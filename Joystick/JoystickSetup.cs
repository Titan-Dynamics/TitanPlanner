using MissionPlanner.Controls;
using MissionPlanner.Utilities;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;


namespace MissionPlanner.Joystick
{
    /// <summary>
    /// Flying with a joystick plugged into this computer: which one, the axis each RC channel takes and what its buttons do. A
    /// window of its own (<see cref="Open"/>) and a page in Setup. What is on it is in JoystickSetup.Layout.cs.
    /// </summary>
    public partial class JoystickSetup : MyUserControl, IActivate, IDeactivate
    {
        // being opened, when what changes on it isn't the user's
        bool startup = true;

        // how long Detect listens for an axis and for a button, and how far (of 65535) an axis must travel to be
        // picked over a hat
        private static readonly TimeSpan AxisDetectTime = TimeSpan.FromSeconds(3);
        private static readonly TimeSpan ButtonDetectTime = TimeSpan.FromSeconds(10);
        private const int AxisDetectThreshold = 16000;

        // the channels' outputs, as the vehicle and the HUD get them
        private static readonly FieldInfo[] OverrideFields = Enumerable.Range(1, 18)
            .Select(channel => typeof(CurrentState).GetField("rcoverridech" + channel)).ToArray();

        // the window open, if any (there is only ever one), and the page opened last, in it or in Setup
        private static Form openWindow;
        private static JoystickSetup openPage;

        /// <summary>
        /// Opens the joystick window, or brings the one open to the front.
        /// </summary>
        public static void Open()
        {
            var open = openWindow;
            if (open != null && !open.IsDisposed)
            {
                if (open.WindowState == FormWindowState.Minimized)
                    open.WindowState = FormWindowState.Normal;
                open.Activate();
                open.BringToFront();
                return;
            }

            Window().Show();
        }

        /// <summary>The window, not shown yet: where it was last, and as big as its page is with all of it side by side.</summary>
        internal static Form Window()
        {
            var setup = new JoystickSetup();
            setup.HideTitle();
            var form = setup.ShowUserControl(false);
            if (string.IsNullOrEmpty(form.Text))
                form.Text = "Joystick";
            openWindow = form;
            form.RestoreStartupLocation();
            // once the page has what it shows (the Load before this one), as big as all of it, not the size it was left at, and
            // no smaller than it can be shown
            form.Load += (s, e) => setup.FitWindow(form);
            form.FormClosing += (s, e) => form.SaveStartupLocation();
            form.FormClosed += (s, e) =>
            {
                if (openWindow == form)
                    openWindow = null;
            };
            return form;
        }

        /// <summary>
        /// Enables the joystick, or disables it if it is enabled, as the page's Enable button does (through the page while
        /// one is open). Without the page: the joystick last used if it is plugged in, else the first, with its
        /// configuration for the connected vehicle's type (else the one last saved) and the options saved.
        /// </summary>
        public static void ToggleEnabled()
        {
            var page = openPage;
            if (page != null && !page.IsDisposed && !page.startup)
            {
                page.BUT_enable_Click(page, EventArgs.Empty);
                return;
            }

            var joy = MainV2.joystick;
            if (joy != null && joy.enabled)
            {
                joy.enabled = false;
                joy.clearRCOverride();
                try
                {
                    joy.UnAcquireJoyStick();
                }
                catch
                {
                }

                MainV2.joystick = null;
                return;
            }

            IList<string> devices;
            try
            {
                devices = JoystickBase.getDevices();
            }
            catch
            {
                devices = new List<string>();
            }

            var saved = Settings.Instance["joystick_name"];
            var device = !string.IsNullOrEmpty(saved) && devices.Contains(saved) ? saved : devices.FirstOrDefault();
            if (device == null)
            {
                AskToPlugIn();
                return;
            }

            // one that stopped on its own (unplugged) keeps the configuration it ran on, for the same joystick and type
            var type = JoystickBase.VehicleConfigType(MainV2.comPort);
            if (joy == null)
            {
                joy = JoystickBase.Create(() => MainV2.comPort);
                joy.elevons = Settings.Instance.GetBoolean("joy_elevons", false);
                joy.manual_control = Settings.Instance.GetBoolean("joy_manual_control", false);
                type = type ?? JoystickBase.DefaultConfigType(MainV2.comPort, device);
            }

            type = type ?? joy.ConfigType;
            if (joy.ConfigDevice != device || joy.ConfigType != type)
                joy.LoadConfig(type, device);

            if (!joy.start(device))
            {
                AskToPlugIn();
                return;
            }

            Settings.Instance["joystick_name"] = device;
            MainV2.joystick = joy;
        }

