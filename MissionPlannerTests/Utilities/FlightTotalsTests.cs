using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MissionPlanner.Utilities.Tests
{
    /// <summary>
    /// A log's time in the air, distance and farthest from home: the UAV Log Viewer's own cases for them
    /// (flightStats.spec.js), as both are to say the same, and reading them from logs.
    /// </summary>
    [TestClass]
    public class FlightTotalsTests
    {
        // a value every second, up to and including the last
        private static FlightTotals.Series PerSecond(int from, int to, double value)
        {
            var series = new FlightTotals.Series();
            for (int second = from; second <= to; second++)
                series.Add(second * 1000, value);
            return series;
        }

        [TestMethod]
        public void TimeAndDistanceAreCountedWhileArmed()
        {
            var flight = new FlightTotals.Flight {Speed = PerSecond(0, 100, 10)};
            flight.AddArmed(20000, true);
            flight.AddArmed(80000, false);
            var totals = FlightTotals.Count(flight);
            Assert.AreEqual(60, totals.AirTime.Value, 0.01);
            Assert.AreEqual(600, totals.Distance.Value, 0.01);
            Assert.IsNull(totals.MostAway);
        }

        [TestMethod]
        public void AHoverIsInTheAirButGoesNowhere()
        {
            var flight = new FlightTotals.Flight {Speed = PerSecond(0, 60, 0.1)};
            flight.Throttle.Add(PerSecond(0, 60, 0));
            flight.Throttle.Add(PerSecond(0, 60, 40));
            var totals = FlightTotals.Count(flight);
            Assert.AreEqual(60, totals.AirTime.Value, 0.01);
            Assert.AreEqual(0, totals.Distance.Value, 0);
        }

        [TestMethod]
        public void StandingArmedOnTheGroundIsNeither()
        {
            var flight = new FlightTotals.Flight {Speed = PerSecond(0, 60, 0.1)};
            flight.AddArmed(0, true);
            flight.Throttle.Add(PerSecond(0, 60, 5));
            var totals = FlightTotals.Count(flight);
            Assert.AreEqual(0, totals.AirTime.Value, 0);
            Assert.AreEqual(0, totals.Distance.Value, 0);
        }

        [TestMethod]
        public void ALongGapIsNotCountedAsFlown()
        {
            var speed = new FlightTotals.Series();
            speed.Add(0, 20);
            speed.Add(1000, 20);
            speed.Add(601000, 20);
            var totals = FlightTotals.Count(new FlightTotals.Flight {Speed = speed});
            // 1 s, and 10 s of the 10 minutes
            Assert.AreEqual(11, totals.AirTime.Value, 0.01);
            Assert.AreEqual(220, totals.Distance.Value, 0.01);
        }

        [TestMethod]
        public void HomeIsWhereEachFlightWasArmed()
        {
            var flight = new FlightTotals.Flight();
            flight.AddArmed(0, true);
            flight.AddArmed(4000, false);
            flight.AddArmed(7000, true);
            flight.Track.Add(new FlightTotals.Point(0, 50, 10));
            flight.Track.Add(new FlightTotals.Point(1000, 50.01, 10));
            // carried away while disarmed
            flight.Track.Add(new FlightTotals.Point(5000, 51, 10));
            flight.Track.Add(new FlightTotals.Point(8000, 51, 10));
            flight.Track.Add(new FlightTotals.Point(9000, 51.02, 10));
            // a glitch
            flight.Track.Add(new FlightTotals.Point(9500, 0, 80));
            Assert.AreEqual(2223.9, FlightTotals.Count(flight).MostAway.Value, 0.2);
        }

        [TestMethod]
        public void ALogWithoutAnyOfItHasNothingToSay()
        {
            var totals = FlightTotals.Count(new FlightTotals.Flight());
            Assert.IsNull(totals.AirTime);
            Assert.IsNull(totals.Distance);
            Assert.IsNull(totals.MostAway);
        }

        private static readonly DateTime Start = new DateTime(2026, 12, 15, 20, 0, 0, DateTimeKind.Utc);

        // a packet as a telemetry log has it: the time in microseconds, high byte first, then the packet
        private static void Write(Stream log, double second, MAVLink.MAVLINK_MSG_ID id, object message, uint system = 3)
        {
            var time = BitConverter.GetBytes(
                (ulong) ((Start.AddSeconds(second) - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds * 1000));
            Array.Reverse(time);
            log.Write(time, 0, time.Length);
            var packet = new MAVLink.MavlinkParse().GenerateMAVLinkPacket20(id, message, false, system, 1);
            log.Write(packet, 0, packet.Length);
        }

        private static void WriteHeartbeat(Stream log, double second, MAVLink.MAV_TYPE type, bool armed, uint system = 3)
        {
            Write(log, second, MAVLink.MAVLINK_MSG_ID.HEARTBEAT,
                new MAVLink.mavlink_heartbeat_t {type = (byte) type, base_mode = (byte) (armed ? 128 : 0)}, system);
        }

        // two minutes: armed at 30 s, flying north at 10 m/s until disarmed at 90 s
        private static MemoryStream TelemetryLog()
        {
            var log = new MemoryStream();
            for (int second = 0; second <= 120; second++)
            {
                bool armed = second >= 30 && second < 90;
                WriteHeartbeat(log, second, MAVLink.MAV_TYPE.GCS, false, 255);
                WriteHeartbeat(log, second, MAVLink.MAV_TYPE.FIXED_WING, armed);
                // nearly 0, 0 until there is a fix
                double lat = second < 10 ? 0.00001 : 34 + Math.Min(60, Math.Max(0, second - 30)) * 0.00009;
                Write(log, second, MAVLink.MAVLINK_MSG_ID.GLOBAL_POSITION_INT, new MAVLink.mavlink_global_position_int_t
                    {lat = (int) (lat * 1e7), lon = second < 10 ? 100 : -1180000000});
                Write(log, second, MAVLink.MAVLINK_MSG_ID.VFR_HUD,
                    new MAVLink.mavlink_vfr_hud_t {groundspeed = armed ? 10 : 0, throttle = (ushort) (armed ? 50 : 0)});
                // bytes that aren't a packet
                log.WriteByte(MAVLink.MAVLINK_STX);
                log.WriteByte(7);
            }

            log.Position = 0;
            return log;
        }

        [TestMethod]
        public void ATelemetryLogIsSummedUp()
        {
            var summary = LogSummary.ReadTelemetry(TelemetryLog());
            Assert.AreEqual("FIXED_WING", summary.VehicleType);
            Assert.AreEqual(3u, summary.SystemId);
            Assert.AreEqual(Start.ToLocalTime(), summary.Date);
            Assert.AreEqual(120, summary.Duration, 0.01);
            Assert.AreEqual(60, summary.Totals.AirTime.Value, 0.01);
            Assert.AreEqual(600, summary.Totals.Distance.Value, 0.01);
            // 59 s of 0.00009 degrees of latitude
            Assert.AreEqual(590.5, summary.Totals.MostAway.Value, 0.5);
            Assert.AreEqual(34, summary.Home.Value.Lat, 0.000001);
            Assert.AreEqual(-118, summary.Home.Value.Lng, 0.000001);
        }

        [TestMethod]
        public void ATelemetryLogWithoutPacketsOrStoppedGivesNothing()
        {
            Assert.IsNull(LogSummary.ReadTelemetry(new MemoryStream(Enumerable.Repeat((byte) 0xFD, 9000).ToArray())));
            Assert.IsNull(LogSummary.ReadTelemetry(new MemoryStream()));
            using (var stop = new CancellationTokenSource())
            {
                stop.Cancel();
                Assert.IsNull(LogSummary.ReadTelemetry(TelemetryLog(), stop.Token));
            }
        }

        // a text dataflash log, its GPS once a second
        private static LogSummary ReadDataflash(params string[] more)
        {
            var lines = new List<string>
            {
                "FMT, 128, 89, FMT, BBnNZ, Type,Length,Name,Format,Columns",
                "FMT, 130, 45, GPS, QBIHBcLLefffB, TimeUS,Status,GMS,GWk,NSats,HDop,Lat,Lng,Alt,Spd,GCrs,VZ,U",
                "FMT, 131, 12, EV, QB, TimeUS,Id",
                "FMT, 132, 40, PARM, QNf, TimeUS,Name,Value",
                "FMT, 133, 20, CTUN, Qf, TimeUS,ThO"
            };
            for (int second = 1; second <= 100; second++)
                lines.Add(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "GPS, {0}, {1}, {2}, 2400, 12, 0.8, {3:0.0000000}, -80.5, 100, 8, 0, 0, 1", second * 1000000L,
                    second < 5 ? 1 : 3, 100000000 + second * 1000, 28.5 + second * 0.0001));
            lines.AddRange(more);
            using (var log = new DFLogBuffer(new MemoryStream(Encoding.ASCII.GetBytes(string.Join("\n", lines) + "\n"))))
                return LogSummary.ReadDataflash(log);
        }

        [TestMethod]
        public void ADataflashLogGoesByItsArmedEvents()
        {
            var totals = ReadDataflash("EV, 20000000, 10", "EV, 25000000, 25", "EV, 70000000, 11").Totals;
            Assert.AreEqual(50, totals.AirTime.Value, 0.01);
            Assert.AreEqual(400, totals.Distance.Value, 0.01);

            // disarmed first: it was armed from the start, with a fix from 5 s
            totals = ReadDataflash("EV, 70000000, 11").Totals;
            Assert.AreEqual(65, totals.AirTime.Value, 0.01);
        }

        [TestMethod]
        public void ADataflashLogThatDoesNotSayIsAFlightUnlessItLogsWhileDisarmed()
        {
            Assert.AreEqual(95, ReadDataflash().Totals.AirTime.Value, 0.01);
            Assert.AreEqual(95, ReadDataflash("PARM, 1, LOG_DISARMED, 0").Totals.AirTime.Value, 0.01);
            var totals = ReadDataflash("PARM, 1, LOG_DISARMED, 1").Totals;
            Assert.AreEqual(0, totals.AirTime.Value, 0);
            Assert.AreEqual(0, totals.MostAway.Value, 0);
        }
    }
}
