using MissionPlanner.Controls;
using MissionPlanner.Utilities;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;


namespace MissionPlanner.Joystick
{
    public partial class JoystickSetup : MyUserControl, IDeactivate
    {
        bool startup = true;

        private const int MaxChannels = 16;
        private const int MaxButtonRows = 16;

        // how long Detect listens for an axis and for a button, and how far (of 65535) an axis must travel to be
        // picked over a hat
        private static readonly TimeSpan AxisDetectTime = TimeSpan.FromSeconds(3);
        private static readonly TimeSpan ButtonDetectTime = TimeSpan.FromSeconds(10);
        private const int AxisDetectThreshold = 16000;

        // every button on the page is this size, and the channel and button rows this tall
        private static readonly Size ButtonSize = new Size(80, 23);
        private const int RowHeight = 29;

        // the button rows' columns
        private const int ButtonNameX = 8;
        private const int ButtonNumberX = 58;
        private const int ButtonDetectX = 134;
        private const int ButtonBarX = 220;
        private const int ButtonActionX = 326;
        private const int ButtonSettingsX = 462;

        // the channels' outputs, as the vehicle and the HUD get them
        private static readonly FieldInfo[] OverrideFields = Enumerable.Range(1, 18)
            .Select(channel => typeof(CurrentState).GetField("rcoverridech" + channel)).ToArray();

        // the window open, if any: there is only ever one, as each edits MainV2.joystick
        private static Form openWindow;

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

            var form = new JoystickSetup().ShowUserControl(false);
            openWindow = form;
            form.FormClosed += (s, e) =>
            {
                if (openWindow == form)
                    openWindow = null;
            };
            form.Show();
        }

        public JoystickSetup()
        {
            InitializeComponent();

            // the window's title (ShowUserControl takes it from Text)
            Text = "Joystick configuration";

            // the timer shows what the joystick reads once the page is built, at the send rate; it builds nothing
            timer1.Enabled = false;

            MissionPlanner.Utilities.Tracking.AddPage(this.GetType().ToString(), this.Text);
        }

        // left to right: the joystick's own inputs, the RC channels made from them, and the button assignments
        private GroupBox inputsGroup;
        private GroupBox channelsGroup;
        private GroupBox buttonsGroup;
        private Label inputsInfo;
        private Label inputsButtonsLabel;
        private ButtonGrid inputsButtons;
        private Label buttonsInfo;
        private Label[] buttonsHeadings;
        private Label rateLabel;
        private NumericUpDown rateBox;
        private readonly Dictionary<joystickaxis, InputRow> inputRows = new Dictionary<joystickaxis, InputRow>();
        private readonly List<JoystickAxis> channelRows = new List<JoystickAxis>();
        private readonly List<ButtonRow> buttonRows = new List<ButtonRow>();

        // the joystick chosen above, which the page reads whether or not it is enabled
        private JoystickBase reader;

        // what Detect is listening for, if anything
        private Detection detection;

        // refilling the joystick list, which moves its selection on the way
        private bool listing;

        // The joysticks are listed when a device is plugged in or out (Windows' device notifications, through MainV2, or
        // /dev/input changing on Linux): once the notifications settle, and again a little later, as DirectInput can list
        // a joystick a moment after its device arrives. Each listing runs on another thread (DirectInput can take a while)
        // and is handed to DevicesListed.
        private const int ListSettleMs = 500;
        private const int ListAgainMs = 2500;
        private System.Windows.Forms.Timer listSettle;
        private System.Windows.Forms.Timer listAgain;
        private FileSystemWatcher inputWatch;
        private bool watching;

        // a listing under way, and another asked for meanwhile
        private bool listingDevices;
        private bool listWanted;

        // what the last listing found
        private List<string> devicesListed = new List<string>();

        // a listing that came while it couldn't be shown (a dialog open, the list dropped down, the configuration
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

        // an input's row: its name, a bar of where it is, and its value
        private class InputRow
        {
            public Label Name;
            public HorizontalProgressBar2 Bar;
            public Label Value;
            public bool Hat;
        }

        // a button function's row: the joystick button that triggers it, Detect, whether that button is down, the
        // function and its settings
        private class ButtonRow
        {
            public Control[] Controls;
            public ChoiceBox Number;
            public MyButton Detect;
            public HorizontalProgressBar Bar;
        }

        // a Detect under way: the row that started it, until when it listens, how its button shows it, what it does
        // with each reading (true once it has its answer) and what it does when the time is up
        private class Detection
        {
            public object Owner;
            public DateTime Ends;
            public Action<bool> Show;
            public Func<Dictionary<joystickaxis, int>, bool[], bool> Step;
            public Action Expire;
        }

        private const int InputNameWidth = 170;
        private const int InputBarWidth = 110;
        private const int InputValueWidth = 60;
        private const int InputRowHeight = 22;

        private static GroupBox CreateGroup(string title)
        {
            // sized by LayoutPage from what it holds: AutoSize catches up with new rows only on a later layout, and the
            // groups placed beside it by the stale size overlap it
            return new GroupBox
            {
                Text = title,
                AutoSize = false,
                Padding = new Padding(6)
            };
        }