        private static void AskToPlugIn()
        {
            CustomMessageBox.Show("Plug in a joystick first.", "No joystick");
        }

        public JoystickSetup()
        {
            InitializeComponent();

            // the window's title (ShowUserControl takes it from Text), and the size it opens at: all the channels in sight
            Text = "Joystick";
            Size = new Size(1064, Math.Min(900, Screen.PrimaryScreen.WorkingArea.Height - 60));

            // the timer shows what the joystick reads while the page is open, at the send rate
            timer1.Enabled = false;

            BuildPage();

            MissionPlanner.Utilities.Tracking.AddPage(this.GetType().ToString(), this.Text);
        }

        // the joystick chosen, which the page reads whether or not it is enabled; its axes by the names it gives them, and how
        // many buttons it has
        private JoystickBase reader;
        private List<KeyValuePair<joystickaxis, string>> axes = new List<KeyValuePair<joystickaxis, string>>();
        private int buttonCount;

        // where they were when it was last read, and the channels' outputs
        private Dictionary<joystickaxis, int> values = new Dictionary<joystickaxis, int>();
        private bool[] down = new bool[0];
        private readonly short[] outputs = new short[OverrideFields.Length];

        // what Detect is listening for, if anything
        private Detection detection;

        // refilling the joystick list, which moves its selection on the way
        private bool listing;

        // it couldn't be listed, as where DirectX is missing
        private bool unlisted;

        // open, until it is left or its window closes, and following the joysticks plugged in, as JoystickDevices lists them
        private bool opened;
        private bool watching;

        // what the last listing found
        private List<string> devicesListed = new List<string>();

        // a listing that came while it couldn't be shown (a dialog open, a list dropped down, the configuration
        // switching), shown once it can be
        private IList<string> pendingDevices;
        private System.Windows.Forms.Timer pendingRetry;

        // a joystick listed again is opened at most this many times until it reads (one that is listed but won't open
        // isn't opened over and over), again once the list changes
        private const int MaxReopenTries = 3;
        private int reopenTries = MaxReopenTries;

        // the reader has read the joystick since it was opened
        private bool readOnce;

        // Windows' timer at 1 ms while the page is open, so it can show the joystick at the send rate
        private IDisposable fineTimer;

        // the connected vehicle's configuration type when last looked (null with none), and a switch to it under way
        private string lastVehicle;
        private bool switching;

        // the configuration has changes Save hasn't written
        private bool dirty;

        // a Detect under way: the row it is for, until when it listens, what its button says, what it does with each
        // reading (true once it has its answer; null for one that only says how it went) and what it does when the time is up
        private class Detection
        {
            public bool ForAxis;
            public int Row;
            public DateTime Ends;
            public string Says;
            public Func<Dictionary<joystickaxis, int>, bool[], bool> Step;
            public Action Expire;
        }

        private void Joystick_Load(object sender, EventArgs e)
        {
            OpenPage();
        }

        /// <summary>Shown again in Setup, which keeps the page it has left.</summary>
        public void Activate()
        {
            OpenPage();
        }

