using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using MissionPlanner.ArduPilot;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// The FLY screen's Actions tab, in as many columns as fit: cards for the mode, the mission, speed and altitude and the
    /// rest, then tables of the servos, relays and aux functions to work from here. What the cards' controls do, and what is
    /// in their lists, is FlightData's: they are off the page, shown by cells.
    /// </summary>
    public class FlightDataActions : UserControl, IActivate, IDeactivate
    {
        private const int ServoCount = 12, RelayCount = 16, AuxCount = 4;

        // high enough to hit in a hurry, with the buttons for what is beside them all of a width
        private const int CellHeight = 30, RowHeight = 32, SetWidth = 116, PositionWidth = 48;

        private readonly List<CellSurface> _surfaces = new List<CellSurface>();
        private readonly Timer _timer = new Timer {Interval = 200};
        private readonly ButtonCell _arm;
        private readonly NumberCell _altitude, _loiterRadius;

        private readonly SettingsTable _servoTable, _relayTable, _auxTable;
        private readonly List<ServoOptions> _servos = new List<ServoOptions>();
        private readonly List<RelayOptions> _relays = new List<RelayOptions>();

        public FlightDataActions()
        {
            Name = "FlightDataActions";
            AutoScaleMode = AutoScaleMode.None;

            var flight = Card("Flight");
            _arm = Press(BUT_ARM, "Arm the vehicle, or disarm it");
            _arm.Live = true;
            flight.AddAcross(_arm, Mode(BUT_quickauto, "Fly the mission"), Mode(BUT_quickmanual, "Stay here; a plane circles"),
                Mode(BUT_quickrtl, "Return to launch"));
            flight.AddAcross(Cell.Of(CMB_modes), Set(BUT_setmode, "Change to the mode beside it"));

            var mission = Card("Mission");
            mission.AddAcross(Cell.Of(CMB_setwp), Set(BUT_setwp, "Fly the mission from the waypoint beside it"));
            var abort = Press(BUT_abortland, "Break off the landing and go around");
            abort.VisibleWhen = () => _lands;
            mission.AddAcross(Press(BUTrestartmission, "Fly the mission from its beginning"),
                Press(BUT_resumemis, "Fly on from where the mission was broken off. The rest of it is written to the vehicle,\n" +
                                     "and a copter arms and takes off."), abort);

            var changes = Card("Speed and Altitude");
            Change(changes, modifyandSetSpeed, "Fly at this speed, until the mission or another mode changes it").Units = "m/s";
            _altitude = Change(changes, modifyandSetAlt, "Fly at this height above home");
            _loiterRadius = Change(changes, modifyandSetLoiterRad,
                "How wide it circles, which it keeps from now on. Below zero is counterclockwise.", () => _circles);

            var more = Card("More");
            // a plugin's action can do without a vehicle
            more.AddAcross(ActionChoice(), Press(BUTactiondo, "Do the action beside it", false, SetWidth));
            var mount = Cell.Of(CMB_mountmode);
            var setMount = Set(BUT_mountmode, "Change to the gimbal mode beside it");
            mount.VisibleWhen = setMount.VisibleWhen = () => _hasMount;
            more.AddAcross(mount, setMount);
            more.AddAcross(Press(BUT_RAWSensor, "What the gyros, accelerometers and radio read", false),
                Press(BUT_joystick, "Set up a joystick, and fly with it", false),
                Press(BUT_SendMSG, "Send a message to be kept in the vehicle's log"));
            var seaLevel = Press(BUT_Homealt, "Show the height above sea level in place of above home", false);
            seaLevel.Live = true;
            seaLevel.On = () => MainV2.comPort.MAV.cs.altoffsethome != 0;
            var reboot = Press(BUT_Reboot, "Restart the autopilot");
            reboot.Tone = ButtonTone.Danger;
            more.AddAcross(Press(BUT_clear_track, "Clear the path flown from the map", false), seaLevel, reboot);

            _servoTable = Table("Servo").AddColumn("Low", 48, 0, TextFormatFlags.Right, true)
                .AddColumn("High", 48, 0, TextFormatFlags.Right, true).AddColumn("", 4 * PositionWidth + 4);
            _relayTable = Table("Relay").AddColumn("", 3 * PositionWidth + 4);
            _relayTable.EmptyText = "No relays are set up on this vehicle";
            _auxTable = Table("Aux Function").AddColumn("", 3 * PositionWidth + 4);

            var page = new CardPage {Tight = true};
            page.Add(new CardGrid(280, flight, mission, changes, more) {Tight = true}, 0);
            page.Add(new CardGrid(358, _servoTable, _relayTable, _auxTable) {Tight = true, Packed = true}, 8);
            Controls.Add(page);

            _timer.Tick += (s, e) =>
            {
                // not while the screen it is on is hidden
                if (Visible)
                    ShowState();
            };
            Disposed += (s, e) =>
            {
                _timer.Dispose();
                // their controls went with the cells
                foreach (var control in _servos.Cast<Control>().Concat(_relays))
                    control.Dispose();
            };
        }

        public void Initialize()
        {
            ThemeManager.ApplyThemeTo(this);
        }

        #region The controls FlightData works with

        public MyButton BUT_ARM { get; } = new MyButton {Text = "Arm"};
        public MyButton BUT_quickauto { get; } = new MyButton {Text = "Auto"};
        public MyButton BUT_quickmanual { get; } = new MyButton {Text = "Loiter"};
        public MyButton BUT_quickrtl { get; } = new MyButton {Text = "RTL"};
        public ComboBox CMB_modes { get; } = Choice();
        public MyButton BUT_setmode { get; } = new MyButton {Text = "Set Mode"};

        public ComboBox CMB_setwp { get; } = Choice();
        public MyButton BUT_setwp { get; } = new MyButton {Text = "Set Waypoint"};
        public MyButton BUTrestartmission { get; } = new MyButton {Text = "Restart"};
        public MyButton BUT_resumemis { get; } = new MyButton {Text = "Resume"};
        public MyButton BUT_abortland { get; } = new MyButton {Text = "Abort Landing"};

        public ModifyandSet modifyandSetSpeed { get; } = new ModifyandSet {ButtonText = "Set Speed", DecimalPlaces = 1, Value = 0};
        public ModifyandSet modifyandSetAlt { get; } = new ModifyandSet {ButtonText = "Set Altitude", Maximum = 10000, Value = 100};

        public ModifyandSet modifyandSetLoiterRad { get; } = new ModifyandSet
            {ButtonText = "Set Loiter Radius", Maximum = 10000, Minimum = -10000, Increment = 10, Value = 100};

        public ComboBox CMB_action { get; } = Choice();
        public MyButton BUTactiondo { get; } = new MyButton {Text = "Do Action"};
        public ComboBox CMB_mountmode { get; } = Choice();
        public MyButton BUT_mountmode { get; } = new MyButton {Text = "Set Mount"};
        public MyButton BUT_RAWSensor { get; } = new MyButton {Text = "Raw Sensors"};
        public MyButton BUT_joystick { get; } = new MyButton {Text = "Joystick"};
        public MyButton BUT_SendMSG { get; } = new MyButton {Text = "Message"};
        public MyButton BUT_clear_track { get; } = new MyButton {Text = "Clear Track"};
        public MyButton BUT_Homealt { get; } = new MyButton {Text = "Alt AMSL"};
        public MyButton BUT_Reboot { get; } = new MyButton {Text = "Reboot"};

        // the gimbal's, which nothing shows: its handlers go by the track bars
        public TrackBar TrackBarPitch { get; } = new TrackBar {Minimum = -90, Maximum = 90};
        public TrackBar TrackBarRoll { get; } = new TrackBar {Minimum = -90, Maximum = 90};
        public TrackBar TrackBarYaw { get; } = new TrackBar {Minimum = -180, Maximum = 180};
        public TextBox TXT_gimbalPitchPos { get; } = new TextBox();
        public TextBox TXT_gimbalRollPos { get; } = new TextBox();
        public TextBox TXT_gimbalYawPos { get; } = new TextBox();
        public MyButton BUT_resetGimbalPos { get; } = new MyButton {Text = "Reset Position"};
        public MyButton BUT_GimbalVideo { get; } = new MyButton {Text = "Video Control"};

        private static ComboBox Choice()
        {
            // off a page it has no items of a data source without a context of its own
            return new ComboBox {DropDownStyle = ComboBoxStyle.DropDownList, FormattingEnabled = true, BindingContext = new BindingContext()};
        }

        #endregion

        #region Cards

        private SettingsCard Card(string title)
        {
            var card = new SettingsCard(title) {Tight = true, CellHeight = CellHeight};
            _surfaces.Add(card);
            return card;
        }

        /// <param name="link">Whether it is for the vehicle, so it can't be used without one.</param>
        private ButtonCell Press(MyButton button, string toolTip, bool link = true, int width = 0)
        {
            var cell = (ButtonCell) Cell.Of(button, width, toolTip);
            if (link)
                cell.EnabledWhen = () => _connected;
            return cell;
        }

        private ButtonCell Set(MyButton button, string toolTip)
        {
            return Press(button, toolTip, true, SetWidth);
        }

        // the button of the mode the vehicle is in is lit
        private ButtonCell Mode(MyButton button, string toolTip)
        {
            var cell = Press(button, toolTip);
            cell.Live = true;
            cell.On = () => _connected && string.Equals(MainV2.comPort.MAV.cs.mode, button.Text, StringComparison.OrdinalIgnoreCase);
            return cell;
        }

        // a number, and the button that has the vehicle take it
        private NumberCell Change(SettingsCard card, ModifyandSet change, string toolTip, Func<bool> when = null)
        {
            var number = (NumberCell) Cell.Of(change.NumericUpDown, 0, toolTip);
            var set = Set(change.Button, toolTip);
            number.EnabledWhen = () => change.Enabled;
            set.EnabledWhen = () => _connected && change.Enabled;
            number.VisibleWhen = set.VisibleWhen = when;
            card.AddAcross(number, set);
            return number;
        }

        // the list has the actions by the names the code goes by, such as Loiter_Unlim
        private Cell ActionChoice()
        {
            return new ChoiceCell(
                () => CMB_action.Items.Cast<object>().Select((a, i) => new DropItem(CMB_action.GetItemText(a).Replace('_', ' '), i)),
                () => CMB_action.SelectedIndex < 0 ? (object) null : CMB_action.SelectedIndex, a => CMB_action.SelectedIndex = (int) a)
                // plugins add to it
                {Live = true};
        }

        #endregion

        #region Tables

        private SettingsTable Table(string name)
        {
            var table = new SettingsTable {RowHeight = RowHeight};
            _surfaces.Add(table);
            return table.AddColumn(name, 62, 1);
        }

        // Servos and relays number themselves in the order made, from 5 and from 1, which their settings are kept under.
        private void AddServos()
        {
            for (int i = 0; i < ServoCount; i++)
            {
                _servos.Add(new ServoOptions());
                _servoTable.AddRow(_servos[i].Cells(() => _connected, PositionWidth));
            }
        }

        private void AddRelays(int count)
        {
            while (_relays.Count < count)
            {
                int relay = _relays.Count;
                _relays.Add(new RelayOptions());
                _relayTable.AddRow(_relays[relay].Cells(() => _connected, PositionWidth)).VisibleWhen =
                    () => _relaysSetUp?.Contains(relay) != false;
            }
        }

        // Rows that each run an aux function (any RCx_OPTION) on the vehicle at a switch position, as an RC switch assigned to
        // it would. The function a row runs is kept in the settings.
        private void AddAuxFunctions()
        {
            for (int i = 0; i < AuxCount; i++)
            {
                var aux = new Aux {Setting = "Aux" + i + "_desc"};
                _aux.Add(aux);
                if (int.TryParse(Settings.Instance[aux.Setting], out int saved))
                    aux.Function = saved;

                var function = new ChoiceCell(() => AuxChoices(aux), () => aux.Function, a =>
                {
                    if (aux.Function == (int) a)
                        return;
                    aux.Function = (int) a;
                    aux.Position = null;
                    Settings.Instance[aux.Setting] = a.ToString();
                }) {Strong = true, FaintWhen = () => aux.Function == 0, ToolTip = "What a switch of the transmitter would do, to do from here"};

                Cell Position(string text, int position)
                {
                    // Do Nothing has nothing to run
                    return new ButtonCell(() => text, () => Run(aux, position))
                        {Width = PositionWidth, EnabledWhen = () => _connected && aux.Function != 0, On = () => aux.Position == position};
                }

                _auxTable.AddRow(function, new[] {Position("Low", 0), Position("Mid", 1), Position("High", 2)});
            }
        }

        private sealed class Aux
        {
            public string Setting;
            public int Function;

            /// <summary>The one it was last run at from here, or null.</summary>
            public int? Position;
        }

        private readonly List<Aux> _aux = new List<Aux>();

        // the functions differ between vehicle types
        private List<DropItem> _auxChoices = new List<DropItem>();
        private string _auxFirmware;

        private IEnumerable<DropItem> AuxChoices(Aux aux)
        {
            var firmware = MainV2.comPort.MAV.cs.firmware.ToString();
            if (firmware != _auxFirmware)
            {
                _auxFirmware = firmware;
                _auxChoices = ParameterMetaDataRepository.GetParameterOptionsInt("RC6_OPTION", firmware)
                    .Select(a => new DropItem(a.Value, a.Key)).ToList();
            }

            return _auxChoices.Any(a => (int) a.Value == aux.Function)
                ? _auxChoices
                : _auxChoices.Concat(new[] {new DropItem("Function " + aux.Function, aux.Function)});
        }

        private static void Run(Aux aux, int position)
        {
            try
            {
                if (MainV2.comPort.doCommand(MainV2.comPort.sysidcurrent, (byte) MainV2.comPort.compidcurrent,
                        MAVLink.MAV_CMD.DO_AUX_FUNCTION, aux.Function, position, 0, 0, 0, 0, 0))
                    aux.Position = position;
                else
                    CustomMessageBox.Show(Strings.CommandFailed, Strings.ERROR);
            }
            catch (Exception ex)
            {
                CustomMessageBox.Show(Strings.CommandFailed + ex, Strings.ERROR);
            }
        }

        #endregion

        #region The vehicle

        private (bool Connected, MAVState Vehicle, int Params, int Reported, Firmwares Firmware) _read;

        // what it has, so what doesn't work on it isn't shown: all of it until that is known
        private bool _connected, _lands = true, _circles = true, _hasMount = true;
        private HashSet<int> _relaysSetUp;

        public void Activate()
        {
            // not until the tab is opened, as they take a while to make
            if (_servos.Count == 0)
            {
                AddServos();
                AddAuxFunctions();
            }

            _altitude.Units = CurrentState.AltUnit;
            _loiterRadius.Units = CurrentState.DistanceUnit;
            // a parameter can have been changed meanwhile
            _read.Params = -1;
            ShowState();
            _timer.Start();
        }

        public void Deactivate()
        {
            _timer.Stop();
        }

        private void ShowState()
        {
            ReadVehicle();
            bool armed = MainV2.comPort.MAV.cs.armed;
            _arm.Tone = armed ? ButtonTone.Danger : ButtonTone.Quiet;
            BUT_ARM.Text = armed ? "Disarm" : "Arm";
            foreach (var surface in _surfaces)
                surface.RefreshLive();
        }

        private void ReadVehicle()
        {
            var vehicle = MainV2.comPort.MAV;
            var param = vehicle.param;
            var now = (MainV2.comPort.BaseStream?.IsOpen == true, vehicle, param.Count, param.TotalReported, vehicle.cs.firmware);
            if (now.Equals(_read))
                return;

            if (vehicle != _read.Vehicle)
            {
                // where another's were put isn't known
                _servos.ForEach(a => a.Forget());
                _relays.ForEach(a => a.Forget());
                _aux.ForEach(a => a.Position = null);
            }

            _read = now;
            _connected = now.Item1;
            _lands = !_connected || vehicle.cs.firmware == Firmwares.ArduPlane;
            bool known = _connected && param.Count > 0 && param.Count >= param.TotalReported;
            try
            {
                _circles = !known || param.ContainsKey("WP_LOITER_RAD") || param.ContainsKey("LOITER_RAD");
                _hasMount = !known || new[] {"MNT1_TYPE", "MNT2_TYPE", "MNT_TYPE"}.Any(a => (param[a]?.Value ?? 0) != 0);
                _relaysSetUp = known ? new HashSet<int>(Enumerable.Range(0, RelayCount).Where(a => HasRelay(param, a))) : null;
            }
            catch (ApplicationException)
            {
                // a download holds the list: again at the next tick
                _read.Params = -1;
            }

            // as many as it takes to have those
            AddRelays(_relaysSetUp == null ? RelayCount : _relaysSetUp.Select(a => a + 1).DefaultIfEmpty().Max());
            foreach (var surface in _surfaces)
                surface.LayOut();
        }

        // One with a pin. Since ArduPilot 4.5 they have functions as well, and those but Relay are the autopilot's own to work.
        private static bool HasRelay(MAVLink.MAVLinkParamList param, int relay)
        {
            var name = "RELAY" + (relay + 1);
            return param[name + "_FUNCTION"] != null
                ? param[name + "_FUNCTION"].Value == 1 && param[name + "_PIN"]?.Value != -1
                : (param["RELAY_PIN" + (relay == 0 ? "" : (relay + 1).ToString())]?.Value ?? -1) != -1;
        }

        #endregion
    }
}
