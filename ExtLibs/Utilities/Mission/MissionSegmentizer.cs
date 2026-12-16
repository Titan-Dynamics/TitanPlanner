using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using MissionPlanner.Utilities.Mission;
using static MissionPlanner.Utilities.Mission.CommandUtils;

namespace MissionPlanner.Utilities
{
    /// <summary>
    /// Flags describing a segment's role in the mission. Multiple flags can be combined.
    /// </summary>
    [Flags]
    public enum SegmentFlags
    {
        None = 0,
        Alternate = 1 << 0, // All jumps and non-jump (spline) segments whose shape depends on a jump segment
        UnknownCommand = 1 << 1,
        FromTakeoff = 1 << 2,
        FromBookmark = 1 << 3,
        ReturnPath = 1 << 4,
        LandSequence = 1 << 5,
    }

    /// <summary>
    /// The geometric shape of a rendered segment.
    /// </summary>
    public enum SegmentKind
    {
        Straight,
        Spline,
        LoiterArc,
        ArcTurn,
    }

    /// <summary>
    /// Converts a <see cref="MissionGraph"/> into renderable path segments
    /// (straight lines, splines, and loiter arcs) for map display.
    /// </summary>
    public class MissionSegmentizer
    {
        /// <summary>
        /// A renderable path segment between two mission nodes (or around a loiter).
        /// </summary>
        public sealed class Segment
        {
            public SegmentKind Kind;
            public SegmentFlags Flags;
            public MissionNode StartNode;
            public MissionNode EndNode;         // null for loiter arcs
            public List<PointLatLngAlt> Path;
            /// <summary>Midpoint along the path, used for plus-marker placement.</summary>
            public PointLatLngAlt Midpoint;
        }

        sealed class LoiterInfo
        {
            public MissionNode Node;
            public PointLatLngAlt Center;
            public double? EntryBearing;
            public double? ExitBearing;
            public double Radius;
            public bool IsClockwise;
            public SegmentFlags Flags = SegmentFlags.None;
        }