        private void OpenPage()
        {
            if (opened)
                return;

            opened = true;
            startup = true;
            openPage = this;

            unlisted = false;
            try
            {
                devicesListed = JoystickBase.getDevices().ToList();
            }
            catch
            {
                devicesListed = new List<string>();
                unlisted = true;
            }

            // the joystick last used if it is plugged in, else the first
            listing = true;
            CMB_joysticks.Items.Clear();
            CMB_joysticks.Items.AddRange(devicesListed.Cast<object>().ToArray());
            var saved = Settings.Instance["joystick_name"];
            if (!string.IsNullOrEmpty(saved) && CMB_joysticks.Items.Contains(saved))
                CMB_joysticks.SelectedItem = saved;
            else if (CMB_joysticks.Items.Count > 0)
                CMB_joysticks.SelectedIndex = 0;
            listing = false;

            // the enabled joystick's options, else the ones saved
            if (MainV2.joystick != null && MainV2.joystick.enabled)
            {
                CHK_elevons.Checked = MainV2.joystick.elevons;
                chk_manualcontrol.Checked = MainV2.joystick.manual_control;
            }
            else
            {
                CHK_elevons.Checked = Settings.Instance.GetBoolean("joy_elevons", false);
                chk_manualcontrol.Checked = Settings.Instance.GetBoolean("joy_manual_control", false);
            }

            lastVehicle = JoystickBase.VehicleConfigType(MainV2.comPort);

            // the joystick and the configuration the page edits
            OpenJoystick();

            startup = false;
            dirty = false;
            fineTimer = JoystickBase.FineTimer();
            timer1.Interval = RefreshInterval;
            timer1.Start();
            StartDeviceWatch();
        }

        #region The configuration

        private static JoyChannel ChannelOf(int channel)
        {
            return MainV2.joystick?.getChannel(channel) ?? default(JoyChannel);
        }

        private static JoyButton ButtonOf(int slot)
        {
            return MainV2.joystick?.getButton(slot) ?? new JoyButton {buttonno = -1};
        }

        private bool IsDown(int button)
        {
            return button >= 0 && button < down.Length && down[button];
        }

        /// <summary>The user changes something in the configuration.</summary>
        private void Change(Action<JoystickBase> change)
        {
            var joy = MainV2.joystick;
            if (joy == null)
                return;

            change(joy);
            dirty = true;
        }

        private void ChooseButton(int slot, int button)
        {
            Change(joy => joy.changeButton(slot, button));
            CountButtonRows();
            _buttons.LayOut();
        }

        /// <summary>The user goes to another vehicle type's configuration.</summary>
        private void ChooseVehicle(string type)
        {
            var joy = MainV2.joystick;
            // a type with none saved starts from what is shown
            if (joy != null && !joy.enabled && type != joy.ConfigType && ConfirmLeave(true))
                SwitchConfig(type, true);
        }

        /// <summary>
        /// With changes unsaved, asks whether to save them first; false if the user cancels (when they can).
        /// </summary>
        private bool ConfirmLeave(bool cancellable)
        {
            var joy = MainV2.joystick;
            if (!dirty || joy == null)
                return true;

            var answer = (int)CustomMessageBox.Show(
                "Save the changes to the " + JoystickBase.ConfigTypeName(joy.ConfigType) + " settings of " +
                (string.IsNullOrEmpty(joy.ConfigDevice) ? "this joystick" : joy.ConfigDevice) + "?", Text,
                cancellable ? MessageBoxButtons.YesNoCancel : MessageBoxButtons.YesNo);
            if (answer == (int)DialogResult.Cancel)
                return false;

            if (answer == (int)DialogResult.Yes)
                SaveConfig();
            dirty = false;
            return true;
        }

        /// <summary>
        /// The page on another vehicle type's configuration for the joystick chosen.
        /// </summary>
        private void SwitchConfig(string type, bool keepIfUnsaved)
        {
            CancelDetection();
            MainV2.joystick.LoadConfig(type, MainV2.joystick.ConfigDevice, keepIfUnsaved);
            dirty = false;
            ShowAll();
        }

