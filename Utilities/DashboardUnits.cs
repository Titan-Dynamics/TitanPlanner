using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MissionPlanner.Utilities
{
    /// <summary>What a dashboard value measures, which says the units it can be shown in.</summary>
    public enum Quantity
    {
        /// <summary>A unit of its own that can't be changed (V, %), or none.</summary>
        None,

        Distance,
        Altitude,
        Speed,

        /// <summary>Speed up or down.</summary>
        Climb,

        Temperature,
        Time,
        Pressure,
        Charge
    }

    /// <summary>A unit a dashboard value can be shown in, by how many of it make one of its quantity's base unit.</summary>
    public sealed class DashboardUnit
    {
        public DashboardUnit(string key, string symbol, double perBase, int decimals, double offset = 0, string name = null)
        {
            Key = key;
            Symbol = symbol;
            PerBase = perBase;
            Decimals = decimals;
            Offset = offset;
            Name = name ?? symbol;
        }

        /// <summary>What the dashboard keeps it as.</summary>
        public string Key { get; }

        /// <summary>What shows beside a value.</summary>
        public string Symbol { get; }

        /// <summary>What it is called where it is chosen: its symbol, or a word for one that has none.</summary>
        public string Name { get; }

        /// <summary>How many of it make one of the base unit (meters, m/s, °C, seconds, hPa, mAh).</summary>
        public double PerBase { get; }

        /// <summary>What is added after, as for °F.</summary>
        public double Offset { get; }

        public int Decimals { get; }

        /// <summary>Hours, minutes and seconds, as a clock shows them.</summary>
        public bool IsClock => Key == DashboardUnits.Clock;

        public double FromBase(double value)
        {
            return value * PerBase + Offset;
        }

        public double ToBase(double value)
        {
            return (value - Offset) / PerBase;
        }

        public override string ToString()
        {
            return Key;
        }
    }

    /// <summary>The units the planner is set to (Config, Planner), as what CurrentState multiplies its values by.</summary>
    public struct PlannerUnits
    {
        public PlannerUnits(double distance, double altitude, double speed)
        {
            Distance = distance;
            Altitude = altitude;
            Speed = speed;
        }

        public double Distance { get; }
        public double Altitude { get; }
        public double Speed { get; }

        public static PlannerUnits Current =>
            new PlannerUnits(CurrentState.multiplierdist, CurrentState.multiplieralt, CurrentState.multiplierspeed);

        /// <summary>What a value of the quantity in its base unit is multiplied by to be in the planner's: 1 for one it has none for.</summary>
        public double Of(Quantity quantity)
        {
            switch (quantity)
            {
                case Quantity.Distance:
                    return Distance;
                case Quantity.Altitude:
                    return Altitude;
                case Quantity.Speed:
                case Quantity.Climb:
                    return Speed;
                default:
                    return 1;
            }
        }
    }

    /// <summary>The units dashboard values can be shown in, and how a value is written in one.</summary>
    public static class DashboardUnits
    {
        /// <summary>The key of time as a clock shows it.</summary>
        public const string Clock = "clock";

        /// <summary>What shows where there is no number.</summary>
        public const string None = "--";

        private const double Feet = 3.2808399;

        private static readonly Dictionary<Quantity, DashboardUnit[]> Units = new Dictionary<Quantity, DashboardUnit[]>
        {
            [Quantity.Distance] = new[]
            {
                new DashboardUnit("m", "m", 1, 0),
                new DashboardUnit("km", "km", 0.001, 2),
                new DashboardUnit("ft", "ft", Feet, 0),
                new DashboardUnit("mi", "mi", 1 / 1609.344, 2),
                new DashboardUnit("nmi", "NM", 1 / 1852.0, 2)
            },
            [Quantity.Altitude] = new[]
            {
                new DashboardUnit("m", "m", 1, 1),
                new DashboardUnit("ft", "ft", Feet, 0)
            },
            [Quantity.Speed] = new[]
            {
                new DashboardUnit("m/s", "m/s", 1, 1),
                new DashboardUnit("km/h", "km/h", 3.6, 1),
                new DashboardUnit("mph", "mph", 3600 / 1609.344, 1),
                new DashboardUnit("kn", "kn", 3600 / 1852.0, 1),
                new DashboardUnit("ft/s", "ft/s", Feet, 1)
            },
            [Quantity.Climb] = new[]
            {
                new DashboardUnit("m/s", "m/s", 1, 1),
                new DashboardUnit("ft/min", "ft/min", Feet * 60, 0),
                new DashboardUnit("ft/s", "ft/s", Feet, 1),
                new DashboardUnit("km/h", "km/h", 3.6, 1),
                new DashboardUnit("mph", "mph", 3600 / 1609.344, 1),
                new DashboardUnit("kn", "kn", 3600 / 1852.0, 1)
            },
            [Quantity.Temperature] = new[]
            {
                new DashboardUnit("C", "°C", 1, 0),
                new DashboardUnit("F", "°F", 1.8, 0, 32)
            },
            [Quantity.Time] = new[]
            {
                new DashboardUnit(Clock, "", 1, 0, name: "Clock"),
                new DashboardUnit("s", "s", 1, 0, name: "Seconds"),
                new DashboardUnit("min", "min", 1 / 60.0, 1, name: "Minutes")
            },
            [Quantity.Pressure] = new[]
            {
                new DashboardUnit("hPa", "hPa", 1, 1),
                new DashboardUnit("kPa", "kPa", 0.1, 2),
                new DashboardUnit("inHg", "inHg", 1 / 33.8638866667, 2),
                new DashboardUnit("psi", "psi", 1 / 68.9475729318, 2)
            },
            [Quantity.Charge] = new[]
            {
                new DashboardUnit("mAh", "mAh", 1, 0),
                new DashboardUnit("Ah", "Ah", 0.001, 2)
            }
        };

        // for distances of a long way, in place of the planner's
        private static readonly Dictionary<string, string> LongerOf = new Dictionary<string, string> {["m"] = "km", ["ft"] = "mi"};

        // the default climb rate unit for each speed unit: ft/min for knots and mph, m/s for km/h
        private static readonly Dictionary<string, string> ClimbWith = new Dictionary<string, string>
        {
            ["kn"] = "ft/min", ["mph"] = "ft/min", ["km/h"] = "m/s"
        };

        /// <summary>
        /// Adds a unit to the end of a quantity's list, or replaces the existing unit with the same key. Plugins can use this
        /// to add their own units. Call from the UI thread.
        /// </summary>
        public static void Add(Quantity quantity, DashboardUnit unit)
        {
            var units = Of(quantity).ToList();
            int at = units.FindIndex(a => a.Key == unit.Key);
            if (at >= 0)
                units[at] = unit;
            else
                units.Add(unit);
            Units[quantity] = units.ToArray();
        }

        /// <summary>
        /// Removes a unit from a quantity's list by its key. Tiles set to that unit show the default instead. Returns whether
        /// the unit was found. Call from the UI thread.
        /// </summary>
        public static bool Remove(Quantity quantity, string key)
        {
            var units = Of(quantity).Where(a => a.Key != key).ToArray();
            if (units.Length == Of(quantity).Count)
                return false;
            Units[quantity] = units;
            return true;
        }

        /// <summary>The units a value of the quantity can be shown in; none for one that has a unit of its own.</summary>
        public static IReadOnlyList<DashboardUnit> Of(Quantity quantity)
        {
            return Units.TryGetValue(quantity, out var units) ? units : new DashboardUnit[0];
        }

        /// <summary>Whether the planner is set to a unit for it, which it is shown in where none is chosen.</summary>
        public static bool FollowsPlanner(Quantity quantity)
        {
            return quantity == Quantity.Distance || quantity == Quantity.Altitude || quantity == Quantity.Speed ||
                   quantity == Quantity.Climb;
        }

        /// <summary>
        /// The unit a value is shown in where none is chosen: the planner's, its longer one (km for m, mi for ft) for a
        /// distance of a long way, the unit that matches the speed unit for a climb rate (ft/min for kn), or the quantity's
        /// first. Null for a quantity with none.
        /// </summary>
        public static DashboardUnit Default(Quantity quantity, PlannerUnits planner, bool longWay = false)
        {
            var units = Of(quantity);
            if (units.Count == 0)
                return null;
            if (!FollowsPlanner(quantity))
                return units[0];

            if (quantity == Quantity.Climb && ClimbWith.TryGetValue(Default(Quantity.Speed, planner)?.Key ?? "", out var climb) &&
                units.FirstOrDefault(a => a.Key == climb) is DashboardUnit withSpeed)
                return withSpeed;

            double multiplier = planner.Of(quantity);
            var unit = units.FirstOrDefault(a => a.Offset == 0 && Math.Abs(a.PerBase - multiplier) <= multiplier * 1e-4);
            if (unit == null)
                return new DashboardUnit("", "", multiplier, units[0].Decimals);
            if (longWay && LongerOf.TryGetValue(unit.Key, out var longer))
                return units.FirstOrDefault(a => a.Key == longer) ?? unit;
            return unit;
        }

        /// <summary>The unit of the quantity by its key, or the one where none is chosen for none, or for one it doesn't have.</summary>
        public static DashboardUnit Find(Quantity quantity, string key, PlannerUnits planner, bool longWay = false)
        {
            return string.IsNullOrEmpty(key) ? Default(quantity, planner, longWay)
                : Of(quantity).FirstOrDefault(a => a.Key == key) ?? Default(quantity, planner, longWay);
        }

        /// <summary>A number to so many decimals, its thousands parted, as Windows writes them; "-0" is "0".</summary>
        public static string Number(double value, int decimals)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
                return None;

            decimals = Math.Max(0, Math.Min(10, decimals));
            var rounded = Math.Round(value, decimals, MidpointRounding.AwayFromZero);
            if (rounded == 0)
                rounded = 0;
            return rounded.ToString("N" + decimals, CultureInfo.CurrentCulture);
        }

        /// <summary>Seconds as a clock shows them: 4:05, or 1:04:05 from an hour on.</summary>
        public static string ClockText(double seconds)
        {
            if (double.IsNaN(seconds) || double.IsInfinity(seconds))
                return None;

            // whole seconds gone by, as a clock counts them
            var whole = (long) Math.Floor(Math.Abs(seconds));
            long hours = whole / 3600, minutes = whole / 60 % 60, rest = whole % 60;
            var text = hours > 0
                ? hours + ":" + minutes.ToString("00", CultureInfo.InvariantCulture) + ":" + rest.ToString("00", CultureInfo.InvariantCulture)
                : minutes + ":" + rest.ToString("00", CultureInfo.InvariantCulture);
            return seconds < 0 && whole > 0 ? "-" + text : text;
        }
    }
}
