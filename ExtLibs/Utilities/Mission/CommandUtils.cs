using System;
using System.Collections.Generic;
using System.Linq;

namespace MissionPlanner.Utilities.Mission
{
    /// <summary>
    /// Classification helpers for MAV_CMD command IDs and Locationwp items.
    /// </summary>
    public static class CommandUtils
    {
        public static bool IsLoiter(ushort cmd)
        {
            return cmd == (ushort)MAVLink.MAV_CMD.LOITER_UNLIM ||
                   cmd == (ushort)MAVLink.MAV_CMD.LOITER_TIME ||
                   cmd == (ushort)MAVLink.MAV_CMD.LOITER_TURNS ||
                   cmd == (ushort)MAVLink.MAV_CMD.LOITER_TO_ALT;
        }

        public static bool IsTakeoff(ushort cmd)
        {
            return cmd == (ushort)MAVLink.MAV_CMD.TAKEOFF ||
                   cmd == (ushort)MAVLink.MAV_CMD.TAKEOFF_LOCAL ||
                   cmd == (ushort)MAVLink.MAV_CMD.VTOL_TAKEOFF;
        }

        public static bool IsLand(ushort cmd)
        {
            return cmd == (ushort)MAVLink.MAV_CMD.LAND ||
                   cmd == (ushort)MAVLink.MAV_CMD.VTOL_LAND ||
                   cmd == (ushort)MAVLink.MAV_CMD.LAND_LOCAL;
        }

        /// <summary>Plane's radius where WP_LOITER_RAD is a meter or less (its LOITER_RADIUS_DEFAULT).</summary>
        public const double PlaneLoiterRadius = 60;

        /// <summary>
        /// The radius a plane flies a loiter command at, as Plane's update_loiter has it.
        /// Sign indicates direction: positive = clockwise, negative = counter-clockwise.
        /// Uses param3 for most loiters, param2 for LOITER_TO_ALT. One of a meter or less is
        /// <paramref name="defaultRadius"/>, its direction too unless the command's is counter-clockwise. A timed
        /// loiter has no radius of its own: the vehicle keeps its direction, and gives back 1 or -1.
        /// </summary>
        /// <exception cref="ArgumentException">Command is not a loiter.</exception>
        public static double LoiterRadius(Locationwp cmd, double defaultRadius)
        {
            double radius;
            switch (cmd.id)
            {
            case (ushort)MAVLink.MAV_CMD.LOITER_TURNS:
            case (ushort)MAVLink.MAV_CMD.LOITER_UNLIM:
                radius = cmd.p3;
                break;
            case (ushort)MAVLink.MAV_CMD.LOITER_TIME:
                radius = cmd.p3 < 0 ? -1 : 0;
                break;
            case (ushort)MAVLink.MAV_CMD.LOITER_TO_ALT:
                radius = cmd.p2;
                break;
            default:
                throw new ArgumentException("Command is not a loiter command");
            }

            // kept in whole meters, so anything under 2 is 1 at the most
            if (Math.Abs(radius) >= 2)
            {
                return radius;
            }
            return radius < 0 ? -Math.Abs(defaultRadius) : defaultRadius;
        }

        /// <summary>
        /// Whether the vehicle flies round this command on a circle, and the circle's radius (positive = clockwise,
        /// negative = counter-clockwise). Planes circle every loiter. Copters and rovers circle LOITER_TURNS, where it
        /// has a radius, and stay at the others.
        /// </summary>
        public static bool TryGetOrbit(Locationwp cmd, VehicleClass vehicleClass, double defaultRadius, out double radius)
        {
            radius = 0;
            if (!IsLoiter(cmd.id) || !HasLocation(cmd))
            {
                return false;
            }
            if (vehicleClass == VehicleClass.Plane)
            {
                radius = LoiterRadius(cmd, Math.Abs(defaultRadius) >= 2 ? defaultRadius
                    : defaultRadius < 0 ? -PlaneLoiterRadius : PlaneLoiterRadius);
                return true;
            }
            if (cmd.id == (ushort)MAVLink.MAV_CMD.LOITER_TURNS && Math.Abs(cmd.p3) >= 1)
            {
                radius = cmd.p3;
                return true;
            }
            return false;
        }

