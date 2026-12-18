using System;
using System.Collections.Generic;
using System.Linq;
using MissionPlanner.Utilities.Mission;

namespace MissionPlanner.Utilities
{
    /// <summary>
    /// Where a waypoint added into a mission goes: on the way between the items either side of it, so it is on the map
    /// beside them, to be dragged where it is wanted.
    /// </summary>
    public static class NewWaypoint
    {
        /// <summary>
        /// Where a waypoint added at <paramref name="at"/> goes: halfway between the places before and after it, or, with a
        /// place on one side only, on from that one by half the way to it from the next one on that side. Before the first
        /// is home, and a return to launch is at home. Null where there is nothing to go by.
        /// </summary>
        /// <param name="items">The mission, without the new waypoint.</param>
        /// <param name="at">Where it goes: before the item there, or at the end.</param>
        /// <param name="home">Home, null where it isn't known.</param>
        public static PointLatLngAlt Place(IList<Locationwp> items, int at, PointLatLngAlt home)
        {
            if (home != null && home.Lat == 0 && home.Lng == 0)
                home = null;
            at = Math.Max(0, Math.Min(items.Count, at));

            var before = Places(items, at - 1, -1, home);
            var after = Places(items, at, 1, home);
            var last = before.FirstOrDefault();
            var next = after.FirstOrDefault();
            if (last != null && next != null)
                return Along(last, next, 0.5);

            var near = last ?? next;
            if (near == null)
                return null;
            var far = (last != null ? before : after).Skip(1).FirstOrDefault(a => a.GetDistance(near) > 1);
            return far == null ? null : Along(far, near, 1.5);
        }

        // the places on one side, nearest first: the items' that are on the way, and home before the first
        private static IEnumerable<PointLatLngAlt> Places(IList<Locationwp> items, int from, int step, PointLatLngAlt home)
        {
            for (int i = from; i >= 0 && i < items.Count; i += step)
            {
                var item = items[i];
                if (item.id == (ushort) MAVLink.MAV_CMD.RETURN_TO_LAUNCH)
                {
                    if (home != null)
                        yield return home;
                }
                else if (CommandUtils.IsNode(item) && CommandUtils.HasLocation(item))
                {
                    yield return new PointLatLngAlt(item.lat, item.lng);
                }
            }

            if (step < 0 && home != null)
                yield return home;
        }

        // the place a share of the way from one to the other, past it for more than 1
        private static PointLatLngAlt Along(PointLatLngAlt from, PointLatLngAlt to, double share)
        {
            double lng = to.Lng - from.Lng;
            // the short way round
            if (lng > 180)
                lng -= 360;
            else if (lng < -180)
                lng += 360;
            lng = from.Lng + lng * share;
            if (lng > 180)
                lng -= 360;
            else if (lng < -180)
                lng += 360;
            double lat = Math.Max(-90, Math.Min(90, from.Lat + (to.Lat - from.Lat) * share));
            return new PointLatLngAlt(lat, lng);
        }
    }
}