        /// <summary>
        /// As a vehicle connects, the page goes to its type's configuration (unless the joystick is enabled, when it
        /// keeps the one it runs on); as it disconnects, the type can be chosen again.
        /// </summary>
        private void FollowVehicle()
        {
            // not while a window is open over the page, as a button's settings are for the configuration shown
            var vehicle = JoystickBase.VehicleConfigType(MainV2.comPort);
            if (vehicle == lastVehicle || switching || FindForm()?.CanFocus == false)
                return;

            switching = true;
            try
            {
                lastVehicle = vehicle;
                var joy = MainV2.joystick;
                if (vehicle != null && joy != null && !joy.enabled && joy.ConfigType != vehicle)
                {
                    ConfirmLeave(false);
                    SwitchConfig(vehicle, false);
                }
                else
                {
                    ShowAll();
                }
            }
            finally
            {
                switching = false;
            }
        }

        #endregion

        // the page shows the joystick as often as it is sent
        private static int RefreshInterval => Math.Max(1, 1000 / JoystickBase.RateHz);

        /// <summary>
        /// Opens the joystick chosen, for the page to read whether or not it is enabled, with the configuration the page
        /// edits on MainV2.joystick (the enabled joystick, or one the page opens), and shows what it has.
        /// </summary>
        private void OpenJoystick()
        {
            CancelDetection();
            CloseReader();

            var name = CMB_joysticks.Text;
            if (!string.IsNullOrEmpty(name))
            {
                try
                {
                    reader = JoystickBase.getJoyStickByName(name);
                    readOnce = false;
                }
                catch
                {
                    reader = null;
                }
            }

            if (MainV2.joystick == null || !MainV2.joystick.enabled)
                OpenConfigJoystick();

            try
            {
                if (reader != null)
                {
                    axes = reader.GetAxes();
                    buttonCount = reader.getNumButtons();
                }
            }
            catch
            {
                // it has what was found until then
            }

            ShowAll();
        }

        /// <summary>
        /// The configuration the page edits while the joystick isn't enabled: the one for the joystick chosen and the
        /// connected vehicle's type (else the type chosen, at first the one saved last), loaded when the page opens
        /// or another joystick is chosen and kept through Enable and Disable, so what the page shows is what is used and
        /// saved.
        /// </summary>
        private void OpenConfigJoystick()
        {
            var joy = MainV2.joystick;
            var device = CMB_joysticks.Text;
            if (joy == null)
            {
                joy = JoystickBase.Create(() => MainV2.comPort);
                joy.LoadConfig(JoystickBase.DefaultConfigType(MainV2.comPort, device), device);
                dirty = false;
                MainV2.joystick = joy;
            }
            else
            {
                try
                {
                    joy.UnAcquireJoyStick();
                }
                catch
                {
                }

                if (joy.ConfigDevice != device)
                {
                    joy.LoadConfig(JoystickBase.VehicleConfigType(MainV2.comPort) ?? joy.ConfigType, device);
                    dirty = false;
                }
            }

            joy.elevons = CHK_elevons.Checked;
            joy.manual_control = chk_manualcontrol.Checked;
            joy.name = device;
            try
            {
                joy.AcquireJoystick(joy.name);
            }
            catch
            {
                // not plugged in: it still holds the configuration
            }
        }

        private void CloseReader()
        {
            try
            {
                reader?.Dispose();
            }
            catch
            {
            }

            reader = null;
            axes = new List<KeyValuePair<joystickaxis, string>>();
            buttonCount = 0;
            values = new Dictionary<joystickaxis, int>();
            down = new bool[0];
        }

        #region Detect

        private bool IsDetecting(bool forAxis, int row)
        {
            return detection != null && detection.ForAxis == forAxis && detection.Row == row;
        }