        /// <summary>
        /// Whether the loiter's cross-track line to the next waypoint is
        /// tangent to the loiter circle (param4 over 0) rather than passing
        /// through the center. Only meaningful for non-terminal loiters.
        /// </summary>
        public static bool IsLoiterXTrackTangent(Locationwp cmd)
        {
            return IsLoiter(cmd.id) && !IsTerminal(cmd.id) && cmd.p4 > 0;
        }

        /// <summary>
        /// Returns the radius for the map marker circle drawn around a
        /// waypoint. Loiters use their loiter radius; everything else uses the
        /// WP acceptance radius. Always returns a non-negative value.
        /// </summary>
        public static double MarkerRadius(Locationwp cmd, double defaultLoiterRadius, double defaultWPRadius)
        {
            if (IsLoiter(cmd.id))
            {
                return Math.Abs(LoiterRadius(cmd, defaultLoiterRadius));
            }
            else
            {
                return Math.Abs(defaultWPRadius);
            }
        }

        /// <summary>
        /// Whether the command has a meaningful lat/lon position. Returns false
        /// for takeoffs (ArduPilot ignores their lat/lon) and for commands
        /// without the [hasLocation] MAVLink attribute.
        /// </summary>
        public static bool HasLocation(Locationwp cmd)
        {
            if (!HasLatLon(cmd))
            {
                return false;
            }
            // ArduPilot ignores takeoff lat/lon (vehicle takes off from current
            // position). The MAVLink spec marks these [hasLocation] for the
            // altitude field, probably to indicate that the altitude is stored,
            // but the lat/lon are not meaningful.
            if (IsTakeoff(cmd.id))
            {
                return false;
            }
            return hasLocationAttribute.GetOrAdd(cmd.id, CommandHasLocationAttribute);
        }

        // HasLocation runs many times per item on every rebuild; the reflection result only depends on the id
        static readonly System.Collections.Concurrent.ConcurrentDictionary<ushort, bool> hasLocationAttribute =
            new System.Collections.Concurrent.ConcurrentDictionary<ushort, bool>();

        static bool CommandHasLocationAttribute(ushort id)
        {
            var mavCmdType = typeof(MAVLink.MAV_CMD);
            if (!Enum.IsDefined(mavCmdType, id))
                return true; // unknown, assume positional if lat/lon present
            var name = ((MAVLink.MAV_CMD)id).ToString();
            var memberInfo = mavCmdType.GetMember(name).FirstOrDefault();
            if (memberInfo == null)
                return true; // should not be possible

            return memberInfo
                .GetCustomAttributes(false)
                .OfType<MAVLink.hasLocation>()
                .Any();
        }

        static bool HasLatLon(Locationwp cmd)
        {
            return !(cmd.lat == 0 && cmd.lng == 0) &&
                   !double.IsNaN(cmd.lat) &&
                   !double.IsNaN(cmd.lng);
        }

        /// <summary>
        /// Whether the command ends a flight path with no sequential fallthrough to
        /// the next command (RTL, LOITER_UNLIM, FLIGHT_TERMINATION, DO_RALLY_LAND).
        /// </summary>
        public static bool IsTerminal(ushort cmd)
        {
            return cmd == (ushort)MAVLink.MAV_CMD.DO_RALLY_LAND ||
                   cmd == (ushort)MAVLink.MAV_CMD.RETURN_TO_LAUNCH ||
                   cmd == (ushort)MAVLink.MAV_CMD.DO_FLIGHTTERMINATION ||
                   cmd == (ushort)MAVLink.MAV_CMD.LOITER_UNLIM;
        }

        /// <summary>Whether the vehicle is on the ground after this command, which only a takeoff can follow.</summary>
        public static bool EndsOnGround(ushort cmd)
        {
            return IsLand(cmd) || cmd == (ushort)MAVLink.MAV_CMD.RETURN_TO_LAUNCH;
        }

        /// <summary>
        /// Whether a nav command isn't a node, such as a delay, or a waypoint or loiter at 0, 0, which is here: the
        /// vehicle stops for it at the node before.
        /// </summary>
        public static bool IsStopInPlace(Locationwp cmd)
        {
            return cmd.id > 0 && cmd.id < (ushort)MAVLink.MAV_CMD.LAST && cmd.id != (ushort)MAVLink.MAV_CMD.ROI &&
                   !IsNode(cmd);
        }