        /// <summary>
        /// Whether the page shows a control: Control.Visible reads false for all of them until the window is shown, and
        /// the page lays out before that.
        /// </summary>
        private bool Shown(Control control)
        {
            if (control == inputsButtons || control == inputsButtonsLabel)
                return inputsButtons.Count > 0;
            if (control == buttonsInfo)
                return buttonRows.Count == 0;
            if (buttonsHeadings.Contains(control))
                return buttonRows.Count > 0;
            return true;
        }

        /// <summary>A group sized to what it shows, with its padding below and to the right.</summary>
        private void FitGroup(GroupBox group)
        {
            var shown = group.Controls.Cast<Control>().Where(Shown).ToList();
            var width = shown.Count == 0 ? 0 : shown.Max(control => control.Right);
            var height = shown.Count == 0 ? 0 : shown.Max(control => control.Bottom);

            // wide enough for its title too
            var title = TextRenderer.MeasureText(group.Text, group.Font).Width + 16;
            group.Size = new Size(Math.Max(width + group.Padding.Right + 2, title),
                height + group.Padding.Bottom + 2);
        }

        /// <summary>
        /// The input rows and buttons under the text, wherever its font (the theme's) wraps it to.
        /// </summary>
        private void ArrangeInputs()
        {
            var y = inputsInfo.Top + inputsInfo.PreferredSize.Height + 8;
            foreach (var row in inputRows.Values.OrderBy(row => row.Name.Top))
            {
                row.Name.Top = y;
                row.Bar.Top = y + 3;
                row.Value.Top = y;
                y += InputRowHeight + 2;
            }

            inputsButtonsLabel.Top = y + 6;
            inputsButtons.Top = inputsButtonsLabel.Top + inputsButtonsLabel.PreferredHeight + 4;
        }

        private void Joystick_Load(object sender, EventArgs e)
        {
            SuspendLayout();

            listing = true;
            try
            {
                foreach (var device in JoystickBase.getDevices())
                    CMB_joysticks.Items.Add(device);
            }
            catch
            {
                listing = false;
                ResumeLayout();
                CustomMessageBox.Show("Error getting joystick list: do you have the directx redist installed?");
                BeginInvoke((Action)(() => FindForm()?.Close()));
                return;
            }

            // the joystick last used if it is plugged in, else the first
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

            // which vehicle type's configuration to edit
            vehicleBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            vehicleBox.SelectedIndexChanged += vehicleBox_SelectedIndexChanged;
            vehicleTip = new ToolTip();
            vehicleTip.SetToolTip(vehicleBox,
                "The vehicle type whose configuration for this joystick is shown, used and saved: each joystick has one " +
                "for each type.\nThe connected vehicle's type while one is connected, and kept while the joystick is " +
                "enabled; with neither, choose any to edit it.\nA type marked (new) has none saved yet: it starts from " +
                "the configuration shown, and Save keeps it as that type's.");
            Controls.Add(vehicleBox);
            lastVehicle = JoystickBase.VehicleConfigType(MainV2.comPort);

            // how often the joystick is read and sent, for every joystick, taking effect at once
            rateLabel = new Label { AutoSize = true, Text = "Send Rate (Hz)" };
            rateBox = new NumericUpDown
            {
                Minimum = JoystickBase.MinRateHz,
                Maximum = JoystickBase.MaxRateHz,
                Increment = 5,
                Value = JoystickBase.RateHz,
                Width = 55
            };
            rateBox.ValueChanged += (s, ev) =>
            {
                JoystickBase.RateHz = (int)rateBox.Value;
                timer1.Interval = RefreshInterval;
            };
            Controls.AddRange(new Control[] { rateLabel, rateBox });

            // the groups, filled before they go on the page so it lays them out once
            inputsGroup = CreateGroup("Joystick inputs");
            inputsInfo = new Label { AutoSize = true, Location = new Point(8, 20) };
            inputsButtonsLabel = new Label { AutoSize = true, Text = "Buttons" };
            inputsButtons = new ButtonGrid();
            inputsGroup.Controls.AddRange(new Control[] { inputsInfo, inputsButtonsLabel, inputsButtons });

            channelsGroup = CreateGroup("RC channels");

            buttonsGroup = CreateGroup("Buttons");
            buttonsInfo = new Label
            {
                AutoSize = true,
                Location = new Point(ButtonNameX, 20),
                Text = "Shown once the joystick is found."
            };
            buttonsHeadings = new[]
            {
                new Label { AutoSize = true, Location = new Point(ButtonNumberX, 20), Text = "Joystick button" },
                new Label { AutoSize = true, Location = new Point(ButtonBarX, 20), Text = "Pressed" },
                new Label { AutoSize = true, Location = new Point(ButtonActionX, 20), Text = "Function" }
            };
            buttonsGroup.Controls.Add(buttonsInfo);
            buttonsGroup.Controls.AddRange(buttonsHeadings);

            // the joystick and the configuration the page edits, and the rows that show them
            OpenJoystick();

            Controls.AddRange(new Control[] { inputsGroup, channelsGroup, buttonsGroup });

            // once, with everything on the page
            ThemeManager.ApplyThemeTo(this);

            ResumeLayout(true);
            LayoutPage();

            if (MainV2.joystick != null && MainV2.joystick.enabled)
                BUT_enable.Text = "Disable";

            startup = false;
            dirty = false;
            fineTimer = JoystickBase.FineTimer();
            timer1.Interval = RefreshInterval;
            timer1.Start();

            devicesListed = CMB_joysticks.Items.Cast<object>().Select(item => item.ToString()).ToList();
            StartDeviceWatch();
        }

