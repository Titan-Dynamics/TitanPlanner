using MissionPlanner.Controls;
using MissionPlanner.Utilities;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    public partial class ConfigRadioOutput : MyUserControl, IActivate, IDeactivate
    {
        // PWM range the min/trim/max boxes and trim slider allow
        private const int ServoMin = 500;
        private const int ServoMax = 2500;

        public ConfigRadioOutput()
        {
            InitializeComponent();

            // the Test column, after Equidistant
            tableLayoutPanel1.ColumnCount = TestColumn + 1;
            tableLayoutPanel1.ColumnStyles.Add(new ColumnStyle());
            tableLayoutPanel1.Controls.Add(new Label { Text = "Test", AutoSize = true }, TestColumn, 0);

            // the output is set back after the page is gone
            Disposed += (sender, e) => _ = StopTest();

            bindingSource1.DataSource = typeof(CurrentState);

            var num_servos = 16;

            // See if 32 servo support is enabled
            if (MainV2.comPort.MAV.param.ContainsKey("SERVO_32_ENABLE") &&
                    (MainV2.comPort.MAV.param["SERVO_32_ENABLE"].Value > 0))
            {
                num_servos = 32;
            }

            SuspendLayout();
            foreach (var i in Enumerable.Range(1, num_servos))
            {
                setup(i);
            }

            ResumeLayout(true);
        }

        private void setup(int servono)
        {
            var servo = String.Format("SERVO{0}", servono);
            var initializing = true;
            var applyingEquidistant = false;
            var syncingTrimSlider = false;

            const int controlHeight = 25;
            var horizontalMargin = new System.Windows.Forms.Padding(2, 0, 2, 0);

            var label = new Label()
            {
                Text = servono.ToString(),
                AutoSize = false,
                Height = controlHeight,
                Width = 20,
                TextAlign = System.Drawing.ContentAlignment.MiddleCenter,
                Anchor = AnchorStyles.None,
                Margin = horizontalMargin
            };
            var bAR1 = new HorizontalProgressBar2()
            {
                Minimum = 500,
                Maximum = 2500,
                Value = 1500,
                DrawLabel = true,
                Name = "BAR" + servono,
                Height = controlHeight,
                Width = 200,
                Anchor = AnchorStyles.None,
                Margin = horizontalMargin
            };
            var rev1 = new MissionPlanner.Controls.MavlinkCheckBox()
            {
                WriteInBackground = true,
                Enabled = false,
                AutoSize = false,
                Height = controlHeight,
                Width = 20,
                Anchor = AnchorStyles.None,
                Margin = horizontalMargin,
                CheckAlign = System.Drawing.ContentAlignment.MiddleCenter
            };
            var func1 = new MavlinkComboBox()
            {
                WriteInBackground = true,
                Enabled = false,
                DropDownStyle = ComboBoxStyle.DropDownList,
                Width = 160,
                Height = controlHeight,
                Anchor = AnchorStyles.None,
                Margin = horizontalMargin
            };
            var min1 = new MavlinkNumericUpDown()
            {
                WriteInBackground = true,
                Minimum = 500,
                Maximum = 2500,
                Value = 1500,
                Enabled = false,
                Width = 50,
                Height = controlHeight,
                Anchor = AnchorStyles.None,
                Margin = horizontalMargin
            };
            var trimSlider = new TrackBar()
            {
                Minimum = 500,
                Maximum = 2500,
                Value = 1500,
                Width = 420,
                Height = controlHeight,
                AutoSize = false,
                TickFrequency = 100,
                SmallChange = 10,
                LargeChange = 10,
                Enabled = false,
                Anchor = AnchorStyles.None,
                Margin = horizontalMargin
            };
            var trim1 = new MavlinkNumericUpDown()
            {
                WriteInBackground = true,
                Minimum = 500,
                Maximum = 2500,
                Value = 1500,
                Enabled = false,
                Width = 50,
                Height = controlHeight,
                Anchor = AnchorStyles.None,
                Margin = horizontalMargin
            };
            var max1 = new MavlinkNumericUpDown()
            {
                WriteInBackground = true,
                Minimum = 500,
                Maximum = 2500,
                Value = 1500,
                Enabled = false,
                Width = 50,
                Height = controlHeight,
                Anchor = AnchorStyles.None,
                Margin = horizontalMargin
            };
            var minMaxFromTrim1 = new NumericUpDown()
            {
                Minimum = 0,
                Maximum = 1000,
                Value = 0,
                Width = 50,
                Height = controlHeight,
                Visible = false,
                Increment = 10
            };
            var equidistantCheck = new CheckBox()
            {
                Text = "",
                AutoSize = false,
                Height = controlHeight,
                Width = 20,
                Anchor = AnchorStyles.None,
                Margin = new System.Windows.Forms.Padding(8, 0, 0, 0)
            };
            var equidistantPanel = new FlowLayoutPanel()
            {
                AutoSize = false,
                Height = controlHeight,
                Width = 80,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Anchor = AnchorStyles.None,
                Margin = horizontalMargin
            };
            equidistantPanel.Controls.Add(equidistantCheck);
            equidistantPanel.Controls.Add(minMaxFromTrim1);
            var test1 = new FlowLayoutPanel()
            {
                AutoSize = true,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Anchor = AnchorStyles.None,
                Margin = horizontalMargin
            };
            var testButtons = new Dictionary<TestMode, MyButton>();
            foreach (TestMode mode in Enum.GetValues(typeof(TestMode)))
            {
                var button = new MyButton()
                {
                    Text = mode.ToString(),
                    Width = 46,
                    Height = controlHeight - 2,
                    Margin = new System.Windows.Forms.Padding(1, 0, 1, 0)
                };
                testButtons[mode] = button;
                test1.Controls.Add(button);
            }

            this.tableLayoutPanel1.Controls.Add(label, 0, servono);
            this.tableLayoutPanel1.Controls.Add(bAR1, 1, servono);
            this.tableLayoutPanel1.Controls.Add(rev1, 2, servono);
            this.tableLayoutPanel1.Controls.Add(func1, 3, servono);
            this.tableLayoutPanel1.Controls.Add(min1, 4, servono);
            this.tableLayoutPanel1.Controls.Add(trimSlider, 5, servono);
            this.tableLayoutPanel1.Controls.Add(trim1, 6, servono);
            this.tableLayoutPanel1.Controls.Add(max1, 7, servono);
            this.tableLayoutPanel1.Controls.Add(equidistantPanel, 8, servono);
            this.tableLayoutPanel1.Controls.Add(test1, TestColumn, servono);

            bAR1.DataBindings.Add("Value", bindingSource1, "ch" + servono + "out");
            rev1.setup(1, 0, servo + "_REVERSED", MainV2.comPort.MAV.param);
            func1.setup(ParameterMetaDataRepository.GetParameterOptionsInt(servo + "_FUNCTION",
                    MainV2.comPort.MAV.cs.firmware.ToString()), servo + "_FUNCTION", MainV2.comPort.MAV.param);
            min1.setup(ServoMin, ServoMax, 1, 1, servo + "_MIN", MainV2.comPort.MAV.param);
            trim1.setup(ServoMin, ServoMax, 1, 1, servo + "_TRIM", MainV2.comPort.MAV.param);
            max1.setup(ServoMin, ServoMax, 1, 1, servo + "_MAX", MainV2.comPort.MAV.param);
            // range and step like the trim slider; set after setup, which takes them from the param metadata
            foreach (var pwm in new[] { min1, trim1, max1 })
            {
                pwm.Minimum = Math.Min(ServoMin, pwm.Value);
                pwm.Maximum = Math.Max(ServoMax, pwm.Value);
                pwm.Increment = 10;
            }

            var row = new TestRow { Servo = servono, Function = func1, Min = min1, Trim = trim1, Max = max1, Buttons = testButtons };
            _testRows.Add(row);
            foreach (var testButton in testButtons)
            {
                var mode = testButton.Key;
                // the running mode's button stops the test
                testButton.Value.Click += async (sender, e) =>
                {
                    if (_testRow == row && _testMode == mode)
                        await StopTest();
                    else
                        StartTest(row, mode);
                };
            }
            func1.SelectedIndexChanged += (sender, e) => UpdateTestButtons();
            UpdateTestButton(row);

            // Enable slider if trim parameter exists
            if (MainV2.comPort.MAV.param.ContainsKey(servo + "_TRIM"))
            {
                trimSlider.Enabled = true;
            }

            equidistantCheck.CheckedChanged += (sender, e) =>
            {
                if (initializing)
                    return;

                var checkedState = equidistantCheck.Checked;
                min1.Enabled = !checkedState;
                max1.Enabled = !checkedState;
                minMaxFromTrim1.Visible = checkedState;

                if (checkedState)
                {
                    applyingEquidistant = true;
                    ApplyEquidistantRange(servo, trim1, min1, max1, minMaxFromTrim1);
                    applyingEquidistant = false;
                }
            };

            // Add event handler for min/max from trim control
            minMaxFromTrim1.ValueChanged += (sender, e) =>
            {
                if (initializing)
                    return;

                if (!equidistantCheck.Checked)
                    return;

                applyingEquidistant = true;
                ApplyEquidistantRange(servo, trim1, min1, max1, minMaxFromTrim1);
                applyingEquidistant = false;
            };

            // Add event handler for trim changes - uncheck equidistant when trim changes in ANY way
            trim1.ValueChanged += (sender, e) =>
            {
                if (initializing || applyingEquidistant)
                    return;

                // Sync slider with trim value (only if not already syncing)
                if (!syncingTrimSlider)
                {
                    syncingTrimSlider = true;
                    try
                    {
                        var newSliderValue = Math.Max(trimSlider.Minimum, Math.Min(trimSlider.Maximum, (int)trim1.Value));
                        if (trimSlider.Value != newSliderValue)
                        {
                            trimSlider.Value = newSliderValue;
                        }
                    }
                    finally
                    {
                        syncingTrimSlider = false;
                    }
                }

                // Always uncheck equidistant when trim changes
                if (equidistantCheck.Checked)
                {
                    equidistantCheck.Checked = false;
                }
            };

            // Add event handler for slider changes - sync with trim
            trimSlider.ValueChanged += (sender, e) =>
            {
                if (initializing || syncingTrimSlider)
                    return;

                // Round to nearest 10 immediately for visual feedback
                var roundedValue = (int)(Math.Round(trimSlider.Value / 10.0) * 10);
                if (trimSlider.Value != roundedValue)
                {
                    syncingTrimSlider = true;
                    try
                    {
                        trimSlider.Value = roundedValue;
                    }
                    finally
                    {
                        syncingTrimSlider = false;
                    }
                    // Don't return - continue to sync the rounded value
                }

                // Sync trim with slider value
                syncingTrimSlider = true;
                try
                {
                    if (trim1.Value != trimSlider.Value)
                    {
                        trim1.Value = trimSlider.Value;
                    }
                }
                finally
                {
                    syncingTrimSlider = false;
                }
            };

            // Add event handlers for min/max changes - uncheck equidistant if values change
            min1.ValueChanged += (sender, e) =>
            {
                if (initializing || applyingEquidistant)
                    return;

                if (equidistantCheck.Checked)
                {
                    equidistantCheck.Checked = false;
                }
            };

            max1.ValueChanged += (sender, e) =>
            {
                if (initializing || applyingEquidistant)
                    return;

                if (equidistantCheck.Checked)
                {
                    equidistantCheck.Checked = false;
                }
            };

            if (IsEquidistant(min1.Value, trim1.Value, max1.Value, out var offset))
            {
                minMaxFromTrim1.Value = Math.Min(minMaxFromTrim1.Maximum, Math.Max(minMaxFromTrim1.Minimum, offset));
                equidistantCheck.Checked = true;
            }

            // Sync slider with trim value after all setup is complete
            if (MainV2.comPort.MAV.param.ContainsKey(servo + "_TRIM"))
            {
                trimSlider.Value = Math.Max(trimSlider.Minimum, Math.Min(trimSlider.Maximum, (int)trim1.Value));
            }

            initializing = false;

            if (equidistantCheck.Checked)
            {
                min1.Enabled = false;
                max1.Enabled = false;
                minMaxFromTrim1.Visible = true;
            }

            // Subscribe to trim1 value changes that happen after setup (e.g., param refresh)
            trim1.EnabledChanged += (sender, e) =>
            {
                if (trim1.Enabled && !syncingTrimSlider)
                {
                    syncingTrimSlider = true;
                    try
                    {
                        var newValue = Math.Max(trimSlider.Minimum, Math.Min(trimSlider.Maximum, (int)trim1.Value));
                        if (trimSlider.Value != newValue)
                        {
                            trimSlider.Value = newValue;
                        }
                    }
                    finally
                    {
                        syncingTrimSlider = false;
                    }
                }
            };
        }

        // Output test. DO_SET_SERVO only drives an output with no function, so a test borrows the output as the fixed-wing
        // Motor Setup does: its function is set to none for the test and set back after. The borrowed output is kept in
        // the settings until it is set back, so one left borrowed (the app closing, the link dropping) is set back the
        // next time the page opens on that vehicle. One output is tested at a time.

        private const int TestColumn = 9;
        private const string BorrowedSetting = "ServoOutputTest_Borrowed";
        // a sweep goes once from trim to max, to min and back to trim in this time, a step at a time, and stops
        private const int SweepPeriodMs = 4000;
        // min, trim and max are held this long, then the test stops
        private const int HoldMs = 3000;
        private const int TestStepMs = 50;
        // a held pulse is sent again this often, in case one is lost
        private const int ResendMs = 1000;

        private enum TestMode { Min, Trim, Max, Sweep }

        private sealed class TestRow
        {
            public int Servo;
            public MavlinkComboBox Function;
            public NumericUpDown Min, Trim, Max;
            public Dictionary<TestMode, MyButton> Buttons;
        }

        private readonly List<TestRow> _testRows = new List<TestRow>();

        // the row under test, its mode, and the function to set back (null when the output had none)
        private TestRow _testRow;
        private TestMode _testMode;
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

        private static int FunctionOf(TestRow row)
        {
            // the dropdown has a change not written yet; the param the vehicle's value
            if (row.Function.SelectedValue is int selected)
                return selected;
            var name = $"SERVO{row.Servo}_FUNCTION";
            return Param.ContainsKey(name) ? (int)Math.Round(Param[name].Value) : 0;
        }

        private void UpdateTestButtons()
        {
            foreach (var row in _testRows)
                UpdateTestButton(row);
        }

        private void UpdateTestButton(TestRow row)
        {
            bool testing = _testRow == row;
            bool motor = !testing && IsMotorFunction(FunctionOf(row));
            bool enabled = !_testBusy && !motor && Param.ContainsKey($"SERVO{row.Servo}_FUNCTION");
            foreach (var button in row.Buttons)
            {
                button.Value.Enabled = enabled;
                button.Value.Text = testing && _testMode == button.Key ? "Stop" : button.Key.ToString();
            }
            // its function stays as it was set while the output is borrowed
            row.Function.Enabled = !testing && Param.ContainsKey($"SERVO{row.Servo}_FUNCTION");
        }

        private async void StartTest(TestRow row, TestMode mode)
        {
            if (row == null || _testBusy)
                return;

            // the same output: only the mode changes, and the loop sends the new pulse
            if (_testRow == row)
            {
                _testMode = mode;
                UpdateTestButton(row);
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
            int function = FunctionOf(row);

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
            _testTask = RunTest(row, sysid, compid, _testCancel.Token);
        }

        /// <summary>Drives the output until the test is stopped: the pulse its mode asks for, sent when it changes.</summary>
        private async Task RunTest(TestRow row, uint sysid, byte compid, CancellationToken token)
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
                    if (elapsed >= (mode == TestMode.Sweep ? SweepPeriodMs : HoldMs))
                        break;

                    int pwm = TestPwm(row, elapsed);
                    // a held value edited during the hold is held its full time again
                    if (mode != TestMode.Sweep && sent >= 0 && pwm != sent)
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

        private int TestPwm(TestRow row, double elapsedMs)
        {
            int min = (int)row.Min.Value, trim = (int)row.Trim.Value, max = (int)row.Max.Value;
            switch (_testMode)
            {
                case TestMode.Min:
                    return min;
                case TestMode.Max:
                    return max;
                case TestMode.Trim:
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

                var row = _testRows.FirstOrDefault(r => r.Servo == function.Key);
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
                    if (_borrowedFunction == null && row.Function.DataSource != null)
                        row.Function.SelectedValue = function.Value;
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

        private static void ApplyEquidistantRange(string servo, NumericUpDown trim, NumericUpDown min, NumericUpDown max,
            NumericUpDown offset)
        {
            var trimValue = trim.Value;
            var newMin = ClampServoValue(trimValue - offset.Value);
            var newMax = ClampServoValue(trimValue + offset.Value);

            min.Value = newMin;
            max.Value = newMax;

            // Explicitly write the new limits so the change is not UI-only
            WriteServoRange(servo, newMin, newMax);
        }

        private static decimal ClampServoValue(decimal value)
        {
            if (value < ServoMin) return ServoMin;
            if (value > ServoMax) return ServoMax;
            return value;
        }

        private static bool IsEquidistant(decimal min, decimal trim, decimal max, out decimal offset)
        {
            offset = 0;
            if (trim < min || trim > max)
                return false;

            var diffLow = trim - min;
            var diffHigh = max - trim;

            if (diffLow == diffHigh)
            {
                offset = diffLow;
                return true;
            }

            return false;
        }

        private static void WriteServoRange(string servo, decimal newMin, decimal newMax)
        {
            if (MainV2.comPort?.BaseStream == null || !MainV2.comPort.BaseStream.IsOpen)
                return;

            var minParam = servo + "_MIN";
            var maxParam = servo + "_MAX";

            if (MainV2.comPort.MAV?.param == null)
                return;

            if (MainV2.comPort.MAV.param.ContainsKey(minParam))
                ParamWriteQueue.Write(minParam, (double)newMin);

            if (MainV2.comPort.MAV.param.ContainsKey(maxParam))
                ParamWriteQueue.Write(maxParam, (double)newMax);
        }

        public void Activate()
        {
            timer1.Start();
            if (MainV2.comPort?.BaseStream != null && MainV2.comPort.BaseStream.IsOpen)
                SetBackLeftOver();
        }

        public void Deactivate()
        {
            timer1.Stop();
            // a test running is stopped and its output set back, which goes on after the page is left
            _ = StopTest();
        }


        private void timer1_Tick(object sender, EventArgs e)
        {
            try
            {
                MainV2.comPort.MAV.cs.UpdateCurrentSettings(bindingSource1.UpdateDataSource(MainV2.comPort.MAV.cs));
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex.ToString());
            }
        }
    }
}
