using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;

namespace MissionPlanner.Utilities
{
    /// <summary>
    /// What the Log Index says about a log, read straight from its file: when it was, the vehicle, its home, and its
    /// totals (<see cref="FlightTotals"/>). Which messages the totals come from, and how their times are taken, is as the
    /// UAV Log Viewer has it (its mavlinkDataExtractor.js and dataflashDataExtractor.js), so that both say the same.
    /// </summary>
    public sealed class LogSummary
    {
        /// <summary>Local time; MinValue for a log that doesn't say.</summary>
        public DateTime Date { get; private set; }

        /// <summary>Seconds from the log's first time to its last (a dataflash log's, from its first fix to its last).</summary>
        public double Duration { get; private set; }

        /// <summary>The vehicle's system id, 0 for a log that doesn't say.</summary>
        public uint SystemId { get; private set; }

        /// <summary>The vehicle's type; null for a log that doesn't say.</summary>
        public string VehicleType { get; private set; }

        /// <summary>Where it was first armed, or first was if it never was; null without positions.</summary>
        public FlightTotals.Point? Home { get; private set; }

        public int Photos { get; private set; }

        public FlightTotals Totals { get; private set; }

        // latitude and longitude are this close to 0 before there is a fix
        private const double NoFix = 0.01;

        private void Finish(FlightTotals.Flight flight)
        {
            Totals = FlightTotals.Count(flight);

            var fixes = flight.Track.Where(a => Math.Abs(a.Lat) > NoFix || Math.Abs(a.Lng) > NoFix).ToList();
            if (fixes.Count == 0)
                return;
            var armed = flight.Armed.Where(a => a.Value).Select(a => a.Key).DefaultIfEmpty(double.MaxValue).First();
            int home = fixes.FindIndex(a => a.Time >= armed);
            Home = fixes[Math.Max(0, home)];
        }

        #region Telemetry logs

        private const int SystemTime = 2, Heartbeat = 0, GpsRaw = 24, Position = 33, VfrHud = 74, Ahrs2 = 178, Ahrs3 = 182,
            CameraFeedback = 180;

        // the first of these the log has gives the time the others count from, as the viewer reads them in this order
        private static readonly uint[] TimeFrom = {SystemTime, Position, GpsRaw, Heartbeat, 30, 163, 22, 253, Ahrs2, Ahrs3, 251, VfrHud};

        // the MAV_TYPEs that are vehicles: a ground station, gimbal, camera or companion computer sends heartbeats too
        private static readonly HashSet<int> Vehicles = new HashSet<int>
            {1, 2, 3, 4, 5, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 19, 20, 21, 22, 23, 24, 25, 28, 29, 35};

        private const int GroundStation = 6;

        // a message that claims to be later than this after the log's start has a broken time
        private const double LongestLog = 8640000000; // ms

        private struct Beat
        {
            public double Time;
            public int Type;
            public bool Armed;
            public uint SystemId;
        }

