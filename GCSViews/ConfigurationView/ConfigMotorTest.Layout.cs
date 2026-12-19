using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using MissionPlanner.Controls;
using MissionPlanner.Utilities;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    // the page as cards: how hard and how long a test spins, the motors in a table beside the frame they are on, and a bar at
    // the foot with what is going on and the Stop. The designer's controls have the values and texts, off the page
    public partial class ConfigMotorTest
    {
        private const int TestColumn = 5, SpinWidth = 62, IdentifyWidth = 76;

        private readonly SettingsTable _table = new SettingsTable();
        private readonly MotorFrameCard _frame = new MotorFrameCard();
        // while a test goes on, as the autopilot doesn't say how it goes
        private readonly Timer _timer = new Timer {Interval = 50};
        private CardWarning _warning;
        // once a motor is reversed, or no longer
        private readonly ActionCard _reboot = PageParams.RebootCard();
        private SettingsCard _test, _slow;
        private Control[] _parts;
        private CardGrid _grid;
        private CardText _none;
        private CellRow _bar;

        // what is going on, or went wrong, beside the Stop; nothing while there is nothing to say
        private string _status;
        // the motor that was spun to find out which one turns, while that is asked
        private MotorOutput _asked;
        private Dictionary<int, string> _functions = new Dictionary<int, string>();
        // what was done or went wrong last, and what of the test is shown
        private string _said, _shown;
        private bool _wrong;

        private void BuildPage()
        {
            var throttle = (NumberCell) Cell.Of(NUM_thr_percent);
            throttle.Units = "%";
            var duration = (NumberCell) Cell.Of(NUM_duration);
            duration.Units = "s";
            _test = new SettingsCard("Test");
            _test.Add(label1, throttle);
            _test.Add(label3, duration);
            _test.Add("All motors",
                TestButton(btnTestAll, () => motors.Count > 1 && motors.All(Spins), () => but_TestAll(this, EventArgs.Empty)),
                TestButton(btnTestSequence, () => _run.IsInOrder(DateTime.UtcNow), () => but_TestAllSeq(this, EventArgs.Empty)));

            // as wide as the card beside the frame
            _table.AddColumn("Motor", 92).AddColumn("Position", 122, 1).AddColumn("Turns", 56).AddColumn("Output", 92, 1)
                .AddColumn("Reverse", 64, 0, TextFormatFlags.HorizontalCenter).AddColumn("Test", SpinWidth + IdentifyWidth);

            _slow = new SettingsCard("Slowest spin");
            foreach (var (label, number) in new[]
                     {
                         (label4, NUM_mot_spin_arm),
                         (label5, NUM_mot_spin_min)
                     })
            {
                var cell = Cell.Of(number);
                // only what the vehicle has
                cell.VisibleWhen = () => number.Enabled;
                cell.ToolTipWhen = () => Cell.Description(number.ParamName, MainV2.comPort.MAV.cs.firmware.ToString());
                _slow.Add(label, cell);
            }

            _none = new CardText("This kind of frame has no motors to spin here.", 9.5F);
            var guide = new ActionCard("Connecting the motors", linkLabel1.Text, 0,
                ActionCard.Button<SecondaryButton>("Read the Guide", () => linkLabel1_LinkClicked(this, null)));
            var left = new CardStack(_test, _table, _slow);
            var right = new CardStack(_frame, guide);
            _grid = new CardGrid(446, left, right) {Shares = new[] {4, 3}};

            var page = new CardPage("Motor Setup", "Spin each motor to check its position and direction");
            page.Add(_warning = new CardWarning {Text = label2.Text}, 16);
            page.Add(_reboot, 16);
            page.Add(_grid);
            page.Add(_none, 20);
            _parts = new Control[] {page, _grid, left, right};

            // at the bottom of the page
            _bar = new CellRow(
                new ButtonCell(() => btnStopAll.Text, () => but_StopAll(this, EventArgs.Empty))
                {
                    Tone = ButtonTone.Stop, Width = 200,
                    ToolTipWhen = () => KeyboardShortcuts.Label("Stop every motor now", GetType(), nameof(StopByKey))
                },
                new ButtonCell(() => "Spin Again", () => SpinMotor(_asked)) {VisibleWhen = () => _asked != null},
                new ButtonCell(() => "Cancel", EndAsking) {VisibleWhen = () => _asked != null},
                new ValueCell(() => _status ?? "") {Live = true, Ink = () => _wrong ? Look.Error : Look.Dim(Look.Page)});
            page.Add(_bar, 16);

            // its text is set as the frame is found
            FrameClass.Parent = null;
            Controls.Clear();
            panel1.Dispose();
            Controls.Add(page);

            _timer.Tick += (s, e) => ShowRun();
            Disposed += (s, e) => _timer.Dispose();
            EndAsking();
        }

        private void SuspendPage()
        {
            foreach (var part in _parts)
                part.SuspendLayout();
        }

        private void ResumePage()
        {
            // from the inside out, as one that stays the size it was isn't laid out by what it is in
            foreach (var part in _parts.Reverse())
                part.ResumeLayout(true);
        }

        // what is going on is stopped by the button that started it
        private Cell TestButton(Button button, Func<bool> on, Action start)
        {
            return new ButtonCell(() => on() ? "Stop" : button.Text, () =>
            {
                if (on())
                    but_StopAll(this, EventArgs.Empty);
                else
                    start();
            }) {On = on, Width = 92, EnabledWhen = () => _asked == null && !writing};
        }

        private bool Spins(MotorOutput motor)
        {
            return _run.Spinning(DateTime.UtcNow).Contains(motor.MotorIndex);
        }

        private string PlaceOf(MotorOutput motor)
        {
            return _frame.Frame?.Find(motor.Letter)?.Place ?? "";
        }

        private void ShowMotors()
        {
            _warning.Visible = _grid.Visible = _bar.Visible = motors.Count > 0;
            _none.Visible = motors.Count == 0;
            _frame.Title = FrameClass.Text;

            _functions = ParameterMetaDataRepository.GetParameterOptionsInt("SERVO1_FUNCTION", MainV2.comPort.MAV.cs.firmware.ToString())
                .GroupBy(a => a.Key).ToDictionary(a => a.Key, a => a.First().Value);
            _table.ClearRows();
            foreach (var motor in motors)
                AddRow(motor);
            ShowOutputs();
        }

        /// <summary>The motors' outputs as the vehicle has them.</summary>
        private void ShowOutputs()
        {
            foreach (var motor in motors)
                motor.Outputs = OutputsFor(motor);
            _table.LayOut();
            _slow.LayOut();
        }

        // with what else each is set to, which a motor moved onto it takes the place of
        private List<DropItem> OutputsFor(MotorOutput motor)
        {
            var outputs = new List<DropItem> {new DropItem("Not assigned", 0)};
            foreach (int servo in Enumerable.Range(1, MAX_SERVO_CHANNELS).Where(a => MainV2.comPort.MAV.param.ContainsKey($"SERVO{a}_FUNCTION")))
            {
                int function = FunctionOf(servo);
                outputs.Add(new DropItem("Servo " + servo, servo) {Detail = function == 0 || function == motor.Function ? null : NameOf(function)});
            }

            return outputs;
        }

        private string NameOf(int function)
        {
            var motor = motors.Find(a => a.Function == function);
            return motor != null ? "Motor " + motor.Letter : _functions.TryGetValue(function, out var name) ? name : "Function " + function;
        }

        private void AddRow(MotorOutput motor)
        {
            bool Free() => !writing && !_run.IsRunning(DateTime.UtcNow);

            _table.AddRow(
                new Cell[]
                {
                    new ValueCell(() => motor.Letter) {Strong = true, Width = 28},
                    new ValueCell(() => "Motor " + motor.MotorNumber)
                },
                (Func<string>) (() => PlaceOf(motor)),
                new ValueCell(() => motor.Rotation)
                {
                    ToolTip = motor.Rotation == "CW" ? "Clockwise, seen from above" : motor.Rotation == "CCW" ? "Counterclockwise, seen from above" : null
                },
                new ChoiceCell(() => motor.Outputs, () => motor.ServoChannel, a => AssignServo(motor, (int) a))
                    {FaintWhen = () => motor.ServoChannel == 0, EnabledWhen = () => Free() && _asked == null},
                // its output's ESC, which stays with the output when the motor is moved
                new TickCell(() => MotorReversal.IsReversed(ParamOf, motor.ServoChannel), a => Reverse(motor, a))
                {
                    VisibleWhen = () => motor.ServoChannel > 0 && MotorReversal.Can(ParamOf),
                    EnabledWhen = () => Free() && _asked == null,
                    ToolTipWhen = () => Cell.Description(MotorReversal.Mask, MainV2.comPort.MAV.cs.firmware.ToString())
                },
                new Cell[]
                {
                    // the running one's button stops it
                    new ButtonCell(() => Spins(motor) ? "Stop" : "Spin", () =>
                    {
                        if (Spins(motor))
                            but_StopAll(this, EventArgs.Empty);
                        else
                            SpinMotor(motor);
                    }) {Width = SpinWidth, On = () => Spins(motor), EnabledWhen = () => !writing, VisibleWhen = () => _asked == null},
                    new ButtonCell(() => "Identify", () => SmartAssign(motor))
                    {
                        Width = IdentifyWidth, EnabledWhen = () => Free() && motor.ServoChannel > 0, VisibleWhen = () => _asked == null,
                        ToolTip = "Wrong motor? Spin it and say which one turned:\nthe outputs are then set to match"
                    },
                    new ButtonCell(() => "This One", () => Turned(_asked, motor))
                        {Width = SpinWidth + IdentifyWidth, EnabledWhen = () => !writing, VisibleWhen = () => _asked != null}
                }).Mark = () => motor == _asked || Spins(motor) ? Look.Accent : (Color?) null;
        }

        private void Ask(MotorOutput motor)
        {
            _asked = motor;
            _table.SetHeading(TestColumn, "Which one turned?");
            _frame.About = $"Servo {motor.ServoChannel} was spun. Click the motor that turned.";
            _frame.Pick = letter =>
            {
                var turned = motors.Find(a => a.Letter == letter);
                if (turned != null)
                    Turned(_asked, turned);
            };
            _table.LayOut();
            _test.LayOut();
            _bar.LayOut();
            Say(null);
        }

        private void EndAsking()
        {
            _asked = null;
            _table.SetHeading(TestColumn, "Test");
            _frame.About = null;
            _frame.Pick = null;
            _table.LayOut();
            _test.LayOut();
            _bar.LayOut();
            ShowRun();
        }

        /// <summary>Says what was done or went wrong, until there is something else to say; null for neither.</summary>
        private void Say(string said, bool wrong = false)
        {
            _said = said;
            _wrong = wrong;
            ShowRun();
        }

        private void ShowRun()
        {
            if (IsDisposed)
                return;

            var now = DateTime.UtcNow;
            bool running = _run.IsRunning(now);
            var spinning = motors.Where(Spins).ToList();
            _timer.Enabled = running && Visible;
            _frame.Spin(spinning.Select(a => a.Letter));

            var shown = running + " " + writing + string.Concat(spinning.Select(a => a.Letter));
            if (shown != _shown)
            {
                _shown = shown;
                _table.Invalidate();
                _test.Invalidate();
            }

            _status = _wrong ? _said
                : _stopping ? "Stopping"
                : _asked != null ? $"Servo {_asked.ServoChannel} was spun. Which motor turned? Press This One at it" +
                                   (_frame.Frame == null ? "" : ", or click it on the drawing") + ", and the outputs are set to match."
                : running ? Spinning(spinning)
                : _said;
            _bar.RefreshLive();
        }

        private string Spinning(List<MotorOutput> spinning)
        {
            if (spinning.Count == 0)
                return "On to the next motor";
            if (spinning.Count == motors.Count)
                return "All motors are spinning";
            if (spinning.Count > 1)
                return "Motors " + string.Join(", ", spinning.Take(spinning.Count - 1).Select(a => a.Letter)) + " and " +
                       spinning.Last().Letter + " are spinning";
            var place = PlaceOf(spinning[0]);
            return $"Motor {spinning[0].Letter} is spinning" + (place.Length > 0 ? ": " + place.ToLowerInvariant() : "");
        }
    }
}
