using log4net;
using MissionPlanner.Controls;
using MissionPlanner.Controls.Logs;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    public partial class ConfigHWESP8266 : MyUserControl, IActivate, IDeactivate
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        private const byte Bridge = (byte)MAVLink.MAV_COMPONENT.MAV_COMP_ID_UDP_BRIDGE;

        // a name and a password are four parameters each, of four letters
        private const int Parts = 4, MostLetters = 16;

        // what shows of the module's parameters, which come some time after they are asked for
        private static readonly string[] Needed = Parted("WIFI_SSID").Concat(Parted("WIFI_PASSWORD")).Concat(new[]
        {
            "WIFI_CHANNEL", "UART_BAUDRATE", "WIFI_MODE", "WIFI_IPADDRESS", "WIFI_UDP_HPORT", "WIFI_UDP_CPORT", "WIFI_IPSTA", "WIFI_GATEWAYSTA",
            "WIFI_SUBNET_STA", "DEBUG_ENABLED"
        }).ToArray();

        private DateTime _asked;
        private bool _has, _busy;

        public ConfigHWESP8266()
        {
            InitializeComponent();
            BuildPage();
        }

        private static IEnumerable<string> Parted(string name)
        {
            return Enumerable.Range(1, Parts).Select(a => name + a);
        }

        private static MAVLink.MAVLinkParamList Param => MainV2.comPort.MAVlist[MainV2.comPort.MAV.sysid, Bridge].param;

        private static bool IsConnected => MainV2.comPort.BaseStream?.IsOpen == true;

        public void Activate()
        {
            Ask();
            _timer.Start();
        }

        public void Deactivate()
        {
            _timer.Stop();
        }

        private void Ask()
        {
            _asked = DateTime.UtcNow;
            _has = false;
            if (IsConnected)
            {
                MainV2.comPort.sendPacket(new MAVLink.mavlink_param_request_list_t()
                {
                    target_system =(byte)( (byte)0),
                    target_component = Bridge
                }, MainV2.comPort.sysidcurrent, Bridge);
            }

            ShowModule();
        }

        private void timer1_Tick(object sender, EventArgs e)
        {
            if (!_has)
                ShowModule();
        }

        private static string Letters(string name)
        {
            return string.Concat(Parted(name).Select(a => Encoding.ASCII.GetString(Param[a].data))).TrimEnd('\0');
        }

        private static string Address(string name)
        {
            return new IPAddress(BitConverter.GetBytes((int)Param[name])).ToString();
        }

        /// <summary>Shows what the module is set to, once all of it has come.</summary>
        private bool ReadModule()
        {
            if (!IsConnected || !Needed.All(Param.ContainsKey))
                return false;

            txt_ssid.Text = Letters("WIFI_SSID");
            txt_password.Text = Letters("WIFI_PASSWORD");
            cmb_baud.Text = Param["UART_BAUDRATE"].ToString();
            cmb_channel.Text = Param["WIFI_CHANNEL"].ToString();

            txt_ip.Text = Address("WIFI_IPSTA");
            txt_gateway.Text = Address("WIFI_GATEWAYSTA");
            txt_subnet.Text = Address("WIFI_SUBNET_STA");

            chk_mode.Checked = Param["WIFI_MODE"].ToString() != "0";
            return true;
        }

        byte[] stringTobytearray(string input, int start, int length)
        {
            var ans = ASCIIEncoding.ASCII.GetBytes(input);

            Array.Resize(ref ans, start + length);

            byte[] dst = new byte[length];

            Array.ConstrainedCopy(ans, start, dst, 0, length);

            return dst;
        }

        private IEnumerable<(string Name, double Value)> Split(string name, string text)
        {
            return Parted(name).Select((a, i) => (a, (double)BitConverter.ToUInt32(stringTobytearray(text, i * 4, 4), 0)));
        }

        /// <summary>What is wrong with what is to be saved, or null.</summary>
        private string Wrong()
        {
            bool Fits(string text) => text.Length <= MostLetters && text.All(a => a >= ' ' && a <= '~');
            bool IsAddress(string text) => text.Count(a => a == '.') == 3 && IPAddress.TryParse(text, out _);

            return !Fits(txt_ssid.Text) || txt_ssid.Text.Length == 0 ? "The network's name has to be 1 to 16 letters and digits."
                : !Fits(txt_password.Text) || txt_password.Text.Length < 8 ? "The password has to be 8 to 16 letters and digits."
                : new[] {txt_ip, txt_subnet, txt_gateway}.Any(a => !IsAddress(a.Text)) ? "An address is four numbers, such as 192.168.4.2."
                : !int.TryParse(cmb_baud.Text, out _) || !int.TryParse(cmb_channel.Text, out _) ? "The channel and the baud rate have to be numbers."
                : null;
        }

        private async void BUT_ESPsettings_Click(object sender, EventArgs e)
        {
            var wrong = Wrong();
            if (wrong != null)
            {
                Say(_save, wrong, StatusTone.Error);
                return;
            }

            double Number(TextBox address) => BitConverter.ToUInt32(IPAddress.Parse(address.Text).GetAddressBytes(), 0);
            var values = new List<(string Name, double Value)> {("WIFI_CHANNEL", int.Parse(cmb_channel.Text)), ("UART_BAUDRATE", int.Parse(cmb_baud.Text))};
            // the network it makes and the one it joins
            values.AddRange(Split("WIFI_SSID", txt_ssid.Text));
            values.AddRange(Split("WIFI_PASSWORD", txt_password.Text));
            values.AddRange(Split("WIFI_SSIDSTA", txt_ssid.Text));
            values.AddRange(Split("WIFI_PWDSTA", txt_password.Text));
            values.Add(("WIFI_IPSTA", Number(txt_ip)));
            values.Add(("WIFI_GATEWAYSTA", Number(txt_gateway)));
            values.Add(("WIFI_SUBNET_STA", Number(txt_subnet)));
            values.Add(("WIFI_MODE", chk_mode.Checked ? 1 : 0));

            await InBackground(_save, "Saving…", (port, sysid) =>
            {
                foreach (var (name, value) in values)
                    port.setParam(sysid, Bridge, name, value);

                // save to eeprom
                bool pass = port.doCommand(sysid, Bridge, MAVLink.MAV_CMD.PREFLIGHT_STORAGE, 1, 0, 0, 0, 0, 0, 0);

                // reboot
                return pass & port.doCommand(sysid, Bridge, MAVLink.MAV_CMD.PREFLIGHT_REBOOT_SHUTDOWN, 0, 1, 0, 0, 0, 0, 0);
            });
        }

        private async void but_resetdefault_Click(object sender, EventArgs e)
        {
            // reset to defaults, and save them
            bool reset = await InBackground(_reset, "Resetting…", (port, sysid) =>
                port.doCommand(sysid, Bridge, MAVLink.MAV_CMD.PREFLIGHT_STORAGE, 2, 0, 0, 0, 0, 0, 0) &&
                port.doCommand(sysid, Bridge, MAVLink.MAV_CMD.PREFLIGHT_STORAGE, 1, 0, 0, 0, 0, 0, 0));
            if (!reset || IsDisposed)
                return;

            // what it has now
            Param.Clear();
            Ask();
        }

        // what takes the module a while, off the window's thread; its row says how it went
        private async Task<bool> InBackground(SettingsRow row, string doing, Func<MAVLinkInterface, uint, bool> work)
        {
            _busy = true;
            Say(row, doing, StatusTone.Info);
            bool done = false;
            try
            {
                var port = MainV2.comPort;
                uint sysid = port.sysidcurrent;
                done = await Task.Run(() => work(port, sysid));
            }
            catch (Exception ex)
            {
                log.Error(ex);
            }

            _busy = false;
            Say(row, done ? Strings.ProgrammedOK : Strings.ErrorSettingParameter, done ? StatusTone.Done : StatusTone.Error);
            return done;
        }

        private void chk_mode_CheckedChanged(object sender, EventArgs e)
        {
            _wifi?.LayOut();
        }
    }
}
