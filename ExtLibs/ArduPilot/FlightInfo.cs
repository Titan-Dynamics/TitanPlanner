using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace MissionPlanner.ArduPilot
{
    /// <summary>
    /// The kinds of vehicle the flight statistics tell apart. None is anything that doesn't fly or drive: a ground
    /// station, gimbal, camera, antenna tracker or companion computer.
    /// </summary>
    public enum VehicleKind
    {
        None,
        Copter,
        Helicopter,
        Plane,
        VTOL,
        Blimp,
        Rover,
        Boat,
        Sub
    }

    /// <summary>
    /// What the flight statistics say about a vehicle, in words that read well in PostHog: its kind, firmware, board
    /// and frame, an id that can't be traced back to its serial number, and the alerts its status texts tell of.
    /// </summary>
    public static class FlightInfo
    {
        public static VehicleKind Classify(MAVLink.MAV_TYPE type)
        {
            switch (type)
            {
                case MAVLink.MAV_TYPE.QUADROTOR:
                case MAVLink.MAV_TYPE.HEXAROTOR:
                case MAVLink.MAV_TYPE.OCTOROTOR:
                case MAVLink.MAV_TYPE.TRICOPTER:
                case MAVLink.MAV_TYPE.COAXIAL:
                case MAVLink.MAV_TYPE.DECAROTOR:
                case MAVLink.MAV_TYPE.DODECAROTOR:
                case MAVLink.MAV_TYPE.GENERIC_MULTIROTOR:
                    return VehicleKind.Copter;
                case MAVLink.MAV_TYPE.HELICOPTER:
                    return VehicleKind.Helicopter;
                case MAVLink.MAV_TYPE.FIXED_WING:
                    return VehicleKind.Plane;
                case MAVLink.MAV_TYPE.VTOL_TAILSITTER_DUOROTOR:
                case MAVLink.MAV_TYPE.VTOL_TAILSITTER_QUADROTOR:
                case MAVLink.MAV_TYPE.VTOL_TILTROTOR:
                case MAVLink.MAV_TYPE.VTOL_FIXEDROTOR:
                case MAVLink.MAV_TYPE.VTOL_TAILSITTER:
                case MAVLink.MAV_TYPE.VTOL_TILTWING:
                case MAVLink.MAV_TYPE.VTOL_RESERVED5:
                case MAVLink.MAV_TYPE.VTOL_GYRODYNE:
                    return VehicleKind.VTOL;
                case MAVLink.MAV_TYPE.AIRSHIP:
                case MAVLink.MAV_TYPE.FREE_BALLOON:
                    return VehicleKind.Blimp;
                case MAVLink.MAV_TYPE.GROUND_ROVER:
                case MAVLink.MAV_TYPE.GROUND_QUADRUPED:
                    return VehicleKind.Rover;
                case MAVLink.MAV_TYPE.SURFACE_BOAT:
                    return VehicleKind.Boat;
                case MAVLink.MAV_TYPE.SUBMARINE:
                    return VehicleKind.Sub;
                default:
                    return VehicleKind.None;
            }
        }

        public static bool IsAircraft(VehicleKind vehicle)
        {
            return vehicle == VehicleKind.Copter || vehicle == VehicleKind.Helicopter ||
                   vehicle == VehicleKind.Plane || vehicle == VehicleKind.VTOL || vehicle == VehicleKind.Blimp;
        }

        /// <summary>
        /// A MAVLink enum value as words: "Quadrotor", "Fixed Wing", "VTOL Tiltrotor", "Ground Rover".
        /// </summary>
        public static string Words(Enum value)
        {
            var parts = value.ToString().Split(new[] {'_'}, StringSplitOptions.RemoveEmptyEntries);
            for (var i = 0; i < parts.Length; i++)
            {
                var part = parts[i];
                if (part == "VTOL" || part == "GCS" || part == "ADSB" || part == "OSD" || part == "IMU" ||
                    part == "GPS" || part == "PX4")
                    continue;
                parts[i] = part.Substring(0, 1).ToUpperInvariant() + part.Substring(1).ToLowerInvariant();
            }

            return string.Join(" ", parts);
        }

        public static string AutopilotName(MAVLink.MAV_AUTOPILOT autopilot)
        {
            switch (autopilot)
            {
                case MAVLink.MAV_AUTOPILOT.ARDUPILOTMEGA:
                    return "ArduPilot";
                case MAVLink.MAV_AUTOPILOT.PX4:
                    return "PX4";
                default:
                    return Words(autopilot);
            }
        }

        /// <summary>
        /// The firmware a vehicle runs: ArduPilot's by the kind of vehicle (a helicopter runs ArduCopter, a VTOL
        /// ArduPlane, a boat ArduRover), else the autopilot's name.
        /// </summary>
        public static string FirmwareName(MAVLink.MAV_AUTOPILOT autopilot, VehicleKind vehicle)
        {
            if (autopilot != MAVLink.MAV_AUTOPILOT.ARDUPILOTMEGA)
                return AutopilotName(autopilot);

            switch (vehicle)
            {
                case VehicleKind.Copter:
                case VehicleKind.Helicopter:
                    return "ArduCopter";
                case VehicleKind.Plane:
                case VehicleKind.VTOL:
                    return "ArduPlane";
                case VehicleKind.Rover:
                case VehicleKind.Boat:
                    return "ArduRover";
                case VehicleKind.Sub:
                    return "ArduSub";
                case VehicleKind.Blimp:
                    return "Blimp";
                default:
                    return "ArduPilot";
            }
        }

        /// <summary>
        /// "4.5.7": the version AUTOPILOT_VERSION gave (CurrentState.version, its release type in the last part),
        /// else the one in the vehicle's banner ("ArduCopter V4.5.7 (2a3dc4b7)"), else null.
        /// </summary>
        public static string FirmwareVersion(Version version, string banner)
        {
            if (version != null && (version.Major > 0 || version.Minor > 0))
                return version.Major + "." + version.Minor + "." + Math.Max(0, version.Build);

            var match = Regex.Match(banner ?? "", @"\bV(\d+\.\d+(?:\.\d+)?)");
            return match.Success ? match.Groups[1].Value : null;
        }

        /// <summary>
        /// official, rc, beta, alpha or dev: the release type AUTOPILOT_VERSION gave, kept as the version's last part.
        /// </summary>
        public static string FirmwareRelease(Version version)
        {
            if (version == null || version.Major == 0 && version.Minor == 0 || version.Revision < 0)
                return null;

            switch ((MAVLink.FIRMWARE_VERSION_TYPE) version.Revision)
            {
                case MAVLink.FIRMWARE_VERSION_TYPE.OFFICIAL:
                    return "official";
                case MAVLink.FIRMWARE_VERSION_TYPE.RC:
                    return "rc";
                case MAVLink.FIRMWARE_VERSION_TYPE.BETA:
                    return "beta";
                case MAVLink.FIRMWARE_VERSION_TYPE.ALPHA:
                    return "alpha";
                case MAVLink.FIRMWARE_VERSION_TYPE.DEV:
                    return "dev";
                default:
                    return null;
            }
        }

        /// <summary>
        /// The board's name from the line ArduPilot sends with its serial number ("CubeOrange 003F0036 3133510D
        /// 36383430"), without the number; null for any other line, or one whose first word could be part of it.
        /// </summary>
        public static string BoardName(string serialLine)
        {
            var match = Regex.Match(serialLine ?? "",
                @"^\s*([A-Za-z][\w\-\.]{0,39})\s+[0-9A-Fa-f]{4,}(?:\s+[0-9A-Fa-f]{4,})*\s*$");
            if (!match.Success)
                return null;

            var name = match.Groups[1].Value;
            return Regex.IsMatch(name, "^[0-9A-Fa-f]+$") ? null : name;
        }

        /// <summary>
        /// "QUAD/X" from ArduPilot's "Frame: QUAD/X", else null.
        /// </summary>
        public static string FrameName(string frameLine)
        {
            var match = Regex.Match(frameLine ?? "", @"^\s*Frame:\s*(\S.*?)\s*$", RegexOptions.IgnoreCase);
            if (!match.Success)
                return null;

            var frame = match.Groups[1].Value;
            return frame.Length > 40 ? frame.Substring(0, 40) : frame;
        }

        /// <summary>
        /// The same short id for the same autopilot every time, from its unique id (AUTOPILOT_VERSION's uid2, else
        /// uid) through SHA-256, so that it counts vehicles without giving their serial numbers. Null without one,
        /// as in SITL.
        /// </summary>
        public static string VehicleId(ulong uid, string uid2)
        {
            string source = null;
            if (!string.IsNullOrEmpty(uid2) && uid2.Trim('0').Length > 0)
                source = uid2.ToLowerInvariant();
            else if (uid != 0)
                source = uid.ToString("x16", CultureInfo.InvariantCulture);

            if (source == null)
                return null;

            using (var sha = SHA256.Create())
            {
                var hash = sha.ComputeHash(Encoding.UTF8.GetBytes("TitanPlanner vehicle " + source));
                return BitConverter.ToString(hash, 0, 8).Replace("-", "").ToLowerInvariant();
            }
        }

        public static string GpsFixName(int fix)
        {
            switch (fix)
            {
                case 0:
                    return "No GPS";
                case 1:
                    return "No Fix";
                case 2:
                    return "2D";
                case 3:
                    return "3D";
                case 4:
                    return "DGPS";
                case 5:
                    return "RTK Float";
                case 6:
                    return "RTK Fixed";
                case 7:
                    return "Static";
                case 8:
                    return "PPP";
                default:
                    return null;
            }
        }

        /// <summary>
        /// The kind of link from its class's name: Serial, TCP, UDP, UDP Client, WebSocket, Bluetooth, USB.
        /// </summary>
        public static string LinkTypeName(string className)
        {
            switch (className)
            {
                case null:
                case "":
                    return null;
                case "SerialPort":
                case "WinSerialPort":
                case "MonoSerialPort":
                case "AndroidSerial":
                case "Serial":
                    return "Serial";
                case "TcpSerial":
                    return "TCP";
                case "UdpSerial":
                    return "UDP";
                case "UdpSerialConnect":
                    return "UDP Client";
                case "WebSocket":
                    return "WebSocket";
                case "BTSerial":
                    return "Bluetooth";
                case "BTSerialBLE":
                case "CommsBLE":
                    return "Bluetooth LE";
                case "CommsWinUSB":
                    return "USB";
                case "CommsSerialPipe":
                    return "Pipe";
                case "CommsInjection":
                    return "Injection";
                default:
                    return className;
            }
        }

        /// <summary>
        /// The alert a status text tells of, by its words and not its numbers: crash, thrust_loss, yaw_imbalance,
        /// parachute, radio_failsafe, gcs_failsafe, ekf_failsafe, battery_failsafe, fence_breach, terrain_failsafe,
        /// gps_glitch, vibration_compensation, ekf_lane_switch, internal_error, or failsafe for another. Null for a
        /// text that tells of none.
        /// </summary>
        public static string Alert(string text)
        {
            if (string.IsNullOrEmpty(text))
                return null;

            var t = text.ToLowerInvariant();

            if (t.Contains("crash") && !t.Contains("crash dump"))
                return "crash";
            if (t.Contains("thrust loss"))
                return "thrust_loss";
            if (t.Contains("yaw imbalance"))
                return "yaw_imbalance";
            if (t.Contains("parachute") && t.Contains("release"))
                return "parachute";
            if (t.Contains("radio failsafe") || t.Contains("rc failsafe") ||
                t.Contains("failsafe") && (t.Contains("radio") || t.Contains("throttle")))
                return "radio_failsafe";
            if (t.Contains("gcs failsafe") || t.Contains("failsafe") && t.Contains("gcs"))
                return "gcs_failsafe";
            if (t.Contains("ekf failsafe") || t.Contains("ekf variance"))
                return "ekf_failsafe";
            if (t.Contains("battery failsafe") ||
                t.StartsWith("battery") && (t.Contains(" low") || t.Contains("critical")))
                return "battery_failsafe";
            if (t.Contains("fence") && t.Contains("breach"))
                return "fence_breach";
            if (t.Contains("terrain") && t.Contains("failsafe"))
                return "terrain_failsafe";
            if (t.Contains("gps glitch"))
                return "gps_glitch";
            if (t.Contains("vibration compensation"))
                return "vibration_compensation";
            if (t.Contains("lane switch"))
                return "ekf_lane_switch";
            if (t.Contains("internal error"))
                return "internal_error";
            if (t.Contains("failsafe"))
                return "failsafe";

            return null;
        }

        public static bool IsMissionComplete(string text)
        {
            return text != null && text.IndexOf("mission complete", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>
        /// The display's units: what a meter of distance or altitude and a m/s of speed are in them, and their names.
        /// </summary>
        public struct DisplayUnits
        {
            public double Distance, Altitude, Speed;
            public string DistanceName, AltitudeName, SpeedName;
        }

        public static string SummaryTitle(VehicleKind vehicle)
        {
            if (IsAircraft(vehicle))
                return "Flight Summary";
            return vehicle == VehicleKind.Sub ? "Dive Summary" : "Drive Summary";
        }

        /// <summary>
        /// A flight's summary (<see cref="FlightRecord.Summary"/>) as lines for the user, in the display's units: its
        /// times, distances, height or depth, speeds, battery, modes and alerts. What wasn't measured is left out.
        /// </summary>
        public static string SummaryText(Dictionary<string, object> summary, VehicleKind vehicle, DisplayUnits units)
        {
            var lines = new List<string>();
            var aircraft = IsAircraft(vehicle);
            double value, other;

            if (Get(summary, "armed_time_s", out value))
                lines.Add("Time armed: " + Duration(value));
            if (Get(summary, aircraft ? "time_in_air_s" : "time_moving_s", out value))
                lines.Add((aircraft ? "Time in the air: " : "Time under way: ") + Duration(value));
            if (Get(summary, "distance_m", out value))
                lines.Add("Distance: " + Length(value, units));
            if (Get(summary, "max_distance_from_home_m", out value))
                lines.Add("Farthest from home: " + Length(value, units));
            if (Get(summary, "max_altitude_m", out value))
                lines.Add("Highest: " + Unit(value * units.Altitude, 0, units.AltitudeName) + " above home");
            if (Get(summary, "max_depth_m", out value))
                lines.Add("Deepest: " + Unit(value * units.Altitude, 1, units.AltitudeName));

            if (Get(summary, "max_ground_speed_mps", out value))
            {
                var line = "Top speed: " + Unit(value * units.Speed, 1, units.SpeedName);
                if (Get(summary, "avg_ground_speed_mps", out other))
                    line += ", average " + Unit(other * units.Speed, 1, units.SpeedName);
                lines.Add(line);
            }

            var used = new List<string>();
            if (Get(summary, "battery_used_mah", out value))
                used.Add(Number(value, 0) + " mAh");
            if (Get(summary, "battery_used_pct", out value))
                used.Add(Number(value, 0) + "%");
            if (Get(summary, "energy_used_wh", out value))
                used.Add(Number(value, 1) + " Wh");
            if (used.Count > 0)
                lines.Add("Battery used: " + string.Join(", ", used));

            if (Get(summary, "battery_start_v", out value) && Get(summary, "battery_end_v", out other))
            {
                var line = "Battery: " + Number(value, 2) + " V to " + Number(other, 2) + " V";
                if (Get(summary, "battery_min_v", out value))
                    line += ", lowest " + Number(value, 2) + " V";
                lines.Add(line);
            }

            if (Get(summary, "mah_per_km", out value))
                lines.Add("Efficiency: " + Number(value, 0) + " mAh/km");
            else if (Get(summary, "wh_per_km", out value))
                lines.Add("Efficiency: " + Number(value, 1) + " Wh/km");

            object modes;
            if (summary.TryGetValue("flight_modes", out modes) && modes is IList<string> modeList && modeList.Count > 0)
                lines.Add("Modes: " + string.Join(", ", modeList));

            object alerts;
            var alertNames = new List<string>();
            if (summary.TryGetValue("alerts", out alerts) && alerts is IList<string> alertList)
                foreach (var alert in alertList)
                    alertNames.Add(AlertName(alert));
            object failsafe;
            if (alertNames.Count == 0 && summary.TryGetValue("failsafe", out failsafe) && failsafe is bool b && b)
                alertNames.Add("failsafe");
            if (alertNames.Count > 0)
                lines.Add("Alerts: " + string.Join(", ", alertNames));

            object complete;
            if (summary.TryGetValue("mission_complete", out complete) && complete is bool done && done)
                lines.Add("Mission completed");

            return string.Join("\n", lines);
        }

        /// <summary>"battery failsafe", "GPS glitch": an alert's name for the user.</summary>
        public static string AlertName(string alert)
        {
            var words = (alert ?? "").Split('_');
            for (var i = 0; i < words.Length; i++)
                if (words[i] == "gps" || words[i] == "ekf" || words[i] == "gcs")
                    words[i] = words[i].ToUpperInvariant();
            return string.Join(" ", words);
        }

        static bool Get(Dictionary<string, object> summary, string name, out double value)
        {
            object found;
            value = 0;
            if (!summary.TryGetValue(name, out found) || found == null || found is string || found is bool)
                return false;

            value = Convert.ToDouble(found, CultureInfo.InvariantCulture);
            return true;
        }

        static string Number(double value, int digits)
        {
            return value.ToString("N" + digits, CultureInfo.CurrentCulture);
        }

        static string Unit(double value, int digits, string unit)
        {
            return (Number(value, digits) + " " + unit).Trim();
        }

        /// <summary>A distance in the display's unit, as km or miles from one of them.</summary>
        static string Length(double meters, DisplayUnits units)
        {
            var value = meters * units.Distance;
            if (units.DistanceName == "m" && value >= 1000)
                return Number(value / 1000, 2) + " km";
            if (units.DistanceName == "ft" && value >= 5280)
                return Number(value / 5280, 2) + " mi";
            return Unit(value, 0, units.DistanceName);
        }

        /// <summary>
        /// A time in its units, to the second: "45 sec", "2 min 20 sec", "2 min", "1 hr 2 min 3 sec"; "0 sec" for none.
        /// </summary>
        public static string Duration(double seconds)
        {
            var total = (long) Math.Round(Math.Max(0, seconds));
            var parts = new List<string>();
            if (total >= 3600)
                parts.Add((total / 3600).ToString(CultureInfo.InvariantCulture) + " hr");
            if (total % 3600 >= 60)
                parts.Add((total % 3600 / 60).ToString(CultureInfo.InvariantCulture) + " min");
            if (total % 60 > 0 || parts.Count == 0)
                parts.Add((total % 60).ToString(CultureInfo.InvariantCulture) + " sec");
            return string.Join(" ", parts);
        }
    }
}
