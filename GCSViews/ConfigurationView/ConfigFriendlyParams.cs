using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using log4net;
using MissionPlanner.Controls;
using MissionPlanner.Controls.Logs;
using MissionPlanner.Joystick;
using MissionPlanner.Utilities;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    /// <summary>
    /// Config's Standard Params page: the vehicle's parameters by what they are for, each with its name in plain words, what it
    /// does and its value, to look through or search. Advanced Params is the same with the rest of them
    /// (<see cref="ParameterMode"/>). Each is written as it is changed, with an Undo back to what it was as the page opened.
    /// </summary>
    [KeyboardShortcutScope("Parameter pages", 3)]
    public class ConfigFriendlyParams : MyUserControl, IActivate, IDeactivate
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        private const string All = "All groups", Favorites = "Favorites", Other = "Other settings";

        // what the first part of a parameter's name stands for, without the number in one there are several of
        private static readonly Dictionary<string, string> Groups = new Dictionary<string, string>
        {
            {"ACRO", "Acro mode"}, {"ADSB", "ADS-B"}, {"AFS", "Advanced failsafe"}, {"AHRS", "Attitude and heading"}, {"AIRSPEED", "Airspeed"},
            {"ALT", "Altitude"}, {"ARMING", "Arming"}, {"AROT", "Autorotation"}, {"ARSPD", "Airspeed sensors"}, {"ATC", "Attitude control"},
            {"AUTOLAND", "Autoland mode"}, {"AUTOTUNE", "Autotune"}, {"AVD", "Avoiding aircraft"}, {"AVOID", "Avoiding obstacles"},
            {"BAL", "Balance bot"}, {"BARO", "Barometers"}, {"BATT", "Batteries"}, {"BCN", "Beacons"}, {"BRD", "Flight controller"},
            {"BTN", "Buttons"}, {"CAM", "Cameras"}, {"CAN", "CAN bus"}, {"CHUTE", "Parachute"}, {"CIRCLE", "Circle mode"},
            {"COMPASS", "Compasses"}, {"CRASH", "Crash detection"}, {"CRUISE", "Cruise"}, {"DID", "Remote ID"}, {"DOCK", "Dock mode"},
            {"DSPOILER", "Differential spoilers"}, {"EAHRS", "External AHRS"}, {"EFI", "Engine sensors"}, {"EK2", "EKF2, the position estimate"},
            {"EK3", "EKF3, the position estimate"}, {"ESC", "ESC telemetry"}, {"FBWB", "Fly by wire B mode"}, {"FENCE", "Geofence"},
            {"FFT", "Vibration analysis in flight"}, {"FHLD", "Flow hold mode"}, {"FILT", "Filters"}, {"FLAP", "Flaps"}, {"FLOW", "Optical flow"},
            {"FLTMODE", "Flight modes"}, {"FOLL", "Follow mode"}, {"FRAME", "Frame"}, {"FRSKY", "FrSky telemetry"}, {"FS", "Failsafe"},
            {"FSTRATE", "Fast rate loop"}, {"FWD", "Forward motor's battery"}, {"GEN", "Generator"}, {"GNDEFF", "Ground effect"}, {"GPS", "GPS"},
            {"GRIP", "Gripper"}, {"GROUND", "Ground steering"}, {"GUID", "Guided mode"}, {"GUIDED", "Guided mode"}, {"H", "Helicopter"},
            {"ICE", "Combustion engine"}, {"IM", "Collective stick"}, {"INS", "Accelerometers and gyros"}, {"JS", "Joystick"},
            {"KFF", "Feedforward mixes"}, {"LAND", "Landing"}, {"LGR", "Landing gear"}, {"LOG", "Logs"}, {"LOIT", "Loiter mode"},
            {"MAN", "Manual mode"}, {"MAV", "MAVLink"}, {"MIS", "Missions"}, {"MIXING", "Elevon and V-tail mixing"}, {"MNT", "Camera gimbals"},
            {"MODE", "Flight modes"}, {"MOT", "Motors"}, {"MSP", "MSP"}, {"NAVL", "Navigation"}, {"NET", "Network"}, {"NMEA", "NMEA output"},
            {"NTF", "Lights and buzzer"}, {"OA", "Path planning"}, {"OSD", "OSD"}, {"PHLD", "Position hold mode"}, {"PILOT", "Pilot's sticks"},
            {"PLDP", "Payload place"}, {"PLND", "Precision landing"}, {"PRX", "Proximity sensors"}, {"PSC", "Position control"},
            {"PTCH", "Pitch control"}, {"PTCH2SRV", "Pitch control"}, {"Q", "VTOL"}, {"RALLY", "Rally points"}, {"RC", "Radio channels"},
            {"RCMAP", "Radio channel order"}, {"RELAY", "Relays"}, {"RLL", "Roll control"}, {"RLL2SRV", "Roll control"}, {"RNGFND", "Rangefinders"},
            {"RPM", "RPM sensors"}, {"RSSI", "Radio signal strength"}, {"RTL", "Return to launch"}, {"SAIL", "Sailing"}, {"SCHED", "Main loop"},
            {"SCR", "Scripting"}, {"SERIAL", "Serial ports"}, {"SERVO", "Servo outputs"}, {"SID", "System identification"}, {"SIM", "Simulator"},
            {"SOAR", "Soaring"}, {"SPRAY", "Sprayer"}, {"SRTL", "Smart RTL"}, {"STAT", "Statistics"}, {"STEER2SRV", "Ground steering"},
            {"SURFTRAK", "Surface tracking"}, {"TCAL", "Temperature calibration"}, {"TECS", "Speed and height control"},
            {"TEMP", "Temperature sensors"}, {"TERRAIN", "Terrain"}, {"THR", "Throttle"}, {"THROW", "Throw mode"}, {"TKOFF", "Takeoff"},
            {"TUNE", "Tuning with a knob"}, {"TURN", "Turning"}, {"VISO", "Visual odometry"}, {"VTX", "Video transmitter"},
            {"WENC", "Wheel encoders"}, {"WINCH", "Winch"}, {"WP", "Waypoints"}, {"WPNAV", "Waypoints"}, {"WVANE", "Weathervaning"},
            {"YAW2SRV", "Yaw control"}, {"ZIGZ", "ZigZag mode"}
        };

        private sealed class Listed
        {
            public string Param, Prefix, Group, Text;
            public ListedSetting Setting;
        }

        private readonly SettingsList _list = new SettingsList();
        private readonly PlaceholderTextBox _search = new PlaceholderTextBox();
        private readonly ChoiceBox _group = new ChoiceBox {Items = new object[] {All}, SelectedItem = All};
        private readonly SecondaryButton BUT_rerequestparams = new SecondaryButton();
        private List<Listed> _listed = new List<Listed>();
        // what each was as the page opened
        private readonly Dictionary<string, double> _was = new Dictionary<string, double>();
        private MAVLinkInterface _port;

        /// <summary>Which parameters it has, as their description says who they are for: standard or advanced.</summary>
        public string ParameterMode { get; set; } = ParameterMetaDataConstants.Standard;

        public ConfigFriendlyParams()
        {
            Name = "ConfigFriendlyParams";
            Size = new System.Drawing.Size(1076, 640);

            var texts = new ComponentResourceManager(typeof(ConfigFriendlyParams));
            _search.PlaceholderText = texts.GetString("BUT_Find.Text");
            _search.Size = new System.Drawing.Size(300, Look.FieldHeight);
            _group.Size = new System.Drawing.Size(230, Look.FieldHeight);
            BUT_rerequestparams.Text = texts.GetString("BUT_rerequestparams.Text");
            BUT_rerequestparams.Click += BUT_rerequestparams_Click;
            int gap = (FieldBox.FieldHeight - Look.FieldHeight) / 2;
            foreach (var field in new Control[] {_search, _group})
            {
                field.Font = Look.Text;
                // the first in line with the cards
                field.Margin = new Padding(field == _search ? 16 : 0, gap, 12, gap);
            }

            var bar = new ToolBarRow {Dock = DockStyle.Top};
            bar.AddSettings(_search, _group, ToolBarRow.Button(BUT_rerequestparams));
            Controls.Add(bar);
            Controls.Add(_list);
            _list.BringToFront();

            _search.TextChanged += (s, e) => ShowFound(false);
            _group.SelectedItemChanged += (s, e) => ShowFound(false);
            Disposed += (s, e) => Deactivate();
        }

        private bool IsAdvanced => ParameterMode == ParameterMetaDataConstants.Advanced;

        private static MAVLink.MAVLinkParamList Param => MainV2.comPort.MAV.param;

        private static string Firmware => MainV2.comPort.MAV.cs.firmware.ToString();

        private static string Describe(string name, string what)
        {
            return ParameterMetaDataRepository.GetParameterMetaData(name, what, Firmware) ?? "";
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            // the shortcuts are the [KeyboardShortcut] methods below
            return KeyboardShortcuts.Handle(this, ref msg, keyData);
        }

        [KeyboardShortcut(Keys.Control | Keys.S, "Write the changed parameters")]
        private void ShortcutWrite()
        {
            // they are as they are changed, but for the one still being typed
            _list.GoTo(null);
            ParamWriteQueue.Flush();
        }

        public void Activate()
        {
            if (_port == null)
            {
                _port = MainV2.comPort;
                _port.ParamListChanged += ParamListChanged;
                MAVLinkInterface.ParamWritten += ParamWritten;
            }

            _search.ApplyTheme();
            BUT_rerequestparams.Enabled = MainV2.comPort.BaseStream.IsOpen;
            _list.SetTitle(IsAdvanced ? Strings.AdvancedParams : Strings.StandardParams, (IsAdvanced
                ? "For tuning and special setups." : "What most vehicles need set.") + " Each change is written to the vehicle as you make it.");
            _was.Clear();
            ReadList(false);
        }

        public void Deactivate()
        {
            if (_port == null)
                return;
            _port.ParamListChanged -= ParamListChanged;
            MAVLinkInterface.ParamWritten -= ParamWritten;
            _port = null;
            ParamWriteQueue.Flush();
        }

        // a whole list has come, as after a refresh; from the link's thread
        private void ParamListChanged(object sender, EventArgs e)
        {
            LogStyle.Post(this, () =>
            {
                if (_port != null)
                    ReadList(true);
            });
        }

        // a changed one has its Undo; from the link's thread
        private void ParamWritten(string name)
        {
            LogStyle.Post(this, _list.LayOut);
        }

        private void BUT_rerequestparams_Click(object sender, EventArgs e)
        {
            if (!MainV2.comPort.BaseStream.IsOpen || MainV2.comPort.MAV.cs.armed &&
                Common.MessageShowAgain("Refresh Params", Strings.WarningUpdateParamList, true) != DialogResult.OK)
                return;

            BUT_rerequestparams.Enabled = false;
            try
            {
                // which says so once it has them (ParamListChanged)
                MainV2.comPort.getParamList();
            }
            catch (Exception ex)
            {
                log.Error("Exception getting param list", ex);
                CustomMessageBox.Show(Strings.ErrorReceivingParams, Strings.ERROR);
            }

            BUT_rerequestparams.Enabled = true;
        }

        #region The list

        /// <summary>The parameters the vehicle has that this page is for, in their groups.</summary>
        private void ReadList(bool stay)
        {
            var favorites = new HashSet<string>(Settings.Instance.GetList("fav_params"));
            _listed.Clear();
            foreach (var name in Param.Keys.ToList())
            {
                var now = Param[name];
                var title = Describe(name, ParameterMetaDataConstants.DisplayName);
                var user = Describe(name, ParameterMetaDataConstants.User);
                if (now == null || title.Length == 0 || user != ParameterMode && !(IsAdvanced && user.Length == 0))
                    continue;

                if (!_was.ContainsKey(name))
                    _was[name] = now.Value;
                _listed.Add(ToList(name, title, favorites.Contains(name)));
            }

            // one by itself has no group of its own
            foreach (var group in _listed.GroupBy(a => a.Group).Where(a => a.Key != Favorites && a.Count() == 1))
                group.First().Group = Other;

            // the first of several before the numbered ones: BATT_ and then BATT2_
            var order = new ConfigRawParams.NaturalStringComparer();
            _listed = _listed.OrderBy(a => a.Group == Favorites ? 0 : a.Group == Other ? 2 : 1).ThenBy(a => a.Group, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(a => a.Param.Replace('_', ' '), order).ToList();

            _group.Items = new object[] {All}.Concat(_listed.Select(a => a.Group).Distinct()).ToArray();
            if (!_group.Items.Contains(_group.SelectedItem))
                _group.SelectedItem = All;
            ShowFound(stay);
        }

        private Listed ToList(string name, string title, bool favorite)
        {
            var about = Regex.Replace(Describe(name, ParameterMetaDataConstants.Description), @"\s+", " ").Trim();
            if (ParameterMetaDataRepository.GetParameterRebootRequired(name, Firmware))
                about += (about.Length == 0 ? "" : about.EndsWith(".") ? " " : ". ") + "Takes effect after a restart.";

            var prefix = PrefixOf(name);
            var group = favorite ? Favorites : Groups.TryGetValue(prefix, out var known) ? known : prefix;
            return new Listed
            {
                Param = name, Prefix = prefix, Group = group, Text = string.Join(" ", title, name, about, group),
                Setting = new ListedSetting {Name = title, Detail = name, About = about, Make = () => CellsOf(name)}
            };
        }

        private static string PrefixOf(string name)
        {
            var prefix = name.Split('_')[0];
            if (Groups.ContainsKey(prefix))
                return prefix;
            var bare = prefix.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
            // after the ninth of them they have letters, as RNGFNDA
            var lettered = bare.Length > 1 ? bare.Substring(0, bare.Length - 1) : bare;
            return !Groups.ContainsKey(bare) && Groups.ContainsKey(lettered) ? lettered : bare;
        }

        /// <summary>Shows those of the group chosen that have every word looked for in their name, parameter or description.</summary>
        private void ShowFound(bool stay)
        {
            var words = _search.Text.Split(new[] {' '}, StringSplitOptions.RemoveEmptyEntries);
            var group = Equals(_group.SelectedItem, All) ? null : (string) _group.SelectedItem;
            var found = _listed.Where(a => (group == null || a.Group == group) &&
                                           words.All(b => a.Text.IndexOf(b, StringComparison.OrdinalIgnoreCase) >= 0 ||
                                                          Translations.Has(a.Group, b)));

            _list.EmptyText = _listed.Count == 0 ? "Connect to a vehicle to see its settings."
                : group != null ? "Nothing in " + group + " matches."
                : "Nothing matches. " + (IsAdvanced ? Strings.StandardParams : Strings.AdvancedParams) + " and the " + Strings.FullParameterList +
                  " have the vehicle's other parameters.";
            _list.Fill(found.GroupBy(a => a.Group).Select(a => new ListedGroup(a.Key,
                Groups.ContainsValue(a.Key) ? string.Join(", ", a.Select(b => b.Prefix).Distinct()) : null, a.Select(b => b.Setting))), stay);
        }

        #endregion

        #region A parameter's cells

        private Cell[] CellsOf(string name)
        {
            var value = Cell.Param(name);
            double least = 0, most = 0;
            bool ranged = ParameterMetaDataRepository.GetParameterRange(name, ref least, ref most, Firmware);
            // what it does is on the row
            value.ToolTip = ranged && value is ChoiceCell choice && choice.Typed != null
                ? "Or type a number from " + Short(least) + " to " + Short(most) : null;
            if (Describe(name, ParameterMetaDataConstants.ReadOnly).Equals("True", StringComparison.OrdinalIgnoreCase))
                value.EnabledWhen = () => false;

            // wide enough for all of a small one's decimals
            if (value is NumberCell number)
                number.Width = Math.Min(180, Math.Max(number.Wanted, Look.WidthOf(number.Shows, Look.Text) + Look.WidthOf(number.Units, Look.Small) + 40));

            var undo = Cell.Button("Undo", () => Undo(name, value));
            undo.VisibleWhen = () => Param[name] != null && _was.TryGetValue(name, out var was) && Param[name].Value != was;
            undo.ToolTipWhen = () => "Back to " + TextOf(name, _was[name]);

            if (!ranged || !(value is NumberCell))
                return new[] {undo, value};

            bool Outside()
            {
                // kept as a float, it isn't quite what it is written as
                double now = Math.Round(Param[name]?.Value ?? least, 5);
                return now < least || now > most;
            }

            return new[]
            {
                undo, new ValueCell(() => Short(least) + " to " + Short(most))
                    {Ink = () => Outside() ? Look.Warning : Look.Blend(Look.Surface, Look.Ink, 0.45)},
                value
            };
        }

        private void Undo(string name, Cell value)
        {
            ParamWriteQueue.Write(name, _was[name], ok =>
            {
                // scrolled away meanwhile, it has another by now
                if (value.Control?.IsDisposed != true)
                    value.Read();
                if (!IsDisposed)
                    _list.LayOut();
            });
        }

        private static string Short(double value)
        {
            return value.ToString("0.######", CultureInfo.CurrentCulture);
        }

        private static string TextOf(string name, double value)
        {
            return ParameterMetaDataRepository.GetParameterOptionsInt(name, Firmware).Where(a => a.Key == value).Select(a => a.Value).FirstOrDefault() ??
                   Short(value);
        }

        #endregion
    }
}
