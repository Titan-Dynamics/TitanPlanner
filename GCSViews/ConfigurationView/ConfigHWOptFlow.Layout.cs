using System.ComponentModel;
using System.Linq;
using System.Windows.Forms;
using MissionPlanner.Controls;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    // the page as cards: the sensor, and how it is mounted, with the designer's texts
    public partial class ConfigHWOptFlow
    {
        // types by ArduPilot's numbers
        private const int Px4Flow = 1, MavLink = 5, DroneCan = 6, Msp = 7;
        private static readonly int[] SerialPort = {4, 8};

        private readonly Timer _timer = new Timer {Interval = 200};
        private PageParams _params;
        private SettingsCard _sensor, _mounted;
        private SettingsRow _type;
        private CardText _none;

        private static MAVLink.MAVLinkParamList Param => MainV2.comPort.MAV.param;

        private static int Type => PageParams.Whole("FLOW_TYPE");

        // older firmware only has an enable
        private static bool IsOn()
        {
            return Type > 0 || PageParams.Whole("FLOW_ENABLE") > 0;
        }

        private void BuildPage()
        {
            Name = "ConfigHWOptFlow";
            var texts = new ComponentResourceManager(typeof(ConfigHWOptFlow));
            string Text(string name) => texts.GetString(name + ".Text").Trim();
            _params = new PageParams(this, ShowOn, "The flight controller only looks for the sensor as it starts.");

            _sensor = new SettingsCard("Sensor");
            _sensor.AddAcross(new ReadingCell("State", State),
                new ReadingCell("Quality, of 255", () => MainV2.comPort.MAV.cs.opt_qua.ToString()),
                new ReadingCell("Movement, X", () => MainV2.comPort.MAV.cs.opt_m_x.ToString("0.00") + " rad/s"),
                new ReadingCell("Movement, Y", () => MainV2.comPort.MAV.cs.opt_m_y.ToString("0.00") + " rad/s")).VisibleWhen = IsOn;
            _sensor.Add(Text("CHK_enableoptflow"), _params.Add("FLOW_ENABLE", Cell.ParamTick(1, 0, "FLOW_ENABLE"), turns: true));
            _type = _sensor.Add(Text("label1"), _params.Add("FLOW_TYPE", Cell.Param("FLOW_TYPE"), turns: true));
            _sensor.Add("Address", Setting("FLOW_ADDR")).WithHint("Which of its eight I2C addresses it is set to, from 0 to 7.").VisibleWhen =
                () => Type == Px4Flow;
            _sensor.Add(Text("label4"), Setting("FLOW_FXSCALER")).WithHint("How much to add to what it measures, in thousandths. 10 is 1% more.")
                .VisibleWhen = IsOn;
            _sensor.Add(Text("label5"), Setting("FLOW_FYSCALER")).VisibleWhen = IsOn;
            _sensor.Add("Leave it out below", Setting("FLOW_ALT_MIN")).WithHint("How near the ground it can't see sharp. 0 for never.").VisibleWhen = IsOn;

            _mounted = new SettingsCard("On the vehicle");
            _mounted.Add(Text("label2"), Turned()).WithHint(Text("label9"));
            _mounted.Add(Text("label13"), PageParams.In(Text("label10"), Setting("FLOW_POS_X"))
                .Concat(PageParams.In(Text("label11"), Setting("FLOW_POS_Y"))).Concat(PageParams.In(Text("label12"), Setting("FLOW_POS_Z"))).ToArray());
            _mounted.Add(Text("label15"), PageParams.In(Text("label16"), Setting("FLOW_HGT_OVR")))
                .WithHint("For a rover, whose sensor is always as high over the ground.");
            _mounted.Add("Options", Setting("FLOW_OPTIONS")).WithHint("Roll and pitch stabilized is for one on a gimbal.");

            _none = new CardText("This vehicle's firmware has no optical flow.", 9.5F);

            var page = new CardPage(Text("label3"),
                "A small camera that looks down and sees how the vehicle moves over the ground, to hold its position without GPS. It takes a range finder too.");
            page.Add(_sensor, 20);
            page.Add(_params.Reboot);
            page.Add(_mounted);
            page.Add(_none, 20);
            Controls.Add(page);

            _timer.Tick += (s, e) => _sensor.RefreshLive();
            Disposed += (s, e) => _timer.Dispose();
        }

        private Cell[] Setting(string name)
        {
            return _params.Cells(IsOn, name);
        }

        // in degrees, of a parameter in hundredths of them
        private Cell Turned()
        {
            const string name = "FLOW_ORIENT_YAW";
            var yaw = new MavlinkNumericUpDown();
            var cell = Cell.Of(yaw, toolTip: Cell.Description(name, MainV2.comPort.MAV.cs.firmware.ToString()));
            PageParams.In("°", new[] {cell});
            cell.Read = () =>
            {
                yaw.setup(-17999, 18000, 100, 1, name, Param);
                yaw.Minimum = -180;
                yaw.Maximum = 180;
                yaw.Increment = 1;
            };
            return _params.Add(name, cell, IsOn);
        }

        private static string State()
        {
            var cs = MainV2.comPort.MAV.cs;
            return !cs.sensors_present.optical_flow ? "–" : cs.sensors_health.optical_flow ? "Works" : "No data";
        }

        // what goes with what is on
        private void ShowOn()
        {
            bool has = Param.ContainsKey("FLOW_TYPE") || Param.ContainsKey("FLOW_ENABLE");
            _sensor.Visible = has;
            _none.Visible = !has;
            _mounted.Visible = IsOn();
            _type.Hint = Type == 0 ? "Pick the one you have."
                : SerialPort.Contains(Type) ? "It has a serial port of its own: set that to OpticalFlow on Serial Ports."
                : Type == Msp ? "It has a serial port of its own: set that to MSP on Serial Ports."
                : Type == Px4Flow ? "On an I2C port."
                : Type == DroneCan ? "On a CAN port."
                : Type == MavLink ? "Another device sends what it sees."
                : null;
        }
    }
}
