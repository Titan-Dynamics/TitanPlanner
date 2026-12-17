using log4net;
using MissionPlanner.Controls;
using MissionPlanner.Controls.Logs;
using MissionPlanner.Utilities;
using System;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    public partial class ConfigHWOSD : MyUserControl, IActivate
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        // the streams of telemetry with what an OSD shows, of each port: SR0_EXTRA1 and so on, or MAV1_EXTRA1 on newer firmware
        private const string Streams = @"^(SR\d+|MAV\d+)_(EXT_STAT|EXTRA1|EXTRA2|EXTRA3|POSITION|RAW_CTRL|RAW_SENS|RC_CHAN)$";

        // how many times a second is enough for one
        private const int Rate = 2;

        public ConfigHWOSD()
        {
            BuildPage();
        }

        public void Activate()
        {
            Enabled = MainV2.comPort.BaseStream?.IsOpen == true;
        }

        private async void BUT_osdrates_Click(object sender, EventArgs e)
        {
            var port = MainV2.comPort;
            var (sysid, compid) = (port.sysidcurrent, (byte) port.compidcurrent);
            var slow = port.MAV.param.Keys.Where(a => Regex.IsMatch(a, Streams) && port.MAV.param[a].Value < Rate).ToList();
            if (slow.Count == 0)
            {
                _telemetry.SetResult("The vehicle sends it already, on every port.");
                return;
            }

            BUT_osdrates.Enabled = false;
            try
            {
                int set = 0;
                await Task.Run(() =>
                {
                    foreach (var name in slow)
                    {
                        int now = ++set;
                        LogStyle.Post(this, () => _telemetry.SetResult($"Setting {now} of {slow.Count}…"));
                        if (!port.setParam(sysid, compid, name, Rate))
                            throw new Exception(string.Format(Strings.ErrorSetValueFailed, name));
                    }
                });
                int ports = slow.Select(a => a.Split('_')[0]).Distinct().Count();
                _telemetry.SetResult(ports == 1 ? "Set on one port." : $"Set on {ports} ports.");
                _reboot.Visible = ParameterMetaDataRepository.GetParameterRebootRequired(slow[0], port.MAV.cs.firmware.ToString());
            }
            catch (Exception ex)
            {
                log.Error(ex);
                _telemetry.SetResult("Failed to set OSD rates. " + ex.Message, StatusTone.Error);
            }

            BUT_osdrates.Enabled = true;
        }
    }
}
