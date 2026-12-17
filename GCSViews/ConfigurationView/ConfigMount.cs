using log4net;
using MissionPlanner.ArduPilot;
using MissionPlanner.Controls;
using MissionPlanner.Utilities;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    /// <summary>
    /// Setup's Camera Gimbal page: what the gimbal is, the servo, the angles and the radio channel of each of its axes, where it
    /// points by itself, and what takes a picture. They are the parameters of the vehicle's first gimbal and camera, written in
    /// the background as they are changed: MNT1_ and CAM1_, or MNT_ and CAM_ on older firmware, which has the limits in smaller
    /// units and the radio's channels in the gimbal's own parameters, not in the channels' options.
    /// </summary>
    public partial class ConfigMount : MyUserControl, IActivate, IDeactivate
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        // the gimbals turned by the flight controller's own outputs, by ArduPilot's numbers (MNT1_TYPE)
        private const int ServoGimbal = 1, BrushlessGimbal = 7;

        // what an output is set to for an axis and the shutter (SERVO9_FUNCTION), and a channel and a relay (RC9_OPTION,
        // RELAY1_FUNCTION)
        private const int PanOutput = 6, TiltOutput = 7, RollOutput = 8, CameraOutput = 10;
        private const int RollOption = 212, TiltOption = 213, PanOption = 214, CameraOption = 9, CameraRelay = 4;

        // a number is written once it has been left alone for this long, as while its arrow is held
        private const int EditDelayMs = 300;

        // what the vehicle lists only while it has a gimbal, and a camera
        private static readonly string[] GimbalSettings =
        {
            "MNT1_DEFLT_MODE", "MNT1_RC_RATE", "MNT1_PITCH_MIN", "MNT1_PITCH_MAX", "MNT1_ROLL_MIN", "MNT1_ROLL_MAX", "MNT1_YAW_MIN",
            "MNT1_YAW_MAX", "MNT1_NEUTRAL_X", "MNT1_NEUTRAL_Y", "MNT1_NEUTRAL_Z", "MNT1_RETRACT_X", "MNT1_RETRACT_Y", "MNT1_RETRACT_Z"
        };

        private static readonly string[] CameraSettings = {"CAM1_DURATION", "CAM1_SERVO_ON", "CAM1_SERVO_OFF", "CAM1_RELAY_ON"};

        /// <summary>The vehicle's outputs, radio channels or relays, by the parameters that say what each is for.</summary>
        private sealed class Slots
        {
            private readonly string _pattern;

            public Slots(string kind, string pattern)
            {
                Kind = kind;
                _pattern = pattern;
            }

            public string Kind { get; }

            public List<string> Names { get; private set; } = new List<string>();

            public static int NumberOf(string name) => int.Parse(Regex.Match(name, @"\d+").Value);

            public void Find(IEnumerable<string> names)
            {
                Names = names.Where(a => Regex.IsMatch(a, _pattern)).OrderBy(NumberOf).ToList();
            }
        }

        private readonly Slots _outputs = new Slots("Output", @"^(SERVO|RC)\d+_FUNCTION$");
        private readonly Slots _channels = new Slots("Channel", @"^(RC\d+_OPTION|CH\d+_OPT)$");
        private readonly Slots _relays = new Slots("Relay", @"^RELAY\d+_FUNCTION$");

        private readonly Dictionary<string, List<KeyValuePair<int, string>>> _options = new Dictionary<string, List<KeyValuePair<int, string>>>();

        // what is on its way to the vehicle: it shows at once
        private readonly Dictionary<string, (double Value, int Writes)> _writing = new Dictionary<string, (double, int)>();

        // what the gimbal's and the camera's types were as they were first seen here: a vehicle only sets them up as it starts
        private static readonly ConditionalWeakTable<MAVState, Dictionary<string, int>> Started =
            new ConditionalWeakTable<MAVState, Dictionary<string, int>>();

        // the settings asked for by name since the page was opened
        private readonly HashSet<string[]> _asked = new HashSet<string[]>();
        private bool _active, _reading;

        public ConfigMount()
        {
            Name = "ConfigMount";
            Size = new Size(1000, 600);
            BuildPage();
        }

        public void Activate()
        {
            _active = true;
            _asked.Clear();
            _options.Clear();
            var names = Param.Keys.ToList();
            foreach (var slots in new[] {_outputs, _channels, _relays})
                slots.Find(names);
            NoteTypes();
            ShowPage();
            ReadHidden();
        }

        public void Deactivate()
        {
            _active = false;
            ParamWriteQueue.Flush();
        }

        #region Its parameters

        private static MAVLink.MAVLinkParamList Param => MainV2.comPort.MAV.param;

        private static string Firmware => MainV2.comPort.MAV.cs.firmware.ToString();

        private static bool Has(string name) => name != null && Param.ContainsKey(name);

        /// <summary>The first of a parameter's names the vehicle has, or null.</summary>
        private static string NameOf(params string[] names) => names.FirstOrDefault(Has);

        private static string About(string name) => name == null ? null : Cell.Description(name, Firmware);

        private double Value(string name)
        {
            return name == null ? 0 : _writing.TryGetValue(name, out var to) ? to.Value : Param[name]?.Value ?? 0;
        }

        private int Whole(string name) => (int) Math.Round(Value(name));

        private void Write(string name, double value, Action then = null, int delayMs = 0)
        {
            _writing.TryGetValue(name, out var was);
            _writing[name] = (value, was.Writes + 1);
            ParamWriteQueue.Write(name, value, ok =>
            {
                var now = _writing[name];
                if (now.Writes > 1)
                    _writing[name] = (now.Value, now.Writes - 1);
                else
                    _writing.Remove(name);
                if (IsDisposed)
                    return;
                if (ok)
                    then?.Invoke();
                ShowPage();
            }, delayMs);
            ShowPage();
        }

        private List<KeyValuePair<int, string>> OptionsOf(string name)
        {
            if (!_options.TryGetValue(name, out var options))
                _options[name] = options = ParameterMetaDataRepository.GetParameterOptionsInt(name, Firmware);
            return options;
        }

        private static string TypeName => NameOf("MNT1_TYPE", "MNT_TYPE");

        private static string ShutterName => NameOf("CAM1_TYPE", "CAM_TRIGG_TYPE");

        // the oldest firmware has a gimbal without a type
        private static bool HasGimbal => TypeName != null || Has("MNT_ANGMIN_TIL");

        private bool GimbalOn => HasGimbal && (TypeName == null || Whole(TypeName) != 0);

        private bool GimbalByServo => GimbalOn && (TypeName == null || Whole(TypeName) == ServoGimbal || Whole(TypeName) == BrushlessGimbal);

        // what takes a picture is a number lower on older firmware, which has no None
        private int Shutter => Has("CAM1_TYPE") ? Whole("CAM1_TYPE") : Has("CAM_TRIGG_TYPE") ? Whole("CAM_TRIGG_TYPE") + 1 : 0;

        private bool ShutterByServo => Shutter == 1;

        private bool ShutterByRelay => Shutter == 2;

        /// <summary>
        /// Has the settings of a gimbal or camera that has been turned on, which the vehicle leaves out of its list while there
        /// is none. They are asked for by name, and show as they come.
        /// </summary>
        private async void ReadHidden()
        {
            var hidden = new[] {("MNT1_TYPE", GimbalSettings), ("CAM1_TYPE", CameraSettings)}
                .Where(a => Whole(a.Item1) != 0 && !a.Item2.Any(Has)).Select(a => a.Item2).ToList();
            if (_reading || hidden.Count(a => _asked.Add(a)) == 0)
                return;

            _reading = true;
            ShowPage();
            try
            {
                var port = MainV2.comPort;
                var (sysid, compid) = (port.sysidcurrent, (byte) port.compidcurrent);
                var reading = Task.Run(() => ParamWriteByName.ReadBatch(port, sysid, compid, hidden.SelectMany(a => a).ToList(), () => !_active));
                while (await Task.WhenAny(reading, Task.Delay(300)) != reading && !IsDisposed)
                    ShowPage();
                await reading;
            }
            catch (Exception ex)
            {
                // the link closed
                log.Error(ex);
            }

            _reading = false;
            if (IsDisposed)
                return;
            ShowPage();
            // the other one turned on meanwhile
            ReadHidden();
        }

        #endregion

        #region Outputs, channels and relays

        /// <summary>The one that is set to something, by the parameter that says so, or null.</summary>
        private string Which(Slots slots, int what) => slots.Names.FirstOrDefault(a => Whole(a) == what);

        /// <summary>A setting of the output that does something, such as SERVO9_MIN, or null without one.</summary>
        private string OfOutput(int function, params string[] settings)
        {
            var output = Which(_outputs, function);
            return output == null ? null : NameOf(settings.Select(a => output.Replace("FUNCTION", a)).ToArray());
        }

        // what one is for, or null for nothing
        private string UseOf(Slots slots, string name)
        {
            if (slots == _channels && Slots.NumberOf(name) == Whole(NameOf("FLTMODE_CH", "MODE_CH")))
                return "Flight mode";
            int now = Whole(name);
            // they all have the same options
            return now == 0 ? null : OptionsOf(slots.Names[0]).Where(a => a.Key == now).Select(a => a.Value).FirstOrDefault() ?? now.ToString();
        }

        private static string TextOf(Slots slots, string name) => slots.Kind + " " + Slots.NumberOf(name);

        /// <summary>Sets one to something and the others not to, or none of them. What it is for already is asked about.</summary>
        private void Give(Slots slots, string to, int what)
        {
            if (to == Which(slots, what))
                return;
            var use = to == null ? null : UseOf(slots, to);
            if (use != null && CustomMessageBox.Show($"{TextOf(slots, to)} is set to {use}. Use it for this instead?", "Camera Gimbal",
                    MessageBoxButtons.YesNo) != (int) DialogResult.Yes)
                return;

            foreach (var other in slots.Names.Where(a => a != to && Whole(a) == what))
                Write(other, 0);
            if (to != null)
                Write(to, what);
        }

        #endregion

        private void NoteTypes()
        {
            var started = Started.GetOrCreateValue(MainV2.comPort.MAV);
            foreach (var type in new[] {TypeName, ShutterName}.Where(a => a != null && !started.ContainsKey(a)))
                started[type] = Whole(type);
        }

        // whether a type is another than the flight controller started with
        private bool IsNew(string type)
        {
            return type != null && Started.GetOrCreateValue(MainV2.comPort.MAV).TryGetValue(type, out int was) && Whole(type) != was;
        }

        private void Reboot()
        {
            if (MainV2.comPort.MAV.cs.armed)
            {
                CustomMessageBox.Show("Disarm the vehicle to reboot it.", "Camera Gimbal");
                return;
            }

            var vehicle = MainV2.comPort.MAV;
            try
            {
                if (MainV2.comPort.doReboot(false, true))
                {
                    Started.Remove(vehicle);
                    NoteTypes();
                }
                else
                {
                    CustomMessageBox.Show(Strings.CommandFailed, Strings.ERROR);
                }
            }
            catch (Exception ex)
            {
                log.Error(ex);
                CustomMessageBox.Show(Strings.CommandFailed, Strings.ERROR);
            }

            if (!IsDisposed)
                ShowPage();
        }

        private static void OpenWiki()
        {
            var firmware = MainV2.comPort.MAV.cs.firmware;
            Process.Start(new ProcessStartInfo("https://ardupilot.org/" +
                                               (firmware == Firmwares.ArduPlane ? "plane" : firmware == Firmwares.ArduRover ? "rover" : "copter") +
                                               "/docs/common-cameras-and-gimbals.html") {UseShellExecute = true});
        }
    }
}
