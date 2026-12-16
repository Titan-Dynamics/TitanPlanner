using System;
using System.Collections.Generic;
using System.Linq;

namespace MissionPlanner.Utilities
{
    /// <summary>
    /// A log's time in the air, distance flown and farthest from home, over all its flights together, counted step for
    /// step as the UAV Log Viewer counts them (its src/shared/lib/flightStats.js), so that the Log Index and the viewer
    /// say the same for a log. Change one with the other.
    /// </summary>
    public sealed class FlightTotals
    {
        // in the air: armed, with more throttle or ground speed than this
        private const double FlyingThrottle = 12; // %
        private const double FlyingSpeed = 3; // m/s
        // slower than this is standing still: GPS noise, not distance (ArduPilot's OSD uses the same)
        private const double StandingStillSpeed = 0.178; // m/s
        // a longer gap in the log is not counted as flown at the speed before it
        private const double MostGap = 10000; // ms
        // a position this far from home is a glitch
        private const double MostFromHome = 500000; // m
        private const double EarthRadius = 6371008.8; // m

        /// <summary>Values at their times (ms, in the log's order).</summary>
        public sealed class Series
        {
            public List<double> Times { get; } = new List<double>();
            public List<double> Values { get; } = new List<double>();

            public void Add(double time, double value)
            {
                Times.Add(time);
                Values.Add(value);
            }
        }

        /// <summary>A position (degrees) at its time (ms).</summary>
        public struct Point
        {
            public double Time, Lat, Lng;

            public Point(double time, double lat, double lng)
            {
                Time = time;
                Lat = lat;
                Lng = lng;
            }
        }

        /// <summary>What is counted from, as a log's reader gives it.</summary>
        public sealed class Flight
        {
            /// <summary>When the vehicle was armed (true) and disarmed. A log that doesn't say is one flight.</summary>
            public List<KeyValuePair<double, bool>> Armed { get; } = new List<KeyValuePair<double, bool>>();

            /// <summary>Ground speed (m/s), null for a log without it.</summary>
            public Series Speed { get; set; }

            /// <summary>Throttle (%), from each message that has one; the most of them counts.</summary>
            public List<Series> Throttle { get; } = new List<Series>();

            public List<Point> Track { get; } = new List<Point>();

            /// <summary>Adds when the vehicle was armed or disarmed, if that is a change.</summary>
            public void AddArmed(double time, bool armed)
            {
                if (Armed.Count == 0 || Armed[Armed.Count - 1].Value != armed)
                    Armed.Add(new KeyValuePair<double, bool>(time, armed));
            }
        }

        /// <summary>Seconds in the air; null without speed or throttle.</summary>
        public double? AirTime { get; private set; }

        /// <summary>Meters over the ground while armed; null without speed.</summary>
        public double? Distance { get; private set; }

        /// <summary>Meters over the ground from where the vehicle was armed, at the most; null without positions.</summary>
        public double? MostAway { get; private set; }

        public static FlightTotals Count(Flight flight)
        {
            var totals = new FlightTotals();
            totals.CountTimeAndDistance(flight);
            totals.CountMostAway(flight);
            return totals;
        }

        private void CountTimeAndDistance(Flight flight)
        {
            var series = new[] {flight.Speed}.Concat(flight.Throttle).Where(a => a != null && a.Times.Count > 0).ToList();
            if (series.Count == 0)
                return;

            var times = series.SelectMany(a => a.Times).ToArray();
            Array.Sort(times);
            var arming = new ArmingReader(flight.Armed);
            var speed = flight.Speed == null ? null : new Reader(flight.Speed);
            var throttle = flight.Throttle.Select(a => new Reader(a)).ToArray();

            double airTime = 0, distance = 0;
            for (int i = 0; i + 1 < times.Length; i++)
            {
                double time = times[i];
                double metersPerSecond = speed?.At(time) ?? 0;
                double percent = 0;
                foreach (var reader in throttle)
                    percent = Math.Max(percent, reader.At(time));
                if (arming.At(time) < 0)
                    continue;

                double seconds = Math.Min(times[i + 1] - time, MostGap) / 1000;
                if (percent > FlyingThrottle || metersPerSecond > FlyingSpeed)
                    airTime += seconds;
                if (metersPerSecond >= StandingStillSpeed)
                    distance += metersPerSecond * seconds;
            }

            AirTime = airTime;
            if (flight.Speed != null && flight.Speed.Times.Count > 0)
                Distance = distance;
        }

        // home is where the vehicle was armed, where ArduPilot sets it
        private void CountMostAway(Flight flight)
        {
            if (flight.Track.Count == 0)
                return;

            var arming = new ArmingReader(flight.Armed);
            int last = -1;
            var home = new Point();
            double most = 0;
            foreach (var point in flight.Track)
            {
                int current = arming.At(point.Time);
                if (current < 0)
                    continue;

                if (current != last)
                {
                    last = current;
                    home = point;
                }

                double away = GroundDistance(home, point);
                if (away < MostFromHome)
                    most = Math.Max(most, away);
            }

            MostAway = most;
        }

        /// <summary>Meters between two positions, along the ground.</summary>
        public static double GroundDistance(Point a, Point b)
        {
            const double radians = Math.PI / 180;
            double lat = Math.Sin((b.Lat - a.Lat) * radians / 2), lng = Math.Sin((b.Lng - a.Lng) * radians / 2);
            double h = lat * lat + Math.Cos(a.Lat * radians) * Math.Cos(b.Lat * radians) * lng * lng;
            return 2 * EarthRadius * Math.Asin(Math.Min(1, Math.Sqrt(h)));
        }

        /// <summary>
        /// Reads a series forwards: its last value at or before each time asked for, 0 before the first and once that
        /// value is older than the longest gap.
        /// </summary>
        private sealed class Reader
        {
            private readonly Series _series;
            private int _at = -1;

            public Reader(Series series)
            {
                _series = series;
            }

            public double At(double time)
            {
                while (_at + 1 < _series.Times.Count && _series.Times[_at + 1] <= time)
                    _at++;
                return _at >= 0 && time - _series.Times[_at] <= MostGap ? _series.Values[_at] : 0;
            }
        }

        /// <summary>Which arming a time belongs to (asked for in order): its number, or -1 while disarmed.</summary>
        private sealed class ArmingReader
        {
            private readonly List<KeyValuePair<double, bool>> _changes;
            private int _at = -1;

            public ArmingReader(List<KeyValuePair<double, bool>> changes)
            {
                _changes = changes;
            }

            public int At(double time)
            {
                if (_changes.Count == 0)
                    return 0;

                while (_at + 1 < _changes.Count && _changes[_at + 1].Key <= time)
                    _at++;
                return _at >= 0 && _changes[_at].Value ? _at : -1;
            }
        }
    }
}
