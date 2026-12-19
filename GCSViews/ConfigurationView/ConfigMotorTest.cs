using MissionPlanner.Controls;
using MissionPlanner.Utilities;
using System;
using System.Collections.Generic;
using System.Windows.Forms;
using System.Reflection;
using System.Threading.Tasks;
using Newtonsoft.Json;
using System.IO;
using System.Linq;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    /// <summary>
    /// Motor Setup for multirotors and quadplanes: which output each motor is on, and tests that spin one, all together or
    /// one after another. The autopilot runs the tests (MAV_CMD_DO_MOTOR_TEST). How it looks is in ConfigMotorTest.Layout.cs.
    /// </summary>
    [KeyboardShortcutScope("Motor Setup", 5)]
    public partial class ConfigMotorTest : MyUserControl, IActivate, IDeactivate
    {
        // Motor function values in ArduPilot (33 = Motor1 to 40 = Motor8, 82 = Motor9 to 85 = Motor12)
        private const int MOTOR_FUNCTION_BASE = 33;
        private const int MOTOR9_FUNCTION_BASE = 82;
        // a vehicle has 16, or these where SERVO_32_ENABLE is on
        private const int MAX_SERVO_CHANNELS = 32;

        public ConfigMotorTest()
        {
            Task.Run(() => all_layouts.Value);
            InitializeComponent();
            BuildPage();

            MotorFrameImages.Updated += MotorFrameImages_Updated;
            Disposed += (sender, e) => MotorFrameImages.Updated -= MotorFrameImages_Updated;
        }

        /// <summary>The frame whose diagram is showing, so a refreshed copy of it can be shown straight away.</summary>
        private (int frameClass, int frameType)? shownFrame;

        private void MotorFrameImages_Updated(int frameClass, int frameType)
        {
            var shown = shownFrame;
            if (shown == null || IsDisposed || !IsHandleCreated ||
                !MotorFrameImages.TryGetFileName(frameClass, frameType, out string updated) ||
                !MotorFrameImages.TryGetFileName(shown.Value.frameClass, shown.Value.frameType, out string showing) ||
                updated != showing)
                return;

            try
            {
                BeginInvoke((Action)(() => UpdateFrameImage(shown.Value.frameClass, shown.Value.frameType)));
            }
            catch (InvalidOperationException)
            {
                // closing
            }
        }

        private int motormax = 0;
        private List<MotorOutput> motors = new List<MotorOutput>();

        private struct _motors
        {
            public int Number { get; set; }
            public int TestOrder { get; set; }
            public string Rotation { get; set; }
            public float Roll { get; set; }
            public float Pitch { get; set; }
        }
        struct _layouts
         {
            public int Class { get; set; }
            public int Type { get; set; }
            public _motors[] motors { get; set; }
        }
        private struct JSON_motors
        {
            public string Version { get; set; }
            public _layouts[] layouts { get; set; }
        }
        private _layouts motor_layout;

        /// <summary>A motor and the output it is on.</summary>
        private class MotorOutput
        {
            public int MotorIndex { get; set; }  // 1-based motor index (A=1, B=2, etc.)
            public int MotorNumber { get; set; }  // which MotorN function its output has
            public string Rotation { get; set; }  // CW, CCW or empty
            public int ServoChannel { get; set; }  // 1-based servo channel, 0 for none

            public List<DropItem> Outputs { get; set; } = new List<DropItem>();  // those it can be moved to

            public string Letter => ((char)('A' + MotorIndex - 1)).ToString();

            public int Function => MotorNumber <= 8 ? MOTOR_FUNCTION_BASE + MotorNumber - 1 : MOTOR9_FUNCTION_BASE + MotorNumber - 9;
        }

        /// <summary>The number of the motor a function is of, or 0.</summary>
        private static int MotorOf(int function)
        {
            return function >= MOTOR_FUNCTION_BASE && function < MOTOR_FUNCTION_BASE + 8 ? function - MOTOR_FUNCTION_BASE + 1
                : function >= MOTOR9_FUNCTION_BASE && function < MOTOR9_FUNCTION_BASE + 4 ? function - MOTOR9_FUNCTION_BASE + 9
                : 0;
        }

        public void Activate()
        {
            // laid out once, with everything in it
            SuspendPage();
            try
            {
                Enabled = true;
                motormax = this.get_motormax();
                if (!Enabled)
                {
                    // no frame, so no motors
                    Enabled = true;
                    motormax = 0;
                }

                // a quadplane's are the same, under names of its own
                NUM_mot_spin_arm.setup(0, 1, 1, 0.01f, new[] { "MOT_SPIN_ARM", "Q_M_SPIN_ARM" }, MainV2.comPort.MAV.param);
                NUM_mot_spin_min.setup(0, 1, 1, 0.01f, new[] { "MOT_SPIN_MIN", "Q_M_SPIN_MIN" }, MainV2.comPort.MAV.param);

                motors = ReadMotors();
                ShowMotors();
            }
            finally
            {
                ResumePage();
            }

            Say(null);
        }

        public void Deactivate()
        {
            // a test goes on, as the autopilot runs it
            EndAsking();
            _timer.Stop();
            _frame.Spin(new string[0]);
        }

        private List<MotorOutput> ReadMotors()
        {
            var motorAssignments = GetMotorAssignments();
            return Enumerable.Range(1, motormax).Select(motorIdx =>
            {
                var read = new MotorOutput
                {
                    MotorIndex = motorIdx,
                    MotorNumber = motorIdx, // Default fallback
                    Rotation = "",
                    ServoChannel = motorAssignments.ContainsKey(motorIdx) ? motorAssignments[motorIdx] : 0
                };

                // Get motor number and rotation info from motor layout
                foreach (var motor in motor_layout.motors ?? new _motors[0])
                {
                    if (motor.TestOrder != motorIdx)
                        continue;
                    read.MotorNumber = motor.Number;
                    read.Rotation = motor.Rotation == "?" ? "" : motor.Rotation;
                    break;
                }

                return read;
            }).ToList();
        }

        private Dictionary<int, int> GetMotorAssignments()
        {
            // Returns a dictionary mapping motor test order (1-12) to servo channel (1-32)
            // Uses the motor_layout to map test order -> motor number -> servo channel
            var assignments = new Dictionary<int, int>();

            // First, build a map of motor number -> servo channel
            var motorToServo = new Dictionary<int, int>();
            for (int servo = 1; servo <= MAX_SERVO_CHANNELS; servo++)
            {
                string paramName = $"SERVO{servo}_FUNCTION";
                if (MainV2.comPort.MAV.param.ContainsKey(paramName))
                {
                    int motorNum = MotorOf((int)MainV2.comPort.MAV.param[paramName].Value);
                    if (motorNum > 0)
                        motorToServo[motorNum] = servo;
                }
            }

            // Now map test order -> servo channel using motor_layout
            if (motor_layout.motors != null)
            {
                foreach (var motor in motor_layout.motors)
                {
                    if (motorToServo.ContainsKey(motor.Number))
                    {
                        assignments[motor.TestOrder] = motorToServo[motor.Number];
                    }
                }
            }
            else
            {
                // Fallback: assume test order = motor number
                assignments = motorToServo;
            }

            return assignments;
        }

        // the functions of outputs are being written
        private bool writing;

        /// <summary>Has an output's function written.</summary>
        private Task SetFunction(int servo, int function)
        {
            return SetParam($"SERVO{servo}_FUNCTION", function);
        }

        /// <summary>Has a parameter written.</summary>
        private static async Task SetParam(string paramName, double value)
        {
            bool set;
            try
            {
                set = await MainV2.comPort.setParamAsync(MainV2.comPort.sysidcurrent,
                    (byte)MainV2.comPort.compidcurrent, paramName, value).ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                throw new Exception($"Failed to set {paramName}: " + ex.Message, ex);
            }

            if (!set)
                throw new Exception($"Failed to set {paramName}");
        }

        /// <summary>A parameter's value, or null where the vehicle hasn't one by that name.</summary>
        private static double? ParamOf(string name)
        {
            return MainV2.comPort.MAV.param.ContainsKey(name) ? MainV2.comPort.MAV.param[name].Value : (double?)null;
        }

        private static bool IsRover => MainV2.comPort.MAV.aptype == MAVLink.MAV_TYPE.GROUND_ROVER ||
                                       MainV2.comPort.MAV.aptype == MAVLink.MAV_TYPE.SURFACE_BOAT;

        /// <summary>
        /// Has the autopilot tell a motor's ESC to turn it the other way, or stop telling it, from when it next starts
        /// (<see cref="MotorReversal"/>).
        /// </summary>
        private async void Reverse(MotorOutput motor, bool reversed)
        {
            int servo = motor.ServoChannel;
            if (writing || servo <= 0 || MotorReversal.IsReversed(ParamOf, servo) == reversed)
                return;
            if (reversed && !MotorReversal.OnDShot(ParamOf, servo, true, IsRover))
            {
                Say($"Servo {servo} isn't set to DShot, so its ESC can't be told to turn motor {motor.Letter} the other way. " +
                    "Swap two of the motor's three wires instead.", true);
                return;
            }

            bool commands = MotorReversal.CommandsAreOn(ParamOf);
            await Write(async () =>
            {
                // without which none is sent
                if (reversed && !commands)
                    await SetParam(MotorReversal.Commands, MotorReversal.CommandsOn);
                await SetParam(MotorReversal.Mask, MotorReversal.With(ParamOf(MotorReversal.Mask) ?? 0, servo, reversed));
                _reboot.Visible = true;
                Tracking.AddFeature("motor_reverse", new Dictionary<string, object> {{"reversed", reversed}});
            }, reversed
                ? $"Motor {motor.Letter} turns the other way once the vehicle is rebooted."
                : $"Motor {motor.Letter} turns its own way again once the vehicle is rebooted and its battery unplugged and plugged back in.");
        }

        /// <summary>Writes outputs' functions or a motor's reversal, and shows what the vehicle has after, or what went wrong.</summary>
        private async Task Write(Func<Task> writes, string done)
        {
            writing = true;
            Say(null);
            string failed = null;
            try
            {
                await writes().ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                failed = ex.Message;
            }
            finally
            {
                writing = false;
            }

            if (IsDisposed)
                return;
            var read = GetMotorAssignments();
            foreach (var motor in motors)
                motor.ServoChannel = read.ContainsKey(motor.MotorIndex) ? read[motor.MotorIndex] : 0;
            ShowOutputs();
            Say(failed ?? done, failed != null);
        }

        /// <summary>Moves a motor to another output (0 for none), which another motor on it swaps with.</summary>
        private async void AssignServo(MotorOutput motor, int newServoChannel)
        {
            if (writing || newServoChannel == motor.ServoChannel)
                return;

            // what else it drives would go without a word
            int onTarget = newServoChannel > 0 ? FunctionOf(newServoChannel) : 0;
            if (onTarget != 0 && MotorOf(onTarget) == 0 && CustomMessageBox.Show(
                    $"Servo {newServoChannel} is set to {NameOf(onTarget)}. Put motor {motor.Letter} on it instead?", "Motor Setup",
                    MessageBoxButtons.YesNo) != (int)DialogResult.Yes)
                return;

            await Write(async () =>
            {
                // Find current servo assigned to this motor
                int currentServoForThisMotor = 0;
                for (int servo = 1; servo <= MAX_SERVO_CHANNELS; servo++)
                {
                    if (FunctionOf(servo) == motor.Function)
                    {
                        currentServoForThisMotor = servo;
                        break;
                    }
                }

                if (newServoChannel <= 0)
                {
                    // Setting to "Not assigned" - clear the current servo if any
                    if (currentServoForThisMotor > 0)
                        await SetFunction(currentServoForThisMotor, 0);
                    return;
                }

                // Check what function is currently on the target servo
                int existingFunctionOnTargetServo = FunctionOf(newServoChannel);

                // Check if target servo is already assigned to another motor
                bool targetHasMotorFunction = MotorOf(existingFunctionOnTargetServo) > 0;

                if (currentServoForThisMotor > 0)
                {
                    // SWAP: Target servo has a motor, which gets this one's servo. Otherwise it is just cleared
                    await SetFunction(currentServoForThisMotor, targetHasMotorFunction ? existingFunctionOnTargetServo : 0);
                }

                // Set the new servo to this motor function
                await SetFunction(newServoChannel, motor.Function);
            }, $"Motor {motor.Letter} is on " + (newServoChannel > 0 ? $"Servo {newServoChannel} now. Spin it to check." : "no output now."));
        }

        private static int FunctionOf(int servo)
        {
            string paramName = $"SERVO{servo}_FUNCTION";
            return MainV2.comPort.MAV.param.ContainsKey(paramName) ? (int)MainV2.comPort.MAV.param[paramName].Value : 0;
        }

        private async void SpinMotor(MotorOutput motor)
        {
            await Test(motor);
        }

        /// <summary>Spins a motor and asks which one turned, to put both on the right outputs.</summary>
        private async void SmartAssign(MotorOutput motor)
        {
            if (motor.ServoChannel > 0 && await Test(motor) && !IsDisposed && motors.Contains(motor))
                Ask(motor);
        }

        /// <summary>The motor that turned when another was spun gets its output, and that one its own.</summary>
        private async void Turned(MotorOutput source, MotorOutput target)
        {
            EndAsking();
            int currentServoChannel = source.ServoChannel, targetCurrentServo = target.ServoChannel;
            // If user selected the same motor, no changes needed
            if (target == source || currentServoChannel == 0)
            {
                Say($"Servo {currentServoChannel} turns motor {source.Letter}, as it is set to.");
                return;
            }

            // a motor isn't to change outputs while it turns
            if (_run.IsRunning(DateTime.UtcNow))
                await StopAll();

            await Write(async () =>
            {
                // Swap: move the target motor's existing servo to the source motor
                if (targetCurrentServo > 0 && targetCurrentServo != currentServoChannel)
                    await SetFunction(targetCurrentServo, source.Function);

                // Set the servo to the target motor's function
                await SetFunction(currentServoChannel, target.Function);
            }, $"Servo {currentServoChannel} is motor {target.Letter}'s now" +
               (targetCurrentServo > 0 ? $", and Servo {targetCurrentServo} motor {source.Letter}'s. Spin them to check." : ". Spin it to check."));
        }

        private int get_motormax()
        {
            var motormax = 8;

            if (MainV2.comPort.MAV.aptype == MAVLink.MAV_TYPE.GROUND_ROVER || MainV2.comPort.MAV.aptype == MAVLink.MAV_TYPE.SURFACE_BOAT)
            {
                return 4;
            }

            var enable = MainV2.comPort.MAV.param.ContainsKey("FRAME") || MainV2.comPort.MAV.param.ContainsKey("Q_FRAME_TYPE") || MainV2.comPort.MAV.param.ContainsKey("FRAME_TYPE");

            if (!enable)
            {
                Enabled = false;
                return motormax;
            }

            if (set_frame_class_and_type("FRAME_CLASS", "FRAME_TYPE") ||
                set_frame_class_and_type("Q_FRAME_CLASS", "Q_FRAME_TYPE"))
            {
                if (motor_layout.motors != null)
                {
                    return motor_layout.motors.Length;
                }
            }

            MAVLink.MAV_TYPE type = MAVLink.MAV_TYPE.QUADROTOR;

            if (MainV2.comPort.MAV.param.ContainsKey("Q_FRAME_CLASS"))
            {
                var value = (int)MainV2.comPort.MAV.param["Q_FRAME_CLASS"].Value;
                switch (value)
                {
                    case 0:
                    case 1:
                        type = MAVLink.MAV_TYPE.QUADROTOR;
                        break;
                    case 2:
                    case 5:
                        type = MAVLink.MAV_TYPE.HEXAROTOR;
                        break;
                    case 3:
                    case 4:
                        type = MAVLink.MAV_TYPE.OCTOROTOR;
                        break;
                    case 6:
                        type = MAVLink.MAV_TYPE.HELICOPTER;
                        break;
                    case 7:
                        type = MAVLink.MAV_TYPE.TRICOPTER;
                        break;
                }

            }
            else if (MainV2.comPort.MAV.param.ContainsKey("FRAME"))
            {
                type = MainV2.comPort.MAV.aptype;
            }
            else if (MainV2.comPort.MAV.param.ContainsKey("FRAME_TYPE"))
            {
                type = MainV2.comPort.MAV.aptype;
            }

            if (type == MAVLink.MAV_TYPE.TRICOPTER)
            {
                motormax = 4;
            }
            else if (type == MAVLink.MAV_TYPE.QUADROTOR)
            {
                motormax = 4;
            }
            else if (type == MAVLink.MAV_TYPE.HEXAROTOR)
            {
                motormax = 6;
            }
            else if (type == MAVLink.MAV_TYPE.OCTOROTOR)
            {
                motormax = 8;
            }
            else if (type == MAVLink.MAV_TYPE.HELICOPTER)
            {
                motormax = 0;
            }
            else if (type == MAVLink.MAV_TYPE.DODECAROTOR)
            {
                motormax = 12;
            }

            return motormax;
        }

        private bool set_frame_class_and_type(string class_param_name, string type_param_name)
        {
            if (!MainV2.comPort.MAV.param.ContainsKey(class_param_name) || !MainV2.comPort.MAV.param.ContainsKey(type_param_name))
            {
                return false;
            }
            var frame_class = (int)MainV2.comPort.MAV.param[class_param_name].Value;
            var frame_type = (int)MainV2.comPort.MAV.param[type_param_name].Value;

            string className = "unknown";
            string typeName = "unknown";

            var class_list = ParameterMetaDataRepository.GetParameterOptionsInt(class_param_name, MainV2.comPort.MAV.cs.firmware.ToString());
            foreach (var item in class_list)
            {
                if (item.Key == Convert.ToInt32(frame_class))
                {
                    className = item.Value;
                    break;
                }
            }

            var type_list = ParameterMetaDataRepository.GetParameterOptionsInt(type_param_name, MainV2.comPort.MAV.cs.firmware.ToString());
            foreach (var item in type_list)
            {
                if (item.Key == Convert.ToInt32(frame_type))
                {
                    typeName = item.Value;
                    break;
                }
            }

            FrameClass.Text = $"{className} {typeName}";

            lookup_frame_layout(frame_class, frame_type);
            UpdateFrameImage(frame_class, frame_type);

            return true;
        }

        private void UpdateFrameImage(int frame_class, int frame_type)
        {
            shownFrame = (frame_class, frame_type);

            // The cached or shipped copy, so it shows without internet. Newer copies are fetched in the background.
            _frame.Frame = MotorFrameImages.LoadFrame(frame_class, frame_type);
            if (MotorFrameImages.TryGetFileName(frame_class, frame_type, out _))
                MotorFrameImages.RefreshInBackground(frame_class, frame_type);
            _table.LayOut();
        }

        // ArduPilot's list of the frames' motors, which takes a moment to read: while the page is made, and once
        private static readonly Lazy<JSON_motors> all_layouts = new Lazy<JSON_motors>(read_frame_layouts);

        private static JSON_motors read_frame_layouts()
        {
            try
            {
                string file = Path.GetDirectoryName(Path.GetFullPath(Assembly.GetExecutingAssembly().Location)) + Path.DirectorySeparatorChar + "APMotorLayout.json";
                using (StreamReader r = new StreamReader(file))
                {
                    string json = r.ReadToEnd();
                    return JsonConvert.DeserializeObject<JSON_motors>(json);
                }
            }
            catch
            {
                return default(JSON_motors);
            }
        }

        private void lookup_frame_layout(int frame_class, int frame_type)
        {
            // not the one of the frame it had before
            motor_layout = default(_layouts);
            if (all_layouts.Value.Version == "AP_Motors library test ver 1.2")
            {
                foreach (var layout in all_layouts.Value.layouts)
                {
                    if ((layout.Class == frame_class) && (layout.Type == frame_type))
                    {
                        motor_layout = layout;
                        break;
                    }
                }
            }
        }

        #region Tests

        // what the autopilot was told to spin
        private readonly MotorTestRun _run = new MotorTestRun();

        // it is told one thing after another, as each waits for its answer. What still waits as the motors are stopped isn't
        // told any more
        private Task _telling = Task.CompletedTask;
        private int _stops;
        private bool _stopping;

        private Task Tell(Func<Task> what)
        {
            return _telling = After(_telling, what);
        }

        private static async Task After(Task before, Func<Task> what)
        {
            try
            {
                await before.ConfigureAwait(true);
            }
            catch
            {
                // not this one's
            }

            await what().ConfigureAwait(true);
        }

        private async void but_TestAll(object sender, EventArgs e)
        {
            await Test(motors.ToArray());
        }

        /// <summary>Spins motors together for the test's time; whether the autopilot does.</summary>
        private async Task<bool> Test(params MotorOutput[] tested)
        {
            int speed = (int)NUM_thr_percent.Value;
            int time = (int)NUM_duration.Value;
            int stops = _stops;
            bool spins = false;
            Tracking.AddFeature("motor_test");

            await Tell(async () =>
            {
                foreach (var motor in tested)
                {
                    if (stops != _stops)
                        return;
                    // the rest would be refused too
                    spins = await testMotor(motor.MotorIndex, speed, time);
                    if (!spins)
                        return;
                    _run.Start(motor.MotorIndex, time, DateTime.UtcNow);
                    Say(null);
                }
            });
            return spins && stops == _stops;
        }

        private async void but_TestAllSeq(object sender, EventArgs e)
        {
            int speed = (int)NUM_thr_percent.Value;
            int time = (int)NUM_duration.Value;
            int stops = _stops;

            await Tell(async () =>
            {
                if (stops != _stops || !await testMotor(1, speed, time, motormax))
                    return;
                _run.StartInOrder(motormax, time, DateTime.UtcNow);
                Say(null);
            });
        }

        private async void but_StopAll(object sender, EventArgs e)
        {
            await StopAll();
        }

        private Task StopAll()
        {
            _stops++;
            _stopping = true;
            Say(null);
            return Tell(async () =>
            {
                // the first heard stops them all
                bool stopped = false;
                for (int i = 1; i <= motormax; i++)
                {
                    if (!await testMotor(i, 0, 0) || stopped)
                        continue;
                    stopped = true;
                    _run.Stop();
                    _stopping = false;
                    Say("Stopped.");
                }

                _stopping = false;
                ShowRun();
            });
        }

        /// <summary>Has the autopilot spin a motor, or stop; whether it does. What went wrong otherwise is said.</summary>
        private async Task<bool> testMotor(int motor, int speed, int time, int motorcount = 0)
        {
            string wrong;
            var sent = DateTime.Now;
            try
            {
                if (await MainV2.comPort.doCommandAsync(MainV2.comPort.sysidcurrent,
                        (byte)MainV2.comPort.compidcurrent,
                        MAVLink.MAV_CMD.DO_MOTOR_TEST,
                        (float)motor,
                        (float)(byte)MAVLink.MOTOR_TEST_THROTTLE_TYPE.MOTOR_TEST_THROTTLE_PERCENT,
                        (float)speed,
                        (float)time,
                        (float)motorcount,
                        0,
                        0).ConfigureAwait(true))
                    return true;
                wrong = MainV2.comPort.BaseStream.IsOpen ? Refused : "Not connected to the vehicle.";
            }
            catch
            {
                wrong = "The vehicle doesn't answer. Check the link to it.";
            }

            // once one has been heard, the rest of a stop are only in case
            if (speed == 0 && time == 0 && !_stopping)
                return false;
            if (_stopping && _run.IsRunning(DateTime.UtcNow))
                wrong = "The motors may still turn: keep clear, and press Stop again. " + wrong;
            SayWrong(wrong, sent);
            return false;
        }

        private const string Refused = "The autopilot refused.";

        // why it refused, the autopilot says in a message of its own, which can come after its answer: nothing waits for it
        private async void SayWrong(string wrong, DateTime since)
        {
            Say(wrong, true);
            for (int i = 0; i < 10 && wrong.EndsWith(Refused) && _said == wrong && !IsDisposed; i++)
            {
                var why = Refusal(since);
                if (why != null)
                    Say(wrong.TrimEnd('.') + ": " + why, true);
                else
                    await Task.Delay(100).ConfigureAwait(true);
            }
        }

        private static string Refusal(DateTime since)
        {
            try
            {
                return MainV2.comPort.MAV.cs.messages.ToArray().Where(m => m.time >= since).Select(m => m.message)
                    .LastOrDefault(m => m != null && m.IndexOf("motor", StringComparison.OrdinalIgnoreCase) >= 0 &&
                                        !m.StartsWith("starting", StringComparison.OrdinalIgnoreCase));
            }
            catch (ArgumentException)
            {
                // one came just then
                return null;
            }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            return KeyboardShortcuts.Handle(this, ref msg, keyData) || base.ProcessCmdKey(ref msg, keyData);
        }

        // not from a field being typed in, or a question, while nothing turns
        [KeyboardShortcut(Keys.Escape, "Stop all motors")]
        private bool StopByKey()
        {
            // or is about to, once the vehicle answers
            if (_run.IsRunning(DateTime.UtcNow) || !_telling.IsCompleted)
                but_StopAll(this, EventArgs.Empty);
            else if (_asked == null)
                return false;
            else
                EndAsking();
            return true;
        }

        #endregion

        // in a window of its own, as the log viewer is
        private void linkLabel1_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
        {
            WebWindow.Open("Connecting the motors",
                "https://ardupilot.org/copter/docs/connect-escs-and-motors.html#motor-order-diagrams",
                "The guide is a website: it needs an internet connection.");
        }
    }
}