        /// <summary>
        /// Generates all renderable segments from the graph edges, including
        /// loiter arcs and bookmark pointer lines.
        /// </summary>
        static public List<Segment> BuildSegments(MissionGraph graph, VehicleClass vehicleClass, double loiterRadius)
        {
            var segments = new List<Segment>();
            var landingEdges = new HashSet<MissionEdge>();
            var returnPathEdges = new HashSet<MissionEdge>();

            // Construct bookmark segments and also traverse and record landing sequence edges
            foreach (var bookmark in graph.Bookmarks)
            {
                // Find sequence edges for landing sequence bookmarks
                HashSet<MissionEdge> outputEdges;
                switch (bookmark.Command.id)
                {
                    case (ushort)MAVLink.MAV_CMD.DO_LAND_START:
                        outputEdges = landingEdges;
                        break;
                    case (ushort)MAVLink.MAV_CMD.DO_RETURN_PATH_START:
                        outputEdges = returnPathEdges;
                        break;
                    default:
                        outputEdges = null;
                        break;
                }
                if (outputEdges != null && bookmark.Target != null)
                {
                    CollectReachableEdges(
                        bookmark.Target,
                        stopAtNode: node => EndsOnGround(node.Command.id),
                        edges: outputEdges
                    );
                }

                // Generate bookmark pointer segments
                if (!HasLocation(bookmark.Command))
                {
                    continue;
                }
                var targetNode = bookmark.Target;
                if (targetNode == null || !HasLocation(targetNode.Command))
                {
                    continue;
                }
                var segment = new Segment
                {
                    Kind = SegmentKind.Straight,
                    Flags = SegmentFlags.FromBookmark | SegmentFlags.Alternate,
                    EndNode = targetNode,
                    Path = new List<PointLatLngAlt>
                    {
                        new PointLatLngAlt(bookmark.Command),
                        new PointLatLngAlt(targetNode.Command)
                    },
                };
                segments.Add(segment);
            }

            var loiters = new Dictionary<MissionNode, LoiterInfo>();
            LoiterInfo LoiterAt(MissionNode node)
            {
                if (!loiters.TryGetValue(node, out var info) &&
                    TryGetOrbit(node.Command, vehicleClass, loiterRadius, out double radius))
                {
                    loiters[node] = info = new LoiterInfo
                    {
                        Node = node,
                        Center = new PointLatLngAlt(node.Command),
                        Radius = Math.Abs(radius),
                        IsClockwise = radius >= 0,
                    };
                }
                return info;
            }

            foreach (var edge in graph.Edges)
            {
                // a takeoff, or a landing without a position, is where the vehicle already is
                if (!HasLocation(edge.ToNode.Command) &&
                    (IsTakeoff(edge.ToNode.Command.id) || IsLand(edge.ToNode.Command.id)))
                {
                    continue;
                }

                if (IsTakeoff(edge.FromNode.Command.id))
                {
                    bool again = false;
                    foreach (var start in GetTakeoffLocations(edge.FromNode, graph.Home))
                    {
                        AddEdge(edge, start, again);
                        again = true;
                    }
                }
                else if (HasLocation(edge.FromNode.Command))
                {
                    AddEdge(edge, null, false);
                }
            }

            // The line or curve along an edge, from the edge's source or where it takes off from.
            // `again` is one of the other places a takeoff is jumped back to from.
            void AddEdge(MissionEdge edge, PointLatLngAlt takeoffPos, bool again)
            {
                var a = edge.FromNode;
                var b = edge.ToNode;
                var destPos = GetNodeLocation(b, graph.Home);
                if (destPos == null)
                {
                    return;
                }

                var srcPos = takeoffPos ?? new PointLatLngAlt(a.Command);
                // only the mission's own order says how a loiter is entered and left, unless jumps are all there is
                bool primary = !edge.IsJump && !again;

                var from = LoiterAt(a);
                var to = LoiterAt(b);
                if (from != null)
                {
                    if (to != null && AreColocated(from, to))
                    {
                        // The same circle: on round it, and entered and left by the ways into and out of both
                        if (primary)
                        {
                            loiters[b] = from;
                        }
                        return;
                    }
                    var exitBearing = GetLoiterExitBearing(a, destPos, from, vehicleClass);
                    if (primary || !from.ExitBearing.HasValue)
                    {
                        from.ExitBearing = exitBearing;
                    }
                    srcPos = from.Center.newpos(exitBearing, from.Radius);
                }
                if (to != null)
                {
                    var entryBearing = GetLoiterEntryBearing(srcPos, to);
                    if (primary || !to.EntryBearing.HasValue)
                    {
                        to.EntryBearing = entryBearing;
                    }
                    destPos = to.Center.newpos(entryBearing, to.Radius);
                }

                SegmentFlags flags = SegmentFlags.None;
                if (!TryGetSegmentKind(b, out SegmentKind kind))
                {
                    flags |= SegmentFlags.UnknownCommand;
                }
                if (!primary)
                {
                    flags |= SegmentFlags.Alternate;
                }
                if (IsTakeoff(a.Command.id))
                {
                    flags |= SegmentFlags.FromTakeoff;
                }

                // Mark one (only one) of the landing/return/go-around flags
                var sequence = landingEdges.Contains(edge) ? SegmentFlags.LandSequence
                    : returnPathEdges.Contains(edge) ? SegmentFlags.ReturnPath
                    : SegmentFlags.None;
                flags |= sequence;

                // a loiter is part of the same sequence, but not of a takeoff or an unknown command next to it
                if (from != null)
                {
                    from.Flags |= sequence;
                }
                if (to != null)
                {
                    to.Flags |= sequence;
                }

                switch (kind)
                {
                    case SegmentKind.Straight:
                    default:
                        // nothing to draw where it doesn't go anywhere
                        if (srcPos.GetDistance2(destPos) > 0.01)
                        {
                            segments.Add(GenerateStraightSegment(edge, flags, srcPos, destPos));
                        }
                        break;
                    case SegmentKind.Spline:
                        segments.AddRange(GenerateSplineSegments(graph, edge, flags, srcPos));
                        break;
                    case SegmentKind.ArcTurn:
                        segments.Add(GenerateArcSegment(edge, flags, srcPos, destPos));
                        break;
                }
            }

            // the ones nothing leads to or from too
            foreach (var node in graph.Nodes)
            {
                LoiterAt(node);
            }
            foreach (var loiterInfo in new HashSet<LoiterInfo>(loiters.Values))
            {
                segments.AddRange(GenerateLoiterArcSegments(loiterInfo));
            }

            return segments;
        }

