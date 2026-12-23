using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

namespace MissionPlanner.Utilities
{
    /// <summary>Which way past its levels a tile's value is a caution and then a warning.</summary>
    public enum AlertWhen
    {
        Never,
        Below,
        Above
    }

    /// <summary>How a tile's value stands against its levels.</summary>
    public enum TileLevel
    {
        Normal,
        Caution,
        Warning
    }

    /// <summary>A tile of the dashboard: the value it shows, and how. Levels and the bar's ends are in the value's base unit.</summary>
    public sealed class DashboardTile
    {
        /// <summary>The value's name (<see cref="DashboardValues.Of"/>).</summary>
        public string Value { get; set; } = "";

        /// <summary>Its label, or "" for its value's.</summary>
        public string Label { get; set; } = "";

        /// <summary>The unit it is shown in by its key, or "" for the planner's (or its value's own).</summary>
        public string Unit { get; set; } = "";

        /// <summary>Its decimals, or -1 for its unit's.</summary>
        public int Decimals { get; set; } = -1;

        /// <summary>Its number's color, as HTML has it (#rrggbb or a color's name), or "" for the theme's text color.</summary>
        public string Color { get; set; } = "";

        /// <summary>A bar along its foot, from one level to another.</summary>
        public bool Bar { get; set; }

        public double BarFrom { get; set; }

        public double BarTo { get; set; } = 100;

        /// <summary>A line of the last minute's readings behind its number.</summary>
        public bool Trend { get; set; }

        public AlertWhen Alert { get; set; }

        /// <summary>The levels past which its value is a caution and a warning; NaN for none.</summary>
        public double Caution { get; set; }

        public double Warning { get; set; }

        public DashboardTile Copy()
        {
            return (DashboardTile) MemberwiseClone();
        }

        /// <summary>How a reading in the value's base unit stands against the levels; normal for none.</summary>
        public TileLevel LevelOf(double value)
        {
            if (Alert == AlertWhen.Never || double.IsNaN(value))
                return TileLevel.Normal;

            bool Past(double level) => Alert == AlertWhen.Below ? value < level : value > level;
            return Past(Warning) ? TileLevel.Warning : Past(Caution) ? TileLevel.Caution : TileLevel.Normal;
        }

        /// <summary>How far along its bar a reading in the base unit is, from 0 to 1.</summary>
        public double BarPart(double value)
        {
            if (double.IsNaN(value) || BarTo == BarFrom)
                return 0;
            return Math.Max(0, Math.Min(1, (value - BarFrom) / (BarTo - BarFrom)));
        }
    }

    /// <summary>The dashboard's tiles: the ones it starts with, as they are kept, and those of the dashboard before them.</summary>
    public static class DashboardTiles
    {
        /// <summary>The setting they are kept in.</summary>
        public const string Setting = "Dashboard_Tiles";

        /// <summary>The setting that stores the number of tiles in a row; 0 is the best fit.</summary>
        public const string ColumnsSetting = "Dashboard_Columns";

        /// <summary>The number of tiles in a row for the default tiles.</summary>
        public const int DefaultColumns = 3;

        /// <summary>The maximum number of tiles in a row.</summary>
        public const int MostColumns = 8;

        // one foot per minute in m/s, the base unit for climb rates
        private const double FeetPerMinute = 0.3048 / 60;

        /// <summary>How many tiles the dashboard before kept, each as dashboardItem and its number.</summary>
        public const int OldMost = 30;

        // the dashboard before's own tiles, in their rows, which a dashboard left as it was is given the new ones for
        private static readonly string[] OldDefaults =
        {
            "battery_voltage", "current", "watts", "battery_usedmah", "battery_mahperkm",
            "airspeed", "groundspeed", "verticalspeed", "alt", "yaw",
            "timeInAirMinSec", "distTraveled", "DistToHome", "wp_dist", "rxrssi"
        };

        private static readonly JsonSerializerSettings Json = new JsonSerializerSettings
        {
            Converters = {new StringEnumConverter()},
            DefaultValueHandling = DefaultValueHandling.Include,
            NullValueHandling = NullValueHandling.Ignore
        };

