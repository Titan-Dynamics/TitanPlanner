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
            var swash = new SettingsCard("Swashplate", "How it is built, and how far it tilts.");
            swash.Add("Type", Setting("H_SW_TYPE"))
                .WithHint("H3 has three servos and H4 has four. For a 90 degree H3 use H4_90.");
            With(() => Whole("H_SW_TYPE") == 0,
                swash.Add("Servo 1 is at", Setting(Positions[0])).WithHint("0 is the front, 90 the right and -90 the left"),
                swash.Add("Servo 2 is at", Setting(Positions[1])),
                swash.Add("Servo 3 is at", Setting(Positions[2])));
            swash.Add("Collective direction", Setting("H_SW_COL_DIR")).WithHint("Reverse it where raising the stick lowers the pitch");
            swash.Add("Phase angle", Setting("H_SW_PHANG", "H_SW_H3_PHANG")).WithHint("For when tilting it forward also rolls the helicopter");
            swash.Add("Even out the servos", Tick("H_SW_LIN_SVO"))
                .WithHint("For the arc their arms move in. The arms have to be centered with the trims near 1500.");
            swash.Add("Flybar", Setting("H_FLYBAR_MODE"));
            swash.Add("Most cyclic", Setting("H_CYC_MAX"))
                .WithHint("Has no unit. Set it for 6 to 7 degrees of blade pitch from the stick's center to its end.");
            swash.Add("Blade pitch at that", Setting("H_CYC_ANG_MAX")).WithHint("Only for the log").Indented = true;

            var collective = new SettingsCard("Collective", "The servos' pulses at each end, and the blade pitch a gauge shows there.");
            collective.Add("Lowest", In(Setting("H_COL_MIN"), "µs"), Setting("H_COL_ANG_MIN"));
            collective.Add("Highest", In(Setting("H_COL_MAX"), "µs"), Setting("H_COL_ANG_MAX"));
            collective.Add("Middle", In(Setting("H_COL_MID"), "µs"));
            collective.Add("Pitch without lift", Setting("H_COL_ZERO_THRST")).WithHint("0 for symmetric blades, and a little under it for others");
            collective.Add("Least on the ground", Setting("H_COL_LAND_MIN")).WithHint("In the modes that hold the altitude");
            collective.Add("To hover", Setting("H_COL_HOVER")).WithHint("From 0, the lowest, to 1, the highest");
            collective.Add("Learn it in flight", Setting("H_HOVER_LEARN")).Indented = true;

            // each a press away, as the pitch is measured at one after another
            _names.Add("H_SV_MAN");
            _hand = new SettingsCard("Manual servo mode",
                "Holds the servos where you want to measure the blades, or has the sticks move them (Passthrough). It has to be Disabled to fly.");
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

            var rotor = new SettingsCard("Rotor speed", "What the throttle does once the motor interlock is on.");
            rotor.Add("Mode", Setting("H_RSC_MODE")).WithHint("Brings the settings it needs: a governor's setpoint, or the throttle curve");
            With(() => IsMode(2), rotor.Add("Throttle for the governor", Setting("H_RSC_SETPOINT")));
            rotor.Add("Idle throttle", Setting("H_RSC_IDLE")).WithHint("Armed, with the interlock off. 0 for an electric motor.");
            rotor.Add("Throttle comes up in", Setting("H_RSC_RAMP_TIME"));
            rotor.Add("Rotor is at full speed after", Setting("H_RSC_RUNUP_TIME"))
                .WithHint("As you measure it, and at least a second more than the throttle takes. Too short, and it can take off before the rotor is fast enough.");
            rotor.Add("Too slow to fly below", Setting("H_RSC_CRITICAL")).WithHint("Of full speed. For a rotor that takes 10 s to come up, 70 %.");
            rotor.Add("Throttle changes at most by", In(Setting("H_RSC_SLEWRATE"), "%/s")).WithHint("0 for no limit");
            rotor.Add("Cool the engine for", Setting("H_RSC_CLDWN_TIME")).WithHint("At a faster idle, after the interlock is off. 0 for an electric motor.");
            rotor.Add("Autorotation", Tick("H_RSC_AROT_ENBL")).WithHint("Keeps the motor ready to come back while the interlock is off in flight");
            With(() => Whole("H_RSC_AROT_ENBL") == 1,
                rotor.Add("Idle throttle", Setting(Autorotation[0])).WithHint("As the speed controller needs to spool up fast. 0 for off."),
                rotor.Add("Throttle comes back in", Setting(Autorotation[1])),
                rotor.Add("Rotor is at full speed after", Setting(Autorotation[2])).WithHint("At least a second more"));

            _curve = new SettingsCard("Throttle curve", "The throttle at each height of the collective.");
            _curve.Add("Lowest", Setting("H_RSC_THRCRV_0"));
            _curve.Add("25 %", Setting("H_RSC_THRCRV_25"));
            _curve.Add("Middle", Setting("H_RSC_THRCRV_50"));
            _curve.Add("75 %", Setting("H_RSC_THRCRV_75"));
            _curve.Add("Highest", Setting("H_RSC_THRCRV_100"));

            _governor = new SettingsCard("Governor", "Holds the rotor's speed, which an RPM sensor has to measure. Tune the throttle curve and ramp first, in Throttle Curve mode.");
            _governor.Add("Rotor speed", Setting("H_RSC_GOV_RPM"));
            _governor.Add("Setpoint", Setting("H_RSC_GOV_SETPNT"));
            _governor.Add("Works within", Setting("H_RSC_GOV_RANGE")).WithHint("Over or under it. Farther off, the throttle curve takes over.");
            _governor.Add("Lets go below", Setting("H_RSC_GOV_DISGAG"));
            _governor.Add("Torque as it speeds up", Setting("H_RSC_GOV_TORQUE"));
            _governor.Add("Compensation for the air", Setting("H_RSC_GOV_COMP")).WithHint("Raise it by 1 % at a time until the speed is right");
            _governor.Add("Droop", Setting("H_RSC_GOV_DROOP")).WithHint("How hard it answers a change of load. Too high, it surges.");
            _governor.Add("Feedforward", Setting("H_RSC_GOV_FF", "H_RSC_GOV_TCGAIN")).WithHint("More for when the speed falls in a full climb");

            var stabilize = new SettingsCard("Collective in Stabilize", "How much of its travel it is at for each height of the stick.");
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
                tail.Add("Trim", Setting("H_YAW_TRIM")).WithHint("What it takes to hold the heading in a hover"),
                tail.Add("Motor runs from", Setting("H_DDFP_SPIN_MIN")).WithHint("Where it starts to give thrust, from 0 to 1"),
                tail.Add("Motor runs up to", Setting("H_DDFP_SPIN_MAX")),
                tail.Add("Thrust curve", Setting("H_DDFP_THST_EXPO")).WithHint("From 0, straight, to 1"),
                tail.Add("Make up for its battery", Setting("H_DDFP_BAT_IDX")),
                tail.Add("Full at", Setting("H_DDFP_BAT_V_MAX")).WithHint("4.2 V for each cell. 0 for not at all."),
                tail.Add("Empty at", Setting("H_DDFP_BAT_V_MIN")).WithHint("3.3 V for each cell. 0 for not at all."));
            tail.Add("Yaw with the collective", Setting("H_COL2YAW", "H_COLYAW")).WithHint("Adds to the tail as the collective goes up");

            // what the vehicle has besides, such as one with two rotors, or a newer firmware
            var other = new SettingsCard("Other settings");
            other.Add("Options", Setting("H_OPTIONS"));
            other.Add("Move the servos at startup", Setting("H_SV_TEST")).WithHint("This many times, to see that they do. 0 for not at all.");
            other.Add("Softer collective in Acro", Setting("IM_ACRO_COL_EXP")).WithHint("Near its middle");
            var rest = Param.Keys.Where(a => (a.StartsWith("H_") || a.StartsWith("IM_")) && !a.EndsWith("_H3_ENABLE")).Except(_names).OrderBy(a => a).ToList();
            foreach (var name in rest)
            {
                var title = ParameterMetaDataRepository.GetParameterMetaData(name, ParameterMetaDataConstants.DisplayName, Firmware);
                other.Add(string.IsNullOrEmpty(title) ? name : title, Cell.Param(name));
            }

            _surfaces = new CellSurface[] {swash, collective, _hand, _servos, rotor, _curve, _governor, stabilize, tail, other};
            _page = new CardPage("Heli Setup", "The swashplate and servos first, then the rotor's speed, and the tail.");
            _page.Add(new CardWarning {Text = "Take the main and tail blades off while you set this up: the rotor can start on its own."}, 16);
            _page.Add(new CardGrid(400, swash, collective));
            _page.Add(_hand);
            // under its buttons, which stay where they are as it comes
            _page.Add(_byHand);
            _page.AddHeading("Servos");
            _page.Add(new CardText("The marks on a servo's position are its min and max. Outputs above 8 are on Servo Output.", 9.5F, dim: true), 4);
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