        /// <summary>
        /// Reads a telemetry log (.tlog); null if told to stop before its end, or if there isn't a message in it.
        /// </summary>
        public static LogSummary ReadTelemetry(Stream log, CancellationToken stop = default(CancellationToken))
        {
            var summary = new LogSummary();
            var firstTimes = new Dictionary<uint, double>();
            var beats = new List<Beat>();
            var hudSpeed = new FlightTotals.Series();
            var hudThrottle = new FlightTotals.Series();
            var positionSpeed = new FlightTotals.Series();
            var tracks = new Dictionary<uint, List<FlightTotals.Point>>();
            double first = double.NaN, last = double.NaN;

            // a payload shorter than its message had zeros at its end
            var payload = new byte[256 + 8];
            bool read = Packets(log, stop, (id, system, time, buffer, start, length) =>
            {
                if (double.IsNaN(first))
                    first = last = time;
                if (time > last && time - first < LongestLog)
                    last = time;
                if (!firstTimes.ContainsKey(id))
                    firstTimes[id] = time;

                switch (id)
                {
                    case CameraFeedback:
                        summary.Photos++;
                        return;
                    case Heartbeat:
                    case VfrHud:
                    case Position:
                    case GpsRaw:
                    case Ahrs2:
                    case Ahrs3:
                        break;
                    default:
                        return;
                }

                Array.Clear(payload, 0, payload.Length);
                Buffer.BlockCopy(buffer, start, payload, 0, length);
                switch (id)
                {
                    case Heartbeat:
                        beats.Add(new Beat {Time = time, Type = payload[4], Armed = (payload[6] & 128) != 0, SystemId = system});
                        break;
                    case VfrHud:
                        hudSpeed.Add(time, BitConverter.ToSingle(payload, 4));
                        hudThrottle.Add(time, BitConverter.ToUInt16(payload, 18));
                        break;
                    case Position:
                        double vx = BitConverter.ToInt16(payload, 20), vy = BitConverter.ToInt16(payload, 22);
                        positionSpeed.Add(time, Math.Sqrt(vx * vx + vy * vy) / 100);
                        AddPosition(tracks, id, time, payload, 4, false);
                        break;
                    case GpsRaw:
                        AddPosition(tracks, id, time, payload, 8, false);
                        break;
                    default:
                        AddPosition(tracks, id, time, payload, 16, id == Ahrs2);
                        break;
                }
            });
            if (!read || double.IsNaN(first))
                return null;

            // as the viewer drops them
            double from = TimeFrom.Where(firstTimes.ContainsKey).Select(a => firstTimes[a]).DefaultIfEmpty(first).First();
            Func<double, bool> sound = time => time - from < LongestLog;
            beats.RemoveAll(a => !sound(a.Time));
            hudSpeed = Sound(hudSpeed, sound);
            hudThrottle = Sound(hudThrottle, sound);
            positionSpeed = Sound(positionSpeed, sound);

            var flight = new FlightTotals.Flight();
            var vehicle = beats.Where(a => Vehicles.Contains(a.Type)).ToList();
            foreach (var beat in vehicle.Count > 0 ? vehicle : beats.Take(1).ToList())
                flight.AddArmed(beat.Time, beat.Armed);

            if (hudSpeed.Times.Count > 0)
            {
                flight.Speed = hudSpeed;
                flight.Throttle.Add(hudThrottle);
            }
            else if (positionSpeed.Times.Count > 0)
            {
                flight.Speed = positionSpeed;
            }

            // the first of these in the log, with positions or without
            foreach (var id in new uint[] {Position, GpsRaw, Ahrs2, Ahrs3})
            {
                if (!tracks.TryGetValue(id, out var track))
                    continue;
                flight.Track.AddRange(track.Where(a => !double.IsNaN(a.Lat) && sound(a.Time)));
                break;
            }

            summary.Finish(flight);

            var named = vehicle.Concat(beats.Where(a => a.Type != GroundStation)).ToList();
            if (named.Count > 0)
            {
                summary.SystemId = named[0].SystemId;
                summary.VehicleType = ((MAVLink.MAV_TYPE) named[0].Type).ToString();
                summary.Date = Time(named[0].Time);
            }
            else
            {
                summary.Date = Time(first);
            }

            summary.Duration = (last - first) / 1000;
            return summary;
        }

        // a message without a position is kept as one that isn't a number, as it still says that the log has them
        private static void AddPosition(Dictionary<uint, List<FlightTotals.Point>> tracks, uint id, double time, byte[] payload,
            int at, bool eitherWillDo)
        {
            if (!tracks.TryGetValue(id, out var track))
                tracks[id] = track = new List<FlightTotals.Point>();
            int lat = BitConverter.ToInt32(payload, at), lng = BitConverter.ToInt32(payload, at + 4);
            bool position = lat != 0 || (eitherWillDo && lng != 0);
            if (position)
                track.Add(new FlightTotals.Point(time, lat / 1e7, lng / 1e7));
            else if (track.Count == 0)
                track.Add(new FlightTotals.Point(time, double.NaN, double.NaN));
        }

        private static FlightTotals.Series Sound(FlightTotals.Series series, Func<double, bool> sound)
        {
            if (series.Times.All(sound))
                return series;
            var kept = new FlightTotals.Series();
            for (int i = 0; i < series.Times.Count; i++)
            {
                if (sound(series.Times[i]))
                    kept.Add(series.Times[i], series.Values[i]);
            }

            return kept;
        }

        private static DateTime Time(double ms)
        {
            // from 2000 to 2100: a log made without a clock has any other
            return ms > 946684800000 && ms < 4102444800000
                ? new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(ms).ToLocalTime()
                : DateTime.MinValue;
        }

        private delegate void Packet(uint id, uint system, double time, byte[] buffer, int payload, int length);