        /// <summary>
        /// Whether a command is a connected point in a route (like nav commands
        /// in missions, or polygon fence points). Terminal commands,
        /// takeoffs and landings are nodes even though they may lack a
        /// lat/lon; <see cref="GetNodeLocation"/> has their position.
        /// </summary>
        public static bool IsNode(Locationwp cmd)
        {
            // Despite not being NAV commands, these fence polygon commands are connected nodes
            if (cmd.id == (ushort)MAVLink.MAV_CMD.FENCE_POLYGON_VERTEX_EXCLUSION ||
                cmd.id == (ushort)MAVLink.MAV_CMD.FENCE_POLYGON_VERTEX_INCLUSION)
            {
                return true;
            }

            // The obsolete "ROI" command is in the "NAV" range, but is not actually a NAV command
            if (cmd.id == (ushort)MAVLink.MAV_CMD.ROI)
            {
                return false;
            }

            // These commands terminate the flight, so even though some do not have a location, they get a node
            if (IsTerminal(cmd.id))
            {
                return true;
            }

            // Takeoffs don't have a lat/lon, and a landing without one is where
            // the vehicle is, but both are still nodes: the flight starts or ends there
            if (IsTakeoff(cmd.id) || IsLand(cmd.id))
            {
                return true;
            }

            // Otherwise, anything in the NAV command range that has a location is a connected node
            if (cmd.id < (ushort)MAVLink.MAV_CMD.LAST)
            {
                return HasLocation(cmd);
            }

            return false;
        }

        /// <summary>
        /// Whether the command is a label that marks a point in the mission
        /// sequence without being a navigated waypoint itself
        /// (JUMP_TAG, DO_LAND_START, DO_RETURN_PATH_START).
        /// </summary>
        public static bool IsBookmark(ushort cmd)
        {
            return cmd == (ushort)MAVLink.MAV_CMD.JUMP_TAG ||
                   cmd == (ushort)MAVLink.MAV_CMD.DO_LAND_START ||
                   cmd == (ushort)MAVLink.MAV_CMD.DO_RETURN_PATH_START;
        }

        public static bool IsRegionOfInterest(ushort cmd)
        {
            return cmd == (ushort)MAVLink.MAV_CMD.ROI ||
                   cmd == (ushort)MAVLink.MAV_CMD.DO_SET_ROI ||
                   cmd == (ushort)MAVLink.MAV_CMD.DO_SET_ROI_LOCATION;
        }

        public static bool IsFencePoint(ushort cmd)
        {
            return cmd == (ushort)MAVLink.MAV_CMD.FENCE_POLYGON_VERTEX_EXCLUSION ||
                   cmd == (ushort)MAVLink.MAV_CMD.FENCE_POLYGON_VERTEX_INCLUSION ||
                   cmd == (ushort)MAVLink.MAV_CMD.FENCE_CIRCLE_EXCLUSION ||
                   cmd == (ushort)MAVLink.MAV_CMD.FENCE_CIRCLE_INCLUSION;
        }

        /// <summary>
        /// Resolves the 0-based mission index that a jump command targets. For
        /// DO_JUMP, converts from the 1-based param1. For DO_JUMP_TAG, looks up
        /// the tag in <paramref name="jumpTags"/> (key = tag value, value =
        /// 0-based mission index). Returns false if the tag is not found.
        /// </summary>
        /// <exception cref="ArgumentException">Command is not a jump.</exception>
        public static bool TryGetJumpTarget(Locationwp cmd, Dictionary<int, int> jumpTags, out int jumpTarget)
        {
            switch (cmd.id)
            {
            case (ushort)MAVLink.MAV_CMD.DO_JUMP:
                jumpTarget = (int)cmd.p1 - 1;
                return true;
            case (ushort)MAVLink.MAV_CMD.DO_JUMP_TAG:
                return jumpTags.TryGetValue((int)cmd.p1, out jumpTarget);
            default:
                throw new ArgumentException("Command is not a jump");
            }
        }

        public static bool IsJumpCommand(ushort cmd)
        {
            return cmd == (ushort)MAVLink.MAV_CMD.DO_JUMP ||
                   cmd == (ushort)MAVLink.MAV_CMD.DO_JUMP_TAG;
        }

