using MissionPlanner.ArduPilot;
using MissionPlanner.Controls;
using System;
using System.Diagnostics;
using System.Linq;
using System.Windows.Forms;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    public partial class ConfigFailSafe : MyUserControl, IActivate, IDeactivate
    {
        private readonly Timer _timer = new Timer();

        public ConfigFailSafe()
        {
            Name = "ConfigFailSafe";
            BuildPage();

            // setup rc update
            _timer.Tick += timer_Tick;
            Disposed += (sender, e) => _timer.Dispose();
        }

        public void Activate()
        {
            // each has the first of its names the vehicle has: they are others in older firmware, and in a plane's
            var param = MainV2.comPort.MAV.param;
            mavlinkComboBox_fs_thr_enable.setup(new[] {"FS_THR_ENABLE", "THR_FAILSAFE"}, param);
            mavlinkNumericUpDownfs_thr_value.setup(800, 1200, 1, 1, new[] {"FS_THR_VALUE", "THR_FS_VALUE"}, param);

            // down to 0, which is off
            mavlinkNumericUpDownlow_voltage.setup(0, 99, 1, 0.1f, new[] {"LOW_VOLT", "FS_BATT_VOLTAGE", "BATT_LOW_VOLT"}, param);
            mavlinkNumericUpDownFS_BATT_MAH.setup(0, 99999, 1, 1, new[] {"FS_BATT_MAH", "BATT_LOW_MAH"}, param);
            mavlinkNumericUpDownBATT_LOW_TIMER.setup(0, 120, 1, 1, "BATT_LOW_TIMER", param);
            mavlinkComboBoxfs_batt_enable.setup(new[] {"BATT_FS_LOW_ACT", "FS_BATT_ENABLE"}, param);
            _criticalVoltage.setup(0, 99, 1, 0.1f, "BATT_CRT_VOLT", param);
            _criticalCapacity.setup(0, 99999, 1, 1, "BATT_CRT_MAH", param);
            ReadPage();

            _timer.Enabled = true;
            _timer.Interval = 100;
            _timer.Start();
        }

        public void Deactivate()
        {
            _timer.Stop();
        }

        private void timer_Tick(object sender, EventArgs e)
        {
            MainV2.comPort.MAV.cs.UpdateCurrentSettings(null);
            _live.RefreshLive();
            // what is done without the ground station follows what is without the radio
            _cards.Last().RefreshLive();
        }

        private static void OpenWiki()
        {
            var firmware = MainV2.comPort.MAV.cs.firmware;
            Process.Start(new ProcessStartInfo("https://ardupilot.org/" +
                                               (firmware == Firmwares.ArduCopter2 ? "copter/docs/failsafe-landing-page.html"
                                                   : firmware == Firmwares.ArduRover ? "rover/docs/rover-failsafes.html"
                                                   : "plane/docs/apms-failsafe-function.html")) {UseShellExecute = true});
        }
    }
}
