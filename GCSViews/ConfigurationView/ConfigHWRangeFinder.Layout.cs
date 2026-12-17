using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows.Forms;
using MissionPlanner.Controls;
using MissionPlanner.Utilities;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    // the page as cards: the sensor, with only what its type goes by, and where it is on the vehicle
    public partial class ConfigHWRangeFinder
    {
        // the types by how they are connected, by ArduPilot's numbers. One it has got since shows all there is to set.
        private const int Analog = 1, MavLink = 10, MaxbotixSerial = 13, TeraRanger = 14, DroneCan = 24, Echo = 30;
        private static readonly int[] Pulse = {5, 22};
        private static readonly int[] I2C = {2, 3, 7, TeraRanger, 15, 16, 21, 25, 28, 40, 46, 48};
        private static readonly int[] SerialPort = {8, 11, 12, MaxbotixSerial, 17, 18, 19, 20, 23, 26, 27, 29, 31, 35, 37, 41, 42, 43, 45, 47};
        private static readonly int[] Can = {33, 34, 38, 39, 44};
        private static readonly int[] Known = new[] {Analog, MavLink, DroneCan, Echo, 6, 9, 32, 36, 100}.Concat(Pulse).Concat(I2C).Concat(SerialPort)
            .Concat(Can).ToArray();

        private readonly Timer _timer = new Timer {Interval = 200};
        private PageParams _params;
        private SettingsCard _sensor, _vehicle;
        private SettingsRow _type;
        private CardText _none;
        // the first one's settings, which older firmware had without its number
        private string _prefix;

        private static MAVLink.MAVLinkParamList Param => MainV2.comPort.MAV.param;

        private int Type => PageParams.Whole(_prefix + "TYPE");

        private bool IsOn()
        {
            return Type > 0;
        }

        private void BuildPage()
        {
            Name = "ConfigHWRangeFinder";
            var texts = new ComponentResourceManager(typeof(ConfigHWRangeFinder));
            string Text(string name) => texts.GetString(name + ".Text").Trim().TrimEnd(':');
            _prefix = Param.ContainsKey("RNGFND_TYPE") ? "RNGFND_" : "RNGFND1_";
            _params = new PageParams(this, ShowOn, "The flight controller only looks for the sensor as it starts.");

            _sensor = new SettingsCard("Sensor");
            _sensor.AddAcross(new ReadingCell(Text("label2"), Distance),
                new ReadingCell(Text("label4"), () => MainV2.comPort.MAV.cs.sonarvoltage.ToString("0.00") + " V")
                    {VisibleWhen = () => MainV2.comPort.MAV.cs.sonarvoltage > 0}).VisibleWhen = IsOn;
            var type = Cell.Param(_prefix + "TYPE");
            if (type.Control is MavlinkComboBox types)
                // picked, not read
                types.SelectionChangeCommitted += CMB_sonartype_SelectedIndexChanged;
            _type = _sensor.Add("Type", _params.Add(_prefix + "TYPE", type, turns: true));

            For(_sensor.Add("Pin", Pin("PIN")), Pulse.Append(Analog).Append(Echo));
            For(_sensor.Add("Trigger pin", Pin("STOP_PIN")).WithHint("Turns the sensor on and off, or has it measure. Not all have one."), Pulse.Append(Echo));
            For(_sensor.Add("From voltage to distance", Setting("FUNCTION")).WithHint("Linear for most. The sensor's data sheet has it."), Analog);
            For(_sensor.Add("Scale", Setting("SCALING")).WithHint("What a reading is multiplied by: for an analog one, the meters for each volt."),
                Pulse.Append(Analog).Append(MaxbotixSerial));
            For(_sensor.Add("Offset", Setting("OFFSET")).WithHint("The reading for no distance."), Pulse.Append(Analog));
            For(_sensor.Add("Its output follows the supply voltage", Setting("RMETRIC")).WithHint("Yes for most. No for one with a regulator of its own."), Analog);
            For(_sensor.Add("Address", Setting("ADDR")).WithHint("0 for the one it comes with, or for any over DroneCAN and MAVLink."),
                I2C.Append(DroneCan).Append(MavLink));
            For(_sensor.Add("CAN ID", Setting("RECV_ID")).WithHint("Of the sensor to listen to. 0 for any."), Can);
            For(_sensor.Add("Weakest signal it takes", Setting("SNR_MIN")), Can);
            For(_sensor.Add("Nearest it can measure", Setting("MIN", "MIN_CM")));
            For(_sensor.Add("Farthest it can measure", Setting("MAX", "MAX_CM")).WithHint("What is farther away is left out."));
            For(_sensor.Add("Rest it above", Setting("PWRRNG")).WithHint("Turns it off to save power while the ground is farther away. 0 for never."), Pulse);

            _vehicle = new SettingsCard("On the vehicle");
            if (Param.ContainsKey("RNGFND_LANDING"))
                _vehicle.Add("Use it for", Cell.Param("RNGFND_LANDING")).WithHint("With none of these it is only shown and logged.");
            _vehicle.Add("Points", Setting("ORIENT"));
            _vehicle.Add("Reads when landed", Setting("GNDCLR", "GNDCLEAR")).WithHint("How far it is from the ground then.");
            _vehicle.Add("Position", PageParams.In("m ahead", Setting("POS_X")).Concat(PageParams.In("m right", Setting("POS_Y")))
                .Concat(PageParams.In("m down", Setting("POS_Z"))).ToArray()).WithHint("From the flight controller.");

            // what this firmware has for the type besides, such as a sensor's own settings, which come once it has started with it
            var firmware = MainV2.comPort.MAV.cs.firmware.ToString();
            foreach (var name in Param.Keys.Where(a => a.StartsWith(_prefix) && !_params.Has(a) && a != "RNGFND_LANDING" && a != "RNGFND_FILT").OrderBy(a => a)
                .ToList())
            {
                var title = ParameterMetaDataRepository.GetParameterMetaData(name, ParameterMetaDataConstants.DisplayName, firmware);
                For(_sensor.Add(string.IsNullOrEmpty(title) ? name : title, _params.Cells(IsOn, name)));
            }

            _none = new CardText("This vehicle's firmware has no range finder.", 9.5F);

            var page = new CardPage(Text("label1"), "Measures how far it is to the ground, or to what is ahead: a lidar, a radar or a sonar.");
            page.Add(_sensor, 20);
            page.Add(_params.Reboot);
            page.Add(_vehicle);
            page.Add(_none, 20);
            Controls.Add(page);

            _timer.Tick += (s, e) => _sensor.RefreshLive();
            Disposed += (s, e) => _timer.Dispose();
        }

        private Cell[] Setting(params string[] names)
        {
            var cells = _params.Cells(IsOn, names.Select(a => _prefix + a).ToArray());
            // these were in cm
            for (int i = 0; i < names.Length; i++)
            {
                if (names[i].EndsWith("_CM") || names[i] == "GNDCLEAR")
                    PageParams.In("cm", new[] {cells[i]});
            }

            return cells;
        }

        private Cell Pin(string name)
        {
            return _params.Add(_prefix + name, Cell.ParamPin(_prefix + name), IsOn);
        }

        // a row for some of the types, or for all of them
        private void For(SettingsRow row, IEnumerable<int> types)
        {
            For(row, types.ToArray());
        }

        private void For(SettingsRow row, params int[] types)
        {
            row.VisibleWhen = () => IsOn() && (types.Length == 0 || types.Contains(Type) || !Known.Contains(Type));
        }

        // the first one's, wherever it points. Older firmware sends only the one that points down, without its number.
        private static string Distance()
        {
            var cs = MainV2.comPort.MAV.cs;
            double distance = cs.rangefinder1 > 0 ? CurrentState.toAltDisplayUnit(cs.rangefinder1 / 100.0) : cs.sonarrange;
            return distance > 0 ? distance.ToString("0.00") + " " + CurrentState.AltUnit : "–";
        }

        // what goes with what is on
        private void ShowOn()
        {
            bool has = Param.ContainsKey(_prefix + "TYPE");
            _sensor.Visible = has;
            _none.Visible = !has;
            _vehicle.Visible = IsOn();
            _type.Hint = Type == 0 ? "Pick the one you have."
                : SerialPort.Contains(Type) ? "It has a serial port of its own: set that to Rangefinder on Serial Ports."
                : I2C.Contains(Type) ? "On an I2C port."
                : Can.Contains(Type) || Type == DroneCan ? "On a CAN port."
                : Type == MavLink ? "Another device sends the distance."
                : null;
            SetTeraRangerRange();
        }
    }
}