        /// <summary>
        /// Listens for AxisDetectTime and gives the channel the axis that moved most. A second click stops it.
        /// </summary>
        private void DetectAxis(int channel)
        {
            if (StopDetection(true, channel) || reader == null)
                return;

            // only the axes the joystick has, so one it doesn't have can't be picked
            var has = new HashSet<joystickaxis>(axes.Select(a => a.Key));
            var min = new Dictionary<joystickaxis, int>();
            var max = new Dictionary<joystickaxis, int>();
            StartDetection(new Detection
            {
                ForAxis = true,
                Row = channel,
                Ends = DateTime.Now + AxisDetectTime,
                Says = MoveIt,
                Step = (read, buttons) =>
                {
                    foreach (var value in read)
                    {
                        if (!has.Contains(value.Key))
                            continue;
                        min[value.Key] = min.TryGetValue(value.Key, out var low) ? Math.Min(low, value.Value) : value.Value;
                        max[value.Key] = max.TryGetValue(value.Key, out var high) ? Math.Max(high, value.Value) : value.Value;
                    }

                    // it listens for the whole time
                    return false;
                },
                Expire = () =>
                {
                    var axis = JoystickBase.MostMovedAxis(min, max, AxisDetectThreshold);
                    if (axis != joystickaxis.None)
                        Change(joy => joy.setAxis(channel, axis));
                    else
                        SayMissed(true, channel, Missed);
                }
            });
        }

        /// <summary>
        /// Listens until a joystick button is pressed, for up to ButtonDetectTime, and gives the row that button. A
        /// second click stops it.
        /// </summary>
        private void DetectButton(int slot)
        {
            if (StopDetection(false, slot) || reader == null)
                return;

            // buttons already down when it starts count once they are let go and pressed again
            HashSet<int> held = null;
            StartDetection(new Detection
            {
                Row = slot,
                Ends = DateTime.Now + ButtonDetectTime,
                Says = PressIt,
                Step = (read, buttons) =>
                {
                    if (held == null)
                    {
                        held = new HashSet<int>(Enumerable.Range(0, buttons.Length).Where(b => buttons[b]));
                        return false;
                    }

                    for (int b = 0; b < buttons.Length; b++)
                    {
                        if (!buttons[b])
                        {
                            held.Remove(b);
                        }
                        else if (!held.Contains(b))
                        {
                            ChooseButton(slot, b);
                            return true;
                        }
                    }

                    return false;
                },
                Expire = () => SayMissed(false, slot, Missed)
            });
        }

        // what a Detect button says while it listens, and for a moment when nothing came
        private const string MoveIt = "Move it", PressIt = "Press it", Missed = "Missed";

        // on its button, for a moment
        private void SayMissed(bool forAxis, int row, string what)
        {
            StartDetection(new Detection {ForAxis = forAxis, Row = row, Ends = DateTime.Now.AddSeconds(2), Says = what});
        }

        private void StartDetection(Detection start)
        {
            detection = start;
            ShowDetection();
        }

        // stops the detection of a row, if it is listening
        private bool StopDetection(bool forAxis, int row)
        {
            if (!IsDetecting(forAxis, row) || detection.Step == null)
                return false;

            CancelDetection();
            return true;
        }

        private void CancelDetection()
        {
            if (detection == null)
                return;

            detection = null;
            ShowDetection();
        }

        // a reading for the detection under way: it ends when it has its answer or its time is up
        private void StepDetection(Dictionary<joystickaxis, int> read, bool[] buttons)
        {
            var current = detection;
            if (current == null)
                return;

            if (current.Step?.Invoke(read, buttons) == true)
            {
                CancelDetection();
            }
            else if (DateTime.Now >= current.Ends)
            {
                CancelDetection();
                current.Expire?.Invoke();
            }
        }

        #endregion

        #region Live readings

        private void timer1_Tick(object sender, EventArgs e)
        {
            // let go of by the toolbar's button, or by another page on it that closed
            if (MainV2.joystick == null)
            {
                OpenConfigJoystick();
                ShowAll();
            }

            FollowVehicle();
            ReadJoystick();
            ReadChannels();
            ShowLive();
        }

        /// <summary>
        /// The chosen joystick's inputs and buttons, and the detection under way.
        /// </summary>
        private void ReadJoystick()
        {
            if (reader == null)
                return;

            IMyJoystickState state;
            try
            {
                state = reader.GetCurrentState();
            }
            catch
            {
                state = null;
            }

            if (state == null)
            {
                // unplugged: shown as not found until it is chosen again
                JoystickLost();
                return;
            }

            readOnce = true;
            values = JoystickBase.ReadAxes(state);
            var buttons = state.GetButtons() ?? new bool[0];
            if (!buttons.SequenceEqual(down))
            {
                down = buttons;
                _buttons.Invalidate();
            }

            StepDetection(values, buttons);
        }