        private static bool AreColocated(LoiterInfo a, LoiterInfo b)
        {
            return a == b || (a.Radius == b.Radius && a.IsClockwise == b.IsClockwise &&
                              a.Center.GetDistance2(b.Center) < 0.01 * a.Radius);
        }

        static double GetAngleDiff(double entryBearing, double exitBearing, bool isClockwise)
        {
            double sign = isClockwise ? 1.0 : -1.0;
            while (sign * exitBearing < sign * entryBearing)
            {
                exitBearing += sign * 360.0;
            }
            var angleDiff = Math.Abs(exitBearing - entryBearing);
            return angleDiff;
        }

        static bool TryGetSegmentKind(MissionNode dest, out SegmentKind kind)
        {
            switch (dest.Command.id)
            {
                case (ushort)MAVLink.MAV_CMD.SPLINE_WAYPOINT:
                    kind = SegmentKind.Spline;
                    return true;
                case (ushort)MAVLink.MAV_CMD.WAYPOINT:
                case (ushort)MAVLink.MAV_CMD.LOITER_UNLIM:
                case (ushort)MAVLink.MAV_CMD.LOITER_TURNS:
                case (ushort)MAVLink.MAV_CMD.LOITER_TIME:
                case (ushort)MAVLink.MAV_CMD.LOITER_TO_ALT:
                case (ushort)MAVLink.MAV_CMD.RETURN_TO_LAUNCH:
                case (ushort)MAVLink.MAV_CMD.LAND:
                case (ushort)MAVLink.MAV_CMD.LAND_LOCAL:
                case (ushort)MAVLink.MAV_CMD.VTOL_LAND:
                case (ushort)MAVLink.MAV_CMD.PAYLOAD_PLACE:
                    kind = SegmentKind.Straight;
                    return true;
                case (ushort)MAVLink.MAV_CMD.ARC_WAYPOINT:
                    kind = SegmentKind.ArcTurn;
                    return true;
                default:
                    kind = SegmentKind.Straight;
                    return false;
            }
        }

