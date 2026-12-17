using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using MissionPlanner.ArduPilot;
using MissionPlanner.Controls;
using MissionPlanner.Utilities;

namespace MissionPlanner.Grid
{
    // the window as the map over the survey's numbers, and beside it tabs of cards: the designer's controls hold the values, off
    // the window
    public partial class GridUI
    {
        private readonly List<SettingsCard> _cards = new List<SettingsCard>();
        private SettingsCard _stats;
        private NumberCell _altitude, _speed;

        private void BuildPage()
        {
            var survey = Pane(tabSimple, PhotosCard(), FlightCard(), MissionCard(), MapCard());
            Pane(tabGrid, LinesCard(), CopterCard(), PlaneCard());
            Pane(tabCamera, TriggerCard(), LensCard());
            // what hid the last two
            CHK_advanced.CheckedChanged -= CHK_advanced_CheckedChanged;

            var open = Cell.Button("Open", LoadGrid);
            open.ToolTip = KeyboardShortcuts.Label("Open a survey kept in a file", typeof(GridUI), nameof(ShortcutLoadGrid));
            var save = Cell.Button("Save", SaveGrid);
            save.ToolTip = KeyboardShortcuts.Label("Keep this survey in a file", typeof(GridUI), nameof(ShortcutSaveGrid));
            var accept = (ButtonCell) Cell.Of(BUT_Accept, 0, "Puts the survey's waypoints after those of the mission in PLAN");
            accept.Tone = ButtonTone.Main;

            WindowMap.LayOut(this, map, tabControl1, new CellBar(survey, open, save, accept) {Height = 44}, _stats = StatsCard());
            WindowMap.Fit(this, 1220, 780);
        }

        private static CardPage Pane(TabPage tab, params SettingsCard[] cards)
        {
            var page = new CardPage {Tight = true};
            foreach (var card in cards)
                page.Add(card, card == cards[0] ? 0 : 8);
            tab.Controls.Clear();
            tab.Controls.Add(page);
            return page;
        }

        #region Parts of the cards

        private SettingsCard Card(string title, string about = null)
        {
            var card = new SettingsCard(title, about) {Tight = true};
            _cards.Add(card);
            return card;
        }

        private static SettingsRow Tick(SettingsCard card, CheckBox box, string hint = null)
        {
            return card.Add(box, Cell.Of(box)).WithHint(hint);
        }

        private static SettingsRow Under(SettingsRow row, Func<bool> when = null)
        {
            row.Indented = true;
            row.VisibleWhen = when;
            return row;
        }

        private static NumberCell Number(NumericUpDown box, string units, string toolTip = null, int width = 0)
        {
            var cell = (NumberCell) Cell.Of(box, width, toolTip);
            cell.Units = units;
            return cell;
        }

        // a number that is kept as text
        private static NumberCell Number(TextBox box, double least, double most, int decimals, string units)
        {
            return new NumberCell(() => double.TryParse(box.Text, out var value) ? value : double.NaN,
                a => box.Text = a.ToString(CultureInfo.CurrentCulture), () => least, () => most, decimals == 0 ? 1 : 0.1, decimals)
                {Units = units, Trimmed = true, Live = true};
        }

        // one for the lines flown out and one for those back
        private static Cell[] Pair(NumericUpDown there, NumericUpDown back)
        {
            return new Cell[] {Number(there, "m", "Of the lines flown out", 84), Number(back, "m", "Of the lines flown back", 84)};
        }

        // lines from side to side, which a corridor and a spiral aren't
        private bool HasStraightLines => !chk_Corridor.Checked && !chk_spiral.Checked || chk_crossgrid.Checked;

        #endregion

        #region The first tab