        /// <summary>
        /// The RC channels' outputs. Enabled, the joystick's own loop works them out; otherwise the page does, from the
        /// configuration it edits.
        /// </summary>
        private void ReadChannels()
        {
            var cs = MainV2.comPort.MAV.cs;
            var joy = MainV2.joystick;
            try
            {
                if (joy != null && !joy.enabled && reader != null && joy.IsJoystickValid())
                {
                    joy.elevons = CHK_elevons.Checked;
                    for (int channel = 1; channel <= OverrideFields.Length; channel++)
                    {
                        if (joy.getJoystickAxis(channel) != joystickaxis.None)
                            OverrideFields[channel - 1].SetValue(cs, joy.getValueForChannel(channel));
                    }
                }
            }
            catch
            {
                // unplugged: the reader shows it
            }

            for (int i = 0; i < outputs.Length; i++)
                outputs[i] = (short)OverrideFields[i].GetValue(cs);
        }

        private void JoystickLost()
        {
            // opened again once it is listed, unless it never read (then only after the list changes)
            if (readOnce)
                reopenTries = MaxReopenTries;
            readOnce = false;

            // the configuration's hold on it, which reading would only fail on until it is back
            var joy = MainV2.joystick;
            if (joy != null && !joy.enabled)
            {
                try
                {
                    joy.UnAcquireJoyStick();
                }
                catch
                {
                }
            }

            CancelDetection();
            CloseReader();
            ShowAll();

            // still plugged in if it only stopped reading: looked for once, as no notification will come
            DevicesMayHaveChanged();
        }

        /// <summary>
        /// Follows the joysticks JoystickDevices lists as devices are plugged in or out, until the page closes.
        /// </summary>
        private void StartDeviceWatch()
        {
            watching = true;

            pendingRetry = new System.Windows.Forms.Timer { Interval = 500 };
            pendingRetry.Tick += (s, e) =>
            {
                pendingRetry.Stop();
                ShowPendingDevices();
            };

            JoystickDevices.Listed += JoystickDevices_Listed;
        }

        private void StopDeviceWatch()
        {
            watching = false;
            JoystickDevices.Listed -= JoystickDevices_Listed;

            pendingRetry?.Dispose();
            pendingRetry = null;
            pendingDevices = null;
        }

        private void JoystickDevices_Listed(IList<string> devices)
        {
            if (watching)
                DevicesListed(devices);
        }

        /// <summary>
        /// A device may have come or gone without a notification: the joysticks listed again shortly.
        /// </summary>
        private void DevicesMayHaveChanged()
        {
            if (watching)
                JoystickDevices.Changed();
        }

        private void ShowPendingDevices()
        {
            var devices = pendingDevices;
            pendingDevices = null;
            if (devices != null && watching)
                DevicesListed(devices);
        }

        /// <summary>
        /// The joysticks plugged in, in the list; the one chosen opened again as it is plugged back in (or the one last
        /// used, or the first, when none was there to choose), and shown as not found when it is unplugged.
        /// </summary>
        private void DevicesListed(IList<string> devices)
        {
            if (startup || IsDisposed)
                return;

            // not while a dialog is open (it disables the window, natively: CanFocus reads that), a list is dropped
            // down or the configuration is switching: shown once it can be
            var form = FindForm();
            if (form == null || !form.CanFocus || DropList.IsOpen || switching)
            {
                pendingDevices = devices;
                pendingRetry.Stop();
                pendingRetry.Start();
                return;
            }

            unlisted = false;
            var listed = devices.ToList();
            if (!listed.SequenceEqual(devicesListed))
            {
                devicesListed = listed;
                reopenTries = MaxReopenTries;
                ShowDevices(listed);
            }

            var chosen = CMB_joysticks.Text;
            var plugged = !string.IsNullOrEmpty(chosen) && listed.Contains(chosen);

            if (reader != null)
            {
                // unplugged on Linux, where reading it gives its last state rather than failing (DirectInput fails)
                if (JoystickBase.pid == PlatformID.Unix && !string.IsNullOrEmpty(chosen) && !plugged)
                    JoystickLost();
                return;
            }

            if (string.IsNullOrEmpty(chosen))
            {
                // none was plugged in to choose: the one last used, else the first
                if (listed.Count == 0)
                    return;

                var saved = Settings.Instance["joystick_name"];
                listing = true;
                CMB_joysticks.SelectedItem = listed.Contains(saved) ? saved : listed[0];
                listing = false;
            }
            else if (!plugged)
            {
                return;
            }

            if (reopenTries <= 0)
                return;

            reopenTries--;
            JoystickChosen();
        }

