using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using MissionPlanner.Comms;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MissionPlanner.ArduPilot.Tests
{
    /// <summary>
    /// The flights CurrentState records, for the usage statistics and the summary after a flight: what is said about
    /// the vehicle, what a flight's samples and status texts add up to, and a vehicle arming and disarming on a link.
    /// </summary>
    [TestClass]
    public class FlightRecordTests
    {
        static readonly DateTime T0 = new DateTime(2026, 12, 14, 12, 0, 0, DateTimeKind.Utc);

        // a copter at Apollo XI Field, on the ground with a full 4S battery; CurrentState's time in the air so far
        static FlightSample Ground(double seconds, double inAir = 0)
        {
            return new FlightSample
            {
                Time = T0.AddSeconds(seconds),
                LinkOk = true,
                Mode = "Loiter",
                HasPosition = true,
                Lat = 34.2,
                Lng = -118.5,
                TimeInAir = inAir,
                Distance = 5 * inAir,
                Voltage = 16.8,
                Current = 1,
                Remaining = 100,
                UsedMah = 50,
                UsedWh = 0.5,
                Cells = 4,
                MinCell = 4.2,
                GpsFix = 6,
                Satellites = 22,
                Hdop = 0.6,
                Ekf = 0.05,
                Vibration = 3,
                Clipping = 0,
                LinkQuality = 100
            };
        }

        // flying north at 5 m/s, 20 m up, drawing 20 A at 16 V, after `inAir` seconds of it
        static FlightSample Flying(double seconds, double inAir)
        {
            var sample = Ground(seconds, inAir);
            sample.Altitude = 20;
            sample.GroundSpeed = 5;
            sample.Lat = 34.2 + 5 * inAir / 111319.5;
            sample.Voltage = 16;
            sample.Current = 20;
            sample.Remaining = 100 - (int) (seconds / 6);
            sample.UsedMah = 50 + 20000.0 / 3600 * seconds;
            sample.UsedWh = 0.5 + 320.0 / 3600 * seconds;
            sample.MinCell = 3.9;
            return sample;
        }

        static FlightRecord Fly(VehicleKind vehicle, double seconds, double step = 0.2)
        {
            var record = new FlightRecord(vehicle, Ground(0), false);
            for (var t = step; t <= seconds + 1e-9; t += step)
                record.Add(Flying(t, t));
            return record;
        }

        static double Number(Dictionary<string, object> properties, string name)
        {
            Assert.IsTrue(properties.ContainsKey(name), name + " missing");
            return Convert.ToDouble(properties[name]);
        }

        [TestMethod]
        public void AFlightIsWhatTheCountsWentUpByAndItsExtremes()
        {
            var summary = Fly(VehicleKind.Copter, 60).Summary("disarmed");

            Assert.AreEqual("disarmed", summary["end_reason"]);
            Assert.AreEqual(false, summary["armed_before_connect"]);
            Assert.AreEqual(60, Number(summary, "armed_time_s"), 0.5);
            Assert.AreEqual(60, Number(summary, "time_in_air_s"), 0.5);
            Assert.AreEqual(300, Number(summary, "distance_m"), 1);
            Assert.AreEqual(300, Number(summary, "max_distance_from_home_m"), 1);
            Assert.AreEqual(20, Number(summary, "max_altitude_m"), 0.01);
            Assert.AreEqual(5, Number(summary, "max_ground_speed_mps"), 0.01);
            Assert.AreEqual(5, Number(summary, "avg_ground_speed_mps"), 0.1);

            Assert.AreEqual(16.8, Number(summary, "battery_start_v"), 0.001);
            Assert.AreEqual(16, Number(summary, "battery_end_v"), 0.001);
            Assert.AreEqual(16, Number(summary, "battery_min_v"), 0.001);
            Assert.AreEqual(100, Number(summary, "battery_start_pct"));
            Assert.AreEqual(90, Number(summary, "battery_end_pct"));
            Assert.AreEqual(10, Number(summary, "battery_used_pct"));
            Assert.AreEqual(333, Number(summary, "battery_used_mah"), 1);
            Assert.AreEqual(320.0 * 60 / 3600, Number(summary, "energy_used_wh"), 0.05);
            Assert.AreEqual(20, Number(summary, "max_current_a"), 0.01);
            Assert.AreEqual(20, Number(summary, "avg_current_a"), 0.1);
            Assert.AreEqual(320, Number(summary, "max_power_w"), 1);
            Assert.AreEqual(5.33 / 0.3, Number(summary, "wh_per_km"), 0.2);
            Assert.AreEqual(1111, Number(summary, "mah_per_km"), 2);
            Assert.AreEqual(4, Number(summary, "battery_cells"));
            Assert.AreEqual(3.9, Number(summary, "battery_min_cell_v"), 0.001);
        }

        [TestMethod]
        public void NothingSaysWhereTheVehicleIs()
        {
            var record = Fly(VehicleKind.Copter, 10);
            var all = record.Summary("disarmed").Concat(record.ArmedProperties()).ToList();

            foreach (var property in all)
            {
                var name = property.Key.ToLowerInvariant();
                Assert.IsFalse(name.Contains("lat") || name.Contains("lng") || name.Contains("lon") ||
                               name.Contains("position") || name.Contains("asl"), property.Key);

                if (property.Value is double number)
                    Assert.IsFalse(Math.Abs(number - 34.2) < 0.01 || Math.Abs(number + 118.5) < 0.01,
                        property.Key);
            }
        }

        [TestMethod]
        public void TheTimeInTheAirIsCurrentStatesCount()
        {
            var record = new FlightRecord(VehicleKind.Copter, Ground(0), false);
            for (var t = 1; t <= 10; t++)
                record.Add(Ground(t));
            for (var t = 11; t <= 30; t++)
                record.Add(Flying(t, t - 10));
            for (var t = 31; t <= 40; t++)
                record.Add(Ground(t, 20));

            var summary = record.Summary("disarmed");
            Assert.AreEqual(40, Number(summary, "armed_time_s"), 0.5);
            Assert.AreEqual(20, Number(summary, "time_in_air_s"), 0.5);
            Assert.AreEqual(100, Number(summary, "distance_m"), 0.5);
        }

        [TestMethod]
        public void CountsThatStartAgainWithANewConnectionKeepAddingUp()
        {
            var record = new FlightRecord(VehicleKind.Copter, Ground(0), false);
            for (var t = 1; t <= 10; t++)
                record.Add(Flying(t, t));

            // reconnected: CurrentState's counts start again, and the battery's read 0 until its next report
            var fresh = Flying(10.5, 0);
            fresh.UsedMah = 0;
            fresh.UsedWh = 0;
            record.Add(fresh);
            for (var t = 11; t <= 20; t++)
                record.Add(Flying(t, t - 10));

            var summary = record.Summary("disarmed");
            Assert.AreEqual(20, Number(summary, "time_in_air_s"), 0.5);
            Assert.AreEqual(100, Number(summary, "distance_m"), 0.5);
            Assert.AreEqual(20000.0 / 3600 * 20, Number(summary, "battery_used_mah"), 1);
            Assert.AreEqual(320.0 / 3600 * 20, Number(summary, "energy_used_wh"), 0.05);
        }

        [TestMethod]
        public void ALinkLostIsCounted()
        {
            var record = new FlightRecord(VehicleKind.Copter, Ground(0), false);
            for (var t = 1; t <= 10; t++)
                record.Add(Flying(t, t));
            for (var t = 11; t <= 30; t++)
                record.Add(new FlightSample {Time = T0.AddSeconds(t), LinkOk = false});
            for (var t = 31; t <= 40; t++)
                record.Add(Flying(t, t - 20));

            var summary = record.Summary("disarmed");
            Assert.AreEqual(1, Number(summary, "link_lost_count"));
            Assert.AreEqual(20, Number(summary, "link_lost_s"), 1);
            Assert.AreEqual(20, Number(summary, "time_in_air_s"), 0.5);
            Assert.AreEqual(100, Number(summary, "distance_m"), 0.5);
            Assert.AreEqual(40, Number(summary, "armed_time_s"), 0.5);
        }

        [TestMethod]
        public void AFlightEndsWhereTheVehicleWasLastHeard()
        {
            var record = new FlightRecord(VehicleKind.Copter, Ground(0), false);
            for (var t = 1; t <= 10; t++)
                record.Add(Flying(t, t));
            for (var t = 11; t <= 600; t++)
                record.Add(new FlightSample {Time = T0.AddSeconds(t), LinkOk = false});

            var summary = record.Summary("app_closed");
            Assert.AreEqual("app_closed", summary["end_reason"]);
            Assert.AreEqual(10, Number(summary, "armed_time_s"), 0.5);
        }

        [TestMethod]
        public void AGroundVehicleIsUnderWayRatherThanInTheAir()
        {
            var summary = Fly(VehicleKind.Rover, 30).Summary("disarmed");

            Assert.AreEqual(30, Number(summary, "time_moving_s"), 0.5);
            Assert.IsFalse(summary.ContainsKey("time_in_air_s"));
            Assert.IsFalse(summary.ContainsKey("max_altitude_m"));
            Assert.IsFalse(summary.ContainsKey("max_climb_rate_mps"));
            Assert.IsFalse(summary.ContainsKey("max_tilt_deg"));
        }

        [TestMethod]
        public void ASubReportsItsDepth()
        {
            var record = new FlightRecord(VehicleKind.Sub, Ground(0), false);
            for (var t = 1; t <= 20; t++)
            {
                var sample = Ground(t, t);
                sample.Altitude = -t * 0.5;
                sample.ClimbRate = -0.5;
                record.Add(sample);
            }

            var summary = record.Summary("disarmed");
            Assert.AreEqual(10, Number(summary, "max_depth_m"), 0.01);
            Assert.AreEqual(20, Number(summary, "time_moving_s"), 0.5);
            Assert.IsFalse(summary.ContainsKey("max_altitude_m"));
        }

        [TestMethod]
        public void ModesAreListedInTheOrderFirstFlown()
        {
            var record = new FlightRecord(VehicleKind.Copter, Ground(0), false);
            var modes = new[] {"Loiter", "Auto", "Auto", "RTL", "Unknown", "Loiter", "Land"};
            for (var i = 0; i < modes.Length; i++)
            {
                var sample = Flying(i + 1, i + 1);
                sample.Mode = modes[i];
                record.Add(sample);
            }

            var summary = record.Summary("disarmed");
            CollectionAssert.AreEqual(new[] {"Loiter", "Auto", "RTL", "Land"},
                ((List<string>) summary["flight_modes"]).ToArray());
            Assert.AreEqual(4, Number(summary, "mode_changes"));
            Assert.AreEqual("Land", summary["end_mode"]);
        }

        [TestMethod]
        public void StatusTextsBecomeAlertsWithoutTheirNumbers()
        {
            var record = Fly(VehicleKind.Copter, 5);
            record.AddMessage((byte) MAVLink.MAV_SEVERITY.CRITICAL, "Battery 1 is low 14.10V used 2210 mAh");
            record.AddMessage((byte) MAVLink.MAV_SEVERITY.CRITICAL, "Battery 1 is critical 13.20V used 2600 mAh");
            record.AddMessage((byte) MAVLink.MAV_SEVERITY.ERROR, "GPS Glitch or Compass error");
            record.AddMessage((byte) MAVLink.MAV_SEVERITY.INFO, "Mission complete, changing mode to RTL");
            record.AddMessage((byte) MAVLink.MAV_SEVERITY.INFO, "EKF3 IMU0 is using GPS");

            var summary = record.Summary("disarmed");
            CollectionAssert.AreEqual(new[] {"battery_failsafe", "gps_glitch"},
                ((List<string>) summary["alerts"]).ToArray());
            Assert.AreEqual(3, Number(summary, "error_messages"));
            Assert.AreEqual(true, summary["mission_complete"]);
        }

        [TestMethod]
        public void TheWorstOfGpsEkfVibrationAndLink()
        {
            var record = new FlightRecord(VehicleKind.Copter, Ground(0), false);
            for (var t = 1; t <= 10; t++)
            {
                var sample = Flying(t, t);
                if (t == 5)
                {
                    sample.GpsFix = 1;
                    sample.Satellites = 4;
                    sample.Hdop = 99.99;
                    sample.Ekf = 0.9;
                    sample.Vibration = 45;
                    sample.LinkQuality = 62;
                }

                if (t == 6)
                    sample.Hdop = 1.8;
                sample.Clipping = t >= 7 ? 12 : 0;
                record.Add(sample);
            }

            var summary = record.Summary("disarmed");
            Assert.AreEqual(4, Number(summary, "gps_min_satellites"));
            Assert.AreEqual("No Fix", summary["gps_worst_fix"]);
            Assert.AreEqual(true, summary["gps_fix_lost"]);
            Assert.AreEqual(1.8, Number(summary, "gps_max_hdop"), 0.001);
            Assert.AreEqual(0.9, Number(summary, "max_ekf_variance"), 0.001);
            Assert.AreEqual(45, Number(summary, "max_vibration_ms2"), 0.01);
            Assert.AreEqual(12, Number(summary, "vibration_clipping"));
            Assert.AreEqual(62, Number(summary, "min_link_quality_pct"));
        }

        [TestMethod]
        public void TheArmedPropertiesAreTheStateAsItArmed()
        {
            var properties = new FlightRecord(VehicleKind.Copter, Ground(0), false).ArmedProperties();

            Assert.AreEqual("Loiter", properties["flight_mode"]);
            Assert.AreEqual(16.8, Number(properties, "battery_voltage_v"), 0.001);
            Assert.AreEqual(100, Number(properties, "battery_remaining_pct"));
            Assert.AreEqual(4, Number(properties, "battery_cells"));
            Assert.AreEqual("RTK Fixed", properties["gps_fix"]);
            Assert.AreEqual(22, Number(properties, "gps_satellites"));
            Assert.AreEqual(0.6, Number(properties, "gps_hdop"), 0.001);
            Assert.AreEqual(100, Number(properties, "link_quality_pct"));
        }

        static FlightRecord WithoutBattery(VehicleKind vehicle = VehicleKind.Copter)
        {
            var first = Ground(0);
            first.Voltage = 0;
            first.Current = 0;
            first.Remaining = 0;
            first.UsedMah = 0;
            first.UsedWh = 0;
            first.Cells = 0;
            var record = new FlightRecord(vehicle, first, true);
            var sample = first;
            sample.Time = T0.AddSeconds(5);
            record.Add(sample);
            return record;
        }

        [TestMethod]
        public void UnknownBatteryReadingsAreLeftOut()
        {
            var record = WithoutBattery();
            var summary = record.Summary("app_closed");

            Assert.AreEqual(true, summary["armed_before_connect"]);
            foreach (var name in summary.Keys)
                Assert.IsFalse(name.StartsWith("battery_") || name.StartsWith("energy") || name.Contains("current") ||
                               name.Contains("power") || name.Contains("per_km"), name);
            Assert.IsFalse(record.ArmedProperties().Keys.Any(name => name.StartsWith("battery_")));
        }

        [TestMethod]
        public void SummaryValuesAreNumbersTextYesNoOrLists()
        {
            foreach (var value in Fly(VehicleKind.VTOL, 30).Summary("disarmed").Values)
            {
                Assert.IsTrue(value is long || value is int || value is double || value is string || value is bool ||
                              value is List<string>, value?.GetType().Name);
                if (value is double number)
                    Assert.IsFalse(double.IsNaN(number) || double.IsInfinity(number));
            }
        }

        static readonly FlightInfo.DisplayUnits Metric = new FlightInfo.DisplayUnits
        {
            Distance = 1, Altitude = 1, Speed = 1, DistanceName = "m", AltitudeName = "m", SpeedName = "m/s"
        };

        static string Text(FlightRecord record, VehicleKind vehicle, FlightInfo.DisplayUnits units)
        {
            var culture = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
                return FlightInfo.SummaryText(record.Summary("disarmed"), vehicle, units);
            }
            finally
            {
                CultureInfo.CurrentCulture = culture;
            }
        }

        [TestMethod]
        public void TheSummaryReadsInTheDisplaysUnits()
        {
            var record = Fly(VehicleKind.Copter, 754, 1);
            record.AddMessage((byte) MAVLink.MAV_SEVERITY.CRITICAL, "Battery 1 is low 14.10V used 2210 mAh");
            var lines = Text(record, VehicleKind.Copter, Metric).Split('\n');

            CollectionAssert.Contains(lines, "Time armed: 12 min 34 sec");
            CollectionAssert.Contains(lines, "Time in the air: 12 min 34 sec");
            CollectionAssert.Contains(lines, "Distance: 3.77 km");
            CollectionAssert.Contains(lines, "Farthest from home: 3.77 km");
            CollectionAssert.Contains(lines, "Highest: 20 m above home");
            CollectionAssert.Contains(lines, "Top speed: 5.0 m/s, average 5.0 m/s");
            CollectionAssert.Contains(lines, "Battery: 16.80 V to 16.00 V, lowest 16.00 V");
            CollectionAssert.Contains(lines, "Modes: Loiter");
            CollectionAssert.Contains(lines, "Alerts: battery failsafe");
            Assert.IsTrue(lines.Any(line => line.StartsWith("Battery used: 4,189 mAh, ")), string.Join("|", lines));

            var imperial = new FlightInfo.DisplayUnits
            {
                Distance = 3.28084, Altitude = 3.28084, Speed = 2.23694, DistanceName = "ft", AltitudeName = "ft",
                SpeedName = "mph"
            };
            lines = Text(record, VehicleKind.Copter, imperial).Split('\n');
            CollectionAssert.Contains(lines, "Distance: 2.34 mi");
            CollectionAssert.Contains(lines, "Highest: 66 ft above home");
            CollectionAssert.Contains(lines, "Top speed: 11.2 mph, average 11.2 mph");

            Assert.AreEqual("Flight Summary", FlightInfo.SummaryTitle(VehicleKind.VTOL));
            Assert.AreEqual("Drive Summary", FlightInfo.SummaryTitle(VehicleKind.Boat));
            Assert.AreEqual("Dive Summary", FlightInfo.SummaryTitle(VehicleKind.Sub));
        }

        [TestMethod]
        public void TimesAreInTheirUnits()
        {
            Assert.AreEqual("0 sec", FlightInfo.Duration(0));
            Assert.AreEqual("45 sec", FlightInfo.Duration(44.6));
            Assert.AreEqual("2 min 20 sec", FlightInfo.Duration(140));
            Assert.AreEqual("2 min", FlightInfo.Duration(120));
            Assert.AreEqual("1 hr 2 min 3 sec", FlightInfo.Duration(3723));
            Assert.AreEqual("1 hr 5 sec", FlightInfo.Duration(3605));
            Assert.AreEqual("2 hr", FlightInfo.Duration(7200));

            // sent in their units too, with the seconds kept for sums and averages
            var summary = Fly(VehicleKind.Copter, 140, 1).Summary("disarmed");
            Assert.AreEqual("2 min 20 sec", summary["armed_time"]);
            Assert.AreEqual("2 min 20 sec", summary["time_in_air"]);
            Assert.AreEqual("0 sec", summary["link_lost_time"]);
            Assert.AreEqual(140, Number(summary, "armed_time_s"), 0.5);
            Assert.AreEqual("2 min 20 sec", Fly(VehicleKind.Rover, 140, 1).Summary("disarmed")["time_moving"]);
        }

        [TestMethod]
        public void TheSummaryLeavesOutWhatWasNotMeasured()
        {
            var text = Text(WithoutBattery(VehicleKind.Rover), VehicleKind.Rover, Metric);

            StringAssert.Contains(text, "Time under way: 0 sec");
            Assert.IsFalse(text.Contains("Battery") || text.Contains("Efficiency") || text.Contains("Highest") ||
                           text.Contains("Alerts"), text);
        }

        [TestMethod]
        public void VehiclesAreClassifiedByTheirMavType()
        {
            Assert.AreEqual(VehicleKind.Copter, FlightInfo.Classify(MAVLink.MAV_TYPE.QUADROTOR));
            Assert.AreEqual(VehicleKind.Copter, FlightInfo.Classify(MAVLink.MAV_TYPE.OCTOROTOR));
            Assert.AreEqual(VehicleKind.Helicopter, FlightInfo.Classify(MAVLink.MAV_TYPE.HELICOPTER));
            Assert.AreEqual(VehicleKind.Plane, FlightInfo.Classify(MAVLink.MAV_TYPE.FIXED_WING));
            Assert.AreEqual(VehicleKind.VTOL, FlightInfo.Classify(MAVLink.MAV_TYPE.VTOL_TILTROTOR));
            Assert.AreEqual(VehicleKind.VTOL, FlightInfo.Classify(MAVLink.MAV_TYPE.VTOL_TAILSITTER_QUADROTOR));
            Assert.AreEqual(VehicleKind.Rover, FlightInfo.Classify(MAVLink.MAV_TYPE.GROUND_ROVER));
            Assert.AreEqual(VehicleKind.Boat, FlightInfo.Classify(MAVLink.MAV_TYPE.SURFACE_BOAT));
            Assert.AreEqual(VehicleKind.Sub, FlightInfo.Classify(MAVLink.MAV_TYPE.SUBMARINE));
            Assert.AreEqual(VehicleKind.Blimp, FlightInfo.Classify(MAVLink.MAV_TYPE.AIRSHIP));

            foreach (var notVehicle in new[]
                     {
                         MAVLink.MAV_TYPE.GCS, MAVLink.MAV_TYPE.GIMBAL, MAVLink.MAV_TYPE.CAMERA,
                         MAVLink.MAV_TYPE.ANTENNA_TRACKER, MAVLink.MAV_TYPE.ONBOARD_CONTROLLER, MAVLink.MAV_TYPE.ADSB,
                         MAVLink.MAV_TYPE.GENERIC
                     })
                Assert.AreEqual(VehicleKind.None, FlightInfo.Classify(notVehicle), notVehicle.ToString());

            Assert.IsTrue(FlightInfo.IsAircraft(VehicleKind.VTOL));
            Assert.IsFalse(FlightInfo.IsAircraft(VehicleKind.Boat));
        }

        [TestMethod]
        public void NamesReadAsWords()
        {
            Assert.AreEqual("Quadrotor", FlightInfo.Words(MAVLink.MAV_TYPE.QUADROTOR));
            Assert.AreEqual("Fixed Wing", FlightInfo.Words(MAVLink.MAV_TYPE.FIXED_WING));
            Assert.AreEqual("VTOL Tiltrotor", FlightInfo.Words(MAVLink.MAV_TYPE.VTOL_TILTROTOR));
            Assert.AreEqual("ArduPilot", FlightInfo.AutopilotName(MAVLink.MAV_AUTOPILOT.ARDUPILOTMEGA));
            Assert.AreEqual("PX4", FlightInfo.AutopilotName(MAVLink.MAV_AUTOPILOT.PX4));

            Assert.AreEqual("ArduCopter",
                FlightInfo.FirmwareName(MAVLink.MAV_AUTOPILOT.ARDUPILOTMEGA, VehicleKind.Helicopter));
            Assert.AreEqual("ArduPlane", FlightInfo.FirmwareName(MAVLink.MAV_AUTOPILOT.ARDUPILOTMEGA, VehicleKind.VTOL));
            Assert.AreEqual("ArduRover", FlightInfo.FirmwareName(MAVLink.MAV_AUTOPILOT.ARDUPILOTMEGA, VehicleKind.Boat));
            Assert.AreEqual("ArduSub", FlightInfo.FirmwareName(MAVLink.MAV_AUTOPILOT.ARDUPILOTMEGA, VehicleKind.Sub));
            Assert.AreEqual("PX4", FlightInfo.FirmwareName(MAVLink.MAV_AUTOPILOT.PX4, VehicleKind.Copter));

            Assert.AreEqual("RTK Fixed", FlightInfo.GpsFixName(6));
            Assert.AreEqual("3D", FlightInfo.GpsFixName(3));
            Assert.AreEqual("TCP", FlightInfo.LinkTypeName("TcpSerial"));
            Assert.AreEqual("Serial", FlightInfo.LinkTypeName("SerialPort"));
            Assert.AreEqual("UDP Client", FlightInfo.LinkTypeName("UdpSerialConnect"));
            Assert.AreEqual("GPS glitch", FlightInfo.AlertName("gps_glitch"));
            Assert.AreEqual("EKF lane switch", FlightInfo.AlertName("ekf_lane_switch"));
        }

        [TestMethod]
        public void TheFirmwareVersionAndRelease()
        {
            var official = new Version(4, 5, 7, (int) MAVLink.FIRMWARE_VERSION_TYPE.OFFICIAL);
            Assert.AreEqual("4.5.7", FlightInfo.FirmwareVersion(official, ""));
            Assert.AreEqual("official", FlightInfo.FirmwareRelease(official));
            Assert.AreEqual("beta",
                FlightInfo.FirmwareRelease(new Version(4, 6, 0, (int) MAVLink.FIRMWARE_VERSION_TYPE.BETA)));
            Assert.AreEqual("dev",
                FlightInfo.FirmwareRelease(new Version(4, 7, 0, (int) MAVLink.FIRMWARE_VERSION_TYPE.DEV)));

            // before AUTOPILOT_VERSION, the banner's
            Assert.AreEqual("4.5.7", FlightInfo.FirmwareVersion(new Version(), "ArduCopter V4.5.7 (2a3dc4b7)"));
            Assert.IsNull(FlightInfo.FirmwareRelease(new Version()));
            Assert.IsNull(FlightInfo.FirmwareVersion(new Version(), ""));
        }

        [TestMethod]
        public void TheBoardIsNamedWithoutItsSerialNumber()
        {
            Assert.AreEqual("CubeOrange", FlightInfo.BoardName("CubeOrange 003F0036 3133510D 36383430"));
            Assert.AreEqual("MatekH743", FlightInfo.BoardName("MatekH743 00260035 3330510E 36383534"));
            Assert.AreEqual("fmuv3", FlightInfo.BoardName("fmuv3 0029002F 3136510F 36363734"));

            // a serial number alone, or one whose first group could be read as a name
            Assert.IsNull(FlightInfo.BoardName("003F0036 3133510D 36383430"));
            Assert.IsNull(FlightInfo.BoardName("E0360021 3133510D 36383430"));
            Assert.IsNull(FlightInfo.BoardName("ChibiOS: 6d40c5e1"));
            Assert.IsNull(FlightInfo.BoardName(null));

            Assert.AreEqual("QUAD/X", FlightInfo.FrameName("Frame: QUAD/X"));
            Assert.AreEqual("HEXA/PLUS", FlightInfo.FrameName("Frame: HEXA/PLUS "));
            Assert.IsNull(FlightInfo.FrameName("ArduCopter V4.5.7"));
        }

        [TestMethod]
        public void TheVehicleIdIsStableAndHidesTheSerialNumber()
        {
            const string uid2 = "003f00363133510d363834300000000000";
            var id = FlightInfo.VehicleId(0, uid2);

            Assert.AreEqual(16, id.Length);
            Assert.AreEqual(id, FlightInfo.VehicleId(0, uid2.ToUpperInvariant()));
            Assert.AreNotEqual(id, FlightInfo.VehicleId(0, "003f00363133510d363834310000000000"));
            Assert.IsFalse(uid2.Contains(id) || id.Contains("003f0036"));

            Assert.IsNotNull(FlightInfo.VehicleId(0x1234567890abcdef, ""));
            Assert.IsNull(FlightInfo.VehicleId(0, "000000000000000000"));
            Assert.IsNull(FlightInfo.VehicleId(0, null));
        }

        [TestMethod]
        public void AlertsFromArduPilotsTexts()
        {
            Assert.AreEqual("crash", FlightInfo.Alert("Crash: Disarming"));
            Assert.AreEqual("radio_failsafe", FlightInfo.Alert("Radio Failsafe"));
            Assert.AreEqual("radio_failsafe", FlightInfo.Alert("Throttle failsafe on"));
            Assert.AreEqual("gcs_failsafe", FlightInfo.Alert("GCS Failsafe"));
            Assert.AreEqual("ekf_failsafe", FlightInfo.Alert("EKF variance"));
            Assert.AreEqual("fence_breach", FlightInfo.Alert("Fence Breached"));
            Assert.AreEqual("thrust_loss", FlightInfo.Alert("Potential Thrust Loss (3)"));
            Assert.AreEqual("vibration_compensation", FlightInfo.Alert("Vibration compensation ON"));
            Assert.AreEqual("ekf_lane_switch", FlightInfo.Alert("EKF3 lane switch 1"));
            Assert.AreEqual("failsafe", FlightInfo.Alert("Failsafe. Short event on: type=1/reason=3"));
            Assert.IsNull(FlightInfo.Alert("Arming motors"));
            Assert.IsNull(FlightInfo.Alert("Crash dump present"));
            Assert.IsNull(FlightInfo.Alert(null));
        }

        // CurrentState on a link: a copter's heartbeats and status texts read from it

        static byte[] Heartbeat(bool armed, int sequence, uint sysid = 1)
        {
            var heartbeat = new MAVLink.mavlink_heartbeat_t
            {
                type = (byte) MAVLink.MAV_TYPE.QUADROTOR,
                autopilot = (byte) MAVLink.MAV_AUTOPILOT.ARDUPILOTMEGA,
                base_mode = (byte) (MAVLink.MAV_MODE_FLAG.CUSTOM_MODE_ENABLED |
                                    (armed ? MAVLink.MAV_MODE_FLAG.SAFETY_ARMED : 0)),
                custom_mode = 5,
                system_status = (byte) (armed ? MAVLink.MAV_STATE.ACTIVE : MAVLink.MAV_STATE.STANDBY),
                mavlink_version = 3
            };
            return new MAVLink.MavlinkParse().GenerateMAVLinkPacket20(MAVLink.MAVLINK_MSG_ID.HEARTBEAT, heartbeat,
                false, sysid, 1, sequence);
        }

        static byte[] StatusText(string text, int sequence)
        {
            var bytes = new byte[50];
            Encoding.ASCII.GetBytes(text, 0, text.Length, bytes, 0);
            var message = new MAVLink.mavlink_statustext_t
            {
                severity = (byte) MAVLink.MAV_SEVERITY.CRITICAL, text = bytes
            };
            return new MAVLink.MavlinkParse().GenerateMAVLinkPacket20(MAVLink.MAVLINK_MSG_ID.STATUSTEXT, message,
                false, 1, 1, sequence);
        }

        /// <summary>
        /// The packets read on a link, and the flights its copter started and ended.
        /// </summary>
        static void OnLink(Action<Action<byte[]>, MAVLinkInterface> run,
            List<FlightRecord> started, List<(FlightRecord flight, string reason, Dictionary<string, object> summary)> ended)
        {
            using (var port = new MAVLinkInterface())
            {
                var serial = new FeedSerial();
                port.BaseStream = serial;
                port.printbps = false;

                Action<CurrentState, FlightRecord> onStarted = (cs, flight) =>
                {
                    if (cs.parent?.parent == port)
                        started.Add(flight);
                };
                Action<CurrentState, FlightRecord, string> onEnded = (cs, flight, reason) =>
                {
                    if (cs.parent?.parent == port)
                        ended.Add((flight, reason, flight.Summary(reason)));
                };

                CurrentState.FlightStarted += onStarted;
                CurrentState.FlightEnded += onEnded;
                try
                {
                    run(bytes =>
                    {
                        serial.Feed(bytes);
                        port.readPacket();
                    }, port);
                }
                finally
                {
                    CurrentState.FlightStarted -= onStarted;
                    CurrentState.FlightEnded -= onEnded;
                }
            }
        }

        [TestMethod]
        public void ArmingAndDisarmingOnALinkMakeAFlight()
        {
            var started = new List<FlightRecord>();
            var ended = new List<(FlightRecord flight, string reason, Dictionary<string, object> summary)>();

            OnLink((read, port) =>
            {
                read(Heartbeat(false, 0));
                read(Heartbeat(false, 1));
                Assert.AreEqual(0, started.Count);
                Assert.IsNull(port.MAVlist[1, 1].cs.GetFlight());

                read(Heartbeat(true, 2));
                Assert.AreEqual(1, started.Count);
                Assert.IsFalse(started[0].ArmedBeforeConnect);
                Assert.AreEqual(VehicleKind.Copter, started[0].Vehicle);
                Assert.AreSame(started[0], port.MAVlist[1, 1].cs.GetFlight());

                read(StatusText("Battery 1 is low 14.10V used 2210 mAh", 3));
                read(Heartbeat(true, 4));
                read(Heartbeat(false, 5));
            }, started, ended);

            Assert.AreEqual(1, started.Count);
            Assert.AreEqual(1, ended.Count);
            Assert.AreSame(started[0], ended[0].flight);
            Assert.AreEqual("disarmed", ended[0].reason);
            CollectionAssert.AreEqual(new[] {"battery_failsafe"}, ((List<string>) ended[0].summary["alerts"]).ToArray());
        }

        [TestMethod]
        public void AVehicleFirstHeardArmedWasArmedBeforeTheConnection()
        {
            var started = new List<FlightRecord>();
            var ended = new List<(FlightRecord flight, string reason, Dictionary<string, object> summary)>();

            OnLink((read, port) =>
            {
                read(Heartbeat(true, 0));
                read(Heartbeat(true, 1));
            }, started, ended);

            Assert.AreEqual(1, started.Count);
            Assert.IsTrue(started[0].ArmedBeforeConnect);
        }

        [TestMethod]
        public void ALinksVehiclesClearedEndTheirFlights()
        {
            var started = new List<FlightRecord>();
            var ended = new List<(FlightRecord flight, string reason, Dictionary<string, object> summary)>();

            OnLink((read, port) =>
            {
                read(Heartbeat(false, 0));
                read(Heartbeat(true, 1));
                port.MAVlist.Clear();
            }, started, ended);

            Assert.AreEqual(1, ended.Count);
            Assert.AreEqual("disconnected", ended[0].reason);
        }

        [TestMethod]
        public void EveryVehiclesClockRunsOnALink()
        {
            OnLink((read, port) =>
            {
                read(Heartbeat(false, 0, 1));
                read(Heartbeat(false, 0, 2));
                read(Heartbeat(false, 1, 2));

                // the selected vehicle's and the other's: their distance and time in the air count by it
                Assert.AreNotEqual(DateTime.MinValue, port.MAVlist[1, 1].cs.datetime);
                Assert.AreNotEqual(DateTime.MinValue, port.MAVlist[2, 1].cs.datetime);
            }, new List<FlightRecord>(),
                new List<(FlightRecord flight, string reason, Dictionary<string, object> summary)>());
        }

        /// <summary>A link that reads what it is fed.</summary>
        internal sealed class FeedSerial : ICommsSerial
        {
            readonly Queue<byte> incoming = new Queue<byte>();
            readonly MemoryStream written = new MemoryStream();
            public void Feed(byte[] bytes) { foreach (var b in bytes) incoming.Enqueue(b); }
            public Stream BaseStream => written;
            public int BaudRate { get; set; }
            public int BytesToRead => incoming.Count;
            public int BytesToWrite => 0;
            public int DataBits { get; set; }
            public bool DtrEnable { get; set; }
            public bool IsOpen { get; private set; } = true;
            public string PortName { get; set; } = "test";
            public int ReadBufferSize { get; set; }
            public int ReadTimeout { get; set; } = 100;
            public bool RtsEnable { get; set; }
            public int WriteBufferSize { get; set; }
            public int WriteTimeout { get; set; }
            public void Close() { IsOpen = false; }
            public void Open() { IsOpen = true; }
            public void DiscardInBuffer() { incoming.Clear(); }

            public int Read(byte[] buffer, int offset, int count)
            {
                var n = Math.Min(count, incoming.Count);
                for (var i = 0; i < n; i++)
                    buffer[offset + i] = incoming.Dequeue();
                return n;
            }

            public int ReadByte() { return incoming.Dequeue(); }
            public int ReadChar() { return ReadByte(); }
            public string ReadExisting() { return ""; }
            public string ReadLine() { return ""; }
            public void Write(string text) { var bytes = Encoding.ASCII.GetBytes(text); Write(bytes, 0, bytes.Length); }
            public void Write(byte[] buffer, int offset, int count) { written.Write(buffer, offset, count); }
            public void WriteLine(string text) { Write(text + "\n"); }
            public void toggleDTR() { }
            public void Dispose() { Close(); written.Dispose(); }
        }
    }
}