        private SettingsCard PhotosCard()
        {
            var card = Card("Photos");
            var camera = Cell.Choice(
                () => new[] {new DropItem("None", "")}.Concat(CMB_camera.Items.Cast<string>().Select((a, i) => new DropItem(a, a) {Apart = i == 0})),
                () => CMB_camera.Text, a =>
                {
                    if ((string) a == "")
                        CMB_camera.SelectedIndex = -1;
                    else
                        CMB_camera.Text = (string) a;
                });
            camera.Live = true;
            camera.ToolTip = "What the lines' distance, the photos' and the numbers under the map are worked out for.\n" +
                             "With none the lines are as far apart as is set on the Lines tab.";
            card.Add(label26, camera);

            Func<bool> has = () => CMB_camera.Text != "";
            var front = Number(num_overlap, "%", "How much of a photo the next one along the line has too");
            var side = Number(num_sidelap, "%", "How much of a photo the one beside it on the next line has too");
            front.EnabledWhen = side.EnabledWhen = has;
            card.Add(label8, front);
            card.Add(label15, side);
            Tick(card, CHK_camdirection).Cells[0].ToolTip = "The photos' shorter side along the lines. Unticked, the camera is mounted sideways.";
            return card;
        }

        private SettingsCard FlightCard()
        {
            var card = Card("Flight");
            card.Add(label1, _altitude = Number(NUM_altitude, null));
            var angle = Number(NUM_angle, "°", "Which way the lines go. They start out along the area's longest side.");
            angle.EnabledWhen = () => HasStraightLines;
            card.Add(label4, angle);
            card.Add(label24, _speed = Number(NUM_UpDownFlySpeed, null, "What the times and the shutter under the map are worked out for"));
            Under(Tick(card, CHK_usespeed, "Otherwise it flies at the vehicle's own"));
            return card;
        }

        private SettingsCard MissionCard()
        {
            var card = Card("Mission");
            Tick(card, CHK_toandland);
            Under(Tick(card, CHK_toandland_RTL, "Otherwise it lands at home"), () => CHK_toandland.Checked);
            card.Add(label37, Number(NUM_split, null)).WithHint("Each with takeoff and landing");
            return card;
        }

        private SettingsCard MapCard()
        {
            var card = Card(groupBox4.Text);

            Cell Shown(CheckBox box)
            {
                var cell = (TickCell) Cell.Of(box);
                cell.Text = box.Text;
                return cell;
            }

            card.AddAcross(Shown(CHK_boundary), Shown(CHK_grid), Shown(CHK_markers));
            // the last is only room, to have them under those
            card.AddAcross(Shown(CHK_internals), Shown(CHK_footprints), new ValueCell(() => "") {Width = 1});
            return card;
        }

        #endregion

        #region The lines

        private SettingsCard LinesCard()
        {
            var card = Card(groupBox1.Text);
            var pattern = Cell.Choice(
                () => new[] {new DropItem(tabGrid.Text, 0), new DropItem(chk_Corridor.Text, 1), new DropItem(chk_spiral.Text, 2)},
                () => chk_Corridor.Checked ? 1 : chk_spiral.Checked ? 2 : 0, a =>
                {
                    chk_Corridor.Checked = (int) a == 1;
                    chk_spiral.Checked = (int) a == 2;
                    domainUpDown1_ValueChanged(null, null);
                });
            pattern.ToolTip = "Lines from side to side over the area, a corridor along its outline as a path, or a spiral into it";
            card.Add("Pattern", pattern);
            Under(card.Add(label43, Number(num_corridorwidth, "m")), () => chk_Corridor.Checked);
            Func<bool> spiral = () => chk_spiral.Checked && !chk_Corridor.Checked;
            Under(card.Add(LBL_laps, Number(NUM_laps, null)), spiral).Hint = "The most there can be";
            Under(card.Add(LBL_clockwise_laps, Number(NUM_clockwise_laps, null)), spiral).Hint = LBL_clockwise_laps1.Text;
            Under(Tick(card, CHK_match_spiral_perimeter, "Goes all the way round the area first"), spiral);

            var distance = Number(NUM_Distance, "m");
            distance.EnabledWhen = () => CMB_camera.Text == "";
            distance.ToolTipWhen = () => distance.Enabled ? null : "The camera, the altitude and the side overlap set it";
            card.Add(label2, distance);
            CMB_startfrom.DropDownStyle = ComboBoxStyle.DropDownList;
            var start = (ChoiceCell) Cell.Of(CMB_startfrom, 176, "The corner the first line is nearest to");
            start.TextOf = StartText;
            card.Add(label6, start);
            card.Add(label5, Pair(NUM_overshoot, NUM_overshoot2)).WithHint("Past each line's end, out and back").VisibleWhen = () => HasStraightLines;
            card.Add(label32, Pair(NUM_leadin, NUM_leadin2)).WithHint("Before each line's start, out and back").VisibleWhen = () => HasStraightLines;
            Tick(card, chk_crossgrid, "A second set of lines across the first");
            return card;
        }

