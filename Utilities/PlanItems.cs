using System;
using System.Collections.Generic;

namespace MissionPlanner.Utilities
{
    /// <summary>Whether two missions, fences or sets of rally points are the same.</summary>
    public static class PlanItems
    {
        /// <summary>
        /// Whether they have the same items, as near as the way to a vehicle and back, or into the PLAN screen's table,
        /// leaves them.
        /// </summary>
        /// <param name="frames">Whether an item's altitude frame counts: a fence and rally points are written in one.</param>
        public static bool Same(IList<Locationwp> a, IList<Locationwp> b, bool frames)
        {
            if (a.Count != b.Count)
                return false;

            for (int i = 0; i < a.Count; i++)
            {
                if (a[i].id != b[i].id || !Near(a[i].lat, b[i].lat, 1e-6) || !Near(a[i].lng, b[i].lng, 1e-6) ||
                    !Near(a[i].alt, b[i].alt, 0.02) || !Near(a[i].p1, b[i].p1, 0.01) || !Near(a[i].p2, b[i].p2, 0.01) ||
                    !Near(a[i].p3, b[i].p3, 0.01) || !Near(a[i].p4, b[i].p4, 0.01) ||
                    (frames && Frame(a[i].frame) != Frame(b[i].frame)))
                    return false;
            }

            return true;
        }

        /// <summary>
        /// Whether one is the other, but for what is lost in the PLAN screen's table, which has them as text: an edit of
        /// any size makes them differ.
        /// </summary>
        public static bool Identical(IList<Locationwp> a, IList<Locationwp> b)
        {
            if (a.Count != b.Count)
                return false;

            for (int i = 0; i < a.Count; i++)
            {
                if (a[i].id != b[i].id || a[i].frame != b[i].frame ||
                    !Near(a[i].lat, b[i].lat, 1e-9) || !Near(a[i].lng, b[i].lng, 1e-9) || !Near(a[i].alt, b[i].alt, 1e-3) ||
                    !Near(a[i].p1, b[i].p1, 1e-4) || !Near(a[i].p2, b[i].p2, 1e-4) ||
                    !Near(a[i].p3, b[i].p3, 1e-4) || !Near(a[i].p4, b[i].p4, 1e-4))
                    return false;
            }

            return true;
        }

        // a parameter that isn't set can be NaN
        private static bool Near(double a, double b, double within)
        {
            return double.IsNaN(a) ? double.IsNaN(b) : Math.Abs(a - b) <= within;
        }

        // the same one either way an item is sent
        private static MAVLink.MAV_FRAME Frame(byte frame)
        {
            switch ((MAVLink.MAV_FRAME) frame)
            {
                case MAVLink.MAV_FRAME.GLOBAL_INT:
                    return MAVLink.MAV_FRAME.GLOBAL;
                case MAVLink.MAV_FRAME.GLOBAL_RELATIVE_ALT_INT:
                    return MAVLink.MAV_FRAME.GLOBAL_RELATIVE_ALT;
                case MAVLink.MAV_FRAME.GLOBAL_TERRAIN_ALT_INT:
                    return MAVLink.MAV_FRAME.GLOBAL_TERRAIN_ALT;
                default:
                    return (MAVLink.MAV_FRAME) frame;
            }
        }
    }
}