        static Segment GenerateArcSegment(MissionEdge edge, SegmentFlags flags, PointLatLngAlt srcPos, PointLatLngAlt destPos, int samplesPerFullTurn = 40)
        {
            // kept in whole degrees
            var arcAngleDeg = Math.Truncate((double)edge.ToNode.Command.p1);
            var halfAngleRad = arcAngleDeg * Math.PI / 360.0;
            var sinHalf = Math.Sin(halfAngleRad);

            // On flat ground around the source, east and north in meters, so that it ends on the destination
            // however wide the circle. (Half the chord each way from its middle.)
            const double metersPerDegree = 6371000.0 * Math.PI / 180.0;
            var metersPerLng = metersPerDegree * Math.Max(1e-6, Math.Cos(srcPos.Lat * Math.PI / 180.0));
            var halfEast = (destPos.Lng - srcPos.Lng) * metersPerLng / 2.0;
            var halfNorth = (destPos.Lat - srcPos.Lat) * metersPerDegree / 2.0;

            // Fall back to straight when sin(angle/2) is near zero (radius blows up). The threshold
            // is 1 degree from multiples of 360, as in ArduPilot's SCurve, which also flies an arc
            // between two waypoints at the same place as nothing. An angle that isn't a number fails
            // the comparison too.
            const double halfTolerance = 0.5 * Math.PI / 180.0;
            if (!(Math.Abs(sinHalf) >= Math.Sin(halfTolerance) - 1e-12) || halfEast * halfEast + halfNorth * halfNorth < 1e-4)
            {
                return GenerateStraightSegment(edge, flags, srcPos, destPos);
            }

            // Signed perpendicular offset from chord midpoint to arc center, as a share of half the chord.
            // Positive means center is to the right of the chord (looking from src to dest) and negative
            // means left. tan(half) naturally handles all four cases: CW/CCW and <180/>180.
            var offset = 1.0 / Math.Tan(halfAngleRad);
            var centerEast = halfEast + halfNorth * offset;
            var centerNorth = halfNorth - halfEast * offset;

            // AP supports angles beyond 360 (e.g. 540 = full circle then semicircle). We strip off
            // full turns beyond two turns to bound the vertex counts; two turns (not one) so the
            // midpoint marker doesn't land on top of either endpoint.
            var absAngle = Math.Abs(arcAngleDeg);
            if (absAngle > 720.0)
                absAngle -= Math.Ceiling((absAngle - 720.0) / 360.0) * 360.0;
            int samples = Math.Max(2, (int)(samplesPerFullTurn * absAngle / 360.0) + 2);
            var drawSweep = Math.Sign(arcAngleDeg) * absAngle * Math.PI / 180.0;

            // the source, turned clockwise about the center
            PointLatLngAlt PointAt(double t)
            {
                double cos = Math.Cos(drawSweep * t), sin = Math.Sin(drawSweep * t);
                double east = centerEast - centerEast * cos - centerNorth * sin;
                double north = centerNorth + centerEast * sin - centerNorth * cos;
                return new PointLatLngAlt(srcPos.Lat + north / metersPerDegree, srcPos.Lng + east / metersPerLng, srcPos.Alt);
            }

            var path = new List<PointLatLngAlt>(samples + 1);
            for (int i = 0; i <= samples; i++)
            {
                path.Add(PointAt(i / (double)samples));
            }

            return new Segment
            {
                Kind = SegmentKind.ArcTurn,
                Flags = flags,
                StartNode = edge.FromNode,
                EndNode = edge.ToNode,
                Path = path,
                Midpoint = PointAt(0.5),
            };
        }

        static Segment GenerateStraightSegment(MissionEdge edge, SegmentFlags flags, PointLatLngAlt srcPos, PointLatLngAlt destPos)
        {
            var src = edge.FromNode;
            var dest = edge.ToNode;
            var distance = srcPos.GetDistance2(destPos);
            var midpoint = srcPos;
            if (distance > 1e-6)
            {
                var bearing = srcPos.GetBearing(destPos);
                midpoint = srcPos.newpos(bearing, distance / 2.0);
            }
            return new Segment
            {
                Kind = SegmentKind.Straight,
                Flags = flags,
                StartNode = src,
                EndNode = dest,
                Path = new List<PointLatLngAlt>
                {
                    srcPos,
                    destPos
                },
                Midpoint = midpoint,
            };
        }

