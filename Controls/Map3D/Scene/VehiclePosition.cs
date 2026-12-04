using System;

namespace MissionPlanner.Controls.Scene3D
{
    /// <summary>
    /// Whether a vehicle's messages say where it is now. CurrentState keeps the last latitude and longitude it was told,
    /// from an earlier connection too, and takes GPS_RAW_INT's without a fix, so a position there isn't one by itself.
    /// The vehicle has one when, lately: its position estimate (GLOBAL_POSITION_INT) is away from 0, 0, its GPS has a
    /// 2D fix or better, or a high-latency report (HIGH_LATENCY2) gives one. Until then the 3D map stays on the 2D map's
    /// position.
    /// </summary>
    public static class VehiclePosition
    {
        /// <summary>
        /// How old a GLOBAL_POSITION_INT or GPS_RAW_INT may be, against the latest heartbeat: a link that drops stops the
        /// heartbeats too, so the vehicle stays where it was last seen; one that loses a few position messages keeps it.
        /// </summary>
        public const double FreshSeconds = 10;

        /// <summary>How old a HIGH_LATENCY2 may be: it comes seconds to minutes apart.</summary>
        public const double HighLatencyFreshSeconds = 120;

        /// <summary>A position message: when it came, where it says (1e7 degrees), and GPS_RAW_INT's fix type.</summary>
        public struct Report
        {
            public DateTime Time;
            public int Lat;
            public int Lon;
            public int FixType;

            public bool Located => Lat != 0 && Lon != 0 && Lat != int.MaxValue && Lon != int.MaxValue;
        }

        /// <param name="now">The latest heartbeat's arrival (or the time now without one): a log plays in its own time.</param>
        public static bool Known(DateTime now, Report? estimate, Report? gps, Report? highLatency)
        {
            if (estimate.HasValue && estimate.Value.Located && Fresh(now, estimate.Value.Time, FreshSeconds))
                return true;

            // GPS_FIX_TYPE: 2 is a 2D fix, and up from there
            if (gps.HasValue && gps.Value.FixType >= 2 && gps.Value.Located && Fresh(now, gps.Value.Time, FreshSeconds))
                return true;

            return highLatency.HasValue && highLatency.Value.Located &&
                   Fresh(now, highLatency.Value.Time, HighLatencyFreshSeconds);
        }

        private static bool Fresh(DateTime now, DateTime time, double seconds)
        {
            return Math.Abs((now - time).TotalSeconds) <= seconds;
        }
    }
}
