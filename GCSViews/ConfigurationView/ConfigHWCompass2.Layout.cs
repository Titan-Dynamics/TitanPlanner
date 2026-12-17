using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using MissionPlanner.Controls;
using MissionPlanner.Utilities;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    // how the page looks: the compasses in a table, what has to be seen to, and the ways to calibrate them
    public partial class ConfigHWCompass2
    {
        private readonly SettingsTable _table = new SettingsTable {EmptyText = "No compass was found. Check its wiring, and reboot the vehicle."};
        private readonly Timer _timer = new Timer {Interval = 200};
        private List<DropItem> _orientations;
        private Cell[] _use;
        private ActionCard _missing, _order;
        private CompassCalibration _calibration;
        private CardPage _page;
        // what shows parameters, and what is of no use without a compass
        private CellSurface[] _surfaces;
        private Control[] _calibrate;

        private void BuildPage()
        {
            var param = MainV2.comPort.MAV.param;
            _orientations = ParameterMetaDataRepository.GetParameterOptionsInt(
                    param.ContainsKey("COMPASS1_ORIENT") ? "COMPASS1_ORIENT" : "COMPASS_ORIENT", MainV2.comPort.MAV.cs.firmware.ToString())
                .Select(a => new DropItem(a.Value, a.Key)).ToList();
            // these go with the places, not with the compasses
            _use = new[] {new[] {"COMPASS_USE", "COMPASS1_USE"}, new[] {"COMPASS_USE2", "COMPASS2_USE"}, new[] {"COMPASS_USE3", "COMPASS3_USE"}}
                .Select(a => Cell.ParamTick(1, 0, a)).ToArray();
            _table.AddColumn("#", 36, 0, TextFormatFlags.HorizontalCenter).AddColumn("Use", 52, 0, TextFormatFlags.HorizontalCenter)
                .AddColumn("Compass", 136, 3).AddColumn("Connection", 146, 3).AddColumn("ID", 66).AddColumn("Mounted", 78, 1)
                .AddColumn("State", 100, 1).AddColumn("Orientation", 130, 3).AddColumn("", 84);

            _missing = new ActionCard("A compass is missing",
                "The vehicle had it before and doesn't find it now. Check its wiring and reboot, or remove it from the list if it is gone.", 0,
                ActionCard.Button<SecondaryButton>("Remove Missing", RemoveMissing)) {Tint = () => Look.Error, Visible = false};
            _order = new ActionCard("Reboot to use the new order",
                "The vehicle keeps to the old order until it is rebooted, and can't calibrate its compasses until then.", 0,
                ActionCard.Button<MyButton>("Reboot", () => _calibration.Reboot())) {Tint = () => Look.Accent, Visible = false};

            _calibration = new CompassCalibration(NameOf, new ButtonCell(() => "Start", Start), new ButtonCell(() => "Accept", () => _calibration.Accept()),
                new ButtonCell(() => "Cancel", () => _calibration.Cancel())) {NotYet = () => rebootrequired};
            _calibration.Finished += AfterCalibration;
            _calibration.Rebooted += () =>
            {
                _started = Order;
                ShowNotices();
            };
            _calibration.Card.Add("Fitness", Cell.Param("COMPASS_CAL_FIT"))
                .WithHint("How closely the readings have to fit. Relax it if the calibration keeps failing.");

            var ways = new List<Control>
            {
                _calibration.LargeVehicleCard("Large Vehicle MagCal",
                    ActionCard.Button<SecondaryButton>("Enter Heading", _calibration.CalibrateByHeading))
            };
            if (param.ContainsKey("COMPASS_LEARN"))
            {
                var learn = new SettingsCard("Learn it in flight",
                    "On the next flight the vehicle works the calibration out by itself. Modes that hold position, such as Loiter, can't be " +
                    "used until it has.");
                learn.Add("Learn on the next flight", Cell.ParamTick(3, 0, "COMPASS_LEARN"));
                ways.Add(learn);
            }

            var heading = new CardText("Other ways to calibrate", 10.5F, FontStyle.Bold);
            var others = new CardGrid(400, ways.ToArray());

            _page = new CardPage("Compass",
                "The vehicle goes by the first compass that works, and uses up to three. Put the one farthest from the motors and power " +
                "wires first: usually an external one.");
            _page.SuspendLayout();
            _page.Add(_table, 20);
            _page.Add(_missing);
            _page.Add(_order);
            _page.Add(_calibration.Card);
            _page.Add(heading, 26);
            _page.Add(others);
            _page.ResumeLayout(false);
            Controls.Add(_page);

            _surfaces = ways.OfType<CellSurface>().Concat(new CellSurface[] {_table, _calibration.Card}).ToArray();
            _calibrate = new Control[] {_calibration.Card, heading, others};
            _timer.Tick += (s, e) =>
            {
                _calibration.Show();
                _table.RefreshLive();
            };
            Disposed += (s, e) => _timer.Dispose();
        }

        private void AddRow(int place)
        {
            CompassDeviceInfo Here() => list[place];
            var up = Cell.IconButton(RowIcon.Up, () => Move(place, -1), "Move up");
            up.EnabledWhen = () => place > 0;
            var down = Cell.IconButton(RowIcon.Down, () => Move(place, 1), "Move down");
            down.EnabledWhen = () => place < list.Count - 1;

            _table.AddRow(
                new ValueCell(() => (place + 1).ToString()) {Dim = true, Middle = true},
                place < Used ? _use[place] : null,
                new ValueCell(() => Here().Sensor) {Strong = true},
                new ValueCell(() => Here().Connection),
                new ValueCell(() => Here().DevID.ToString()) {Dim = true},
                new ValueCell(() => Here().External == null ? "" : Here().External == true ? "External" : "Built in"),
                new ValueCell(() => StateOf(place).Text)
                {
                    Live = true, Ink = () => StateOf(place).Ink,
                    ToolTip = place < Used ? null : "Only the first three are used. Move it up to use it."
                },
                new Cell[]
                {
                    new ChoiceCell(() => _orientations, () => Here().Orient, a => Turn(Here(), (int) a))
                    {
                        Live = true, VisibleWhen = () => Here().External == true,
                        ToolTip = "How it is turned from the vehicle. Calibrate again after changing it."
                    },
                    new ValueCell(() => "As the board")
                    {
                        Dim = true, VisibleWhen = () => Here().External == false,
                        ToolTip = "A built-in compass is turned as the autopilot is (AHRS_ORIENTATION)"
                    }
                },
                new Cell[] {new ValueCell(() => "") {Width = 16}, up, down}).Mark = () => Here().Missing ? Look.Error : (Color?) null;
        }

        private (string Text, Color Ink) StateOf(int place)
        {
            var compass = list[place];
            return compass.Missing ? ("Missing", Look.Ink)
                : place >= Used ? ("Not used", Look.Dim(Look.Page))
                : compass.Calibrated == false ? ("Not calibrated", Look.Warning)
                : (compass.Calibrated == null ? "" : "Calibrated", Look.Ink);
        }

        // a row for each place: what is in it is looked up as it is drawn
        private void ShowCompasses()
        {
            if (_table.Rows.Count != list.Count)
            {
                _table.ClearRows();
                for (int i = 0; i < list.Count; i++)
                    AddRow(i);
            }

            _table.LayOut();
            foreach (var control in _calibrate)
                control.Visible = list.Count > 0;
            ShowNotices();
        }

        private void ShowNotices()
        {
            _missing.Visible = list.Any(a => a.Missing);
            _order.Visible = rebootrequired;
        }

        // the current row goes along with the compass that was moved
        private void FollowTo(int place, int by)
        {
            _table.GoTo(_table.Rows[place].Cells.Last()[by < 0 ? 0 : 1]);
            _table.LayOut();
        }

        // the vehicle numbers those it calibrates by the order it started with
        private string NameOf(int place)
        {
            var compass = list.FirstOrDefault(a => a.DevID == _started?[place]);
            return "Compass " + (place + 1) + (compass == null ? "" : ", " + compass.Sensor);
        }
    }
}
