using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using MissionPlanner.Attributes;

namespace MissionPlanner.Utilities
{
    /// <summary>
    /// A value of <see cref="CurrentState"/> as the dashboard shows it: its name, what it measures, the unit it comes in and
    /// how it is written.
    /// </summary>
    public sealed class DashboardValue
    {
        /// <summary>The property it is, or "customfield:" and the name the vehicle gives one of its own.</summary>
        public string Name { get; internal set; }

        public string Label { get; internal set; }

        public string Group { get; internal set; } = DashboardValues.OtherGroup;

        public Quantity Quantity { get; internal set; }

        /// <summary>Its unit where it can't be changed (<see cref="Utilities.Quantity.None"/>): "V", "%", or none.</summary>
        public string Symbol { get; internal set; } = "";

        /// <summary>
        /// What its reading is multiplied by to be in its quantity's base unit (meters, m/s, °C, seconds, hPa, mAh), or in
        /// <see cref="Symbol"/>; null for one CurrentState gives in the units the planner is set to.
        /// </summary>
        public double? Scale { get; internal set; } = 1;

        /// <summary>Its reading in the base unit, for one that isn't a multiple of it (minutes and seconds as one number).</summary>
        internal Func<double, double> Convert { get; set; }

        /// <summary>Decimals in any unit, or null for its unit's.</summary>
        public int? Decimals { get; internal set; }

        /// <summary>Its own unit where none is chosen, in place of the planner's; "" for that.</summary>
        public string Unit { get; internal set; } = "";

        /// <summary>A distance of a long way, which is in km (or mi) where the planner has m (or ft).</summary>
        public bool LongWay { get; internal set; }

        /// <summary>What its numbers stand for, shown in their place (a GPS fix's kind).</summary>
        public IReadOnlyDictionary<long, string> Names { get; internal set; }

        /// <summary>Yes or no, read as 1 or 0.</summary>
        public bool IsYesNo { get; internal set; }

        /// <summary>Text, which is shown as it is (the flight mode).</summary>
        public bool IsText { get; internal set; }

        /// <summary>The text CurrentState labels it with, units and all, as old dashboards were labeled.</summary>
        internal string OwnText { get; set; } = "";

        /// <summary>Whether a unit can be chosen for it.</summary>
        public bool HasUnits => !IsText && !IsYesNo && Names == null && DashboardUnits.Of(Quantity).Count > 0;

        /// <summary>Whether it is a number that can be measured against levels, a bar and a trend.</summary>
        public bool IsMeasure => !IsText && !IsYesNo && Names == null;

        /// <summary>Its reading in its quantity's base unit, or as it is shown where it has none.</summary>
        public double ToBase(double reading, PlannerUnits planner)
        {
            if (Convert != null)
                return Convert(reading);
            if (Scale != null)
                return reading * Scale.Value;
            var multiplier = planner.Of(Quantity);
            return multiplier == 0 ? reading : reading / multiplier;
        }

        /// <summary>The unit it is shown in for the key chosen ("" for none); null where it has no choice of one.</summary>
        public DashboardUnit UnitFor(string key, PlannerUnits planner)
        {
            if (!HasUnits)
                return null;
            return DashboardUnits.Find(Quantity, string.IsNullOrEmpty(key) ? Unit : key, planner, LongWay);
        }

        /// <summary>The unit's text beside its number.</summary>
        public string SymbolIn(DashboardUnit unit)
        {
            if (IsText || IsYesNo || Names != null)
                return "";
            return unit != null ? unit.Symbol : Symbol;
        }

        public int DecimalsIn(DashboardUnit unit)
        {
            return Decimals ?? unit?.Decimals ?? 2;
        }

        /// <summary>A reading in its base unit, as it is shown in the unit.</summary>
        public string Text(double value, DashboardUnit unit, int decimals)
        {
            if (Names != null && !double.IsNaN(value) && Names.TryGetValue((long) Math.Round(value), out var name))
                return name;
            if (IsYesNo)
                return double.IsNaN(value) ? DashboardUnits.None : value != 0 ? "Yes" : "No";
            if (unit != null && unit.IsClock)
                return DashboardUnits.ClockText(value);
            return DashboardUnits.Number(unit != null ? unit.FromBase(value) : value, decimals);
        }

