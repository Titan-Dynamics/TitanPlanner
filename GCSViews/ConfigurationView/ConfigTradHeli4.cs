using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;
using log4net;
using MissionPlanner.Controls;
using MissionPlanner.Controls.Logs;
using MissionPlanner.Utilities;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    /// <summary>
    /// Setup's page for traditional helicopters, in the order one is set up: the swashplate and the collective, the servos moved
    /// by hand to measure them, the rotor's speed, and the tail. What only goes with one type or mode shows while that is the
    /// one set. Each parameter is written as it is changed.
    /// </summary>
    public class ConfigTradHeli4 : MyUserControl, IActivate, IDeactivate
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        private const int Servos = 8, LeastPulse = 800, MostPulse = 2200;

        // a generic swashplate's, and those of autorotations, which the vehicle lists once they are in use
        private static readonly string[] Positions = {"H_SW_H3_SV1_POS", "H_SW_H3_SV2_POS", "H_SW_H3_SV3_POS"};
        private static readonly string[] Autorotation = {"H_RSC_AROT_IDLE", "H_RSC_AROT_RAMP", "H_RSC_AROT_RUNUP"};

        private readonly Timer _timer = new Timer {Interval = 100};
        private readonly CardWarning _byHand = new CardWarning {Mild = true};
        private readonly SettingsTable _servos = new SettingsTable();
        // every parameter there is a row for
        private readonly HashSet<string> _names = new HashSet<string>();
        private SettingsCard _hand, _curve, _governor;
        private CellSurface[] _surfaces;
        private CardPage _page;
        // those the vehicle has been asked for, whether or not it has them
        private readonly HashSet<string> _asked = new HashSet<string>();
        private bool _active, _reading;

        public ConfigTradHeli4()
        {
            Name = "ConfigTradHeli4";
            Size = new System.Drawing.Size(1076, 640);
            BuildPage();
            _timer.Tick += (s, e) =>
            {
                MainV2.comPort.MAV.cs.UpdateCurrentSettings(null);
                _servos.RefreshLive();
            };
            Disposed += (s, e) => _timer.Dispose();
        }

        private static MAVLink.MAVLinkParamList Param => MainV2.comPort.MAV.param;

        private static string Firmware => MainV2.comPort.MAV.cs.firmware.ToString();

        // rounded, as it is kept as a float; -1 for one the vehicle doesn't have
        private static int Whole(string name)
        {
            return Param.ContainsKey(name) ? (int) Math.Round(Param[name].Value) : -1;
        }

        // what the throttle comes from. One this page doesn't know, as of another firmware, has everything shown
        private static bool IsMode(params int[] modes)
        {
            int mode = Whole("H_RSC_MODE");
            return modes.Contains(mode) || mode < 1 || mode > 5;
        }

        private static bool IsTail(params int[] types)
        {
            int type = Whole("H_TAIL_TYPE");
            return types.Contains(type) || type < 0 || type > 5;
        }

        #region The page

        private Cell Setting(params string[] names)
        {
            _names.UnionWith(names);
            return Cell.Param(names);
        }

        private static Cell In(Cell cell, string units)
        {
            if (cell is NumberCell number)
                number.Units = units;
            return cell;
        }

        private Cell Tick(string name)
        {
            _names.Add(name);
            return Cell.ParamTick(1, 0, name);
        }

        private static void With(Func<bool> when, params SettingsRow[] rows)
        {
            foreach (var row in rows)
            {
                row.VisibleWhen = when;
                row.Indented = true;
            }
        }

        private void BuildPage()
        {
            var swash = new SettingsCard("Swashplate");
            swash.Add("Type", Setting("H_SW_TYPE"));
            With(() => Whole("H_SW_TYPE") == 0,
                swash.Add("Servo 1 is at", Setting(Positions[0])),
                swash.Add("Servo 2 is at", Setting(Positions[1])),
                swash.Add("Servo 3 is at", Setting(Positions[2])));
            swash.Add("Collective direction", Setting("H_SW_COL_DIR"));
            swash.Add("Phase angle", Setting("H_SW_PHANG", "H_SW_H3_PHANG"));
            swash.Add("Even out the servos", Tick("H_SW_LIN_SVO"));
            swash.Add("Flybar", Setting("H_FLYBAR_MODE"));
            swash.Add("Most cyclic", Setting("H_CYC_MAX"));
            swash.Add("Blade pitch at that", Setting("H_CYC_ANG_MAX")).Indented = true;

            var collective = new SettingsCard("Collective");
            collective.Add("Lowest", In(Setting("H_COL_MIN"), "µs"), Setting("H_COL_ANG_MIN"));
            collective.Add("Highest", In(Setting("H_COL_MAX"), "µs"), Setting("H_COL_ANG_MAX"));
            collective.Add("Middle", In(Setting("H_COL_MID"), "µs"));
            collective.Add("Pitch without lift", Setting("H_COL_ZERO_THRST"));
            collective.Add("Least on the ground", Setting("H_COL_LAND_MIN"));
            collective.Add("To hover", Setting("H_COL_HOVER"));
            collective.Add("Learn it in flight", Setting("H_HOVER_LEARN")).Indented = true;

            // each a press away, as the pitch is measured at one after another
            _names.Add("H_SV_MAN");
            _hand = new SettingsCard("Manual servo mode");
            var modes = ParameterMetaDataRepository.GetParameterOptionsInt("H_SV_MAN", Firmware);
            if (modes.Count == 0)
                _hand.Add("Mode", Setting("H_SV_MAN"));
            else
                _hand.AddAcross(modes.Select(a => (Cell) new ButtonCell(() => a.Value, () => ParamWriteQueue.Write("H_SV_MAN", a.Key))
                    {On = () => Whole("H_SV_MAN") == a.Key}).ToArray());

            _servos.AddColumn("#", 48, 0, TextFormatFlags.HorizontalCenter).AddColumn("Position", 130, 40).AddColumn("Function", 160, 60)
                .AddColumn("Min", 92, 0, TextFormatFlags.Right).AddColumn("Trim", 92, 0, TextFormatFlags.Right)
                .AddColumn("Max", 92, 0, TextFormatFlags.Right).AddColumn("Reversed", 88, 0, TextFormatFlags.HorizontalCenter);
            for (int i = 1; i <= Servos; i++)
                AddServo(i);

            var rotor = new SettingsCard("Rotor speed");
            rotor.Add("Mode", Setting("H_RSC_MODE"));
            With(() => IsMode(2), rotor.Add("Throttle for the governor", Setting("H_RSC_SETPOINT")));
            rotor.Add("Idle throttle", Setting("H_RSC_IDLE"));
            rotor.Add("Throttle comes up in", Setting("H_RSC_RAMP_TIME"));
            rotor.Add("Rotor is at full speed after", Setting("H_RSC_RUNUP_TIME"));
            rotor.Add("Too slow to fly below", Setting("H_RSC_CRITICAL"));
            rotor.Add("Throttle changes at most by", In(Setting("H_RSC_SLEWRATE"), "%/s"));
            rotor.Add("Cool the engine for", Setting("H_RSC_CLDWN_TIME"));
            rotor.Add("Autorotation", Tick("H_RSC_AROT_ENBL"));
            With(() => Whole("H_RSC_AROT_ENBL") == 1,
                rotor.Add("Idle throttle", Setting(Autorotation[0])),
                rotor.Add("Throttle comes back in", Setting(Autorotation[1])),
                rotor.Add("Rotor is at full speed after", Setting(Autorotation[2])));

            _curve = new SettingsCard("Throttle curve");
            _curve.Add("Lowest", Setting("H_RSC_THRCRV_0"));
            _curve.Add("25 %", Setting("H_RSC_THRCRV_25"));
            _curve.Add("Middle", Setting("H_RSC_THRCRV_50"));
            _curve.Add("75 %", Setting("H_RSC_THRCRV_75"));
            _curve.Add("Highest", Setting("H_RSC_THRCRV_100"));

            _governor = new SettingsCard("Governor");
            _governor.Add("Rotor speed", Setting("H_RSC_GOV_RPM"));
            _governor.Add("Setpoint", Setting("H_RSC_GOV_SETPNT"));
            _governor.Add("Works within", Setting("H_RSC_GOV_RANGE"));
            _governor.Add("Lets go below", Setting("H_RSC_GOV_DISGAG"));
            _governor.Add("Torque as it speeds up", Setting("H_RSC_GOV_TORQUE"));
            _governor.Add("Compensation for the air", Setting("H_RSC_GOV_COMP"));
            _governor.Add("Droop", Setting("H_RSC_GOV_DROOP"));
            _governor.Add("Feedforward", Setting("H_RSC_GOV_FF", "H_RSC_GOV_TCGAIN"));

            var stabilize = new SettingsCard("Collective in Stabilize");
            stabilize.Add("Lowest", Setting("IM_STB_COL_1"));
            stabilize.Add("40 %", Setting("IM_STB_COL_2"));
            stabilize.Add("60 %", Setting("IM_STB_COL_3"));
            stabilize.Add("Highest", Setting("IM_STB_COL_4"));

            var tail = new SettingsCard("Tail");
            tail.Add("Type", Setting("H_TAIL_TYPE"));
            With(() => IsTail(2, 5),
                tail.Add("Motor speed", Setting("H_TAIL_SPEED")),
                tail.Add("Motor comes up in", Setting("H_TAIL_RAMP_TIME")));
            With(() => IsTail(1),
                tail.Add("Gyro gain", Setting("H_GYR_GAIN")),
                tail.Add("Gyro gain in Acro", Setting("H_GYR_GAIN_ACRO")));
            With(() => IsTail(3, 4),
                tail.Add("Trim", Setting("H_YAW_TRIM")),
                tail.Add("Motor runs from", Setting("H_DDFP_SPIN_MIN")),
                tail.Add("Motor runs up to", Setting("H_DDFP_SPIN_MAX")),
                tail.Add("Thrust curve", Setting("H_DDFP_THST_EXPO")),
                tail.Add("Make up for its battery", Setting("H_DDFP_BAT_IDX")),
                tail.Add("Full at", Setting("H_DDFP_BAT_V_MAX")),
                tail.Add("Empty at", Setting("H_DDFP_BAT_V_MIN")));
            tail.Add("Yaw with the collective", Setting("H_COL2YAW", "H_COLYAW"));

            // what the vehicle has besides, such as one with two rotors, or a newer firmware
            var other = new SettingsCard("Other settings");
            other.Add("Options", Setting("H_OPTIONS"));
            other.Add("Move the servos at startup", Setting("H_SV_TEST"));
            other.Add("Softer collective in Acro", Setting("IM_ACRO_COL_EXP"));
            var rest = Param.Keys.Where(a => (a.StartsWith("H_") || a.StartsWith("IM_")) && !a.EndsWith("_H3_ENABLE")).Except(_names).OrderBy(a => a).ToList();
            foreach (var name in rest)
            {
                var title = ParameterMetaDataRepository.GetParameterMetaData(name, ParameterMetaDataConstants.DisplayName, Firmware);
                other.Add(string.IsNullOrEmpty(title) ? name : title, Cell.Param(name));
            }

            _surfaces = new CellSurface[] {swash, collective, _hand, _servos, rotor, _curve, _governor, stabilize, tail, other};
            _page = new CardPage("Heli Setup", "Set up the rotor, swashplate and tail");
            _page.Add(new CardWarning {Text = "Remove the main and tail blades before setting up."}, 16);
            _page.Add(new CardGrid(400, swash, collective));
            _page.Add(_hand);
            // under its buttons, which stay where they are as it comes
            _page.Add(_byHand);
            _page.AddHeading("Servos");
            _page.Add(_servos);
            _page.AddHeading("Rotor and tail");
            _page.Add(new CardGrid(400, rotor, _curve, _governor, stabilize, tail, other) {Packed = true});
            Controls.Add(_page);
        }

        private void AddServo(int servo)
        {
            string name = "SERVO" + servo;
            double Pulse() => StatusValues.Read(MainV2.comPort.MAV.cs, "ch" + servo + "out") ?? 0;
            double Value(string of) => Param[name + of]?.Value ?? 0;

            var position = Cell.Bar(Pulse, LeastPulse, MostPulse, () => Pulse() == 0 ? "No signal" : Pulse().ToString("0"));
            position.Marks = () => new[] {Value("_MIN"), Value("_MAX")};
            var function = Cell.Param(name + "_FUNCTION");
            if (function is ChoiceCell choice)
            {
                choice.Strong = true;
                choice.FaintWhen = () => Value("_FUNCTION") == 0;
            }

            _servos.AddRow(new ValueCell(() => servo.ToString()) {Dim = true, Middle = true}, position, function,
                In(Cell.Param(name + "_MIN"), null), In(Cell.Param(name + "_TRIM"), null), In(Cell.Param(name + "_MAX"), null),
                Cell.ParamTick(1, 0, name + "_REVERSED"));
        }

        #endregion

        public void Activate()
        {
            _active = true;
            _asked.Clear();
            MAVLinkInterface.ParamWritten += ParamWritten;
            ReadCards();
            ReadBehind();
            _timer.Start();
        }

        public void Deactivate()
        {
            _active = false;
            _timer.Stop();
            MAVLinkInterface.ParamWritten -= ParamWritten;
            ParamWriteQueue.Flush();
        }

        // from the link's thread
        private void ParamWritten(string name)
        {
            if (!name.StartsWith("H_"))
                return;
            LogStyle.Post(this, () =>
            {
                if (!_active)
                    return;
                ShowInUse();
                ReadBehind();
            });
        }

        private void ReadCards()
        {
            _page.SuspendLayout();
            foreach (var surface in _surfaces)
                surface.ReadParams();
            _page.ResumeLayout();
            ShowInUse();
        }

        /// <summary>Shows what goes with the types and modes the vehicle has now.</summary>
        private void ShowInUse()
        {
            _page.SuspendLayout();
            _curve.Visible = IsMode(3, 4);
            _governor.Visible = IsMode(4);
            _hand.Visible = Param.ContainsKey("H_SV_MAN");
            _byHand.Text = Whole("H_SV_MAN") > 0 ? "The servos are moved by hand. Set Manual servo mode to Disabled to fly: the helicopter doesn't arm until then." : "";
            foreach (var surface in _surfaces)
                surface.LayOut();
            _page.ResumeLayout();
        }

        /// <summary>Asks the vehicle for what it hasn't listed, as it wasn't in use then.</summary>
        private async void ReadBehind()
        {
            var missing = (Whole("H_SW_TYPE") == 0 ? Positions : new string[0])
                .Concat(Whole("H_RSC_AROT_ENBL") == 1 ? Autorotation : new string[0])
                .Where(a => !Param.ContainsKey(a) && !_asked.Contains(a)).ToList();
            if (missing.Count == 0 || _reading)
                return;

            _asked.UnionWith(missing);
            _reading = true;
            try
            {
                var port = MainV2.comPort;
                var (sysid, compid) = (port.sysidcurrent, (byte) port.compidcurrent);
                await Task.Run(() => ParamWriteByName.ReadBatch(port, sysid, compid, missing, () => !_active));
            }
            catch (Exception ex)
            {
                // the link closed
                log.Error(ex);
            }

            _reading = false;
            if (!IsDisposed)
                ReadCards();
        }
    }
}