        // the vehicle type of the configuration the page edits, and its tip
        private ComboBox vehicleBox;
        private ToolTip vehicleTip;

        // refilling the vehicle box, which moves its selection on the way
        private bool choosingVehicle;

        // the connected vehicle's configuration type when last looked (null with none), and a switch to it under way
        private string lastVehicle;
        private bool switching;

        // the configuration has changes Save hasn't written
        private bool dirty;

        private class VehicleChoice
        {
            public string Type;
            public string Text;
            public override string ToString() => Text;
        }

        /// <summary>
        /// The vehicle types in the box, (new) for those with no configuration saved for the joystick, the one the page
        /// edits chosen; it can be changed while no vehicle is connected and the joystick isn't enabled.
        /// </summary>
        private void ShowVehicleBox()
        {
            var joy = MainV2.joystick;
            var device = joy?.ConfigDevice ?? CMB_joysticks.Text;

            choosingVehicle = true;
            vehicleBox.BeginUpdate();
            vehicleBox.Items.Clear();
            foreach (var type in JoystickBase.ConfigTypes)
            {
                var saved = JoystickBase.ConfigSaved(type, device) || JoystickBase.ConfigSaved(type, "");
                vehicleBox.Items.Add(new VehicleChoice
                {
                    Type = type,
                    Text = JoystickBase.ConfigTypeName(type) + (saved ? "" : " (new)")
                });
            }

            vehicleBox.SelectedIndex = Math.Max(0, Array.IndexOf(JoystickBase.ConfigTypes, joy?.ConfigType ?? ""));
            vehicleBox.EndUpdate();
            choosingVehicle = false;

            vehicleBox.Enabled = joy != null && !joy.enabled && JoystickBase.VehicleConfigType(MainV2.comPort) == null;

            // as wide as its longest choice
            vehicleBox.Width = vehicleBox.Items.Cast<object>()
                .Max(item => TextRenderer.MeasureText(item.ToString(), vehicleBox.Font).Width) + 28;
        }

        private void vehicleBox_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (startup || choosingVehicle || !(vehicleBox.SelectedItem is VehicleChoice choice))
                return;

            var joy = MainV2.joystick;
            if (joy == null || joy.enabled || choice.Type == joy.ConfigType)
                return;

            if (!ConfirmLeave(true))
            {
                // staying on the one shown
                ShowVehicleBox();
                return;
            }