        public override string ToString()
        {
            return Name;
        }
    }

    /// <summary>
    /// The values the dashboard can show: <see cref="CurrentState"/>'s numbers, yes/no values and flight mode, and the
    /// vehicle's own named values, each with what it measures and the unit CurrentState gives it in (which its label
    /// doesn't always say: some in the planner's units, some not).
    /// </summary>
    public static class DashboardValues
    {
        /// <summary>The start of a vehicle's own named value, by its name.</summary>
        public const string CustomPrefix = "customfield:";

        public const string OtherGroup = "Other", CustomGroup = "Vehicle's Own";

        // the Status tab's groups in words, in the order they are listed; the rest after them, by name
        private static readonly (string Group, string Name)[] Groups =
        {
            ("Position", "Position"),
            ("Attitude", "Attitude"),
            ("NAV", "Navigation"),
            ("Battery", "Battery"),
            ("Telem", "Telemetry"),
            ("Sensor", "Sensors"),
            ("ESC", "ESC"),
            ("Hardware", "Hardware"),
            ("MCU", "Hardware"),
            ("EKF", "EKF"),
            ("Vibe", "Vibration"),
            ("Terrain", "Terrain"),
            ("RadioIn", "RC Input"),
            ("RadioOut", "Servo Output"),
            ("Software", "Software"),
            ("Enviromental", "Environment"),
            ("Flow", "Optical Flow"),
            ("Transponder Status", "Transponder")
        };

        private static readonly string[] GpsFix =
            {"No GPS", "No Fix", "2D Fix", "3D Fix", "DGPS", "RTK Float", "RTK Fixed", "Static", "PPP"};