        static List<Segment> GenerateSplineSegments(MissionGraph graph, MissionEdge edge, SegmentFlags flags, PointLatLngAlt srcPos)
        {
            var src = edge.FromNode;
            var dest = edge.ToNode;
            var segments = new List<Segment>();

            // Each way into the source and on from the destination bends the curve its own way. They are all the same
            // where the vehicle stops.
            var starts = new List<KeyValuePair<SplineEndpointType, PointLatLngAlt>>();
            foreach (var inEdge in src.IncomingEdges)
            {
                var prevPos = GetNodeLocation(inEdge.FromNode, graph.Home);
                if (prevPos != null)
                {
                    // home's height is above the sea, and the takeoff's the one it climbed to
                    prevPos.Alt = inEdge.FromNode.Command.alt;
                }
                starts.Add(Endpoint(src, src, prevPos));
            }
            var ends = dest.OutgoingEdges.Select(outEdge => Endpoint(dest, outEdge.ToNode,
                HasLocation(outEdge.ToNode.Command) ? new PointLatLngAlt(outEdge.ToNode.Command) : null)).ToList();

            foreach (var start in Distinct(starts))
            {
                foreach (var end in Distinct(ends))
                {
                    var splineGenerator = new Spline3(
                        start.Value,
                        srcPos,
                        new PointLatLngAlt(dest.Command),
                        end.Value,
                        start.Key,
                        end.Key
                    );
                    segments.Add(
                        new Segment
                        {
                            Kind = SegmentKind.Spline,
                            Flags = flags,
                            StartNode = src,
                            EndNode = dest,
                            Path = splineGenerator.BuildPath(),
                            Midpoint = splineGenerator.GetPointAt(0.5),
                        }
                    );

                    // Every segment generated after this will be non-primary
                    flags |= SegmentFlags.Alternate;
                }
            }
            return segments;
        }

        // How a spline starts or ends at a node: with a stop, in line with a straight leg to the neighbor, or on a curve
        // through both, as `by` (the command of the leg on that side) is a spline.
        static KeyValuePair<SplineEndpointType, PointLatLngAlt> Endpoint(MissionNode at, MissionNode by, PointLatLngAlt neighbor)
        {
            var type = neighbor == null || at.StopsHere || IsSplineStoppedCopter(at.Command) ? SplineEndpointType.Stop
                : by.Command.id == (ushort)MAVLink.MAV_CMD.SPLINE_WAYPOINT ? SplineEndpointType.Spline
                : SplineEndpointType.Straight;
            return new KeyValuePair<SplineEndpointType, PointLatLngAlt>(type, type == SplineEndpointType.Stop ? null : neighbor);
        }

        // one stop however many ways there are to it, and a stop where there is none
        static IEnumerable<KeyValuePair<SplineEndpointType, PointLatLngAlt>> Distinct(
            List<KeyValuePair<SplineEndpointType, PointLatLngAlt>> endpoints)
        {
            bool stopped = endpoints.Count == 0;
            if (stopped)
            {
                yield return new KeyValuePair<SplineEndpointType, PointLatLngAlt>(SplineEndpointType.Stop, null);
            }
            foreach (var endpoint in endpoints)
            {
                if (endpoint.Key != SplineEndpointType.Stop)
                {
                    yield return endpoint;
                }
                else if (!stopped)
                {
                    stopped = true;
                    yield return endpoint;
                }
            }
        }

        /// <summary>
        /// The circle, as the way round it from the entry to the exit and the rest of it. All of it is the way where
        /// they are at the same place, or where one of them isn't known: a loiter goes all the way round at least once.
        /// </summary>
        static List<Segment> GenerateLoiterArcSegments(LoiterInfo loiterInfo)
        {
            const double same = 1; // degrees
            var entry = loiterInfo.EntryBearing ?? loiterInfo.ExitBearing ?? 0;
            var exit = loiterInfo.ExitBearing ?? entry;
            var sweep = GetAngleDiff(entry, exit, loiterInfo.IsClockwise);
            if (sweep < same || sweep > 360 - same)
            {
                return new List<Segment> { GenerateLoiterArcSegment(loiterInfo, entry, 360, loiterInfo.Flags) };
            }
            return new List<Segment>
            {
                GenerateLoiterArcSegment(loiterInfo, entry, sweep, loiterInfo.Flags),
                GenerateLoiterArcSegment(loiterInfo, exit, 360 - sweep, loiterInfo.Flags | SegmentFlags.Alternate),
            };
        }