        /// <summary>What the other surveys' windows have the corner to start from as too.</summary>
        public static string StartText(object where)
        {
            switch (where as string)
            {
                case nameof(Utilities.Grid.StartPosition.BottomLeft):
                    return "Bottom left";
                case nameof(Utilities.Grid.StartPosition.TopLeft):
                    return "Top left";
                case nameof(Utilities.Grid.StartPosition.BottomRight):
                    return "Bottom right";
                case nameof(Utilities.Grid.StartPosition.TopRight):
                    return "Top right";
                case nameof(Utilities.Grid.StartPosition.Point):
                    return "Corner by its number";
                default:
                    return null;
            }
        }

        // whether the vehicle is one of these, as far as is known: none is connected, or it has what it needs set already
        private bool IsFor(Func<bool> set, params Firmwares[] vehicles)
        {
            return plugin.Host.comPort.BaseStream?.IsOpen != true || vehicles.Contains(plugin.Host.cs.firmware) || set();
        }

        private SettingsCard CopterCard()
        {
            var card = Card(groupBox_copter.Text);
            var wait = card.Add(LBL_copter_delay, Number(NUM_copter_delay, "s"));
            var hold = Tick(card, CHK_copter_headinghold, "Rather than turn into each line");
            Func<bool> holds = () => CHK_copter_headinghold.Checked;
            // its arrows go on past north
            var heading = new NumberCell(() => int.TryParse(TXT_headinghold.Text, out int value) ? value : double.NaN,
                a => TXT_headinghold.Text = ((a + 360) % 360).ToString("0"), () => -1, () => 360, 1)
                {Units = "°", Live = true, EnabledWhen = () => !TXT_headinghold.ReadOnly};
            var turn = Cell.Button("Turn 180°", () => BUT_headingholdplus_Click(null, null));
            turn.ToolTip = "Has it point the other way along the lines";
            turn.VisibleWhen = () => !CHK_copter_headingholdlock.Checked;
            Under(card.Add("Heading", turn, heading), holds);
            Under(Tick(card, CHK_copter_headingholdlock, "Otherwise it goes with the lines"), holds);
            var spline = Tick(card, chk_spline, "Spline waypoints at the lines' starts");

            Func<bool> copter = () => IsFor(() => NUM_copter_delay.Value > 0 || CHK_copter_headinghold.Checked || chk_spline.Checked,
                Firmwares.ArduCopter2, Firmwares.ArduRover, Firmwares.ArduSub);
            ShowsWhile(card, copter);
            return card;
        }

        private SettingsCard PlaneCard()
        {
            var card = Card(groupBox7.Text);
            card.Add(LBL_Lane_Dist, Number(NUM_Lane_Dist, null)).WithHint("If it can't turn into the next one").VisibleWhen = () => HasStraightLines;
            Tick(card, chk_optimize_for_distance, "Goes on to the line nearest the end of the overshoot").VisibleWhen = () => HasStraightLines;
            ShowsWhile(card, () => HasStraightLines && IsFor(() => NUM_Lane_Dist.Value > 0 || chk_optimize_for_distance.Checked,
                Firmwares.ArduPlane, Firmwares.Ateryx, Firmwares.ArduRover));
            return card;
        }

        // the cards that come and go as a whole, and when each is there
        private readonly Dictionary<SettingsCard, Func<bool>> _when = new Dictionary<SettingsCard, Func<bool>>();

        private void ShowsWhile(SettingsCard card, Func<bool> when)
        {
            _when[card] = when;
        }

        #endregion

        #region The camera