        /// <summary>
        /// Returns the repeat count for a jump command (param2).
        /// Positive values = finite repeats, negative = jump forever, 0 = don't jump.
        /// </summary>
        /// <exception cref="ArgumentException">Command is not a jump.</exception>
        public static int GetJumpCount(Locationwp cmd)
        {
            if (IsJumpCommand(cmd.id))
            {
                return (int)cmd.p2;
            }
            else
            {
                throw new ArgumentException("Command is not a jump");
            }
        }

        /// <summary>
        /// Whether the copter comes to a stop at this waypoint, affecting the
        /// spline tangent calculation. Waypoints with a delay (param1 > 0), loiter
        /// turns, takeoffs, and landings all cause a stop.
        /// </summary>
        public static bool IsSplineStoppedCopter(Locationwp cmd)
        {
            if (IsTakeoff(cmd.id) || IsLand(cmd.id))
            {
                return true;
            }
            switch (cmd.id)
            {
            case (ushort)MAVLink.MAV_CMD.WAYPOINT:
            case (ushort)MAVLink.MAV_CMD.SPLINE_WAYPOINT:
            case (ushort)MAVLink.MAV_CMD.LOITER_TIME:
                return cmd.p1 > 0;
            case (ushort)MAVLink.MAV_CMD.LOITER_TURNS:
            case (ushort)MAVLink.MAV_CMD.PAYLOAD_PLACE:
                return true;
            default:
                return false;
            }
        }

        /// <summary>
        /// Home, or null until it is known (a home at 0, 0 is one that isn't).
        /// </summary>
        public static PointLatLngAlt KnownHome(PointLatLngAlt home)
        {
            return home == null || (home.Lat == 0 && home.Lng == 0) ? null : home;
        }

        /// <summary>
        /// Where the vehicle is at a node: its own position; home for a return to launch, which ignores any it has (a
        /// rally point may be used instead, which the mission doesn't tell); and for a takeoff, or a landing without a
        /// position, where it comes to it from, as both happen where the vehicle is. A takeoff nothing leads to is at
        /// home. Null where that isn't known.
        /// </summary>
        public static PointLatLngAlt GetNodeLocation(MissionNode node, PointLatLngAlt home)
        {
            var visited = new HashSet<MissionNode>();
            while (node != null && visited.Add(node))
            {
                if (HasLocation(node.Command))
                {
                    return new PointLatLngAlt(node.Command);
                }
                if (node.Command.id == (ushort)MAVLink.MAV_CMD.RETURN_TO_LAUNCH)
                {
                    break;
                }
                if (!IsTakeoff(node.Command.id) && !IsLand(node.Command.id))
                {
                    return null;
                }
                var sequential = node.IncomingEdges.FirstOrDefault(e => !e.IsJump);
                // a takeoff that is only jumped to is also where the mission starts
                node = (sequential ?? (IsLand(node.Command.id) ? node.IncomingEdges.FirstOrDefault() : null))?.FromNode;
            }
            home = KnownHome(home);
            return home == null ? null : new PointLatLngAlt(home);
        }

        /// <summary>
        /// Where a takeoff node takes off from: first where the mission does in its order (home for the first), then
        /// where each jump back to it comes from, landed or in the air, where it only climbs. At the height it climbs to.
        /// </summary>
        /// <exception cref="ArgumentException">Node is not a takeoff.</exception>
        public static List<PointLatLngAlt> GetTakeoffLocations(MissionNode node, PointLatLngAlt home)
        {
            if (!IsTakeoff(node.Command.id))
            {
                throw new ArgumentException("Command is not a takeoff");
            }

            var locations = new List<PointLatLngAlt>();
            foreach (var location in new[] { GetNodeLocation(node, home) }.Concat(
                         node.IncomingEdges.Where(e => e.IsJump).Select(e => GetNodeLocation(e.FromNode, home))))
            {
                if (location != null && !locations.Any(a => a.GetDistance2(location) < 0.1))
                {
                    locations.Add(new PointLatLngAlt(location.Lat, location.Lng, node.Command.alt));
                }
            }
            return locations;
        }
    }
}