        /// <summary>
        /// The colors the dashboard before gave its tiles, which the color picker offers and a tile added takes one of.
        /// </summary>
        public static readonly string[] Colors =
        {
            "Blue", "Yellow", "Pink", "LimeGreen", "Orange", "Aqua", "LightCoral", "LightSteelBlue", "DarkKhaki", "LightYellow",
            "Violet", "YellowGreen", "OrangeRed", "Tomato", "Teal", "CornflowerBlue"
        };

        /// <summary>
        /// The default tiles, three in a row: airspeed, heading and altitude; battery voltage, distance to the next waypoint
        /// in nautical miles and vertical speed in feet per minute; battery current, distance to home in nautical miles and
        /// link quality.
        /// </summary>
        public static List<DashboardTile> Defaults()
        {
            return new List<DashboardTile>
            {
                new DashboardTile {Value = "airspeed", Color = "#FF80FF", Decimals = 0, Trend = true},
                new DashboardTile {Value = "yaw", Color = "#8080C0"},
                new DashboardTile {Value = "alt", Color = "#0080C0", Decimals = 0, Trend = true},
                new DashboardTile {Value = "battery_voltage", Color = "#FFFF80", Decimals = 1, Trend = true},
                new DashboardTile {Value = "wp_dist", Color = "Orange", Unit = "nmi"},
                new DashboardTile
                {
                    Value = "verticalspeed", Color = "#FFFF80", Unit = "ft/min", Bar = true, BarFrom = -1000 * FeetPerMinute,
                    BarTo = 1000 * FeetPerMinute
                },
                new DashboardTile {Value = "current", Color = "#FF8080"},
                new DashboardTile {Value = "DistToHome", Color = "LimeGreen", Unit = "nmi"},
                new DashboardTile {Value = "linkqualitygcs", Color = "YellowGreen"}
            };
        }

        /// <summary>
        /// The number of tiles in a row from the saved setting. If it isn't saved, the default tiles are three in a row and
        /// any others use the best fit (0).
        /// </summary>
        public static int ColumnsOf(string kept, IEnumerable<DashboardTile> tiles)
        {
            if (int.TryParse(kept, NumberStyles.Integer, CultureInfo.InvariantCulture, out var columns))
                return Math.Max(0, Math.Min(MostColumns, columns));
            return tiles.Select(a => a.Value).SequenceEqual(Defaults().Select(a => a.Value)) ? DefaultColumns : 0;
        }

        /// <summary>
        /// Resets tiles with their own unit to the default if the Config, Planner unit for that kind of value has changed.
        /// Returns whether any tile was reset.
        /// </summary>
        public static bool FollowPlanner(IEnumerable<DashboardTile> tiles, PlannerUnits was, PlannerUnits now)
        {
            bool any = false;
            foreach (var tile in tiles.Where(a => a.Unit.Length > 0))
            {
                var value = DashboardValues.Of(tile.Value);
                if (value == null || !DashboardUnits.FollowsPlanner(value.Quantity) || was.Of(value.Quantity) == now.Of(value.Quantity))
                    continue;
                tile.Unit = "";
                any = true;
            }

            return any;
        }

        /// <summary>
        /// The color for a tile added for a value: the value's in <see cref="Defaults"/>, else the one of
        /// <see cref="Colors"/> the fewest of the tiles have.
        /// </summary>
        public static string ColorFor(string value, IEnumerable<DashboardTile> tiles)
        {
            var own = Defaults().FirstOrDefault(a => a.Value == value);
            if (own != null)
                return own.Color;

            var used = tiles.Select(a => ColorOf(a.Color)).Where(a => a != null).Select(a => a.Value.ToArgb()).ToList();
            return Colors.OrderBy(a => used.Count(b => b == ColorOf(a).Value.ToArgb())).First();
        }