        private SettingsCard TriggerCard()
        {
            var card = Card(groupBox3.Text);
            // in their group box still, which has one of them on
            var ways = new[] {rad_trigdist, rad_digicam, rad_repeatservo, rad_do_set_servo};
            var way = Cell.Choice(() => ways.Select((a, i) => new DropItem(a.Text, i)), () => Array.FindIndex(ways, a => a.Checked),
                a => ways[(int) a].Checked = true);
            way.Live = true;
            card.Add("Photos are taken", way);
            void Explain()
            {
                card.About = rad_trigdist.Checked ? "The autopilot fires the camera by itself as it flies."
                    : rad_digicam.Checked ? "A waypoint at each photo point has the autopilot fire the camera."
                    : rad_do_set_servo.Checked ? "A servo output is held for as long as a line is flown."
                    : chk_stopstart.Checked ? "A servo output pulses all along a line."
                    : "A waypoint at each photo point has a servo output pulse once.";
                card.LayOut();
            }

            foreach (var one in ways)
                one.CheckedChanged += (s, e) => Explain();
            chk_stopstart.CheckedChanged += (s, e) => Explain();
            Explain();

            Tick(card, chk_stopstart, "Not in the turns").VisibleWhen = () => rad_trigdist.Checked || rad_repeatservo.Checked;

            Func<bool> pulses = () => rad_repeatservo.Checked, held = () => rad_do_set_servo.Checked;
            card.Add(label16, Number(NUM_reptservo, null)).VisibleWhen = pulses;
            card.Add(label18, Number(num_reptpwm, "µs")).VisibleWhen = pulses;
            card.Add(label17, Number(NUM_repttime, "s")).VisibleWhen = pulses;
            card.Add(label42, Number(num_setservono, null)).VisibleWhen = held;
            card.Add(label39, Number(num_setservolow, "µs")).VisibleWhen = held;
            card.Add(label41, Number(num_setservohigh, "µs")).VisibleWhen = held;
            return card;
        }

        private SettingsCard LensCard()
        {
            var card = Card(groupBox2.Text);
            card.Add(label11, Number(NUM_focallength, "mm"));
            card.Add(label10, Number(TXT_senswidth, 0.1, 1000, 2, "mm"));
            card.Add(label9, Number(TXT_sensheight, 0.1, 1000, 2, "mm"));
            card.Add(label13, Number(TXT_imgwidth, 1, 100000, 0, "px"));
            card.Add(label14, Number(TXT_imgheight, 1, 100000, 0, "px"));
            card.AddAcross(Cell.Of(BUT_samplephoto, 0, "Reads the focal length and the image's size from a photo the camera took"),
                Cell.Of(BUT_save, 0, "Keeps these under a name in the list of cameras"));
            return card;
        }

        #endregion

        #region Its numbers

        private SettingsCard StatsCard()
        {
            var card = new SettingsCard {Tight = true};

            ReadingCell Reading(Label name, Label value, string toolTip = null)
            {
                return new ReadingCell(name.Text.Trim().TrimEnd(':'), () => HasLines ? value.Text : "–") {ToolTip = toolTip};
            }

            card.AddAcross(Reading(label31, lbl_flighttime, "With the way there and back, at four fifths of the flying speed"),
                Reading(label23, lbl_distance, "With the way there and back"), Reading(label34, lbl_pictures),
                Reading(label22, lbl_area), Reading(label29, lbl_grndres, "What a pixel covers on the ground"));

            var small = new[]
            {
                Reading(label33, lbl_strips), Reading(label25, lbl_distbetweenlines), Reading(label27, lbl_spacing), Reading(label35, lbl_photoevery),
                Reading(label30, lbl_footprint, "What a photo covers on the ground"),
                Reading(label36, lbl_turnrad, "At a 45° bank. A plane needs lines this far apart to turn from one into the next."),
                Reading(label44, lbl_minshutter, "Any slower, and a photo is blurred by more than half a pixel"),
                Reading(label40, lbl_gndelev, "The lowest and the highest ground under the lines, above sea level")
            };
            foreach (var cell in small)
                cell.Small = true;
            card.AddAcross(small.ToArray<Cell>());
            return card;
        }

        private bool HasLines => grid != null && grid.Count > 0;

        // after the lines are worked out: the numbers they come to, and the settings that go with them
        private void ShowResults()
        {
            _stats.About = HasLines ? null : "No line crosses the area: bring the lines closer together, or make the area larger.";
            _stats.RefreshLive();
            foreach (var card in _cards)
                card.RefreshLive();
            foreach (var card in _when)
                card.Key.Visible = card.Value();
        }

        #endregion
    }
}