        static Segment GenerateLoiterArcSegment(LoiterInfo loiterInfo, double bearing, double sweep, SegmentFlags flags, int samplesPerTurn = 40)
        {
            int samples = (int)(samplesPerTurn * sweep / 360.0) + 2;
            var direction = loiterInfo.IsClockwise ? 1.0 : -1.0;
            var path = new List<PointLatLngAlt>();
            for (int i = 0; i <= samples; i++)
            {
                path.Add(loiterInfo.Center.newpos(bearing + direction * sweep * i / samples, loiterInfo.Radius));
            }

            return new Segment()
            {
                Kind = SegmentKind.LoiterArc,
                Flags = flags,
                StartNode = loiterInfo.Node,
                EndNode = null,
                Path = path,
                Midpoint = loiterInfo.Center.newpos(bearing + direction * sweep / 2.0, loiterInfo.Radius),
            };
        }

        static double GetLoiterExitBearing(MissionNode srcNode, PointLatLngAlt destPoint, LoiterInfo loiterInfo, VehicleClass vehicleClass)
        {
            // Copters and rovers go round a number of times from where they came to the circle, and leave from there
            if (vehicleClass != VehicleClass.Plane && loiterInfo.EntryBearing.HasValue)
            {
                var turned = Math.Max(0, srcNode.Command.p1) % 1.0 * 360.0;
                return loiterInfo.EntryBearing.Value + (loiterInfo.IsClockwise ? turned : -turned);
            }

            bool crosstrackTangent = vehicleClass == VehicleClass.Plane && IsLoiterXTrackTangent(srcNode.Command);

            var distance = loiterInfo.Center.GetDistance2(destPoint);

            // If the next point is exactly at the loiter center, just assume it's North
            // (we have to pick somewhere on the circle to exit)
            var bearing = (distance > 1e-6) ? loiterInfo.Center.GetBearing(destPoint) : 0.0;
            if (vehicleClass != VehicleClass.Plane)
            {
                return bearing;
            }

            double bearingChange = 0;
            if (distance < loiterInfo.Radius)
            {
                // When the destination is inside the loiter circle, we can't exit tangentially,
                // The alternative calculation is best explained in this PR: https://github.com/ArduPilot/ardupilot/pull/26102
                bearingChange = 2 * Math.Asin((loiterInfo.Radius - distance) / loiterInfo.Radius / 2) * (180.0 / Math.PI);
            }
            else if (crosstrackTangent)
            {
                // The center, the destination, and the exit point form a right triangle
                // center -> dest point is the hypotenuse
                // center -> exit point -> dest point is the right angle
                // We solve for the angle between the center->dest line and the center->exit line
                // and add that to the bearing to the dest point
                bearingChange = Math.Acos(loiterInfo.Radius / distance) * (180.0 / Math.PI);
            }
            if (loiterInfo.IsClockwise)
            {
                bearingChange = -bearingChange;
            }
            bearing += bearingChange;
            return bearing;
        }

        static double GetLoiterEntryBearing(PointLatLngAlt srcPos, LoiterInfo loiterInfo)
        {
            var distance = loiterInfo.Center.GetDistance2(srcPos);
            return (distance > 1e-6) ? loiterInfo.Center.GetBearing(srcPos) : 0.0;
        }

        /// <summary>
        /// Collects all outgoing edges reachable from <paramref name="startNode"/>,
        /// stopping traversal at nodes matching <paramref name="stopAtNode"/>
        /// (the edge into a stop-node is still included).
        /// </summary>
        static void CollectReachableEdges(
            MissionNode startNode,
            Func<MissionNode, bool> stopAtNode,
            HashSet<MissionEdge> edges)
        {
            var queue = new Queue<MissionNode>();
            var visitedNodes = new HashSet<MissionNode>();

            queue.Enqueue(startNode);
            visitedNodes.Add(startNode);

            while (queue.Count > 0)
            {
                var node = queue.Dequeue();

                foreach (var edge in node.OutgoingEdges)
                {
                    edges.Add(edge);

                    var nextNode = edge.ToNode;
                    if (stopAtNode != null && stopAtNode(nextNode))
                        continue;

                    if (!visitedNodes.Add(nextNode))
                        continue;

                    queue.Enqueue(nextNode);
                }
            }
        }
    }
}