        // those known by name, each group's in the order it lists them first
        private static readonly DashboardValue[] KnownList =
        {
            // Position
            InPlanner("alt", "Altitude", Quantity.Altitude),
            InPlanner("altasl", "Altitude AMSL", Quantity.Altitude),
            Measured("altasl2", "GPS2 Altitude AMSL", Quantity.Altitude),
            Measured("altoffsethome", "Home Altitude Offset", Quantity.Altitude),
            Measured("HomeAlt", "Home Altitude AMSL", Quantity.Altitude),
            InPlanner("DistToHome", "Distance to Home", Quantity.Distance),
            InPlanner("DistFromMovingBase", "Distance to Moving Base", Quantity.Distance),
            InPlanner("distTraveled", "Distance Traveled", Quantity.Distance),
            InPlanner("horizondist", "Horizon Distance", Quantity.Distance),
            InPlanner("radius", "Turn Radius", Quantity.Distance),
            InPlanner("groundspeed", "Ground Speed", Quantity.Speed),
            Measured("groundspeed2", "GPS2 Ground Speed", Quantity.Speed),
            InPlanner("verticalspeed", "Vertical Speed", Quantity.Climb),
            Measured("verticalspeed_fpm", "Vertical Speed", Quantity.Climb, 1 / (3.2808399 * 60), unit: "ft/min"),
            InPlanner("climbrate", "Climb Rate", Quantity.Climb),
            InPlanner("wind_vel", "Wind Speed", Quantity.Speed),
            Fixed("wind_dir", "Wind Direction", "°", 0),
            Fixed("groundcourse", "Ground Course", "°", 0),
            Fixed("groundcourse2", "GPS2 Ground Course", "°", 0),
            Fixed("gpsyaw", "GPS Heading", "°", 0),
            Fixed("gpsyaw2", "GPS2 Heading", "°", 0),
            Fixed("gpshdop", "GPS HDOP", "", 2),
            Fixed("gpshdop2", "GPS2 HDOP", "", 2),
            Fixed("gpsvdop", "GPS VDOP", "", 2),
            Fixed("gpsvdop2", "GPS2 VDOP", "", 2),
            Fixed("satcount", "Satellites", "", 0),
            Fixed("satcount2", "GPS2 Satellites", "", 0),
            Fixed("satcountB", "Satellites Blended", "", 0),
            Named("gpsstatus", "GPS Fix", GpsFix),
            Named("gpsstatus2", "GPS2 Fix", GpsFix),
            Measured("gpsh_acc", "GPS Horizontal Accuracy", Quantity.Distance, decimals: 2),
            Measured("gpsh_acc2", "GPS2 Horizontal Accuracy", Quantity.Distance, decimals: 2),
            Measured("gpsv_acc", "GPS Vertical Accuracy", Quantity.Distance, decimals: 2),
            Measured("gpsv_acc2", "GPS2 Vertical Accuracy", Quantity.Distance, decimals: 2),
            Measured("gpsvel_acc", "GPS Speed Accuracy", Quantity.Speed, decimals: 2),
            Measured("gpsvel_acc2", "GPS2 Speed Accuracy", Quantity.Speed, decimals: 2),
            Fixed("gpshdg_acc", "GPS Heading Accuracy", "°", 1),
            Fixed("gpshdg_acc2", "GPS2 Heading Accuracy", "°", 1),
            Fixed("lat", "Latitude", "°", 7),
            Fixed("lng", "Longitude", "°", 7),
            Fixed("lat2", "GPS2 Latitude", "°", 7),
            Fixed("lng2", "GPS2 Longitude", "°", 7),
            Fixed("AZToMAV", "Bearing to Vehicle", "°", 0),
            Fixed("ELToMAV", "Elevation to Vehicle", "°", 1),
            Measured("timeInAir", "Time in Air", Quantity.Time),
            Measured("timeSinceArmInAir", "Time in Air Since Arming", Quantity.Time),
            new DashboardValue
            {
                Name = "timeInAirMinSec", Label = "Time in Air", Quantity = Quantity.Time,
                // minutes, and seconds as hundredths
                Convert = a => Math.Truncate(a) * 60 + Math.Round((a - Math.Truncate(a)) * 100)
            },
            Fixed("turng", "Turn G", "g", 2),
            Fixed("turnrate", "Turn Rate", "°/s", 1),
            Fixed("glide_ratio", "Glide Ratio", "", 1),
            Measured("posn", "Position North", Quantity.Distance, decimals: 1),
            Measured("pose", "Position East", Quantity.Distance, decimals: 1),
            Measured("posd", "Position Down", Quantity.Distance, decimals: 1),
            Measured("vx", "Velocity North", Quantity.Speed),
            Measured("vy", "Velocity East", Quantity.Speed),
            Measured("vz", "Velocity Down", Quantity.Speed),
            Measured("QNH", "QNH", Quantity.Pressure),

            // Attitude
            Fixed("roll", "Roll", "°", 0),
            Fixed("pitch", "Pitch", "°", 0),
            Fixed("yaw", "Heading", "°", 0),
            Fixed("AOA", "Angle of Attack", "°", 1),
            Fixed("SSA", "Sideslip Angle", "°", 1),
            Fixed("crit_AOA", "Critical Angle of Attack", "°", 1),

            // Navigation
            InPlanner("wp_dist", "Distance to WP", Quantity.Distance),
            Fixed("wpno", "Waypoint", "", 0),
            Fixed("nav_bearing", "Nav Bearing", "°", 0),
            Fixed("target_bearing", "Target Bearing", "°", 0),
            Fixed("nav_roll", "Roll Target", "°", 0),
            Fixed("nav_pitch", "Pitch Target", "°", 0),
            Fixed("ber_error", "Bearing Error", "°", 0),
            InPlanner("alt_error", "Altitude Error", Quantity.Altitude),
            InPlanner("targetalt", "Target Altitude", Quantity.Altitude),
            InPlanner("aspd_error", "Airspeed Error", Quantity.Speed),
            InPlanner("targetairspeed", "Target Airspeed", Quantity.Speed),
            Measured("xtrack_error", "Crosstrack Error", Quantity.Distance, decimals: 1),
            Measured("toh", "Time over Home", Quantity.Time),
            Measured("tot", "Time over Target", Quantity.Time),
            new DashboardValue {Name = "mode", Label = "Flight Mode", IsText = true},

            // Sensors
            InPlanner("airspeed", "Airspeed", Quantity.Speed),
            // in the planner's speed unit each second
            Fixed("accel_air", "Airspeed Acceleration", "", 2),
            Fixed("asratio", "Airspeed Ratio", "", 2),
            InPlanner("sonarrange", "Rangefinder", Quantity.Altitude),
            Fixed("sonarvoltage", "Rangefinder Voltage", "V", 2),
            Measured("hygrotemp1", "Hygrometer Temperature", Quantity.Temperature, 0.01),
            Measured("hygrotemp2", "Hygrometer 2 Temperature", Quantity.Temperature, 0.01),
            Fixed("hygrohumi1", "Humidity", "%", 0, 0.01),
            Fixed("hygrohumi2", "Humidity 2", "%", 0, 0.01),
            Measured("press_abs", "Pressure", Quantity.Pressure),
            Measured("press_abs2", "Pressure 2", Quantity.Pressure),
            Fixed("rpm1", "RPM 1", "rpm", 0),
            Fixed("rpm2", "RPM 2", "rpm", 0),

            // Battery
            Fixed("battery_voltage", "Battery Voltage", "V", 2),
            Fixed("current", "Battery Current", "A", 1),
            Fixed("watts", "Power", "W", 0),
            Fixed("battery_remaining", "Battery Remaining", "%", 0),
            Measured("battery_usedmah", "Battery Used", Quantity.Charge),
            Fixed("battery_usedwh", "Energy Used", "Wh", 1),
            Fixed("battery_mahperkm", "Efficiency", "mAh/km", 0),
            Fixed("battery_whperkm", "Energy Efficiency", "Wh/km", 1),
            Measured("battery_kmleft", "Range Left", Quantity.Distance, 1000, longWay: true),

            // Hardware
            Fixed("boardvoltage", "Board Voltage", "V", 2, 0.001),
            Fixed("servovoltage", "Servo Rail Voltage", "V", 2, 0.001),
            Fixed("hwvoltage", "Hardware Voltage", "V", 2),
            Measured("mcutemp", "MCU Temperature", Quantity.Temperature),
            Fixed("mcuvoltage", "MCU Voltage", "V", 2),
            Fixed("mcuminvolt", "MCU Lowest Voltage", "V", 2),
            Fixed("mcumaxvolt", "MCU Highest Voltage", "V", 2),

            // Telemetry
            Fixed("rxrssi", "RC RSSI", "%", 0),
            Fixed("linkqualitygcs", "Link Quality", "%", 0),
            Fixed("rssi", "Radio RSSI", "", 0),
            Fixed("remrssi", "Radio Remote RSSI", "", 0),
            Fixed("noise", "Radio Noise", "", 0),
            Fixed("remnoise", "Radio Remote Noise", "", 0),
            Fixed("localsnrdb", "Radio SNR", "dB", 0),
            Fixed("remotesnrdb", "Radio Remote SNR", "dB", 0),
            Fixed("txbuffer", "Radio TX Buffer", "%", 0),
            Measured("DistRSSIRemain", "Radio Range Left", Quantity.Distance, longWay: true),

            // EKF
            Measured("ekfposhoracc", "EKF Horizontal Accuracy", Quantity.Distance, decimals: 2),
            Measured("ekfposvertacc", "EKF Vertical Accuracy", Quantity.Distance, decimals: 2),
            Fixed("ekfvelv", "EKF Velocity Variance", "", 2),
            Fixed("ekfposhor", "EKF Horizontal Position Variance", "", 2),
            Fixed("ekfposvert", "EKF Vertical Position Variance", "", 2),
            Fixed("ekfcompv", "EKF Compass Variance", "", 2),
            Fixed("ekfteralt", "EKF Terrain Variance", "", 2),

            // Vibration
            Fixed("vibex", "Vibration X", "m/s²", 1),
            Fixed("vibey", "Vibration Y", "m/s²", 1),
            Fixed("vibez", "Vibration Z", "m/s²", 1),

            // Terrain
            InPlanner("ter_alt", "Terrain Altitude", Quantity.Altitude),
            InPlanner("ter_curalt", "Height Above Terrain", Quantity.Altitude),

            // EFI
            Fixed("efi_rpm", "EFI RPM", "rpm", 0),
            Fixed("efi_load", "EFI Load", "%", 0),
            Measured("efi_headtemp", "EFI Head Temperature", Quantity.Temperature),
            Measured("efi_exhasttemp", "EFI Exhaust Temperature", Quantity.Temperature),
            Measured("efi_intaketemp", "EFI Intake Temperature", Quantity.Temperature),
            Fixed("efi_fuelflow", "EFI Fuel Flow", "cm³/min", 1),
            Fixed("efi_fuelconsumed", "EFI Fuel Used", "cm³", 0),
            Measured("efi_baro", "EFI Baro", Quantity.Pressure, 10, unit: "kPa"),
            Measured("efi_fuelpressure", "EFI Fuel Pressure", Quantity.Pressure, 10, unit: "kPa"),

            // Generator
            Fixed("gen_voltage", "Generator Voltage", "V", 1),
            Fixed("gen_current", "Generator Current", "A", 1),
            Fixed("gen_speed", "Generator Speed", "rpm", 0),
            Measured("gen_runtime", "Generator Run Time", Quantity.Time),
            Measured("gen_maint_time", "Generator Time to Service", Quantity.Time),

            // Software
            Named("landed_state", "Landed State", "Unknown", "On Ground", "In Air", "Taking Off", "Landing"),
            Named("vtol_state", "VTOL State", "Unknown", "To Fixed Wing", "To Multicopter", "Multicopter", "Fixed Wing"),
            Named("fenceb_status", "Fence", "Inside", "Breached"),
            Fixed("armed", "Armed", "", 0),
            Fixed("landed", "Landed", "", 0),
            Fixed("safetyactive", "Safety Switch On", "", 0),
            Fixed("terrainactive", "Terrain Following", "", 0),
            Fixed("load", "CPU Load", "%", 1)
        };

