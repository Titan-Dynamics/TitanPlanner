using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows.Forms;
using MissionPlanner.Controls;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    // the page as cards: the sensor, with only what its type goes by, and how the vehicle uses it
    public partial class ConfigHWAirspeed
    {
        // types by ArduPilot's numbers: the one on an analog pin, and those that aren't on an I2C port either (DroneCAN, NMEA, MSP,
        // external AHRS, scripting and the simulator's)
        private const int Analog = 2, Ms4525 = 1;
        private static readonly int[] NotOnI2C = {Analog, 8, 13, 14, 16, 20, 100};

        private readonly Timer _timer = new Timer {Interval = 200};
        private PageParams _params;
        private SettingsCard _sensor, _use;
        private SettingsRow _type;
        private CardText _none;

        private static MAVLink.MAVLinkParamList Param => MainV2.comPort.MAV.param;

        // older firmware has no types, and one it always lists the settings of; a copter has an enable over it all
        private static bool HasTypes => Param.ContainsKey("ARSPD_TYPE");

        private static bool IsEnabled()
        {
            return !Param.ContainsKey("ARSPD_ENABLE") || PageParams.Whole("ARSPD_ENABLE") > 0;
        }

        private static int Type => PageParams.Whole("ARSPD_TYPE");

        private static bool IsOn()
        {
            return IsEnabled() && (!HasTypes || Type > 0);
        }

        private void BuildPage()
        {
            Name = "ConfigHWAirspeed";
            var texts = new ComponentResourceManager(typeof(ConfigHWAirspeed));
            string Text(string name) => texts.GetString(name + ".Text");
            _params = new PageParams(this, ShowOn, "The flight controller only looks for the sensor as it starts.");

            _sensor = new SettingsCard("Sensor");
            _sensor.AddAcross(new ReadingCell(Text("label2"), () => MainV2.comPort.MAV.cs.airspeed.ToString("0.0") + " " + CurrentState.SpeedUnit),
                new ReadingCell("State", State)).VisibleWhen = IsOn;
            _sensor.Add(Text("CHK_enableairspeed"), _params.Add("ARSPD_ENABLE", Cell.ParamTick(1, 0, "ARSPD_ENABLE"), turns: true));
            _type = _sensor.Add(Text("label1"), _params.Add("ARSPD_TYPE", Cell.Param("ARSPD_TYPE"), IsEnabled, true));
            _sensor.Add("I2C bus", Setting("ARSPD_BUS")).WithHint("If the sensor isn't found, try another and reboot.").VisibleWhen =
                () => IsOn() && HasTypes && !NotOnI2C.Contains(Type);
            _sensor.Add(Text("lbl_airspeed_pin"), Pin()).VisibleWhen = () => IsOn() && (!HasTypes || Type == Analog);
            _sensor.Add("Pressure range", PageParams.In("psi", Setting("ARSPD_PSI_RANGE")))
                .WithHint("As the sensor's data sheet has it: 1 for nearly all.").VisibleWhen = () => IsOn() && Type == Ms4525;
            _sensor.Add("Tubes", PageParams.Worded(Setting("ARSPD_TUBE_ORDR", "ARSPD_TUBE_ORDER"), "As usual", "The other way round", "Find out by itself"))
                .WithHint("Which of the sensor's two ports the front of the pitot tube goes to.").VisibleWhen = IsOn;

            _use = new SettingsCard("How it is used");
            _use.Add(Text("CHK_airspeeduse"), PageParams.Worded(Setting("ARSPD_USE"), "No, only show and log it", "Yes", "Only with no throttle"))
                .WithHint("To fly at a set airspeed in the automatic modes. Only with no throttle is for a sensor behind the propeller.");
            _use.Add("Set it to zero", PageParams.Worded(Setting("ARSPD_SKIP_CAL"), "At every start", "Not at a start", "By hand after every start"))
                .WithHint("Keep the wind off the pitot tube while it does. Preflight Calibration on the Actions tab does it by hand.");
            _use.Add("Ratio", Setting("ARSPD_RATIO")).WithHint("From the pressure to the speed: a higher one shows a higher airspeed.");
            _use.Add("Work the ratio out in flight", _params.Add("ARSPD_AUTOCAL", Cell.ParamTick(1, 0, "ARSPD_AUTOCAL"), IsOn))
                .WithHint("Turn it on for a flight of circles, about five minutes of them, and off again after it.");

            _none = new CardText("This vehicle's firmware has no airspeed sensor.", 9.5F);

            var page = new CardPage(Text("label2"),
                "Measures how fast the vehicle goes through the air with a pitot tube, which a plane flies by more safely than by GPS.");
            page.Add(_sensor, 20);
            page.Add(_params.Reboot);
            page.Add(_use);
            page.Add(_none, 20);
            Controls.Add(page);

            _timer.Tick += (s, e) => _sensor.RefreshLive();
            Disposed += (s, e) => _timer.Dispose();
        }

        private Cell[] Setting(params string[] names)
        {
            return _params.Cells(IsOn, names);
        }

        // before there were types, the pin told which sensor it is
        private Cell Pin()
        {
            const string name = "ARSPD_PIN";
            if (HasTypes || !Param.ContainsKey(name))
                return _params.Add(name, Cell.ParamPin(name), IsOn);

            var options = Enumerable.Range(0, 10).Select(a => new KeyValuePair<int, string>(a, "APM 2 analog pin " + a)).ToList();
            options.Add(new KeyValuePair<int, string>(64, "APM 1 AS Port"));
            options.Add(new KeyValuePair<int, string>(11, "PX4 Analog AS Port"));
            options.Add(new KeyValuePair<int, string>(15, "Pixhawk Analog AS Port"));
            options.Add(new KeyValuePair<int, string>(65, "PX4/Pixhawk EagleTree or MEAS I2C AS Sensor"));
            var pin = new MavlinkComboBox();
            var cell = Cell.Of(pin, 280, Cell.Description(name, MainV2.comPort.MAV.cs.firmware.ToString()));
            cell.Read = () => pin.setup(options, name, Param);
            return _params.Add(name, cell, IsOn);
        }

        private static string State()
        {
            var cs = MainV2.comPort.MAV.cs;
            return !cs.sensors_present.differential_pressure ? "–" : cs.sensors_health.differential_pressure ? "Works" : "No data";
        }

        // what goes with what is on
        private void ShowOn()
        {
            bool has = HasTypes || Param.ContainsKey("ARSPD_ENABLE") || Param.ContainsKey("ARSPD_USE");
            _sensor.Visible = has;
            _none.Visible = !has;
            _use.Visible = has && IsOn();
            _type.Hint = Type == 0 ? "Pick the one you have." : Type == Analog ? "On an analog pin." : NotOnI2C.Contains(Type) ? null : "On an I2C port.";
        }
    }
}
