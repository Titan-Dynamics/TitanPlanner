using MissionPlanner.Controls;
using MissionPlanner.Utilities;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    /// <summary>
    /// Setup's Servo Output page: each output's position now, whether it is reversed, its function and range, and buttons to
    /// test it, in a table. What is changed is written to the vehicle in the background.
    /// </summary>
    public class ConfigRadioOutput : MyUserControl, IActivate, IDeactivate
    {
        // a number is written once it has been left alone for this long, as while its slider is dragged
        private const int EditDelayMs = 250;
        private const int TestWidth = 54;

        private readonly SettingsTable _table = new SettingsTable();
        private readonly List<ServoRow> _rows = new List<ServoRow>();
        private readonly Timer _timer = new Timer {Interval = 100};
        private List<DropItem> _functions = new List<DropItem>();
        // the parameters being written: what their rows have is on its way to the vehicle
        private readonly Dictionary<string, int> _writing = new Dictionary<string, int>();

        public ConfigRadioOutput()
        {
            Name = "ConfigRadioOutput";
            Size = new System.Drawing.Size(1076, 537);

            // a page as Motor Setup's: what it is for, over the table in a card as wide as its columns need, which scrolls sideways
            // where the page is narrower
            _table.AddColumn("#", 48, 0, TextFormatFlags.HorizontalCenter).AddColumn("Position", 120, 22)
                .AddColumn("Reverse", 72, 0, TextFormatFlags.HorizontalCenter).AddColumn("Function", 150, 26)
                .AddColumn("Min", 84, 0, TextFormatFlags.Right).AddColumn("", 150, 52).AddColumn("Trim", 84, 0, TextFormatFlags.Right)
                .AddColumn("Max", 92, 0, TextFormatFlags.Right).AddColumn("Equidistant", 118).AddColumn("Test", 4 * TestWidth + 8);
            var page = new CardPage("Servo Output", "What each of the autopilot's outputs drives, and how far it moves. The buttons at " +
                                                    "the right move an output to test it.");
            page.Add(new CardFrame(_table, 0, ""), 20);
            page.LeastWidth = page.MostWidth = _table.LeastWidth + 32;
            Controls.Add(page);
            _timer.Tick += timer1_Tick;

            // the output is set back after the page is gone
            Disposed += (sender, e) =>
            {
                _timer.Dispose();
                _ = StopTest();
            };

            ReadRows();
        }

        /// <summary>The outputs as the vehicle has them: 16, or 32 where that is enabled.</summary>
        private void ReadRows()
        {
            int count = Param.ContainsKey("SERVO_32_ENABLE") && Param["SERVO_32_ENABLE"].Value > 0 ? 32 : 16;
            if (_rows.Count != count)
            {
                _functions = ParameterMetaDataRepository.GetParameterOptionsInt("SERVO1_FUNCTION", MainV2.comPort.MAV.cs.firmware.ToString())
                    .Select(a => new DropItem(a.Value, a.Key)).ToList();
                _rows.Clear();
                _rows.AddRange(Enumerable.Range(1, count).Select(a => new ServoRow {Servo = a}));
                _table.ClearRows();
                foreach (var row in _rows)
                    AddRow(row);
                _table.Height = _table.FullHeight;
            }

            foreach (var row in _rows)
                Read(row);
            UpdateTestButtons();
        }

        private void AddRow(ServoRow row)
        {
            const int step = 10;
            NumberCell Pulse(Func<int> get, Action<int> set, Func<bool> when)
            {
                return new NumberCell(() => get(), a => set((int) a), () => ServoRow.Least, () => ServoRow.Most, step) {EnabledWhen = when};
            }

            // moved on its own, trim is no longer in the middle
            void SetTrim(double to)
            {
                row.Trim = (int) to;
                row.Offset = null;
                Write(row, "TRIM", row.Trim, EditDelayMs);
            }

            void WriteRange()
            {
                Write(row, "MIN", row.Min, EditDelayMs);
                Write(row, "MAX", row.Max, EditDelayMs);
            }

            // the running one's button stops it
            var test = new[] {ServoTest.Min, ServoTest.Trim, ServoTest.Max, ServoTest.Sweep}.Select(a => (Cell) new ButtonCell(
                () => row.Testing == a ? "Stop" : a.ToString(), () => Test(row, a))
            {
                Width = TestWidth, EnabledWhen = () => row.CanTest, On = () => row.Testing == a,
                ToolTipWhen = () => IsMotorFunction(row.Function) ? "Motors are tested on Motor Setup" : null
            }).ToArray();

            _table.AddRow(
                new ValueCell(() => row.Servo.ToString()) {Dim = true, Middle = true},
                Cell.Bar(() => row.Position, ServoRow.Least, ServoRow.Most, () => row.Position.ToString()),
                new TickCell(() => row.Reversed, a =>
                {
                    row.Reversed = a;
                    Write(row, "REVERSED", a ? 1 : 0);
                }) {EnabledWhen = () => row.HasReversed},
                new ChoiceCell(() => _functions, () => row.Function, a =>
                {
                    row.Function = (int) a;
                    Write(row, "FUNCTION", row.Function);
                    UpdateTestButtons();
                }) {Strong = true, FaintWhen = () => row.Function == 0, EnabledWhen = () => row.HasFunction && !row.FunctionHeld},
                Pulse(() => row.Min, a => Write(row, "MIN", row.Min = a, EditDelayMs), () => row.HasMin && row.Offset == null),
                new SliderCell(() => row.Trim, SetTrim, () => ServoRow.Least, () => ServoRow.Most)
                    {Grain = step, Ticks = 5, Range = () => (row.Min, row.Max), EnabledWhen = () => row.HasTrim},
                Pulse(() => row.Trim, a => SetTrim(a), () => row.HasTrim),
                Pulse(() => row.Max, a => Write(row, "MAX", row.Max = a, EditDelayMs), () => row.HasMax && row.Offset == null),
                new Cell[]
                {
                    new TickCell(() => row.Offset != null, a =>
                    {
                        if (a)
                            row.Center();
                        else
                            row.Offset = null;
                        // let go of, min and max stay where they are
                        if (a)
                            WriteRange();
                    })
                    {
                        ToolTip = "Keep Min and Max the same distance from Trim",
                        // with trim at an end there is no room on one side of it
                        EnabledWhen = () => row.HasMin && row.HasTrim && row.HasMax && (row.Offset != null || row.MostOffset > 0)
                    },
                    new NumberCell(() => row.Offset ?? 0, a =>
                    {
                        row.Spread((int) a);
                        WriteRange();
                    }, () => 0, () => row.MostOffset, step) {VisibleWhen = () => row.Offset != null}
                },
                test);
        }

        private async void Test(ServoRow row, ServoTest mode)
        {
            if (_testRow == row && _testMode == mode)
                await StopTest();
            else
                StartTest(row, mode);
        }

        private static string NameOf(ServoRow row, string setting)
        {
            return "SERVO" + row.Servo + "_" + setting;
        }

        private void Read(ServoRow row)
        {
            bool Has(string setting, ref int value)
            {
                var name = NameOf(row, setting);
                var param = Param[name];
                if (param == null)
                    return false;

                if (!_writing.ContainsKey(name))
                    value = (int) Math.Round(param.Value);
                return true;
            }

            int reversed = row.Reversed ? 1 : 0;
            row.HasReversed = Has("REVERSED", ref reversed);
            row.Reversed = reversed == 1;
            // the vehicle has none for the output while it is borrowed for a test
            if (_borrowedFunction == null)
                row.HasFunction = Has("FUNCTION", ref row.Function);

            var was = (row.HasTrim, row.Min, row.Trim, row.Max);
            row.HasMin = Has("MIN", ref row.Min);
            row.HasTrim = Has("TRIM", ref row.Trim);
            row.HasMax = Has("MAX", ref row.Max);
            // as the user left it while they are as they were: Equidistant can be off for ones that are
            if (was.Equals((row.HasTrim, row.Min, row.Trim, row.Max)))
                return;
            row.Offset = null;
            if (row.HasMin && row.HasTrim && row.HasMax)
                row.FindOffset();
        }

        private void Write(ServoRow row, string setting, int value, int delayMs = 0)
        {
            var name = NameOf(row, setting);
            if (MainV2.comPort?.BaseStream == null || !MainV2.comPort.BaseStream.IsOpen || !Param.ContainsKey(name))
            {
                // it can't be changed now
                Read(row);
                return;
            }

            _writing.TryGetValue(name, out int writes);
            _writing[name] = writes + 1;
            ParamWriteQueue.Write(name, value, ok =>
            {
                if (--_writing[name] > 0)
                    return;

                _writing.Remove(name);
                if (IsDisposed)
                    return;
                // what the vehicle has now, which is what it had if it didn't take this
                Read(row);
                UpdateTestButtons();
            }, delayMs);
        }

        // Output test. DO_SET_SERVO only drives an output with no function, so a test borrows the output as the fixed-wing
        // Motor Setup does: its function is set to none for the test and set back after. The borrowed output is kept in
        // the settings until it is set back, so one left borrowed (the app closing, the link dropping) is set back the
        // next time the page opens on that vehicle. One output is tested at a time.

        private const string BorrowedSetting = "ServoOutputTest_Borrowed";
        // a sweep goes once from trim to max, to min and back to trim in this time, a step at a time, and stops
        private const int SweepPeriodMs = 4000;
        // min, trim and max are held this long, then the test stops
        private const int HoldMs = 3000;
        private const int TestStepMs = 50;
        // a held pulse is sent again this often, in case one is lost
        private const int ResendMs = 1000;

        // the row under test, its mode, and the function to set back (null when the output had none)
        private ServoRow _testRow;
        private ServoTest _testMode;
        private int? _borrowedFunction;
        private uint _borrowedSysid;
        private CancellationTokenSource _testCancel;
        private Task _testTask = Task.CompletedTask;
        // borrowing or setting back
        private bool _testBusy;

        private static MAVLink.MAVLinkParamList Param => MainV2.comPort.MAV.param;

        /// <summary>Outputs that run a motor or rotor: these are tested on Motor Setup, not here.</summary>
        private static bool IsMotorFunction(int function)
        {
            return function == 70 || function == 73 || function == 74 || // throttle, throttle left, throttle right
                   function == 81 || // boost throttle
                   function == 31 || function == 32 || // heli rotor and tail rotor speed
                   (function >= 33 && function <= 40) || // motor 1 to 8
                   (function >= 82 && function <= 85) || // motor 9 to 12
                   (function >= 160 && function <= 179); // motor 13 to 32
        }

        private void UpdateTestButtons()
        {
            foreach (var row in _rows)
            {
                bool testing = _testRow == row;
                row.CanTest = !_testBusy && row.HasFunction && (testing || !IsMotorFunction(row.Function));
                row.Testing = testing ? _testMode : (ServoTest?) null;
                // its function stays as it was set while the output is borrowed
                row.FunctionHeld = testing;
            }

            _table.LayOut();
        }

        private async void StartTest(ServoRow row, ServoTest mode)
        {
            if (row == null || _testBusy)
                return;

            // the same output: only the mode changes, and the loop sends the new pulse
            if (_testRow == row)
            {
                _testMode = mode;
                UpdateTestButtons();
                return;
            }

            await StopTest();

            if (MainV2.comPort?.BaseStream == null || !MainV2.comPort.BaseStream.IsOpen)
                return;

            if (MainV2.comPort.MAV.cs.armed)
            {
                CustomMessageBox.Show("Disarm the vehicle to test its outputs.", "Servo Output");
                return;
            }

            uint sysid = MainV2.comPort.sysidcurrent;
            byte compid = (byte)MainV2.comPort.compidcurrent;
            int function = row.Function;

            _testBusy = true;
            UpdateTestButtons();
            try
            {
                if (function != 0)
                {
                    // kept before the output is borrowed, so it is set back even if borrowing is cut short
                    _borrowedFunction = function;
                    _borrowedSysid = sysid;
                    SaveBorrowed(row.Servo);
                    await SetFunction(sysid, compid, row.Servo, 0);
                }
            }
            catch (Exception ex)
            {
                _testBusy = false;
                _testRow = row;
                await SetBack(sysid, compid);
                _testRow = null;
                UpdateTestButtons();
                CustomMessageBox.Show("Output test failed: " + ex.Message, Strings.ERROR);
                return;
            }
            finally
            {
                _testBusy = false;
            }

            _testRow = row;
            _testMode = mode;
            _testCancel = new CancellationTokenSource();
            UpdateTestButtons();
            // not if the page was left while the output was being borrowed
            if (_timer.Enabled)
                _testTask = RunTest(row, sysid, compid, _testCancel.Token);
            else
                await StopTest();
        }

        /// <summary>Drives the output until the test is stopped: the pulse its mode asks for, sent when it changes.</summary>
        private async Task RunTest(ServoRow row, uint sysid, byte compid, CancellationToken token)
        {
            int sent = -1;
            var sentAt = DateTime.MinValue;
            var start = DateTime.Now;
            var mode = _testMode;
            bool first = true;
            try
            {
                while (!token.IsCancellationRequested)
                {
                    if (MainV2.comPort.MAV.cs.armed || !MainV2.comPort.BaseStream.IsOpen)
                        break;

                    // another button on the row starts its test over
                    if (_testMode != mode)
                    {
                        mode = _testMode;
                        start = DateTime.Now;
                    }

                    double elapsed = (DateTime.Now - start).TotalMilliseconds;
                    if (elapsed >= (mode == ServoTest.Sweep ? SweepPeriodMs : HoldMs))
                        break;

                    int pwm = TestPwm(row, elapsed);
                    // a held value edited during the hold is held its full time again
                    if (mode != ServoTest.Sweep && sent >= 0 && pwm != sent)
                        start = DateTime.Now;
                    if (pwm != sent || (DateTime.Now - sentAt).TotalMilliseconds >= ResendMs)
                    {
                        // the first is acknowledged, to find out the autopilot takes it
                        bool accepted = await MainV2.comPort.doCommandAsync(sysid, compid, MAVLink.MAV_CMD.DO_SET_SERVO,
                            row.Servo, pwm, 0, 0, 0, 0, 0, first).ConfigureAwait(true);
                        if (first && !accepted)
                            throw new Exception($"the autopilot refused to drive Servo {row.Servo}");
                        first = false;
                        sent = pwm;
                        sentAt = DateTime.Now;
                    }

                    await Task.Delay(TestStepMs, token).ConfigureAwait(true);
                }
            }
            catch (OperationCanceledException)
            {
                // stopped
            }
            catch (Exception ex)
            {
                if (!token.IsCancellationRequested && !IsDisposed)
                    BeginInvoke((Action)(() => CustomMessageBox.Show("Output test failed: " + ex.Message, Strings.ERROR)));
            }

            // stopped from here (armed, link lost, refused): set the output back
            if (!token.IsCancellationRequested && _testRow == row)
                _ = StopTest();
        }

        private int TestPwm(ServoRow row, double elapsedMs)
        {
            int min = row.Min, trim = row.Trim, max = row.Max;
            switch (_testMode)
            {
                case ServoTest.Min:
                    return min;
                case ServoTest.Max:
                    return max;
                case ServoTest.Trim:
                    return trim;
                default:
                    // a triangle, starting at trim on its way to max
                    double phase = (elapsedMs / SweepPeriodMs + (trim - min) / 2.0 / Math.Max(1, max - min)) % 1.0;
                    double position = phase < 0.5 ? phase * 2 : 2 - phase * 2;
                    return (int)Math.Round(min + (max - min) * position);
            }
        }

        /// <summary>Stops the test, if one runs, and sets the output's function back.</summary>
        private async Task StopTest()
        {
            var row = _testRow;
            if (row == null || _testBusy)
                return;

            _testBusy = true;
            UpdateTestButtons();
            try
            {
                try
                {
                    _testCancel?.Cancel();
                }
                catch (ObjectDisposedException)
                {
                }

                try
                {
                    await _testTask.ConfigureAwait(true);
                }
                catch
                {
                    // reported by the test
                }

                _testCancel?.Dispose();
                _testCancel = null;
                await SetBack(_borrowedSysid, (byte)MainV2.comPort.compidcurrent);
            }
            finally
            {
                _testBusy = false;
                _testRow = null;
                if (!IsDisposed)
                    UpdateTestButtons();
            }
        }

        /// <summary>Sets the borrowed output's function back; if that fails it stays kept, to set back later.</summary>
        private async Task SetBack(uint sysid, byte compid)
        {
            var row = _testRow;
            if (row == null || _borrowedFunction == null)
                return;

            var name = $"SERVO{row.Servo}_FUNCTION";
            try
            {
                await SetFunction(sysid, compid, row.Servo, _borrowedFunction.Value);
                _borrowedFunction = null;
                SaveBorrowed(row.Servo);
            }
            catch
            {
                CustomMessageBox.Show(
                    $"Couldn't set {name} back after the output test. The output has no function, so it won't move " +
                    "in flight: reconnect and open Servo Output to set it back.", Strings.ERROR);
            }
        }

        /// <summary>Sets back an output a test left borrowed on this vehicle, if it still has no function.</summary>
        private async void SetBackLeftOver()
        {
            if (_testRow != null || _testBusy ||
                !FixedWingMotors.ParseBorrowed(Settings.Instance[BorrowedSetting], out var sysid, out var functions) ||
                sysid != MainV2.comPort.sysidcurrent)
                return;

            foreach (var function in functions)
            {
                var name = $"SERVO{function.Key}_FUNCTION";
                // one given a function since was set up by hand, and is left as it is
                if (!Param.ContainsKey(name) || (int)Math.Round(Param[name].Value) != 0)
                {
                    Settings.Instance.Remove(BorrowedSetting);
                    continue;
                }

                var row = _rows.FirstOrDefault(r => r.Servo == function.Key);
                if (row == null)
                    continue;

                _testRow = row;
                _borrowedFunction = function.Value;
                _borrowedSysid = sysid;
                _testBusy = true;
                UpdateTestButtons();
                try
                {
                    await SetBack(sysid, (byte)MainV2.comPort.compidcurrent);
                    if (_borrowedFunction == null)
                        Read(row);
                }
                finally
                {
                    _testBusy = false;
                    _testRow = null;
                    UpdateTestButtons();
                }
            }
        }

        private void SaveBorrowed(int servo)
        {
            if (_borrowedFunction != null)
                Settings.Instance[BorrowedSetting] = FixedWingMotors.FormatBorrowed(_borrowedSysid,
                    new Dictionary<int, int> { [servo] = _borrowedFunction.Value });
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

        private static async Task SetFunction(uint sysid, byte compid, int servo, int function)
        {
            var name = $"SERVO{servo}_FUNCTION";
            if (!await MainV2.comPort.setParamAsync(sysid, compid, name, function).ConfigureAwait(true))
                throw new Exception($"{name} is not on the vehicle");
        }

        public void Activate()
        {
            // what was changed elsewhere since it was last open
            ReadRows();
            _timer.Start();
            if (MainV2.comPort?.BaseStream != null && MainV2.comPort.BaseStream.IsOpen)
                SetBackLeftOver();
        }

        public void Deactivate()
        {
            _timer.Stop();
            ParamWriteQueue.Flush();
            // a test running is stopped and its output set back, which goes on after the page is left
            _ = StopTest();
        }

        private void timer1_Tick(object sender, EventArgs e)
        {
            var cs = MainV2.comPort.MAV.cs;
            cs.UpdateCurrentSettings(null);
            foreach (var row in _rows)
                row.Position = (int) (StatusValues.Read(cs, "ch" + row.Servo + "out") ?? 0);
            _table.RefreshLive();
        }
    }
}