        private static readonly Dictionary<string, DashboardValue> Known = KnownList.ToDictionary(a => a.Name);

        private static readonly Dictionary<string, int> KnownRank =
            KnownList.Select((a, i) => (a.Name, i)).ToDictionary(a => a.Name, a => a.i);

        // what another lists better: the same in another unit, and parts of a number for the HUD
        private static readonly HashSet<string> Unlisted = new HashSet<string>
            {"timeInAirMinSec", "verticalspeed_fpm", "altd100", "altd1000", "targetaltd100"};

        // values numbered alike: their label, and how to make the rest of them
        private static readonly (Regex Pattern, Func<string, string, DashboardValue> Make)[] Series =
        {
            (new Regex(@"^battery_voltage(\d)$"), (name, n) => Fixed(name, "Battery " + n + " Voltage", "V", 2)),
            (new Regex(@"^current(\d)$"), (name, n) => Fixed(name, "Battery " + n + " Current", "A", 1)),
            (new Regex(@"^battery_remaining(\d)$"), (name, n) => Fixed(name, "Battery " + n + " Remaining", "%", 0)),
            (new Regex(@"^battery_usedmah(\d)$"), (name, n) => Measured(name, "Battery " + n + " Used", Quantity.Charge)),
            (new Regex(@"^battery_remainmin(\d?)$"), (name, n) => Measured(name, Battery(n) + "Time Left", Quantity.Time, 60)),
            (new Regex(@"^battery_temp(\d?)$"), (name, n) => Measured(name, Battery(n) + "Temperature", Quantity.Temperature)),
            (new Regex(@"^battery_cell(\d+)$"), (name, n) => Fixed(name, "Cell " + n, "V", 2)),
            (new Regex(@"^ch(\d+)in$"), (name, n) => Fixed(name, "RC In " + n, "µs", 0)),
            (new Regex(@"^ch(\d+)out$"), (name, n) => Fixed(name, "Servo " + n, "µs", 0)),
            (new Regex(@"^ch(\d+)percent$"), (name, n) => Fixed(name, "RC " + n, "%", 0)),
            (new Regex(@"^esc(\d+)_volt$"), (name, n) => Fixed(name, "ESC " + n + " Voltage", "V", 2)),
            (new Regex(@"^esc(\d+)_curr$"), (name, n) => Fixed(name, "ESC " + n + " Current", "A", 1)),
            (new Regex(@"^esc(\d+)_rpm$"), (name, n) => Fixed(name, "ESC " + n + " RPM", "rpm", 0)),
            (new Regex(@"^esc(\d+)_temp$"), (name, n) => Measured(name, "ESC " + n + " Temperature", Quantity.Temperature)),
            (new Regex(@"^rangefinder(\d+)$"), (name, n) => Measured(name, "Rangefinder " + n, Quantity.Distance, 0.01, 2)),
            (new Regex(@"^imu(\d)_temp$"), (name, n) => Measured(name, "IMU " + n + " Temperature", Quantity.Temperature)),
            (new Regex(@"^vibeclip(\d)$"), (name, n) => Fixed(name, "IMU " + (int.Parse(n) + 1) + " Clipping", "", 0)),
            (new Regex(@"^errors_count(\d)$"), (name, n) => Fixed(name, "Errors " + n, "", 0)),
            (new Regex(@"^customfield(\d+)$"), (name, n) => Fixed(name, "Custom " + n, "", 2))
        };