        /// <summary>A color as HTML has it (#rrggbb or a color's name), or null for none ("") or one that can't be read.</summary>
        public static Color? ColorOf(string html)
        {
            if (string.IsNullOrWhiteSpace(html))
                return null;
            try
            {
                var color = ColorTranslator.FromHtml(html.Trim());
                return color.IsEmpty ? (Color?) null : Color.FromArgb(255, color);
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// A color as near as it can be that reads on a background: as it is where it stands out enough (3:1, as for large
        /// text), else toward black or white, whichever the background is further from, until it does.
        /// </summary>
        public static Color ReadableOn(Color color, Color back, double contrast = 3)
        {
            if (Contrast(color, back) >= contrast)
                return color;

            var toward = Contrast(Color.White, back) >= Contrast(Color.Black, back) ? Color.White : Color.Black;
            for (int step = 1; step < 40; step++)
            {
                var nearer = Mix(color, toward, step / 40.0);
                if (Contrast(nearer, back) >= contrast)
                    return nearer;
            }

            return toward;
        }

        /// <summary>How far apart two colors stand, as WCAG measures it: from 1 (the same) to 21 (black and white).</summary>
        public static double Contrast(Color a, Color b)
        {
            double one = Luminance(a) + 0.05, other = Luminance(b) + 0.05;
            return one > other ? one / other : other / one;
        }

        private static double Luminance(Color color)
        {
            double Linear(int channel)
            {
                double part = channel / 255.0;
                return part <= 0.03928 ? part / 12.92 : Math.Pow((part + 0.055) / 1.055, 2.4);
            }

            return 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);
        }

        private static Color Mix(Color from, Color to, double amount)
        {
            int Part(int a, int b) => (int) Math.Round(a + (b - a) * amount);
            return Color.FromArgb(255, Part(from.R, to.R), Part(from.G, to.G), Part(from.B, to.B));
        }

        public static string Write(IEnumerable<DashboardTile> tiles)
        {
            return JsonConvert.SerializeObject(tiles.ToList(), Formatting.None, Json);
        }

        /// <summary>The tiles as kept, or null where there are none kept, or they can't be read.</summary>
        public static List<DashboardTile> Read(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return null;
            try
            {
                return JsonConvert.DeserializeObject<List<DashboardTile>>(text, Json)?.Where(a => a != null && !string.IsNullOrEmpty(a.Value))
                    .ToList();
            }
            catch (JsonException)
            {
                return null;
            }
        }

        /// <summary>The tiles kept, else those of the dashboard before, else the ones it starts with.</summary>
        /// <param name="setting">A setting by its name, or null.</param>
        public static List<DashboardTile> Load(Func<string, string> setting, PlannerUnits planner)
        {
            return Read(setting(Setting)) ??
                   FromOld(Enumerable.Range(0, OldMost).Select(a => setting("dashboardItem" + a)).Where(a => !string.IsNullOrEmpty(a)),
                       planner) ??
                   Defaults();
        }

        #region The dashboard before

        // a tile as the dashboard before kept it: row|col|value|label|color|format|scale|offset|gauge|from|to and, later,
        // |colored|red|yellow|green. Its numbers are as Windows writes them, and its levels in the units it showed
        private sealed class Old
        {
            public int Row, Column;
            public string Value, Label, Color, Format;
            public double Scale = 1, Offset, GaugeFrom, GaugeTo = 100, Red, Yellow = 50, Green = 100;
            public bool Gauge, Colored;

            public bool Plain => Scale == 1 && Offset == 0 && !Gauge && !Colored;
        }

        /// <summary>
        /// The tiles of the dashboard before, in its rows, each as it showed (its own label, color and decimals, its scale as
        /// a unit, its gauge as a bar, its three colors as levels). One left as it started is given the new tiles, in the
        /// colors it had them. Null for none.
        /// </summary>
        /// <param name="items">Its tiles, each as it kept it.</param>
        public static List<DashboardTile> FromOld(IEnumerable<string> items, PlannerUnits planner)
        {
            var old = items.Select(Parse).Where(a => a != null).OrderBy(a => a.Row).ThenBy(a => a.Column).ToList();
            if (old.Count == 0)
                return null;
            if (old.Select(a => a.Value).SequenceEqual(OldDefaults) && old.All(a => a.Plain && IsOwnLabel(a)))
            {
                // in the colors it had them
                var tiles = Defaults();
                foreach (var tile in tiles)
                {
                    var was = old.FirstOrDefault(a => a.Value == tile.Value);
                    if (was != null)
                        tile.Color = ColorOf(was);
                }

                return tiles;
            }

            var own = old.Select(a => TileOf(a, planner)).Where(a => a != null).ToList();
            return own.Count > 0 ? own : null;
        }

        // the color it had, or none for white, which every one had unless given another
        private static string ColorOf(Old old)
        {
            var color = ColorOf(old.Color);
            return color == null || color.Value.ToArgb() == System.Drawing.Color.White.ToArgb() ? "" : old.Color;
        }

        private static Old Parse(string item)
        {
            var parts = (item ?? "").Split('|');
            if (parts.Length < 11 || !int.TryParse(parts[0], out var row) || !int.TryParse(parts[1], out var column) ||
                string.IsNullOrWhiteSpace(parts[2]))
                return null;

            var old = new Old
            {
                Row = row, Column = column, Value = parts[2].Trim(), Label = parts[3].Trim(), Color = parts[4].Trim(), Format = parts[5].Trim(),
                Scale = Number(parts[6], 1), Offset = Number(parts[7], 0), Gauge = parts[8] == "1", GaugeFrom = Number(parts[9], 0),
                GaugeTo = Number(parts[10], 100)
            };
            if (parts.Length >= 15)
            {
                old.Colored = parts[11] == "1";
                old.Red = Number(parts[12], 0);
                old.Yellow = Number(parts[13], 50);
                old.Green = Number(parts[14], 100);
            }

            if (old.Scale == 0)
                old.Scale = 1;
            return old;
        }

        // as Windows writes numbers, which it was kept in, or as they are written everywhere
        private static double Number(string text, double otherwise)
        {
            text = (text ?? "").Trim();
            return double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out var value) ||
                   double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
                ? value
                : otherwise;
        }