        // each packet whose checksum is right, with the time (ms since 1970) the ground station put before it; false if
        // told to stop
        private static bool Packets(Stream log, CancellationToken stop, Packet found)
        {
            const int longest = 10 + 255 + 2, stamp = 8;
            var infos = MAVLink.MAVLINK_MESSAGE_INFOS;
            var buffer = new byte[1 << 20];
            int have = 0, at = 0;
            bool end = false;
            while (true)
            {
                if (!end && have - at < longest)
                {
                    if (stop.IsCancellationRequested)
                        return false;

                    // what is still to be read moves to the front, with the time before it
                    int keep = Math.Min(at, stamp);
                    Buffer.BlockCopy(buffer, at - keep, buffer, 0, have - at + keep);
                    have -= at - keep;
                    at = keep;
                    while (have < buffer.Length)
                    {
                        int count = log.Read(buffer, have, buffer.Length - have);
                        if (count <= 0)
                        {
                            end = true;
                            break;
                        }

                        have += count;
                    }
                }

                if (at + 1 >= have)
                    return true;

                bool second = buffer[at] == MAVLink.MAVLINK_STX;
                if (!second && buffer[at] != MAVLink.MAVLINK_STX_MAVLINK1)
                {
                    at++;
                    continue;
                }

                int header = second ? 10 : 6, length = buffer[at + 1];
                if (at + header + length + 2 > have)
                {
                    at++;
                    continue;
                }

                uint id = second
                    ? (uint) (buffer[at + 7] | buffer[at + 8] << 8 | buffer[at + 9] << 16)
                    : buffer[at + 5];
                var info = infos.GetMessageInfo(id);
                int checksum = at + header + length;
                if (info.type == null ||
                    Checksum(buffer, at + 1, checksum, info.crc) != (buffer[checksum] | buffer[checksum + 1] << 8))
                {
                    at++;
                    continue;
                }

                ulong time = 0;
                for (int i = at - stamp; at >= stamp && i < at; i++)
                    time = time << 8 | buffer[i];
                found(id, buffer[at + (second ? 5 : 3)], time / 1000.0, buffer, at + header, length);
                at = checksum + 2;
            }
        }

        private static ushort Checksum(byte[] buffer, int from, int to, byte extra)
        {
            ushort crc = 0xffff;
            for (int i = from; i < to; i++)
                crc = MAVLink.MavlinkCRC.crc_accumulate(buffer[i], crc);
            return MAVLink.MavlinkCRC.crc_accumulate(extra, crc);
        }

        #endregion

        #region Dataflash logs

        /// <summary>Reads a dataflash log (.bin, or .log as text); null if told to stop before its end.</summary>
        public static LogSummary ReadDataflash(DFLogBuffer log, CancellationToken stop = default(CancellationToken))
        {
            var summary = new LogSummary();
            var flight = new FlightTotals.Flight();
            try
            {
                foreach (var change in ArmedChanges(log, stop))
                    flight.AddArmed(change.Key, change.Value);
                flight.Speed = GpsSpeed(log, stop, summary);
                foreach (var throttle in new[]
                         {
                             Throttle(log, "CTUN", "ThO", stop),
                             // the lift motors of a quadplane, whose CTUN has the forward one
                             Throttle(log, "QTUN", "ThO", stop),
                             Throttle(log, "THR", "ThrOut", stop)
                         })
                {
                    if (throttle != null)
                        flight.Throttle.Add(throttle);
                }

                flight.Track.AddRange(Track(log, stop));
                summary.Photos = Items(log, "CAM", stop).Count();
            }
            catch (OperationCanceledException)
            {
                return null;
            }

            summary.Finish(flight);
            return summary;
        }

        private static IEnumerable<DFLog.DFItem> Items(DFLogBuffer log, string type, CancellationToken stop)
        {
            foreach (var item in log.GetEnumeratorType(type))
            {
                stop.ThrowIfCancellationRequested();
                yield return item;
            }
        }

        // a field of the messages of a type, with their times: none for a log without either
        private static IEnumerable<KeyValuePair<double, object>> Fields(DFLogBuffer log, string type, string field,
            CancellationToken stop)
        {
            var name = type.Split('[')[0];
            int time = log.dflog.FindMessageOffset(name, "TimeUS"), value = log.dflog.FindMessageOffset(name, field);
            if (time < 0 || value < 0)
                yield break;
            foreach (var item in Items(log, type, stop))
            {
                if (item.raw.Length > Math.Max(time, value))
                    yield return new KeyValuePair<double, object>(Number(item.raw[time]) / 1000, item.raw[value]);
            }
        }

        private static double Number(object value)
        {
            return Convert.ToDouble(value, CultureInfo.InvariantCulture);
        }