        // the units CurrentState's labels have, as written beside a value
        private static readonly Dictionary<string, string> Symbols = new Dictionary<string, string>
        {
            ["Amps"] = "A", ["mah"] = "mAh", ["Volt"] = "V", ["sec"] = "s", ["Deg"] = "°", ["dd"] = "°", ["cm3"] = "cm³",
            ["cm3/min"] = "cm³/min", ["C"] = "°C", ["ms"] = "m/s", ["load"] = "g"
        };

        private static readonly ConcurrentDictionary<string, DashboardValue> Cache = new ConcurrentDictionary<string, DashboardValue>();

        private static readonly ConcurrentDictionary<string, PropertyInfo> Properties = new ConcurrentDictionary<string, PropertyInfo>();

        #region Making them

        // one CurrentState gives in the planner's units
        private static DashboardValue InPlanner(string name, string label, Quantity quantity)
        {
            return new DashboardValue {Name = name, Label = label, Quantity = quantity, Scale = null};
        }

        // one of a quantity, whose reading is so many of its base unit
        private static DashboardValue Measured(string name, string label, Quantity quantity, double scale = 1, int? decimals = null,
            string unit = "", bool longWay = false)
        {
            return new DashboardValue
            {
                Name = name, Label = label, Quantity = quantity, Scale = scale, Decimals = decimals, Unit = unit, LongWay = longWay
            };
        }