        /// <summary>
        /// The joysticks listed, keeping the one chosen (whose configuration is shown) while it is unplugged.
        /// </summary>
        private void ShowDevices(IList<string> listed)
        {
            var chosen = CMB_joysticks.Text;
            var items = listed.ToList();
            if (!string.IsNullOrEmpty(chosen) && !items.Contains(chosen))
                items.Add(chosen);

            if (items.SequenceEqual(CMB_joysticks.Items.Cast<object>().Select(item => item.ToString())))
                return;

            listing = true;
            CMB_joysticks.BeginUpdate();
            CMB_joysticks.Items.Clear();
            foreach (var item in items)
                CMB_joysticks.Items.Add(item);
            if (!string.IsNullOrEmpty(chosen))
                CMB_joysticks.SelectedItem = chosen;
            CMB_joysticks.EndUpdate();
            listing = false;
        }

        #endregion

        private void BUT_enable_Click(object sender, EventArgs e)
        {
            if (MainV2.joystick == null || MainV2.joystick.enabled == false)
            {
                // the configuration the page shows, edits included, not the files again
                if (MainV2.joystick == null)
                    OpenConfigJoystick();
                var joy = MainV2.joystick;

                joy.elevons = CHK_elevons.Checked;
                joy.manual_control = chk_manualcontrol.Checked;

                //show error message if a joystick is not connected when Enable is clicked
                if (!joy.start(CMB_joysticks.Text))
                {
                    AskToPlugIn();
                    // the page's own again, to edit
                    OpenConfigJoystick();
                    return;
                }

                Settings.Instance["joystick_name"] = CMB_joysticks.Text;
            }
            else
            {
                // the page goes on editing the same configuration, on the joystick it has
                MainV2.joystick.enabled = false;

                MainV2.joystick.clearRCOverride();
            }

            ShowState();
        }

        private void BUT_save_Click(object sender, EventArgs e)
        {
            if (MainV2.joystick == null)
            {
                AskToPlugIn();
                return;
            }

            SaveConfig();
        }

        /// <summary>
        /// Writes the configuration to its vehicle type's files for its joystick, and the page's options.
        /// </summary>
        private void SaveConfig()
        {
            try
            {
                MainV2.joystick.saveconfig();
            }
            catch (Exception ex)
            {
                CustomMessageBox.Show("Couldn't save the joystick's settings: " + ex.Message, Text);
                return;
            }

            dirty = false;
            Settings.Instance["joy_elevons"] = CHK_elevons.Checked.ToString();
            Settings.Instance["joy_manual_control"] = chk_manualcontrol.Checked.ToString();

            // the page opens on this joystick next time
            if (!string.IsNullOrEmpty(MainV2.joystick.ConfigDevice))
                Settings.Instance["joystick_name"] = MainV2.joystick.ConfigDevice;
        }

        private void CMB_joysticks_Click(object sender, EventArgs e)
        {
            // looked for again, in case a device came without a notification
            reopenTries = MaxReopenTries;
            JoystickDevices.Refresh();
        }

        private void CMB_joysticks_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (startup || listing)
                return;

            JoystickChosen();
        }

        private void JoystickChosen()
        {
            var joy = MainV2.joystick;
            if (joy != null && !joy.enabled && joy.ConfigDevice != CMB_joysticks.Text)
                ConfirmLeave(false);

            OpenJoystick();
        }