        // Plane's STAT says it all along, the ARMED and DISARMED events when it changes. Nothing for a log that doesn't
        // say, as one that only runs while armed and was cut off.
        private static List<KeyValuePair<double, bool>> ArmedChanges(DFLogBuffer log, CancellationToken stop)
        {
            const int armed = 10, disarmed = 11;
            var events = Fields(log, "EV", "Id", stop).Select(a => new KeyValuePair<double, double>(a.Key, Number(a.Value)))
                .Where(a => a.Value == armed || a.Value == disarmed)
                .Select(a => new KeyValuePair<double, bool>(a.Key, a.Value == armed)).ToList();
            if (events.Count > 0)
            {
                // disarmed first: the log started armed
                if (!events[0].Value)
                    events.Insert(0, new KeyValuePair<double, bool>(double.NegativeInfinity, true));
                return events;
            }

            var states = Fields(log, "STAT", "Armed", stop)
                .Select(a => new KeyValuePair<double, bool>(a.Key, Number(a.Value) == 1)).ToList();
            if (states.Count > 0)
                return states;

            // it also logs while disarmed, and never said it was armed
            int name = log.dflog.FindMessageOffset("PARM", "Name"), value = log.dflog.FindMessageOffset("PARM", "Value");
            if (name >= 0 && value >= 0)
            {
                foreach (var item in Items(log, "PARM", stop))
                {
                    if (item.raw.Length <= Math.Max(name, value) || item.raw[name].ToString().Trim() != "LOG_DISARMED")
                        continue;
                    if (Number(item.raw[value]) > 0)
                        states.Add(new KeyValuePair<double, bool>(double.NegativeInfinity, false));
                    break;
                }
            }

            return states;
        }

        // GPS, or GPS[0] and GPS[1] in a log that has both under that name
        private static IEnumerable<string> Receivers(DFLogBuffer log)
        {
            if (!log.dflog.logformat.TryGetValue("GPS", out var format))
                return new string[0];
            return log.InstanceType.TryGetValue(format.Id, out var instances)
                ? new[] {"0", "1"}.Where(instances.value.Contains).Select(a => "GPS[" + a + "]")
                : new[] {"GPS"};
        }

        // the ground speed of the first receiver with a 3D fix, while it has one; and the log's date, from it
        private static FlightTotals.Series GpsSpeed(DFLogBuffer log, CancellationToken stop, LogSummary summary)
        {
            int time = log.dflog.FindMessageOffset("GPS", "TimeUS"), speed = log.dflog.FindMessageOffset("GPS", "Spd"),
                status = log.dflog.FindMessageOffset("GPS", "Status");
            foreach (var receiver in Receivers(log))
            {
                var series = new FlightTotals.Series();
                DateTime first = DateTime.MinValue, last = DateTime.MinValue;
                foreach (var item in Items(log, receiver, stop))
                {
                    if (status >= 0 && Number(item.raw[status]) < 3)
                        continue;
                    last = item.time;
                    if (first == DateTime.MinValue)
                        first = last;
                    if (time >= 0 && speed >= 0)
                        series.Add(Number(item.raw[time]) / 1000, Number(item.raw[speed]));
                }

                if (first == DateTime.MinValue)
                    continue;
                summary.Date = first;
                summary.Duration = Math.Max(0, (last - first).TotalSeconds);
                return series.Times.Count > 0 ? series : null;
            }

            return null;
        }

        // in percent: Plane and Rover log percent, the others 0 to 1
        private static FlightTotals.Series Throttle(DFLogBuffer log, string type, string field, CancellationToken stop)
        {
            var values = Fields(log, type, field, stop).Select(a => new KeyValuePair<double, double>(a.Key, Number(a.Value)))
                .ToList();
            if (values.Count == 0)
                return null;

            double scale = values.Any(a => a.Value > 1) ? 1 : 100;
            var series = new FlightTotals.Series();
            foreach (var value in values)
                series.Add(value.Key, value.Value * scale);
            return series;
        }

        // from the first of these the log has, with positions or without, at most five a second
        private static List<FlightTotals.Point> Track(DFLogBuffer log, CancellationToken stop)
        {
            const double apart = 200; // ms
            var track = new List<FlightTotals.Point>();
            var source = new[] {"POS", "AHR2", "SIM"}.Where(log.dflog.logformat.ContainsKey).Concat(Receivers(log))
                .FirstOrDefault();
            if (source == null)
                return track;

            var name = source.Split('[')[0];
            int time = log.dflog.FindMessageOffset(name, "TimeUS"), lat = log.dflog.FindMessageOffset(name, "Lat"),
                lng = log.dflog.FindMessageOffset(name, "Lng");
            if (time < 0 || lat < 0 || lng < 0)
                return track;

            double last = 0;
            foreach (var item in Items(log, source, stop))
            {
                double now = Number(item.raw[time]) / 1000;
                if (now - last < apart)
                    continue;
                last = now;
                var point = new FlightTotals.Point(now, Number(item.raw[lat]), Number(item.raw[lng]));
                if (point.Lat != 0)
                    track.Add(point);
            }

            return track;
        }

        #endregion
    }
}