        // one with a unit of its own
        private static DashboardValue Fixed(string name, string label, string symbol, int decimals, double scale = 1)
        {
            return new DashboardValue {Name = name, Label = label, Symbol = symbol, Decimals = decimals, Scale = scale};
        }

        // one whose numbers stand for names, from 0
        private static DashboardValue Named(string name, string label, params string[] names)
        {
            return new DashboardValue
            {
                Name = name, Label = label, Decimals = 0,
                Names = names.Select((a, i) => (a, i)).ToDictionary(a => (long) a.i, a => a.a)
            };
        }

        private static string Battery(string number)
        {
            return number.Length == 0 ? "Battery " : "Battery " + number + " ";
        }

        #endregion

        #region Finding them

        /// <summary>The value by its name, or null for one CurrentState doesn't have.</summary>
        public static DashboardValue Of(string name)
        {
            if (string.IsNullOrEmpty(name))
                return null;
            return Cache.GetOrAdd(name, a => a.StartsWith(CustomPrefix, StringComparison.Ordinal) ? Custom(a.Substring(CustomPrefix.Length)) : Make(a));
        }

        // null for one CurrentState doesn't have, or that the dashboard can't show
        private static DashboardValue Make(string name)
        {
            var property = Property(name);
            if (property == null || !CanShow(property.PropertyType, name))
                return null;

            var value = Known.TryGetValue(name, out var known) ? Copy(known) : FromSeries(name) ?? FromLabel(property);
            value.OwnText = DisplayText(property);
            value.Group = GroupOf(property);
            if (property.PropertyType == typeof(bool))
                value.IsYesNo = true;
            return value;
        }