        /// <summary>What the button's function needs set, in a window of its own.</summary>
        private void ShowButtonSettings(int slot)
        {
            using (var window = SettingsWindow(slot))
            {
                if (window == null || window.ShowDialog(this) != DialogResult.OK)
                    return;
            }

            dirty = true;
            _buttons.Invalidate();
        }

        private static JoyButtonDialog SettingsWindow(int slot)
        {
            switch (ButtonOf(slot).function)
            {
                case buttonfunction.ChangeMode:
                    return new Joy_ChangeMode(slot);
                case buttonfunction.Mount_Mode:
                    return new Joy_Mount_Mode(slot);
                case buttonfunction.Do_Repeat_Relay:
                    return new Joy_Do_Repeat_Relay(slot);
                case buttonfunction.Do_Repeat_Servo:
                    return new Joy_Do_Repeat_Servo(slot);
                case buttonfunction.Do_Set_Relay:
                    return new Joy_Do_Set_Relay(slot);
                case buttonfunction.Do_Set_Servo:
                    return new Joy_Do_Set_Servo(slot);
                case buttonfunction.Button_axis0:
                case buttonfunction.Button_axis1:
                    return new Joy_Button_axis(slot);
                default:
                    return null;
            }
        }

        private void JoystickSetup_FormClosed(object sender, FormClosedEventArgs e)
        {
            ClosePage();
        }

        private void CHK_elevons_CheckedChanged(object sender, EventArgs e)
        {
            if (MainV2.joystick != null)
                MainV2.joystick.elevons = CHK_elevons.Checked;
            if (!startup)
                dirty = true;
        }

        private void chk_manualcontrol_CheckedChanged(object sender, EventArgs e)
        {
            if (MainV2.joystick != null)
                MainV2.joystick.manual_control = chk_manualcontrol.Checked;
            if (!startup)
                dirty = true;
            // it has only the first channels, each as something else
            _channels.Invalidate();
        }

        public void Deactivate()
        {
            ClosePage();
        }

        private void ClosePage()
        {
            // a window's page is closed twice
            if (!opened)
                return;

            opened = false;
            timer1.Stop();
            StopDeviceWatch();
            if (openPage == this)
                openPage = null;

            // closed with changes unsaved
            ConfirmLeave(false);

            fineTimer?.Dispose();
            fineTimer = null;
            detection = null;
            CloseReader();

            if (MainV2.joystick != null && MainV2.joystick.enabled == false)
            {
                MainV2.joystick.UnAcquireJoyStick();
                MainV2.joystick = null;
            }
        }

        private void but_export_Click(object sender, EventArgs e)
        {
            SaveFileDialog sfd = new SaveFileDialog();
            sfd.Filter = "Joystick config files (*.joycfg)|*.joycfg|All files (*.*)|*.*";
            if (sfd.ShowDialog() == DialogResult.OK)
            {
                SaveConfig();
                try
                {
                    MainV2.joystick.ExportConfig(sfd.FileName);
                }
                catch (Exception ex)
                {
                    CustomMessageBox.Show("Couldn't export the joystick settings: " + ex.Message, Text);
                }
            }
        }

        private void but_import_Click(object sender, EventArgs e)
        {
            if (CustomMessageBox.Show("The settings in the file replace those saved here. Export yours first if you want to keep them.", "Import joystick settings", MessageBoxButtons.OKCancel) == (int)DialogResult.OK)
            {
                OpenFileDialog ofd = new OpenFileDialog();
                ofd.Filter = "Joystick config files (*.joycfg)|*.joycfg|All files (*.*)|*.*";
                if (ofd.ShowDialog() == DialogResult.OK)
                {
                    try
                    {
                        MainV2.joystick.ImportConfig(ofd.FileName);
                    }
                    catch (Exception ex)
                    {
                        CustomMessageBox.Show("Couldn't import the joystick settings: " + ex.Message,
                            "Import joystick settings");
                        return;
                    }

                    // the imported configuration for the type shown
                    SwitchConfig(MainV2.joystick.ConfigType, false);
                }
            }
        }
    }
}