        // the label it was given at first: its value's own, with whatever units it had then
        private static bool IsOwnLabel(Old old)
        {
            if (old.Label.Length == 0 || old.Label == old.Value)
                return true;
            var value = DashboardValues.Of(old.Value);
            return value != null && value.OwnText.Length > 0 &&
                   string.Equals(DashboardValues.Bare(old.Label), DashboardValues.Bare(value.OwnText), StringComparison.OrdinalIgnoreCase);
        }

        private static DashboardTile TileOf(Old old, PlannerUnits planner)
        {
            var value = DashboardValues.Of(old.Value);
            if (value == null)
                return null;

            var tile = new DashboardTile {Value = old.Value, Label = IsOwnLabel(old) ? "" : old.Label, Color = ColorOf(old)};

            // what it showed, in the value's base unit
            double Base(double shown) => value.ToBase((shown - old.Offset) / old.Scale, planner);

            // keep the unit the old tile was scaled to or, for a climb rate, the speed unit it was shown in
            if (value.HasUnits && (old.Scale != 1 || old.Offset != 0 || value.Quantity == Quantity.Climb))
            {
                double perBase = old.Scale / value.ToBase(1, planner), offset = old.Offset;
                var unit = DashboardUnits.Of(value.Quantity).FirstOrDefault(a =>
                    Math.Abs(a.PerBase - perBase) <= Math.Abs(perBase) * 1e-3 && Math.Abs(a.Offset - offset) < 1e-6);
                if (unit != null && unit.Key != value.UnitFor("", planner)?.Key)
                    tile.Unit = unit.Key;
            }

            // its decimals, where they were chosen: every one had two, which few have now
            if (!string.IsNullOrEmpty(old.Format) && old.Format != "0.00" && !old.Format.Contains(":") && value.IsMeasure)
            {
                int point = old.Format.IndexOf('.');
                tile.Decimals = point < 0 ? 0 : old.Format.Skip(point + 1).Count(a => a == '0' || a == '#');
                if (tile.Decimals == value.DecimalsIn(value.UnitFor(tile.Unit, planner)))
                    tile.Decimals = -1;
            }

            if (old.Gauge && value.IsMeasure)
            {
                tile.Bar = true;
                tile.BarFrom = Base(old.GaugeFrom);
                tile.BarTo = Base(old.GaugeTo);
            }

            // red below yellow below green, or the other way, each from its level up
            if (old.Colored && value.IsMeasure)
            {
                if (old.Red <= old.Yellow && old.Yellow <= old.Green)
                {
                    tile.Alert = AlertWhen.Below;
                    tile.Warning = Base(old.Yellow);
                    tile.Caution = Base(old.Green);
                }
                else if (old.Red >= old.Yellow && old.Yellow >= old.Green)
                {
                    tile.Alert = AlertWhen.Above;
                    tile.Warning = Base(old.Red);
                    tile.Caution = Base(old.Yellow);
                }
            }

            return tile;
        }

        #endregion
    }
}