        private static DashboardValue Copy(DashboardValue value)
        {
            return new DashboardValue
            {
                Name = value.Name, Label = value.Label, Quantity = value.Quantity, Symbol = value.Symbol, Scale = value.Scale,
                Convert = value.Convert, Decimals = value.Decimals, Unit = value.Unit, LongWay = value.LongWay, Names = value.Names,
                IsText = value.IsText
            };
        }

        private static DashboardValue FromSeries(string name)
        {
            foreach (var (pattern, make) in Series)
            {
                var match = pattern.Match(name);
                if (match.Success)
                    return make(name, match.Groups[1].Value);
            }

            return null;
        }

        // one known only by CurrentState's label, as "Sonar Voltage (Volt)", whose units in the planner's are a word for them
        private static DashboardValue FromLabel(PropertyInfo property)
        {
            var text = DisplayText(property);
            var units = StatusValues.UnitsOf(text);
            var label = Bare(text);
            var value = new DashboardValue
            {
                Name = property.Name, Label = label.Length > 0 ? label : property.Name,
                Decimals = IsWhole(property.PropertyType) ? 0 : 2
            };

            switch (units)
            {
                case "dist":
                    value.Quantity = Quantity.Distance;
                    value.Scale = null;
                    value.Decimals = null;
                    break;
                case "alt":
                    value.Quantity = Quantity.Altitude;
                    value.Scale = null;
                    value.Decimals = null;
                    break;
                case "speed":
                    value.Quantity = Quantity.Speed;
                    value.Scale = null;
                    value.Decimals = null;
                    break;
                default:
                    value.Symbol = Symbols.TryGetValue(units, out var symbol) ? symbol : units;
                    break;
            }

            return value;
        }

        // a vehicle's own named value, by the name it gives it
        private static DashboardValue Custom(string vehicleName)
        {
            if (string.IsNullOrEmpty(vehicleName))
                return null;
            var label = vehicleName.StartsWith("MAV_", StringComparison.Ordinal) ? vehicleName.Substring(4) : vehicleName;
            return new DashboardValue
            {
                Name = CustomPrefix + vehicleName, Label = label, Group = CustomGroup, Decimals = 2, OwnText = vehicleName
            };
        }

        /// <summary>The property a value is read from: a vehicle's own named value's, while it has named one; else its own.</summary>
        public static string PropertyOf(string name)
        {
            if (name == null || !name.StartsWith(CustomPrefix, StringComparison.Ordinal))
                return name;

            var vehicleName = name.Substring(CustomPrefix.Length);
            return CustomNames().FirstOrDefault(a => a.Value == vehicleName).Key;
        }

        // the names the vehicle has given its own values, which the link's thread adds to as they come
        private static KeyValuePair<string, string>[] CustomNames()
        {
            try
            {
                return CurrentState.custom_field_names?.ToArray() ?? new KeyValuePair<string, string>[0];
            }
            catch (InvalidOperationException)
            {
                return new KeyValuePair<string, string>[0];
            }
        }

        /// <summary>
        /// Every value that can be shown, by its group in the order they are listed, then by label: the numbers, yes/no
        /// values and flight mode, and the vehicle's own named values it has given names.
        /// </summary>
        public static List<DashboardValue> All()
        {
            var values = typeof(CurrentState).GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(a => a.CanRead && a.GetIndexParameters().Length == 0 && !a.Name.StartsWith("customfield", StringComparison.Ordinal) &&
                            !Unlisted.Contains(a.Name))
                .Select(a => Of(a.Name))
                .Where(a => a != null)
                .ToList();

            values.AddRange(CustomNames().Select(a => Of(CustomPrefix + a.Value)).Where(a => a != null));

            return values.OrderBy(a => GroupRank(a.Group)).ThenBy(a => a.Group, StringComparer.OrdinalIgnoreCase)
                .ThenBy(a => KnownRank.TryGetValue(a.Name, out var rank) ? rank : int.MaxValue)
                .ThenBy(a => a.Label, NaturalOrder).ThenBy(a => a.Name, StringComparer.Ordinal).ToList();
        }