            // a type with none saved starts from what is shown
            SwitchConfig(choice.Type, true);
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
                "Save the changes to the " + JoystickBase.ConfigTypeName(joy.ConfigType) + " configuration for " +
                (string.IsNullOrEmpty(joy.ConfigDevice) ? "this joystick" : joy.ConfigDevice) + "?",
                "Joystick configuration",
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
            SuspendLayout();
            CancelDetection();
            MainV2.joystick.LoadConfig(type, MainV2.joystick.ConfigDevice, keepIfUnsaved);
            dirty = false;
            BuildChannelRows();
            BuildButtonRows();
            ThemeManager.ApplyThemeTo(channelsGroup);
            ThemeManager.ApplyThemeTo(buttonsGroup);
            ResumeLayout(true);
            LayoutPage();
        }

        /// <summary>
        /// As a vehicle connects, the page goes to its type's configuration (unless the joystick is enabled, when it
        /// keeps the one it runs on); as it disconnects, the type can be chosen again.
        /// </summary>
        private void FollowVehicle()
        {
            var vehicle = JoystickBase.VehicleConfigType(MainV2.comPort);
            if (vehicle == lastVehicle || switching)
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
                    ShowVehicleBox();
                }
            }
            finally
            {
                switching = false;
            }
        }

        // the page shows the joystick as often as it is sent
        private static int RefreshInterval => Math.Max(1, 1000 / JoystickBase.RateHz);

        /// <summary>
        /// The top row (the joystick, its buttons and the loaded configuration, with the options at the right end), the
        /// groups side by side under it, and the page (and its window) sized to them.
        /// </summary>
        private void LayoutPage()
        {
            var rowCenter = CMB_joysticks.Top + CMB_joysticks.Height / 2;
            int CenterTop(Control control) => rowCenter - control.Height / 2;

            label5.Top = CenterTop(label5);
            var x = CMB_joysticks.Right + 6;
            foreach (var button in new Control[] { BUT_enable, BUT_save, but_export, but_import })
            {
                button.Bounds = new Rectangle(new Point(x, rowCenter - ButtonSize.Height / 2), ButtonSize);
                x = button.Right + 6;
            }

            ShowVehicleBox();
            label14.AutoSize = true;
            label14.Location = new Point(x + 6, CenterTop(label14));
            vehicleBox.Location = new Point(label14.Right + 4, CenterTop(vehicleBox));

            ArrangeInputs();
            foreach (var group in new[] { inputsGroup, channelsGroup, buttonsGroup })
                FitGroup(group);

            var top = Math.Max(CMB_joysticks.Bottom, BUT_enable.Bottom) + 8;
            inputsGroup.Location = new Point(5, top);
            channelsGroup.Location = new Point(inputsGroup.Right + 6, top);
            buttonsGroup.Location = new Point(channelsGroup.Right + 6, top);

            // the options at the right end, in this order, each with the gap after it (the rate's label sits next to
            // its box)
            var options = new (Control Control, int Gap)[]
            {
                (CHK_elevons, 12), (chk_manualcontrol, 12), (rateLabel, 4), (rateBox, 0)
            };
            var optionsWidth = options.Sum(option => option.Control.Width + option.Gap);
            var right = Math.Max(buttonsGroup.Right, vehicleBox.Right + 24 + optionsWidth);
            var optionX = right - optionsWidth;
            foreach (var option in options)
            {
                option.Control.Location = new Point(optionX, CenterTop(option.Control));
                optionX = option.Control.Right + option.Gap;
            }

            var bottom = new Control[] { inputsGroup, channelsGroup, buttonsGroup }.Max(group => group.Bottom);
            Size = new Size(right + 10, bottom + 10);
        }

        /// <summary>
        /// Opens the joystick chosen above, for the page to read whether or not it is enabled, with the configuration
        /// the page edits on MainV2.joystick (the enabled joystick, or one the page opens), and lays out the inputs and
        /// button rows the joystick has.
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

            BuildInputRows();
            BuildChannelRows();
            BuildButtonRows();
        }

        /// <summary>
        /// The configuration the page edits while the joystick isn't enabled: the one for the joystick chosen above and
        /// the connected vehicle's type (else the type chosen, at first the one saved last), loaded when the page opens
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
        }

        /// <summary>
        /// One bar per input the joystick has, named as the joystick names it, with the axis to choose for it, and its
        /// buttons.
        /// </summary>
        private void BuildInputRows()
        {
            inputsGroup.SuspendLayout();

            foreach (var row in inputRows.Values)
            {
                foreach (var control in new Control[] { row.Name, row.Bar, row.Value })
                {
                    inputsGroup.Controls.Remove(control);
                    control.Dispose();
                }
            }

            inputRows.Clear();

            // the text first, so the rows start under however many lines it wraps to
            var rowWidth = InputNameWidth + InputBarWidth + InputValueWidth;
            inputsInfo.MaximumSize = new Size(rowWidth, 0);
            inputsInfo.Text = reader != null
                ? "Move a control to see which input it is. Choose the name in brackets for an RC channel."
                : "Joystick not found. Plug it in and it shows here.";

            var y = inputsInfo.Top + inputsInfo.PreferredSize.Height + 8;
            var axes = new List<KeyValuePair<joystickaxis, string>>();
            try
            {
                if (reader != null)
                    axes = reader.GetAxes();
            }
            catch
            {
            }

            foreach (var axis in axes)
            {
                var row = new InputRow
                {
                    Hat = axis.Key == joystickaxis.Hatud1 || axis.Key == joystickaxis.Hatlr2
                };
                row.Name = new Label
                {
                    AutoSize = false,
                    AutoEllipsis = true,
                    Location = new Point(8, y),
                    Size = new Size(InputNameWidth, InputRowHeight),
                    TextAlign = ContentAlignment.MiddleLeft,
                    Text = axis.Value + " (" + axis.Key + ")"
                };
                row.Bar = new HorizontalProgressBar2
                {
                    Location = new Point(row.Name.Right, y + 3),
                    Size = new Size(InputBarWidth, InputRowHeight - 6),
                    Minimum = 0,
                    // a hat reads its angle x100, -1 when centred
                    Maximum = row.Hat ? 36000 : 65535,
                    DrawLabel = false
                };
                row.Value = new Label
                {
                    AutoSize = false,
                    Location = new Point(row.Bar.Right, y),
                    Size = new Size(InputValueWidth, InputRowHeight),
                    TextAlign = ContentAlignment.MiddleRight
                };
                inputsGroup.Controls.AddRange(new Control[] { row.Name, row.Bar, row.Value });
                inputRows[axis.Key] = row;
                y += InputRowHeight + 2;
            }

            // the buttons, numbered as the button rows number them
            var buttons = 0;
            try
            {
                buttons = reader?.getNumButtons() ?? 0;
            }
            catch
            {
            }

            inputsButtonsLabel.Visible = inputsButtons.Visible = buttons > 0;
            inputsButtonsLabel.Location = new Point(8, y + 6);
            inputsButtons.Location = new Point(8, inputsButtonsLabel.Top + inputsButtonsLabel.PreferredHeight + 4);
            inputsButtons.Width = rowWidth;
            inputsButtons.Count = buttons;

            inputsGroup.ResumeLayout(false);
        }

        /// <summary>
        /// A row per RC channel, from the configuration the page edits, under its column headings.
        /// </summary>
        private void BuildChannelRows()
        {
            channelsGroup.SuspendLayout();

            foreach (var row in channelRows)
            {
                channelsGroup.Controls.Remove(row);
                row.Dispose();
            }

            channelRows.Clear();

            var y = 20 + label8.PreferredHeight + 4;
            var axes = Enum.GetValues(typeof(joystickaxis));
            for (int a = 1; a <= MaxChannels; a++)
            {
                var config = MainV2.joystick.getChannel(a);

                var ax = new JoystickAxis()
                {
                    ChannelNo = a,
                    Label = "RC " + a,
                    AxisArray = axes,
                    ChannelValue = config.axis.ToString(),
                    ExpoValue = config.expo.ToString(),
                    ReverseValue = config.reverse,
                    Location = new Point(6, y),
                    Name = "axis" + a
                };

                ax.Detect = () => DetectAxis(ax);
                ax.Reverse = () =>
                {
                    MainV2.joystick?.setReverse(ax.ChannelNo, ax.ReverseValue);
                    dirty = true;
                };
                ax.SetAxis = () =>
                {
                    MainV2.joystick?.setAxis(ax.ChannelNo,
                        (joystickaxis)Enum.Parse(typeof(joystickaxis), ax.ChannelValue));
                    dirty = true;
                };
                ax.Expo = () =>
                {
                    if (int.TryParse(ax.ExpoValue, out int expoValue))
                    {
                        MainV2.joystick?.setExpo(ax.ChannelNo, expoValue);
                        dirty = true;
                    }
                };

                channelsGroup.Controls.Add(ax);
                channelRows.Add(ax);

                y += ax.Height;
            }

            // the headings over their columns
            var first = channelRows[0];
            foreach (var (heading, column) in new[]
                     {
                         (label8, first.AxisColumn), (label7, first.OutputColumn), (label6, first.ExpoColumn),
                         (label9, first.ReverseColumn)
                     })
            {
                heading.Parent = channelsGroup;
                heading.Location = new Point(first.Left + column, 20);
            }

            channelsGroup.ResumeLayout(false);
        }

        /// <summary>
        /// A row per button function the joystick has buttons for (up to MaxButtonRows), from the configuration the
        /// page edits.
        /// </summary>
        private void BuildButtonRows()
        {
            buttonsGroup.SuspendLayout();

            foreach (var row in buttonRows)
            {
                foreach (var control in row.Controls)
                {
                    buttonsGroup.Controls.Remove(control);
                    control.Dispose();
                }
            }

            buttonRows.Clear();

            var buttons = 0;
            try
            {
                buttons = reader?.getNumButtons() ?? 0;
            }
            catch
            {
            }

            var count = Math.Min(MaxButtonRows, buttons);
            buttonsInfo.Visible = count == 0;
            foreach (var heading in buttonsHeadings)
                heading.Visible = count > 0;

            var y = 20 + label8.PreferredHeight + 4;
            for (int f = 0; f < count; f++)
                buttonRows.Add(BuildButtonRow(f, y + f * RowHeight, buttons));

            buttonsGroup.ResumeLayout(false);
        }

        private ButtonRow BuildButtonRow(int index, int y, int joystickButtons)
        {
            var joy = MainV2.joystick;
            var config = joy.getButton(index);
            joy.setButton(index, config);

            var row = new ButtonRow();

            var label = new Label
            {
                AutoSize = false,
                Location = new Point(ButtonNameX, y),
                Size = new Size(ButtonNumberX - ButtonNameX, RowHeight),
                TextAlign = ContentAlignment.MiddleLeft,
                Text = "But " + (index + 1)
            };

            // none (-1), or one of the joystick's buttons (and the one set, should it have fewer)
            var last = Math.Max(joystickButtons - 1, config.buttonno);
            row.Number = new ChoiceBox
            {
                Location = new Point(ButtonNumberX, y + 4),
                Size = new Size(ButtonDetectX - 6 - ButtonNumberX, 21),
                Items = Enumerable.Range(-1, last + 2).Select(number => (object)number.ToString()).ToArray()
            };
            row.Number.Text = config.buttonno.ToString();
            if (row.Number.SelectedItem == null)
                row.Number.Text = "-1";
            row.Number.SelectedItemChanged += (s, e) =>
            {
                MainV2.joystick?.changeButton(index, int.Parse(row.Number.Text));
                dirty = true;
            };

            row.Detect = new MyButton
            {
                Location = new Point(ButtonDetectX, y + 3),
                Size = ButtonSize,
                Text = "Detect"
            };
            row.Detect.Click += (s, e) => DetectButton(row);

            row.Bar = new HorizontalProgressBar
            {
                Location = new Point(ButtonBarX, y + 4),
                Size = new Size(ButtonActionX - 6 - ButtonBarX, 21)
            };

            var action = new ChoiceBox
            {
                Location = new Point(ButtonActionX, y + 4),
                Size = new Size(ButtonSettingsX - 6 - ButtonActionX, 21),
                Tag = index.ToString(),
                Name = "cmbaction" + index,
                Items = Enum.GetNames(typeof(buttonfunction)).Cast<object>().ToArray()
            };
            action.Text = config.function.ToString();
            action.SelectedItemChanged += cmbaction_SelectedIndexChanged;

            var settings = new MyButton
            {
                Location = new Point(ButtonSettingsX, y + 3),
                Size = ButtonSize,
                Text = "Settings",
                Tag = action
            };
            settings.Click += but_settings_Click;

            row.Controls = new Control[] { label, row.Number, row.Detect, row.Bar, action, settings };
            buttonsGroup.Controls.AddRange(row.Controls);
            return row;
        }

        #region Detect

        /// <summary>
        /// Listens for AxisDetectTime and gives the channel the axis that moved most. A second click stops it.
        /// </summary>
        private void DetectAxis(JoystickAxis ax)
        {
            if (StopDetection(ax) || reader == null)
                return;

            // only the axes the joystick has, so one it doesn't have can't be picked
            HashSet<joystickaxis> axes;
            try
            {
                axes = new HashSet<joystickaxis>(reader.GetAxes().Select(a => a.Key));
            }
            catch
            {
                return;
            }

            var min = new Dictionary<joystickaxis, int>();
            var max = new Dictionary<joystickaxis, int>();
            StartDetection(new Detection
            {
                Owner = ax,
                Ends = DateTime.Now + AxisDetectTime,
                Show = detecting => ax.Detecting = detecting,
                Step = (values, buttons) =>
                {
                    foreach (var value in values)
                    {
                        if (!axes.Contains(value.Key))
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
                        ax.ChannelValue = axis.ToString();
                }
            });
        }

        /// <summary>
        /// Listens until a joystick button is pressed, for up to ButtonDetectTime, and gives the row that button. A
        /// second click stops it.
        /// </summary>
        private void DetectButton(ButtonRow row)
        {
            if (StopDetection(row) || reader == null)
                return;

            // buttons already down when it starts count once they are let go and pressed again
            HashSet<int> held = null;
            StartDetection(new Detection
            {
                Owner = row,
                Ends = DateTime.Now + ButtonDetectTime,
                Show = detecting => row.Detect.Text = detecting ? "Detecting..." : "Detect",
                Step = (values, buttons) =>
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
                            row.Number.Text = b.ToString();
                            return true;
                        }
                    }

                    return false;
                }
            });
        }

        private void StartDetection(Detection start)
        {
            CancelDetection();
            detection = start;
            start.Show(true);
        }

        // stops the detection the row started, if it has one
        private bool StopDetection(object owner)
        {
            if (detection == null || detection.Owner != owner)
                return false;

            CancelDetection();
            return true;
        }

        private void CancelDetection()
        {
            var stopped = detection;
            detection = null;
            stopped?.Show(false);
        }

        // a reading for the detection under way: it ends when it has its answer or its time is up
        private void StepDetection(Dictionary<joystickaxis, int> values, bool[] buttons)
        {
            var current = detection;
            if (current == null)
                return;

            if (current.Step(values, buttons))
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
            FollowVehicle();
            ShowEnabled();
            ReadJoystick();
            ShowChannels();
        }

        /// <summary>
        /// Enable or Disable as the joystick is: an enabled one that is unplugged stops on its own.
        /// </summary>
        private void ShowEnabled()
        {
            var text = MainV2.joystick != null && MainV2.joystick.enabled ? "Disable" : "Enable";
            if (BUT_enable.Text == text)
                return;

            BUT_enable.Text = text;
            ShowVehicleBox();
        }

        /// <summary>
        /// The chosen joystick's inputs and buttons, the button rows' pressed bars, and the detection under way.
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
            var values = JoystickBase.ReadAxes(state);
            var buttons = state.GetButtons() ?? new bool[0];

            foreach (var row in inputRows)
            {
                if (!values.TryGetValue(row.Key, out var value))
                    continue;

                row.Value.Bar.Value = value;
                row.Value.Value.Text = !row.Value.Hat ? value.ToString()
                    : value < 0 ? "centred" : value / 100 + "°";
            }

            inputsButtons.ShowPressed(buttons);

            // each row's bar: whether the button chosen for it is down (-1 for none)
            foreach (var row in buttonRows)
            {
                int.TryParse(row.Number.Text, out var number);
                row.Bar.Value = number >= 0 && number < buttons.Length && buttons[number] ? 100 : 0;
            }

            StepDetection(values, buttons);
        }

        /// <summary>
        /// The RC channels' outputs. Enabled, the joystick's own loop works them out; otherwise the page does, from the
        /// configuration it edits.
        /// </summary>
        private void ShowChannels()
        {
            var cs = MainV2.comPort.MAV.cs;
            var joy = MainV2.joystick;
            try
            {
                if (joy != null && !joy.enabled && reader != null && joy.IsJoystickValid())
                {
                    joy.elevons = CHK_elevons.Checked;
                    for (int channel = 1; channel <= OverrideFields.Length; channel++)
                        OverrideFields[channel - 1].SetValue(cs, joy.getValueForChannel(channel));
                }
            }
            catch
            {
                // unplugged: the reader shows it
            }

            foreach (var row in channelRows)
                row.ShowValue((short)OverrideFields[row.ChannelNo - 1].GetValue(cs));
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

            SuspendLayout();
            CancelDetection();
            CloseReader();
            BuildInputRows();
            BuildButtonRows();
            ThemeManager.ApplyThemeTo(inputsGroup);
            ThemeManager.ApplyThemeTo(buttonsGroup);
            ResumeLayout(true);
            LayoutPage();

            // still plugged in if it only stopped reading: looked for once, as no notification will come
            DevicesMayHaveChanged();
        }

        /// <summary>
        /// Lists the joysticks as devices are plugged in or out, until the page closes.
        /// </summary>
        private void StartDeviceWatch()
        {
            watching = true;

            listSettle = new System.Windows.Forms.Timer { Interval = ListSettleMs };
            listSettle.Tick += (s, e) =>
            {
                listSettle.Stop();
                ListDevices();
            };
            listAgain = new System.Windows.Forms.Timer { Interval = ListAgainMs };
            listAgain.Tick += (s, e) =>
            {
                listAgain.Stop();
                ListDevices();
            };
            pendingRetry = new System.Windows.Forms.Timer { Interval = 500 };
            pendingRetry.Tick += (s, e) =>
            {
                pendingRetry.Stop();
                ShowPendingDevices();
            };

            if (MainV2.instance != null)
                MainV2.instance.DeviceChanged += MainV2_DeviceChanged;

            // Linux has no device notifications: its joysticks come and go in /dev/input/by-id
            if (JoystickBase.pid == PlatformID.Unix && Directory.Exists("/dev/input"))
            {
                try
                {
                    inputWatch = new FileSystemWatcher("/dev/input")
                    {
                        IncludeSubdirectories = true,
                        NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName
                    };
                    FileSystemEventHandler changed = (s, e) => DevicesMayHaveChangedFromAnyThread();
                    inputWatch.Created += changed;
                    inputWatch.Deleted += changed;
                    inputWatch.Renamed += (s, e) => DevicesMayHaveChangedFromAnyThread();
                    inputWatch.EnableRaisingEvents = true;
                }
                catch
                {
                    inputWatch?.Dispose();
                    inputWatch = null;
                }
            }
        }

        private void StopDeviceWatch()
        {
            watching = false;

            if (MainV2.instance != null)
                MainV2.instance.DeviceChanged -= MainV2_DeviceChanged;

            inputWatch?.Dispose();
            inputWatch = null;

            foreach (var timer in new[] { listSettle, listAgain, pendingRetry })
                timer?.Dispose();
            listSettle = listAgain = pendingRetry = null;
            pendingDevices = null;
        }

        private void MainV2_DeviceChanged(MainV2.WM_DEVICECHANGE_enum cause)
        {
            // arrival and removal come for USB devices (what MainV2 registers for), and the device tree changing for any
            // device, Bluetooth controllers among them
            if (cause == MainV2.WM_DEVICECHANGE_enum.DBT_DEVICEARRIVAL ||
                cause == MainV2.WM_DEVICECHANGE_enum.DBT_DEVICEREMOVECOMPLETE ||
                cause == MainV2.WM_DEVICECHANGE_enum.DBT_DEVNODES_CHANGED)
                DevicesMayHaveChanged();
        }

        private void DevicesMayHaveChangedFromAnyThread()
        {
            try
            {
                if (IsHandleCreated && !IsDisposed)
                    BeginInvoke((Action)DevicesMayHaveChanged);
            }
            catch (InvalidOperationException)
            {
                // closed meanwhile
            }
        }

        /// <summary>
        /// A device was plugged in or out: the joysticks listed once the notifications settle, and again a little later.
        /// </summary>
        private void DevicesMayHaveChanged()
        {
            if (!watching)
                return;

            listSettle.Stop();
            listSettle.Start();
            listAgain.Stop();
            listAgain.Start();
        }

        /// <summary>
        /// Lists the joysticks on another thread and hands them to DevicesListed; asked again while it runs, it lists
        /// again after.
        /// </summary>
        private void ListDevices()
        {
            if (!watching)
                return;

            if (listingDevices)
            {
                listWanted = true;
                return;
            }

            listingDevices = true;
            Task.Run(() =>
            {
                IList<string> devices = null;
                try
                {
                    devices = JoystickBase.getDevices();
                }
                catch
                {
                }

                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        listingDevices = false;
                        if (!watching)
                            return;

                        if (devices != null)
                            DevicesListed(devices);

                        if (listWanted)
                        {
                            listWanted = false;
                            ListDevices();
                        }
                    }));
                }
                catch (InvalidOperationException)
                {
                    // closed meanwhile
                }
            });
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

            // not while a dialog is open (it disables the window, natively: CanFocus reads that), the list is dropped
            // down or the configuration is switching: shown once it can be
            var form = FindForm();
            if (form == null || !form.CanFocus || CMB_joysticks.DroppedDown || switching)
            {
                pendingDevices = devices;
                pendingRetry.Stop();
                pendingRetry.Start();
                return;
            }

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
                    CustomMessageBox.Show("Please Connect a Joystick", "No Joystick");
                    // the page's own again, to edit
                    OpenConfigJoystick();
                    return;
                }

                Settings.Instance["joystick_name"] = CMB_joysticks.Text;

                BUT_enable.Text = "Disable";
            }
            else
            {
                MainV2.joystick.enabled = false;

                MainV2.joystick.clearRCOverride();

                // the page goes on editing the same configuration, on the joystick it has
                BUT_enable.Text = "Enable";
            }

            // the type can be chosen only while it isn't enabled
            ShowVehicleBox();
        }

        private void BUT_save_Click(object sender, EventArgs e)
        {
            if (MainV2.joystick == null)
            {
                CustomMessageBox.Show("Please select a joystick");
                return;
            }

            SaveConfig();
            ShowVehicleBox();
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
                CustomMessageBox.Show("Couldn't save the joystick configuration: " + ex.Message, "Joystick configuration");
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
            ListDevices();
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

            SuspendLayout();
            OpenJoystick();
            ThemeManager.ApplyThemeTo(inputsGroup);
            ThemeManager.ApplyThemeTo(channelsGroup);
            ThemeManager.ApplyThemeTo(buttonsGroup);
            ResumeLayout(true);
            LayoutPage();
        }

        void cmbaction_SelectedIndexChanged(object sender, EventArgs e)
        {
            int num = int.Parse(((Control)sender).Tag.ToString());
            var config = MainV2.joystick.getButton(num);
            config.function =
                (buttonfunction)Enum.Parse(typeof(buttonfunction), ((Control)sender).Text);
            MainV2.joystick.setButton(num, config);
            dirty = true;
        }

        void but_settings_Click(object sender, EventArgs e)
        {
            var cmb = ((Control)sender).Tag as ChoiceBox;

            // the dialogs change the button's settings
            dirty = true;

            switch ((buttonfunction)Enum.Parse(typeof(buttonfunction), cmb.SelectedItem.ToString()))
            {
                case buttonfunction.ChangeMode:
                    new Joy_ChangeMode((string)cmb.Tag).ShowDialog();
                    break;
                case buttonfunction.Mount_Mode:
                    new Joy_Mount_Mode((string)cmb.Tag).ShowDialog();
                    break;
                case buttonfunction.Do_Repeat_Relay:
                    new Joy_Do_Repeat_Relay((string)cmb.Tag).ShowDialog();
                    break;
                case buttonfunction.Do_Repeat_Servo:
                    new Joy_Do_Repeat_Servo((string)cmb.Tag).ShowDialog();
                    break;
                case buttonfunction.Do_Set_Relay:
                    new Joy_Do_Set_Relay((string)cmb.Tag).ShowDialog();
                    break;
                case buttonfunction.Do_Set_Servo:
                    new Joy_Do_Set_Servo((string)cmb.Tag).ShowDialog();
                    break;
                case buttonfunction.Button_axis0:
                    new Joy_Button_axis((string)cmb.Tag).ShowDialog();
                    break;
                case buttonfunction.Button_axis1:
                    new Joy_Button_axis((string)cmb.Tag).ShowDialog();
                    break;
                default:
                    CustomMessageBox.Show("No settings to set", "No settings");
                    break;
            }
        }

        private void JoystickSetup_FormClosed(object sender, FormClosedEventArgs e)
        {
            ClosePage();
        }

        private void CHK_elevons_CheckedChanged(object sender, EventArgs e)
        {
            if (MainV2.joystick == null)
            {
                return;
            }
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
        }

        public void Deactivate()
        {
            ClosePage();
        }

        private void ClosePage()
        {
            timer1.Stop();
            StopDeviceWatch();

            // closed with changes unsaved (asked once: it is closed twice)
            if (!startup)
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
                MainV2.joystick.ExportConfig(sfd.FileName);
                ShowVehicleBox();
            }
        }

        private void but_import_Click(object sender, EventArgs e)
        {
            if (CustomMessageBox.Show("NOTE: this will replace any existing joystick configuration.\nPlease make sure you have saved your current configuration if needed.", "Import Joystick Config", MessageBoxButtons.OKCancel) == (int)DialogResult.OK)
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
                        CustomMessageBox.Show("Couldn't import the joystick configuration: " + ex.Message,
                            "Import Joystick Config");
                        return;
                    }

                    // the imported configuration for the type shown
                    SwitchConfig(MainV2.joystick.ConfigType, false);
                }
            }
        }

        /// <summary>
        /// The joystick's buttons as numbered cells, lit while pressed.
        /// </summary>
        private sealed class ButtonGrid : Control
        {
            private const int CellWidth = 26;
            private const int CellHeight = 20;
            private const int Gap = 3;

            private bool[] pressed = new bool[0];

            public ButtonGrid()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                         ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            }

            public int Count
            {
                get { return pressed.Length; }
                set
                {
                    pressed = new bool[Math.Max(0, value)];
                    Height = HeightFor(Width);
                    Invalidate();
                }
            }

            private int Columns => ColumnsFor(Width);

            private static int ColumnsFor(int width) => Math.Max(1, (width + Gap) / (CellWidth + Gap));

            private int HeightFor(int width)
            {
                var rows = (pressed.Length + ColumnsFor(width) - 1) / ColumnsFor(width);
                return Math.Max(0, rows * (CellHeight + Gap) - Gap);
            }

            protected override void OnResize(EventArgs e)
            {
                base.OnResize(e);

                // as tall as its rows of cells at this width
                var height = HeightFor(Width);
                if (Height != height)
                    Height = height;
            }

            public void ShowPressed(bool[] buttons)
            {
                var changed = false;
                for (int i = 0; i < pressed.Length; i++)
                {
                    var down = i < buttons.Length && buttons[i];
                    if (pressed[i] == down)
                        continue;

                    pressed[i] = down;
                    changed = true;
                }

                if (changed)
                    Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.Clear(BackColor);

                // lit as the input bars fill
                var lit = ThemeManager.HorizontalPBValueColor.IsEmpty
                    ? Color.FromArgb(148, 193, 31)
                    : ThemeManager.HorizontalPBValueColor;

                var columns = Columns;
                using (var offBrush = new SolidBrush(ThemeManager.ControlBGColor))
                using (var litBrush = new SolidBrush(lit))
                {
                    for (int i = 0; i < pressed.Length; i++)
                    {
                        var cell = new Rectangle(i % columns * (CellWidth + Gap), i / columns * (CellHeight + Gap),
                            CellWidth, CellHeight);
                        e.Graphics.FillRectangle(pressed[i] ? litBrush : offBrush, cell);
                        TextRenderer.DrawText(e.Graphics, i.ToString(), Font, cell,
                            pressed[i] ? Color.Black : ThemeManager.TextColor,
                            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                            TextFormatFlags.NoPadding);
                    }
                }
            }
        }
    }
}
