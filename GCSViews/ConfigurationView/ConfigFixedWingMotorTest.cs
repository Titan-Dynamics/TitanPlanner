using MissionPlanner.Controls;
using MissionPlanner.Utilities;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    /// <summary>
    /// Motor Setup for a fixed-wing plane. Its motors are the outputs set to Throttle, Throttle Left or Throttle Right
    /// (<see cref="FixedWingMotors"/>): each row moves a motor to another output and spins it, and with two or more, its
    /// Identify spins it and asks which motor turned. ArduPlane has no motor test for a plane's motors, so a spin borrows the
    /// output: its function is set to none, DO_SET_SERVO drives it for the test, and the function is set back. Each
    /// borrowed output is kept in the settings until it is set back, so one a test leaves borrowed (the app closing, the
    /// link dropping) is set back the next time the page opens on that vehicle.
    /// </summary>
    [KeyboardShortcutScope("Motor Setup", 5)]
    public class ConfigFixedWingMotorTest : MyUserControl, IActivate, IDeactivate
    {
        const int MaxServos = 32;
        const string BorrowedSetting = "FixedWingMotorTest_Borrowed";

        // before a spin the output is held at zero throttle this long, for an ESC that had no signal while disarmed
        const int ZeroThrottleMs = 500;

        // between the motors of a test in sequence
        const int SequenceGapMs = 500;

        const int TestColumn = 4, SpinWidth = 62, IdentifyWidth = 76;

        // the warning is shown before the first test of each run of the app
        static bool _warned;

        // of a test, in percent and seconds
        int _throttle = 5, _duration = 2;

        readonly SettingsCard _settings = new SettingsCard("Test");
        readonly SettingsTable _table = new SettingsTable();
        readonly CardText _none = new CardText("No output is set to a motor yet. Choose the one that the motor's ESC is plugged into.", 9.5F);
        readonly CellRow _bar;
        // once a motor is reversed, or no longer
        readonly ActionCard _reboot = PageParams.RebootCard();

        // what is going on beside the Stop, or else what was done last; nothing while there is nothing to say
        string _status, _said;
        readonly List<Row> _rows = new List<Row>();
        List<FixedWingMotors.Motor> _motors = new List<FixedWingMotors.Motor>();
        Dictionary<int, string> _functionNames = new Dictionary<int, string>();

        // the outputs borrowed now, with the functions to set back
        readonly Dictionary<int, int> _borrowed = new Dictionary<int, int>();

        CancellationTokenSource _cancel;
        Task _test = Task.CompletedTask;
        bool _testing, _writing, _sequence;

        // the motors a test has the outputs of now, and the one that was spun to find out which one turns, while that is asked
        List<FixedWingMotors.Motor> _spinning = new List<FixedWingMotors.Motor>();
        FixedWingMotors.Motor _asked;

        sealed class Row
        {
            public FixedWingMotors.Motor Motor;
            public List<DropItem> Outputs;
        }

        public ConfigFixedWingMotorTest()
        {
            Name = "ConfigFixedWingMotorTest";
            Size = new Size(1076, 537);

            _settings.Add("Throttle", Cell.Number(() => _throttle, a => _throttle = (int)a, 0, 100, 1, 0, "%"));
            _settings.Add("Duration", Cell.Number(() => _duration, a => _duration = (int)a, 1, 30, 1, 0, "s"));
            _settings.Add("All motors", TestButton("Spin All", false), TestButton("One by One", true));

            _table.AddColumn("Motor", 130, 1).AddColumn("Function", 130, 1).AddColumn("Output", 130, 2)
                .AddColumn("Reverse", 72, 0, TextFormatFlags.HorizontalCenter).AddColumn("Test", SpinWidth + IdentifyWidth);

            var page = new CardPage("Motor Setup", "Spin each motor to check its direction");
            page.Add(new CardWarning
            {
                Text = "Remove the propellers before testing."
            }, 16);
            page.Add(_reboot, 16);
            page.Add(_settings);
            page.Add(_none, 20);
            page.Add(_table);

            // at the bottom of the page
            _bar = new CellRow(
                new ButtonCell(() => Several ? "Stop All Motors" : "Stop Motor", StopTest)
                {
                    Tone = ButtonTone.Stop, Width = 200,
                    ToolTipWhen = () => KeyboardShortcuts.Label("Stop now", GetType(), nameof(StopByKey))
                },
                new ButtonCell(() => "Spin Again", () => Identify(_asked)) { VisibleWhen = () => _asked != null, EnabledWhen = () => Idle },
                new ButtonCell(() => "Cancel", CancelAsking) { VisibleWhen = () => _asked != null },
                new ValueCell(() => _status ?? "") { Live = true, Dim = true });
            page.Add(_bar, 16);

            Controls.Add(page);
            Disposed += (sender, e) => StopTest();
            ShowState();
        }

        bool Idle => !_testing && !_writing;

        bool Several => _motors.Count > 1;

        // what is going on is stopped by the button that started it
        Cell TestButton(string text, bool sequence)
        {
            bool On() => _testing && _testingAll && _sequence == sequence;
            return new ButtonCell(() => On() ? "Stop" : text, () =>
            {
                if (On())
                    StopTest();
                else
                    TestAll(sequence);
            }) { On = On, Width = 92, VisibleWhen = () => Several, EnabledWhen = () => On() || Idle && _asked == null };
        }

        public void Activate()
        {
            if (!MainV2.comPort.BaseStream.IsOpen)
            {
                Enabled = false;
                return;
            }

            Enabled = true;
            Rebuild();
            SetBackLeftOver();
        }

        public void Deactivate()
        {
            // a test running is stopped and its outputs set back, which goes on after the page is left
            EndAsking();
            StopTest();
        }

        static MAVLink.MAVLinkParamList Param => MainV2.comPort.MAV.param;

        static int FunctionOf(int servo)
        {
            string name = $"SERVO{servo}_FUNCTION";
            return Param.ContainsKey(name) ? (int)Param[name].Value : FixedWingMotors.None;
        }

        string NameOf(int function)
        {
            string name;
            return _functionNames.TryGetValue(function, out name) ? name : "function " + function;
        }

        /// <summary>The motors and their outputs again, from the outputs' functions.</summary>
        void Rebuild()
        {
            if (IsDisposed)
                return;

            // an output borrowed for a test counts as the motor it is
            var functions = new Dictionary<int, int>();
            for (int servo = 1; servo <= MaxServos; servo++)
            {
                int borrowed;
                if (Param.ContainsKey($"SERVO{servo}_FUNCTION"))
                    functions[servo] = _borrowed.TryGetValue(servo, out borrowed) ? borrowed : FunctionOf(servo);
            }

            _functionNames = new Dictionary<int, string>();
            try
            {
                foreach (var option in ParameterMetaDataRepository.GetParameterOptionsInt("SERVO1_FUNCTION",
                             MainV2.comPort.MAV.cs.firmware.ToString()))
                    _functionNames[option.Key] = option.Value;
            }
            catch
            {
                // no metadata: the functions are shown by number
            }

            var motors = FixedWingMotors.Find(functions);
            // with no motor, a row to choose its output
            var shown = motors.Count > 0
                ? motors
                : new List<FixedWingMotors.Motor>
                    { new FixedWingMotors.Motor { Name = "Motor", Servo = 0, Function = FixedWingMotors.Throttle } };

            // the rows stay while they are the same, and the keyboard where it is
            if (_rows.Count != shown.Count || _rows.Zip(shown, (row, motor) => row.Motor.Name != motor.Name ||
                    row.Motor.Servo != motor.Servo || row.Motor.Function != motor.Function).Any(differs => differs))
            {
                EndAsking();
                _motors = motors;
                _rows.Clear();
                _table.ClearRows();
                foreach (var motor in shown)
                    AddRow(motor);
            }

            foreach (var row in _rows)
                row.Outputs = OutputsFor(row.Motor, functions);
            _none.Visible = _motors.Count == 0;
            _settings.LayOut();
            ShowState();
        }

        // what else each is set to, so moving a motor onto it is a choice made knowingly
        List<DropItem> OutputsFor(FixedWingMotors.Motor motor, Dictionary<int, int> functions)
        {
            var outputs = new List<DropItem> { new DropItem("Not assigned", 0) };
            outputs.AddRange(functions.OrderBy(f => f.Key).Select(f => new DropItem($"Servo {f.Key}", f.Key)
            {
                Detail = f.Key != motor.Servo && f.Value != FixedWingMotors.None ? NameOf(f.Value) : null
            }));
            return outputs;
        }

        void AddRow(FixedWingMotors.Motor motor)
        {
            var row = new Row { Motor = motor };
            _rows.Add(row);
            bool Spins() => _spinning.Any(m => m.Servo == motor.Servo);

            // of two, the one that was spun is the left or the right; of more, the one that turned is picked among them
            ButtonCell Answer(string text, int width, Func<bool> asks, Func<Dictionary<int, int>> writes)
            {
                return new ButtonCell(() => text, () => Turned(writes())) { Width = width, VisibleWhen = () => _asked != null && asks() };
            }

            int half = (SpinWidth + IdentifyWidth) / 2;
            _table.AddRow(
                new ValueCell(() => motor.Name) { Strong = true },
                new ValueCell(() => NameOf(motor.Function)),
                new ChoiceCell(() => row.Outputs, () => motor.Servo, a => MoveTo(motor, (int)a))
                    { FaintWhen = () => motor.Servo == 0, EnabledWhen = () => Idle && _asked == null },
                // its output's ESC, which stays with the output when the motor is moved
                new TickCell(() => MotorReversal.IsReversed(ParamOf, motor.Servo), a => Reverse(motor, a))
                {
                    VisibleWhen = () => motor.Servo > 0 && MotorReversal.Can(ParamOf),
                    EnabledWhen = () => Idle && _asked == null,
                    ToolTipWhen = () => Cell.Description(MotorReversal.Mask, MainV2.comPort.MAV.cs.firmware.ToString())
                },
                new Cell[]
                {
                    // the running one's button stops it
                    new ButtonCell(() => Spins() ? "Stop" : "Spin", () =>
                    {
                        if (Spins())
                            StopTest();
                        else
                            SpinMotor(motor);
                    })
                    {
                        Width = SpinWidth, On = Spins, VisibleWhen = () => _asked == null,
                        EnabledWhen = () => motor.Servo > 0 && (Spins() || Idle)
                    },
                    new ButtonCell(() => "Identify", () => Identify(motor))
                    {
                        Width = IdentifyWidth, VisibleWhen = () => _asked == null && Several, EnabledWhen = () => Idle && motor.Servo > 0,
                        ToolTip = "Wrong motor? Spin it and say which one turned:\nthe outputs are then set to match"
                    },
                    Answer("Left", half, () => _motors.Count == 2 && motor == _asked,
                        () => FixedWingMotors.AssignTwin(motor, _motors.First(m => m != motor), true)),
                    Answer("Right", half, () => _motors.Count == 2 && motor == _asked,
                        () => FixedWingMotors.AssignTwin(motor, _motors.First(m => m != motor), false)),
                    Answer("This One", half * 2, () => _motors.Count > 2, () => motor == _asked
                        ? null
                        : FixedWingMotors.Move(_asked.Servo, _asked.Function, motor.Servo, motor.Function))
                }).Mark = () => motor == _asked || Spins() ? Look.Accent : (Color?)null;
        }

        /// <summary>Shows what can be done now, and says what is going on.</summary>
        void ShowState()
        {
            if (IsDisposed)
                return;

            _table.LayOut();
            _settings.Invalidate();
            _bar.LayOut();
            _status = _testing && _cancel.IsCancellationRequested ? "Stopping, and setting the output back"
                : _asked != null ? AskedText()
                : _spinning.Count > 1 ? "All motors are spinning"
                : _spinning.Count > 0 ? _spinning[0].Name + " is spinning"
                : _testing ? "On to the next motor"
                : _said;
            _bar.RefreshLive();
        }

        string AskedText()
        {
            string spun = $"Servo {_asked.Servo} was spun. ";
            if (_motors.Count > 2)
                return spun + "Which motor turned? Press This One at it, and the outputs are set to match.";

            // both on Throttle: the answer sets them apart
            bool sides = _motors.Any(m => m.Function == FixedWingMotors.ThrottleLeft) &&
                         _motors.Any(m => m.Function == FixedWingMotors.ThrottleRight);
            return spun + "Was it the left or the right motor that turned? " + (sides
                ? "The outputs are then set to match."
                : "The two outputs are then set to Throttle Left and Throttle Right, which also steer by differential thrust.");
        }

        async void MoveTo(FixedWingMotors.Motor motor, int target)
        {
            if (target == motor.Servo || _testing || _writing)
                return;

            Dictionary<int, int> writes;
            if (target == 0)
            {
                writes = new Dictionary<int, int> { [motor.Servo] = FixedWingMotors.None };
            }
            else
            {
                int targetFunction = FunctionOf(target);
                if (targetFunction != FixedWingMotors.None && !FixedWingMotors.IsMotor(targetFunction))
                {
                    string question = motor.Servo > 0
                        ? $"Servo {target} is set to {NameOf(targetFunction)}. Swap it with Servo {motor.Servo} ({NameOf(motor.Function)})?"
                        : $"Servo {target} is set to {NameOf(targetFunction)}. Set it to {NameOf(motor.Function)} instead?";
                    if (CustomMessageBox.Show(question, "Motor Setup", MessageBoxButtons.YesNo) != (int)DialogResult.Yes)
                        return;
                }

                writes = FixedWingMotors.Move(motor.Servo, motor.Function, target, targetFunction);
            }

            _said = null;
            await Write(writes);
            RebuildLater();
        }

        // after what asks for it, which can be of a row it replaces
        void RebuildLater()
        {
            if (IsDisposed || !IsHandleCreated)
                return;

            try
            {
                BeginInvoke((Action)Rebuild);
            }
            catch (InvalidOperationException)
            {
                // closing
            }
        }

        /// <summary>Writes outputs' functions, those that change; false, with the error shown, if one fails.</summary>
        async Task<bool> Write(Dictionary<int, int> writes)
        {
            _writing = true;
            ShowState();
            try
            {
                foreach (var write in writes)
                {
                    string name = $"SERVO{write.Key}_FUNCTION";
                    if (!Param.ContainsKey(name) || (int)Param[name].Value == write.Value)
                        continue;

                    try
                    {
                        if (!await MainV2.comPort.setParamAsync(MainV2.comPort.sysidcurrent,
                                (byte)MainV2.comPort.compidcurrent, name, write.Value).ConfigureAwait(true))
                            throw new Exception("not set");
                    }
                    catch (Exception ex)
                    {
                        CustomMessageBox.Show($"Failed to set {name}: " + ex.Message, Strings.ERROR);
                        return false;
                    }
                }

                return true;
            }
            finally
            {
                _writing = false;
                ShowState();
            }
        }

        void SpinMotor(FixedWingMotors.Motor motor)
        {
            if (motor.Servo > 0 && ConfirmTest())
                StartTest(new List<FixedWingMotors.Motor> { motor }, false);
        }

        // whether the test is of all the motors
        bool _testingAll;

        async void TestAll(bool sequence)
        {
            var motors = _motors.Where(m => m.Servo > 0).ToList();
            if (motors.Count == 0 || !ConfirmTest())
                return;

            _testingAll = true;
            await StartTest(motors, sequence);
            _testingAll = false;
            ShowState();
        }

        /// <summary>Spins a motor and asks which one turned, to set the outputs to match.</summary>
        void Identify(FixedWingMotors.Motor motor)
        {
            if (motor.Servo == 0 || _motors.Count < 2 || !ConfirmTest())
                return;

            _asked = motor;
            _table.SetHeading(TestColumn, "Which one turned?");
            StartTest(new List<FixedWingMotors.Motor> { motor }, false);
        }

        void EndAsking()
        {
            if (_asked == null)
                return;
            _asked = null;
            _table.SetHeading(TestColumn, "Test");
            ShowState();
        }

        void CancelAsking()
        {
            EndAsking();
            StopTest();
        }

        /// <summary>It was answered which motor turned: the functions to write to make it so, or null.</summary>
        async void Turned(Dictionary<int, int> writes)
        {
            EndAsking();
            // stopped and set back before the answer is written, or setting it back would undo the answer
            StopTest();
            await _test;

            if (writes != null && !IsDisposed)
            {
                await Write(writes);
                RebuildLater();
            }
        }

        bool ConfirmTest()
        {
            if (MainV2.comPort.MAV.cs.armed)
            {
                CustomMessageBox.Show("Disarm the vehicle to test its motors.", "Motor Setup");
                return false;
            }

            if (_warned)
                return true;

            var answer = CustomMessageBox.Show(
                "ArduPlane has no motor test for a plane's motors, so this page spins one itself: it sets the motor's " +
                "output to no function, drives the output, and sets the function back when the test ends.\n\n" +
                "Remove the propellers. If the link drops during a test, the motor keeps running until the vehicle is " +
                "powered off, or the link is back and this page is opened again to set the output back.",
                "Motor Setup", MessageBoxButtons.OKCancel);
            if (answer != (int)DialogResult.OK)
                return false;

            _warned = true;
            return true;
        }

        Task StartTest(List<FixedWingMotors.Motor> motors, bool sequence)
        {
            Tracking.AddFeature("motor_test", new Dictionary<string, object> {{"fixed_wing", true}});
            var cancel = new CancellationTokenSource();
            _cancel = cancel;
            _testing = true;
            _sequence = sequence;
            _said = null;
            ShowState();
            return _test = RunTest(motors, sequence, _throttle, _duration, cancel.Token);
        }

        void StopTest()
        {
            try
            {
                _cancel?.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }

            ShowState();
        }

        async Task RunTest(List<FixedWingMotors.Motor> motors, bool sequence, int percent, int seconds,
            CancellationToken token)
        {
            try
            {
                if (!sequence)
                {
                    await Spin(motors, percent, seconds, token);
                    return;
                }

                foreach (var motor in motors)
                {
                    if (token.IsCancellationRequested)
                        break;
                    await Spin(new List<FixedWingMotors.Motor> { motor }, percent, seconds, token);
                    try
                    {
                        await Task.Delay(SequenceGapMs, token);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                }
            }
            finally
            {
                _testing = false;
                ShowState();
                // the outputs as they are now
                RebuildLater();
            }
        }

        /// <summary>
        /// Spins motors together for the test's time, or until it is stopped: borrows their outputs, holds them at zero
        /// throttle, drives them, then sets them back.
        /// </summary>
        async Task Spin(List<FixedWingMotors.Motor> motors, int percent, int seconds, CancellationToken token)
        {
            uint sysid = MainV2.comPort.sysidcurrent;
            byte compid = (byte)MainV2.comPort.compidcurrent;
            string error = null;
            _spinning = motors;
            ShowState();
            try
            {
                foreach (var motor in motors)
                {
                    // kept before the output is borrowed, so it is set back even if borrowing it is cut short
                    _borrowed[motor.Servo] = motor.Function;
                    SaveBorrowed(sysid);
                    await SetFunction(sysid, compid, motor.Servo, FixedWingMotors.None);
                }

                foreach (var motor in motors)
                    await DriveOutput(sysid, compid, motor.Servo, ZeroPwm(motor.Servo), true);
                await Task.Delay(ZeroThrottleMs, token);

                foreach (var motor in motors)
                    await DriveOutput(sysid, compid, motor.Servo, Pwm(motor.Servo, percent), true);
                await Task.Delay(seconds * 1000, token);
            }
            catch (OperationCanceledException)
            {
                // stopped
            }
            catch (Exception ex)
            {
                error = ex.Message;
            }
            finally
            {
                await SetBack(sysid, compid);
                _spinning = new List<FixedWingMotors.Motor>();
                ShowState();
            }

            // shown once the outputs are set back, not while a motor may still turn
            if (error != null)
                CustomMessageBox.Show("Motor test failed: " + error, Strings.ERROR);
        }

        /// <summary>Stops the borrowed outputs and sets their functions back; those that fail stay kept, to set back later.</summary>
        async Task SetBack(uint sysid, byte compid)
        {
            var failed = new List<string>();
            foreach (var borrowed in _borrowed.ToList())
            {
                try
                {
                    // zero throttle first, in case the function doesn't go back
                    await DriveOutput(sysid, compid, borrowed.Key, ZeroPwm(borrowed.Key), false);
                }
                catch
                {
                    // refused once the output has its function again
                }

                try
                {
                    await SetFunction(sysid, compid, borrowed.Key, borrowed.Value);
                    _borrowed.Remove(borrowed.Key);
                }
                catch
                {
                    failed.Add($"SERVO{borrowed.Key}_FUNCTION");
                }
            }

            SaveBorrowed(sysid);
            if (failed.Count > 0)
                CustomMessageBox.Show(
                    $"Couldn't set {string.Join(", ", failed)} back after the motor test. The output has no function, " +
                    "so the motor won't run in flight: reconnect and open Motor Setup to set it back.", Strings.ERROR);
        }

        /// <summary>Sets back outputs a test left borrowed on this vehicle, those still with no function.</summary>
        async void SetBackLeftOver()
        {
            uint sysid;
            Dictionary<int, int> functions;
            if (_testing || _borrowed.Count > 0 ||
                !FixedWingMotors.ParseBorrowed(Settings.Instance[BorrowedSetting], out sysid, out functions) ||
                sysid != MainV2.comPort.sysidcurrent)
                return;

            // one given a function since was set up by hand, and is left as it is
            foreach (var function in functions)
                if (FunctionOf(function.Key) == FixedWingMotors.None)
                    _borrowed[function.Key] = function.Value;

            _writing = true;
            ShowState();
            try
            {
                await SetBack(sysid, (byte)MainV2.comPort.compidcurrent);
            }
            finally
            {
                _writing = false;
            }

            Rebuild();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            return KeyboardShortcuts.Handle(this, ref msg, keyData) || base.ProcessCmdKey(ref msg, keyData);
        }

        // not from a field being typed in, or a question, while nothing turns
        [KeyboardShortcut(Keys.Escape, "Stop all motors")]
        bool StopByKey()
        {
            if (_testing)
                StopTest();
            else if (_asked == null)
                return false;
            else
                EndAsking();
            return true;
        }

        void SaveBorrowed(uint sysid)
        {
            if (_borrowed.Count > 0)
                Settings.Instance[BorrowedSetting] = FixedWingMotors.FormatBorrowed(sysid, _borrowed);
            else
                Settings.Instance.Remove(BorrowedSetting);

            try
            {
                Settings.Instance.Save();
            }
            catch
            {
                // kept in memory still
            }
        }

        static async Task SetFunction(uint sysid, byte compid, int servo, int function)
        {
            string name = $"SERVO{servo}_FUNCTION";
            if (!await MainV2.comPort.setParamAsync(sysid, compid, name, function).ConfigureAwait(true))
                throw new Exception($"{name} is not on the vehicle");
        }

        static double? ParamOf(string name)
        {
            return Param.ContainsKey(name) ? Param[name].Value : (double?)null;
        }

        /// <summary>
        /// Has the autopilot tell a motor's ESC to turn it the other way, or stop telling it, from when it next starts
        /// (<see cref="MotorReversal"/>).
        /// </summary>
        async void Reverse(FixedWingMotors.Motor motor, bool reversed)
        {
            int servo = motor.Servo;
            if (!Idle || servo <= 0 || MotorReversal.IsReversed(ParamOf, servo) == reversed)
                return;
            // a plane's motors are on DShot only by the BLHeli mask
            if (reversed && !MotorReversal.OnDShot(ParamOf, servo, false, false))
            {
                CustomMessageBox.Show($"Servo {servo} isn't set to DShot, so its ESC can't be told to turn the motor the other way. " +
                                      "Swap two of the motor's three wires instead.", "Motor Setup");
                return;
            }

            uint sysid = MainV2.comPort.sysidcurrent;
            byte compid = (byte)MainV2.comPort.compidcurrent;
            string setting = null;
            async Task Set(string name, double value)
            {
                setting = name;
                if (!await MainV2.comPort.setParamAsync(sysid, compid, name, value).ConfigureAwait(true))
                    throw new Exception("not set");
            }

            bool commands = MotorReversal.CommandsAreOn(ParamOf);
            _writing = true;
            _said = null;
            ShowState();
            try
            {
                // without which none is sent
                if (reversed && !commands)
                    await Set(MotorReversal.Commands, MotorReversal.CommandsOn);
                await Set(MotorReversal.Mask, MotorReversal.With(ParamOf(MotorReversal.Mask) ?? 0, servo, reversed));
                _reboot.Visible = true;
                Tracking.AddFeature("motor_reverse",
                    new Dictionary<string, object> {{"reversed", reversed}, {"fixed_wing", true}});
                _said = reversed
                    ? $"{motor.Name} turns the other way once the vehicle is rebooted."
                    : $"{motor.Name} turns its own way again once the vehicle is rebooted and its battery unplugged and plugged back in.";
            }
            catch (Exception ex)
            {
                CustomMessageBox.Show($"Failed to set {setting}: " + ex.Message, Strings.ERROR);
            }
            finally
            {
                _writing = false;
                ShowState();
            }
        }

        // the output driven to a pulse; when asked to, refused is an error
        static async Task DriveOutput(uint sysid, byte compid, int servo, int pwm, bool acknowledged)
        {
            bool accepted = await MainV2.comPort.doCommandAsync(sysid, compid, MAVLink.MAV_CMD.DO_SET_SERVO, servo, pwm,
                0, 0, 0, 0, 0, acknowledged).ConfigureAwait(true);
            if (acknowledged && !accepted)
                throw new Exception($"the autopilot refused to drive Servo {servo}");
        }

        static int Pwm(int servo, double percent)
        {
            return FixedWingMotors.Pwm(ParamInt($"SERVO{servo}_MIN", 1100), ParamInt($"SERVO{servo}_MAX", 1900),
                ParamInt($"SERVO{servo}_REVERSED", 0) != 0, percent);
        }

        static int ZeroPwm(int servo)
        {
            return Pwm(servo, 0);
        }

        static int ParamInt(string name, int fallback)
        {
            return Param.ContainsKey(name) ? (int)Param[name].Value : fallback;
        }
    }
}