        // numbers in labels by their value: Cell 2 before Cell 10
        private static readonly IComparer<string> NaturalOrder = Comparer<string>.Create(Natural);

        private static int Natural(string a, string b)
        {
            int i = 0, j = 0;
            while (i < a.Length && j < b.Length)
            {
                if (char.IsDigit(a[i]) && char.IsDigit(b[j]))
                {
                    int startA = i, startB = j;
                    while (i < a.Length && char.IsDigit(a[i]))
                        i++;
                    while (j < b.Length && char.IsDigit(b[j]))
                        j++;
                    string numberA = a.Substring(startA, i - startA).TrimStart('0'), numberB = b.Substring(startB, j - startB).TrimStart('0');
                    int byNumber = numberA.Length != numberB.Length ? numberA.Length.CompareTo(numberB.Length) : string.CompareOrdinal(numberA, numberB);
                    if (byNumber != 0)
                        return byNumber;
                    continue;
                }

                int byLetter = char.ToUpperInvariant(a[i]).CompareTo(char.ToUpperInvariant(b[j]));
                if (byLetter != 0)
                    return byLetter;
                i++;
                j++;
            }

            return (a.Length - i).CompareTo(b.Length - j);
        }

        private static int GroupRank(string group)
        {
            int at = Array.FindIndex(Groups, a => a.Name == group);
            return at >= 0 ? at : group == CustomGroup ? Groups.Length : group == OtherGroup ? Groups.Length + 2 : Groups.Length + 1;
        }

        #endregion

        #region Reading them

        /// <summary>
        /// The value's reading from <paramref name="cs"/>: a number (1 or 0 for yes or no), text, or null where there is none,
        /// as for a vehicle's own value it hasn't named.
        /// </summary>
        public static object Read(CurrentState cs, DashboardValue value)
        {
            if (cs == null || value == null)
                return null;
            var property = Property(PropertyOf(value.Name));
            if (property == null)
                return null;

            object read;
            try
            {
                read = property.GetValue(cs);
            }
            catch
            {
                return null;
            }

            switch (read)
            {
                case null:
                    return null;
                case string text:
                    return text;
                case bool flag:
                    return flag ? 1.0 : 0.0;
                default:
                    try
                    {
                        return System.Convert.ToDouble(read, CultureInfo.InvariantCulture);
                    }
                    catch
                    {
                        return null;
                    }
            }
        }

        private static PropertyInfo Property(string name)
        {
            if (string.IsNullOrEmpty(name))
                return null;
            return Properties.GetOrAdd(name, a => typeof(CurrentState).GetProperty(a, BindingFlags.Public | BindingFlags.Instance));
        }

        #endregion

        #region What CurrentState says of them

        private static bool CanShow(Type type, string name)
        {
            if (type == typeof(string))
                return name == "mode";
            return type == typeof(bool) || type.IsPrimitive && type != typeof(char) && type != typeof(IntPtr) && type != typeof(UIntPtr);
        }

        private static bool IsWhole(Type type)
        {
            return type != typeof(float) && type != typeof(double) && type != typeof(decimal);
        }

        private static string DisplayText(PropertyInfo property)
        {
            return property.GetCustomAttributes(typeof(DisplayTextAttribute), false).OfType<DisplayTextAttribute>().FirstOrDefault()?.Text ??
                   "";
        }

        private static string GroupOf(PropertyInfo property)
        {
            var group = property.GetCustomAttributes(typeof(GroupText), false).OfType<GroupText>().FirstOrDefault()?.DisplayName ?? "";
            foreach (var (from, name) in Groups)
            {
                if (from == group)
                    return name;
            }

            return group.Length > 0 ? group : OtherGroup;
        }

        /// <summary>A label without the units in brackets at its end: "Altitude" for "Altitude (alt)".</summary>
        public static string Bare(string text)
        {
            text = (text ?? "").Trim();
            if (!text.EndsWith(")", StringComparison.Ordinal))
                return text;
            int open = text.LastIndexOf('(');
            return open <= 0 ? text : text.Substring(0, open).Trim();
        }

        #endregion
    }
}
