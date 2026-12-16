using System;
using System.Collections.Generic;
using MissionPlanner.Utilities.Mission;

namespace MissionPlanner.Utilities
{
    /// <summary>
    /// How far along its mission a vehicle is, in meters: the points the route passes in the mission's order, from home,
    /// without jumps, and not what it only points at or marks (an ROI, a landing sequence's start).
    /// </summary>
    public static class MissionProgress
    {
        /// <summary>The length of the leg to each point, the first point's 0.</summary>
        /// <param name="home">Null or at 0, 0 where it isn't known: the route starts at its first point then.</param>
        /// <param name="items">The mission's items, waypoint 1 first.</param>
        /// <param name="waypoint">The one the vehicle is on its way to.</param>
        /// <param name="toWaypoint">
        /// The distance along the route to it; to the last point before it where it has no position, such as a takeoff.
        /// </param>
        public static List<double> Legs(PointLatLngAlt home, IList<Locationwp> items, int waypoint, out double toWaypoint)
        {
            var legs = new List<double>();
            PointLatLngAlt last = CommandUtils.KnownHome(home);
            toWaypoint = 0;
            if (last != null)
                legs.Add(0);

            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                if (!CommandUtils.IsNode(item))
                    continue;

                var point = CommandUtils.HasLocation(item) ? new PointLatLngAlt(item)
                    : item.id == (ushort) MAVLink.MAV_CMD.RETURN_TO_LAUNCH ? CommandUtils.KnownHome(home) : null;
                if (point == null)
                    continue;

                double length = last == null ? 0 : last.GetDistance(point);
                legs.Add(length);
                last = point;
                if (i + 1 <= waypoint)
                    toWaypoint += length;
            }

            return legs;
        }
    }
}
