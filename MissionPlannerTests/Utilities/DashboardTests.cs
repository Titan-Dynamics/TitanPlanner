using System;
using System.Collections.Generic;
using System.Globalization;
using System.Drawing;
using System.Linq;
using System.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MissionPlanner.Utilities.Tests
{
    /// <summary>The dashboard's units, the values it shows and its tiles, as kept and as the dashboard before kept them.</summary>
    [TestClass]
    public class DashboardTests
    {
        private const double Feet = 3.2808399;

        private static readonly PlannerUnits Metric = new PlannerUnits(1, 1, 1);

        // as the planner sets them, in floats
        private static readonly PlannerUnits Imperial = new PlannerUnits(3.2808399f, 3.2808399f, 1.94384449f);

        private CultureInfo _culture;

        [TestInitialize]
        public void Start()
        {
            _culture = Thread.CurrentThread.CurrentCulture;
            Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
        }

        [TestCleanup]
        public void End()
        {
            Thread.CurrentThread.CurrentCulture = _culture;
        }

        #region Units

        [TestMethod]
        public void ThePlannersUnitsAreTheDefault()
        {
            Assert.AreEqual("m", DashboardUnits.Default(Quantity.Distance, Metric).Key);
            Assert.AreEqual("ft", DashboardUnits.Default(Quantity.Distance, Imperial).Key);
            Assert.AreEqual("ft", DashboardUnits.Default(Quantity.Altitude, Imperial).Key);
            Assert.AreEqual("kn", DashboardUnits.Default(Quantity.Speed, Imperial).Key);
            Assert.AreEqual("km/h", DashboardUnits.Default(Quantity.Speed, new PlannerUnits(1, 1, 3.6f)).Key);
            Assert.AreEqual("mph", DashboardUnits.Default(Quantity.Speed, new PlannerUnits(1, 1, 2.23693629f)).Key);
            Assert.AreEqual("ft/s", DashboardUnits.Default(Quantity.Speed, new PlannerUnits(1, 1, 3.2808399f)).Key);
            // those the planner has no setting for
            Assert.AreEqual("C", DashboardUnits.Default(Quantity.Temperature, Imperial).Key);
            Assert.AreEqual(DashboardUnits.Clock, DashboardUnits.Default(Quantity.Time, Imperial).Key);
            Assert.IsNull(DashboardUnits.Default(Quantity.None, Metric));
        }

        [TestMethod]
        public void AClimbRateGoesWithTheSpeed()
        {
            string Climb(float speed) => DashboardUnits.Default(Quantity.Climb, new PlannerUnits(1, 1, speed)).Key;
            Assert.AreEqual("ft/min", Climb(1.94384449f));
            Assert.AreEqual("ft/min", Climb(2.23693629f));
            Assert.AreEqual("ft/s", Climb(3.2808399f));
            Assert.AreEqual("m/s", Climb(1));
            Assert.AreEqual("m/s", Climb(3.6f));
        }

        [TestMethod]
        public void UnitsCanBeAddedAndRemoved()
        {
            var yards = new DashboardUnit("yd", "yd", 1 / 0.9144, 0);
            DashboardUnits.Add(Quantity.Distance, yards);
            try
            {
                Assert.AreSame(yards, DashboardUnits.Of(Quantity.Distance).Last());
                Assert.AreEqual(100, DashboardUnits.Find(Quantity.Distance, "yd", Metric).FromBase(91.44), 1e-9);
                Assert.AreEqual(1, DashboardUnits.Of(Quantity.Altitude).Count(a => a.Key == "ft"));

                // adding a unit with the same key replaces the existing one
                int count = DashboardUnits.Of(Quantity.Distance).Count;
                DashboardUnits.Add(Quantity.Distance, new DashboardUnit("yd", "yds", 1 / 0.9144, 1));
                Assert.AreEqual(count, DashboardUnits.Of(Quantity.Distance).Count);
                Assert.AreEqual("yds", DashboardUnits.Find(Quantity.Distance, "yd", Metric).Symbol);
            }
            finally
            {
                Assert.IsTrue(DashboardUnits.Remove(Quantity.Distance, "yd"));
            }

            Assert.IsFalse(DashboardUnits.Remove(Quantity.Distance, "yd"));
            // a tile still set to the removed unit uses the default
            Assert.AreEqual("m", DashboardUnits.Find(Quantity.Distance, "yd", Metric).Key);
        }

        [TestMethod]
        public void ALongWayIsInTheLongerUnit()
        {
            Assert.AreEqual("km", DashboardUnits.Default(Quantity.Distance, Metric, true).Key);
            Assert.AreEqual("mi", DashboardUnits.Default(Quantity.Distance, Imperial, true).Key);
            Assert.AreEqual("ft", DashboardUnits.Default(Quantity.Altitude, Imperial, true).Key);
        }

        [TestMethod]
        public void AUnitIsFoundByItsKey()
        {
            Assert.AreEqual("nmi", DashboardUnits.Find(Quantity.Distance, "nmi", Metric).Key);
            // none, or one of another quantity, is the default
            Assert.AreEqual("ft", DashboardUnits.Find(Quantity.Distance, "", Imperial).Key);
            Assert.AreEqual("ft", DashboardUnits.Find(Quantity.Distance, "kn", Imperial).Key);
        }

        [TestMethod]
        public void UnitsConvert()
        {
            var ft = DashboardUnits.Find(Quantity.Distance, "ft", Metric);
            Assert.AreEqual(328.08399, ft.FromBase(100), 1e-6);
            Assert.AreEqual(100, ft.ToBase(ft.FromBase(100)), 1e-9);

            var fahrenheit = DashboardUnits.Find(Quantity.Temperature, "F", Metric);
            Assert.AreEqual(212, fahrenheit.FromBase(100), 1e-9);
            Assert.AreEqual(-40, fahrenheit.ToBase(-40), 1e-9);

            Assert.AreEqual(196.850394, DashboardUnits.Find(Quantity.Climb, "ft/min", Metric).FromBase(1), 1e-6);
            Assert.AreEqual(1, DashboardUnits.Find(Quantity.Speed, "kn", Metric).FromBase(1852 / 3600.0), 1e-9);
            Assert.AreEqual(29.92, DashboardUnits.Find(Quantity.Pressure, "inHg", Metric).FromBase(1013.25), 0.005);
        }

        [TestMethod]
        public void NumbersAreWrittenToTheirDecimals()
        {
            Assert.AreEqual("12.35", DashboardUnits.Number(12.345, 2));
            Assert.AreEqual("12,346", DashboardUnits.Number(12345.6, 0));
            Assert.AreEqual("0", DashboardUnits.Number(-0.2, 0));
            Assert.AreEqual("0.0", DashboardUnits.Number(-0.04, 1));
            Assert.AreEqual("-0.1", DashboardUnits.Number(-0.06, 1));
            Assert.AreEqual(DashboardUnits.None, DashboardUnits.Number(double.NaN, 1));
        }

        [TestMethod]
        public void TimeIsAsAClockShowsIt()
        {
            Assert.AreEqual("0:00", DashboardUnits.ClockText(0));
            Assert.AreEqual("0:59", DashboardUnits.ClockText(59.9));
            Assert.AreEqual("4:05", DashboardUnits.ClockText(245));
            Assert.AreEqual("1:04:05", DashboardUnits.ClockText(3845));
            Assert.AreEqual("-1:30", DashboardUnits.ClockText(-90));
            Assert.AreEqual("0:00", DashboardUnits.ClockText(-0.5));
        }

        #endregion

        #region Values

        [TestMethod]
        public void AValueInThePlannersUnitsIsTakenBackToItsBase()
        {
            var alt = DashboardValues.Of("alt");
            Assert.AreEqual(Quantity.Altitude, alt.Quantity);
            Assert.AreEqual("Altitude", alt.Label);
            Assert.AreEqual("Position", alt.Group);
            // 100 m, shown by CurrentState in feet
            Assert.AreEqual(100, alt.ToBase(100 * Feet, Imperial), 1e-3);
            Assert.AreEqual("ft", alt.UnitFor("", Imperial).Key);
            Assert.AreEqual("m", alt.UnitFor("m", Imperial).Key);
            Assert.AreEqual("100.0", alt.Text(100, alt.UnitFor("m", Imperial), alt.DecimalsIn(alt.UnitFor("m", Imperial))));
            Assert.AreEqual("328", alt.Text(100, alt.UnitFor("", Imperial), alt.DecimalsIn(alt.UnitFor("", Imperial))));
        }

        [TestMethod]
        public void AValueInAUnitOfItsOwnIsScaled()
        {
            // millivolts, shown as volts
            var board = DashboardValues.Of("boardvoltage");
            Assert.AreEqual("V", board.SymbolIn(board.UnitFor("", Metric)));
            Assert.AreEqual(5.1, board.ToBase(5100, Metric), 1e-9);
            Assert.IsFalse(board.HasUnits);

            // whatever the planner is set to
            var accuracy = DashboardValues.Of("gpsh_acc");
            Assert.AreEqual(1.5, accuracy.ToBase(1.5, Imperial), 1e-9);
            Assert.AreEqual("ft", accuracy.UnitFor("", Imperial).Key);
            Assert.AreEqual(2, accuracy.DecimalsIn(accuracy.UnitFor("", Imperial)));

            // kilometers, as a long way
            var range = DashboardValues.Of("battery_kmleft");
            Assert.AreEqual(2500, range.ToBase(2.5, Imperial), 1e-9);
            Assert.AreEqual("mi", range.UnitFor("", Imperial).Key);
        }

        [TestMethod]
        public void AValueCanHaveAUnitOfItsOwnByDefault()
        {
            var fpm = DashboardValues.Of("verticalspeed_fpm");
            Assert.AreEqual("ft/min", fpm.UnitFor("", Metric).Key);
            Assert.AreEqual(500, fpm.UnitFor("", Metric).FromBase(fpm.ToBase(500, Metric)), 1e-6);
            Assert.AreEqual("m/s", fpm.UnitFor("m/s", Metric).Key);
        }

        [TestMethod]
        public void TimeInMinutesAndSecondsIsSeconds()
        {
            var minSec = DashboardValues.Of("timeInAirMinSec");
            Assert.AreEqual(4 * 60 + 5, minSec.ToBase(4.05, Metric), 1e-9);
            Assert.AreEqual("4:05", minSec.Text(minSec.ToBase(4.05, Metric), minSec.UnitFor("", Metric), 0));
        }

        [TestMethod]
        public void SomeValuesAreNamesOrWords()
        {
            var fix = DashboardValues.Of("gpsstatus");
            Assert.AreEqual("3D Fix", fix.Text(3, null, 0));
            Assert.AreEqual("RTK Fixed", fix.Text(6, null, 0));
            Assert.AreEqual("12", fix.Text(12, null, 0));
            Assert.IsFalse(fix.IsMeasure);

            var armed = DashboardValues.Of("armed");
            Assert.IsTrue(armed.IsYesNo);
            Assert.AreEqual("Yes", armed.Text(1, null, 0));
            Assert.AreEqual("No", armed.Text(0, null, 0));

            Assert.IsTrue(DashboardValues.Of("mode").IsText);
        }

        [TestMethod]
        public void NumberedValuesAreNamedByTheirNumber()
        {
            Assert.AreEqual("Battery 2 Voltage", DashboardValues.Of("battery_voltage2").Label);
            Assert.AreEqual("Battery Time Left", DashboardValues.Of("battery_remainmin").Label);
            Assert.AreEqual(120, DashboardValues.Of("battery_remainmin3").ToBase(2, Metric), 1e-9);
            Assert.AreEqual(Quantity.Temperature, DashboardValues.Of("esc3_temp").Quantity);
            Assert.AreEqual("Servo 9", DashboardValues.Of("ch9out").Label);
            Assert.AreEqual("IMU 1 Clipping", DashboardValues.Of("vibeclip0").Label);
            // centimeters
            Assert.AreEqual(1.23, DashboardValues.Of("rangefinder2").ToBase(123, Metric), 1e-9);
        }

        [TestMethod]
        public void OthersAreKnownByTheirLabel()
        {
            var magfield = DashboardValues.Of("magfield");
            Assert.AreEqual("Mag Field", magfield.Label);
            Assert.AreEqual(Quantity.None, magfield.Quantity);
            Assert.AreEqual("Sensors", magfield.Group);
        }

        [TestMethod]
        public void WhatCantBeShownIsNone()
        {
            Assert.IsNull(DashboardValues.Of("nothing_like_this"));
            Assert.IsNull(DashboardValues.Of("Location"));
            Assert.IsNull(DashboardValues.Of("message"));
            Assert.IsNull(DashboardValues.Of(""));
        }

        [TestMethod]
        public void AllAreListedByGroup()
        {
            var all = DashboardValues.All();
            Assert.IsTrue(all.Count > 300);
            Assert.AreEqual("Position", all[0].Group);
            Assert.IsTrue(all.Any(a => a.Name == "mode"));
            Assert.IsFalse(all.Any(a => a.Name.StartsWith("customfield", StringComparison.Ordinal)));
            // a group's values are together
            var groups = all.Select(a => a.Group).Where((a, i) => i == 0 || all[i - 1].Group != a).ToList();
            Assert.AreEqual(groups.Count, groups.Distinct().Count());
        }

        [TestMethod]
        public void AVehiclesOwnValueIsFoundByItsName()
        {
            var own = DashboardValues.Of(DashboardValues.CustomPrefix + "MAV_TEMP");
            Assert.AreEqual("TEMP", own.Label);
            Assert.AreEqual(DashboardValues.CustomGroup, own.Group);

            var names = CurrentState.custom_field_names;
            CurrentState.custom_field_names = new Dictionary<string, string> {["customfield3"] = "MAV_TEMP"};
            try
            {
                Assert.AreEqual("customfield3", DashboardValues.PropertyOf(own.Name));
                Assert.IsNull(DashboardValues.PropertyOf(DashboardValues.CustomPrefix + "MAV_OTHER"));
                Assert.IsTrue(DashboardValues.All().Any(a => a.Name == own.Name));
            }
            finally
            {
                CurrentState.custom_field_names = names;
            }
        }

        #endregion

        #region Tiles

        [TestMethod]
        public void LevelsAreCautionsAndWarnings()
        {
            var low = new DashboardTile {Alert = AlertWhen.Below, Caution = 30, Warning = 20};
            Assert.AreEqual(TileLevel.Normal, low.LevelOf(50));
            Assert.AreEqual(TileLevel.Caution, low.LevelOf(25));
            Assert.AreEqual(TileLevel.Warning, low.LevelOf(10));
            Assert.AreEqual(TileLevel.Normal, low.LevelOf(double.NaN));

            var high = new DashboardTile {Alert = AlertWhen.Above, Caution = 100, Warning = 120};
            Assert.AreEqual(TileLevel.Normal, high.LevelOf(90));
            Assert.AreEqual(TileLevel.Caution, high.LevelOf(110));
            Assert.AreEqual(TileLevel.Warning, high.LevelOf(130));

            Assert.AreEqual(TileLevel.Normal, new DashboardTile {Caution = 1, Warning = 2}.LevelOf(5));

            // a level left empty is none
            var caution = new DashboardTile {Alert = AlertWhen.Above, Caution = 100, Warning = double.NaN};
            Assert.AreEqual(TileLevel.Normal, caution.LevelOf(50));
            Assert.AreEqual(TileLevel.Caution, caution.LevelOf(150));
        }

        [TestMethod]
        public void ABarGoesFromItsStartToItsEnd()
        {
            var tile = new DashboardTile {Bar = true, BarFrom = 10, BarTo = 20};
            Assert.AreEqual(0, tile.BarPart(5));
            Assert.AreEqual(0.5, tile.BarPart(15), 1e-9);
            Assert.AreEqual(1, tile.BarPart(25));
        }

        [TestMethod]
        public void TilesAreKeptAndReadBack()
        {
            var tiles = new List<DashboardTile>
            {
                new DashboardTile
                {
                    Value = "alt", Label = "AGL", Unit = "ft", Decimals = 1, Color = "orange", Bar = true, BarFrom = 0, BarTo = 120,
                    Trend = true, Alert = AlertWhen.Above, Caution = 100, Warning = 120
                },
                new DashboardTile {Value = "mode"},
                new DashboardTile {Value = "current", Alert = AlertWhen.Above, Caution = double.NaN, Warning = 40}
            };

            var read = DashboardTiles.Read(DashboardTiles.Write(tiles));
            Assert.AreEqual(3, read.Count);
            Assert.AreEqual(DashboardTiles.Write(tiles), DashboardTiles.Write(read));
            Assert.AreEqual(AlertWhen.Above, read[0].Alert);
            Assert.IsTrue(double.IsNaN(read[2].Caution));
            Assert.AreEqual(40, read[2].Warning);

            Assert.AreEqual(0, DashboardTiles.Read("[]").Count);
            Assert.IsNull(DashboardTiles.Read("not tiles"));
            Assert.IsNull(DashboardTiles.Read(""));
        }

        [TestMethod]
        public void TheKeptTilesComeFirst()
        {
            var kept = DashboardTiles.Write(new[] {new DashboardTile {Value = "mode"}});
            var settings = new Dictionary<string, string>
            {
                [DashboardTiles.Setting] = kept,
                ["dashboardItem0"] = "0|0|alt|Alt|White|0|1|0|0|0|100"
            };
            Assert.AreEqual("mode", DashboardTiles.Load(Setting(settings), Metric).Single().Value);

            settings.Remove(DashboardTiles.Setting);
            Assert.AreEqual("alt", DashboardTiles.Load(Setting(settings), Metric).Single().Value);

            settings.Clear();
            Assert.AreEqual(DashboardTiles.Defaults().Count, DashboardTiles.Load(Setting(settings), Metric).Count);
        }

        [TestMethod]
        public void TheTilesItStartsWithAreThreeByThree()
        {
            var tiles = DashboardTiles.Defaults();
            Assert.AreEqual("airspeed,yaw,alt,battery_voltage,wp_dist,verticalspeed,current,DistToHome,linkqualitygcs",
                string.Join(",", tiles.Select(a => a.Value)));
            Assert.AreEqual(3, DashboardTiles.ColumnsOf(null, tiles));

            // each value exists and supports the unit it is set to
            foreach (var tile in tiles)
            {
                var value = DashboardValues.Of(tile.Value);
                Assert.IsNotNull(value, tile.Value);
                Assert.IsTrue(tile.Unit == "" || DashboardUnits.Of(value.Quantity).Any(a => a.Key == tile.Unit), tile.Value);
            }

            Assert.AreEqual("NM", DashboardUnits.Find(Quantity.Distance, tiles[4].Unit, Metric).Symbol);
            Assert.AreEqual("NM", DashboardUnits.Find(Quantity.Distance, tiles[7].Unit, Metric).Symbol);
            // the bar runs from -1000 to 1000 ft/min
            var climb = DashboardUnits.Find(Quantity.Climb, tiles[5].Unit, Metric);
            Assert.AreEqual(-1000, climb.FromBase(tiles[5].BarFrom), 1e-3);
            Assert.AreEqual(1000, climb.FromBase(tiles[5].BarTo), 1e-3);
        }

        [TestMethod]
        public void ColumnsAreAsKept()
        {
            Assert.AreEqual(5, DashboardTiles.ColumnsOf("5", DashboardTiles.Defaults()));
            Assert.AreEqual(0, DashboardTiles.ColumnsOf("0", DashboardTiles.Defaults()));
            Assert.AreEqual(DashboardTiles.MostColumns, DashboardTiles.ColumnsOf("99", DashboardTiles.Defaults()));
            // custom tiles saved before the columns setting existed use the best fit
            Assert.AreEqual(0, DashboardTiles.ColumnsOf(null, new[] {new DashboardTile {Value = "alt"}}));
        }

        [TestMethod]
        public void ThePlannersUnitsTakeOverFromATilesOwn()
        {
            var tiles = DashboardTiles.Defaults();
            tiles[0].Unit = "mph";
            tiles.Add(new DashboardTile {Value = "timeInAir", Unit = "min"});

            // changing only the speed unit resets airspeed and climb rate, not the distances or the time
            Assert.IsTrue(DashboardTiles.FollowPlanner(tiles, Metric, new PlannerUnits(1, 1, 3.6f)));
            Assert.AreEqual("", tiles[0].Unit);
            Assert.AreEqual("", tiles[5].Unit);
            Assert.AreEqual("nmi", tiles[4].Unit);
            Assert.AreEqual("min", tiles[9].Unit);

            Assert.IsTrue(DashboardTiles.FollowPlanner(tiles, Metric, new PlannerUnits(3.2808399f, 1, 1)));
            Assert.AreEqual("", tiles[4].Unit);
            Assert.AreEqual("", tiles[7].Unit);

            tiles[4].Unit = "km";
            Assert.IsFalse(DashboardTiles.FollowPlanner(tiles, Metric, Metric));
            Assert.AreEqual("km", tiles[4].Unit);
        }

        [TestMethod]
        public void AnOldClimbRateKeepsTheSpeedsUnit()
        {
            var tile = DashboardTiles.FromOld(new[] {"0|0|verticalspeed|Vertical Speed (kts)|White|0.00|1|0|0|0|100"}, Imperial).Single();
            Assert.AreEqual("kn", tile.Unit);
            tile = DashboardTiles.FromOld(new[] {"0|0|verticalspeed|Vertical Speed (m/s)|White|0.00|1|0|0|0|100"}, Metric).Single();
            Assert.AreEqual("", tile.Unit);
        }

        private static Func<string, string> Setting(Dictionary<string, string> settings)
        {
            return a => settings.TryGetValue(a, out var value) ? value : null;
        }

        [TestMethod]
        public void ADashboardLeftAsItStartedGetsTheNewTiles()
        {
            // as it kept them: each labeled as CurrentState labels it, in the units the planner had then
            var old = new[]
            {
                "battery_voltage|Bat Voltage (V)", "current|Bat Current (Amps)", "watts|Bat Watts", "battery_usedmah|Bat used (mah)",
                "battery_mahperkm|Bat efficiency (mah/km)", "airspeed|AirSpeed (kts)", "groundspeed|GroundSpeed (kts)",
                "verticalspeed|Vertical Speed (kts)", "alt|Altitude (ft)", "yaw|Heading (°)", "timeInAirMinSec|Time in Air (min.sec)",
                "distTraveled|Dist Traveled (ft)", "DistToHome|Dist to Home (ft)", "wp_dist|Dist to WP (ft)", "rxrssi|RX Rssi"
            }.Select((a, i) =>
            {
                var parts = a.Split('|');
                // each in a color of its own, but one left white
                var color = parts[0] == "current" ? "White" : "#FFFF80";
                return (i / 5) + "|" + (i % 5) + "|" + parts[0] + "|" + parts[1] + "|" + color + "|0.00|1|0|0|0|100|0|0|50|100";
            }).Reverse();

            var tiles = DashboardTiles.FromOld(old, Imperial);
            var defaults = DashboardTiles.Defaults();
            Assert.AreEqual(string.Join(",", defaults.Select(a => a.Value)), string.Join(",", tiles.Select(a => a.Value)));

            // in the colors it had them, white as none, and the new ones in theirs
            for (int i = 0; i < tiles.Count; i++)
            {
                var value = tiles[i].Value;
                var color = value == "linkqualitygcs" ? defaults[i].Color : value == "current" ? "" : "#FFFF80";
                Assert.AreEqual(color, tiles[i].Color, value);
                tiles[i].Color = defaults[i].Color = "";
            }

            Assert.AreEqual(DashboardTiles.Write(defaults), DashboardTiles.Write(tiles));
        }

        [TestMethod]
        public void AChangedDashboardIsKeptAsItShowed()
        {
            var old = new[]
            {
                // in feet, though the planner has meters, colored by levels: red under 50 ft, yellow under 100 ft
                "0|1|alt|Height|Red|0.0|3.2808399|0|1|0|400|1|0|50|100",
                // red over 100 %, yellow over 80 %
                "0|0|battery_remaining|Bat Remaining (%)|White|0|1|0|0|0|100|1|100|80|0",
                // a value there is no more
                "1|0|gone_now|Gone|White|0.00|1|0|0|0|100",
                // as it was before it kept colors, with a clock
                "1|1|timeInAir|Time in Air (sec)|White|mm\\:ss|1|0|0|0|100"
            };

            var tiles = DashboardTiles.FromOld(old, Metric);
            Assert.AreEqual(3, tiles.Count);

            var remaining = tiles[0];
            Assert.AreEqual("battery_remaining", remaining.Value);
            Assert.AreEqual("", remaining.Label);
            Assert.AreEqual(-1, remaining.Decimals);
            Assert.AreEqual(AlertWhen.Above, remaining.Alert);
            Assert.AreEqual(100, remaining.Warning, 1e-9);
            Assert.AreEqual(80, remaining.Caution, 1e-9);
            Assert.AreEqual("", remaining.Color);

            var alt = tiles[1];
            Assert.AreEqual("alt", alt.Value);
            Assert.AreEqual("Height", alt.Label);
            Assert.AreEqual("Red", alt.Color);
            Assert.AreEqual("ft", alt.Unit);
            // one more than feet have
            Assert.AreEqual(1, alt.Decimals);
            Assert.IsTrue(alt.Bar);
            Assert.AreEqual(0, alt.BarFrom, 1e-9);
            Assert.AreEqual(400 / Feet, alt.BarTo, 1e-6);
            Assert.AreEqual(AlertWhen.Below, alt.Alert);
            Assert.AreEqual(50 / Feet, alt.Warning, 1e-6);
            Assert.AreEqual(100 / Feet, alt.Caution, 1e-6);

            var time = tiles[2];
            Assert.AreEqual("timeInAir", time.Value);
            Assert.AreEqual("", time.Unit);
            Assert.AreEqual(-1, time.Decimals);
            Assert.AreEqual("", time.Color);
        }

        [TestMethod]
        public void ColorsAreReadAsHtmlHasThem()
        {
            Assert.AreEqual(Color.FromArgb(0xFF, 0xFF, 0x80).ToArgb(), DashboardTiles.ColorOf("#FFFF80")?.ToArgb());
            Assert.AreEqual(Color.LightSteelBlue.ToArgb(), DashboardTiles.ColorOf("LightSteelBlue")?.ToArgb());
            Assert.IsNull(DashboardTiles.ColorOf(""));
            Assert.IsNull(DashboardTiles.ColorOf("not a color"));
            Assert.IsTrue(DashboardTiles.Colors.All(a => DashboardTiles.ColorOf(a) != null));
            Assert.IsTrue(DashboardTiles.Defaults().All(a => DashboardTiles.ColorOf(a.Color) != null));
        }

        [TestMethod]
        public void ATileAddedTakesAColor()
        {
            // a value of the tiles it starts with, its color there
            Assert.AreEqual("#0080C0", DashboardTiles.ColorFor("alt", new DashboardTile[0]));

            // another, the first color no tile has, whatever its name is written as
            var tiles = new[] {new DashboardTile {Value = "alt", Color = "blue"}, new DashboardTile {Value = "yaw", Color = "#FFFF00"}};
            Assert.AreEqual("Pink", DashboardTiles.ColorFor("battery_remaining", tiles));
        }

        [TestMethod]
        public void AColorIsMadeToRead()
        {
            var dark = Color.FromArgb(0x2D, 0x2E, 0x30);

            // one that reads is as it is
            Assert.AreEqual(Color.FromArgb(0xFF, 0xFF, 0x80).ToArgb(), DashboardTiles.ReadableOn(Color.FromArgb(0xFF, 0xFF, 0x80), dark).ToArgb());

            // pale yellow on white is darkened, blue on a dark card lightened, just enough
            foreach (var (color, back) in new[] {(Color.FromArgb(0xFF, 0xFF, 0x80), Color.White), (Color.Blue, dark)})
            {
                var readable = DashboardTiles.ReadableOn(color, back);
                Assert.IsTrue(DashboardTiles.Contrast(readable, back) >= 3, color.Name);
                Assert.IsTrue(DashboardTiles.Contrast(readable, back) < 3.6, color.Name);
            }

            Assert.AreEqual(21, DashboardTiles.Contrast(Color.Black, Color.White), 1e-9);
        }

        [TestMethod]
        public void ChosenDecimalsAreKept()
        {
            var tiles = DashboardTiles.FromOld(new[] {"0|0|groundspeed|GroundSpeed (m/s)|White|0.000|1|0|0|0|100"}, Metric);
            Assert.AreEqual(3, tiles.Single().Decimals);

            // as the unit has them
            tiles = DashboardTiles.FromOld(new[] {"0|0|groundspeed|GroundSpeed (m/s)|White|0.0|1|0|0|0|100"}, Metric);
            Assert.AreEqual(-1, tiles.Single().Decimals);
        }

        [TestMethod]
        public void NoOldTilesAreNone()
        {
            Assert.IsNull(DashboardTiles.FromOld(new string[0], Metric));
            Assert.IsNull(DashboardTiles.FromOld(new[] {"broken"}, Metric));
            Assert.IsNull(DashboardTiles.FromOld(new[] {"0|0|gone_now|Gone|White|0.00|1|0|0|0|100"}, Metric));
        }

        #endregion
    }
}
