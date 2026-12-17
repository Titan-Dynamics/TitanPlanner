using System;
using System.Windows.Forms;
using MissionPlanner.Controls;
using MissionPlanner.Controls.Logs;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    // the page as cards: the designer's fields hold what is to be set, off the page
    public partial class ConfigHWESP8266
    {
        // how long the module is given to answer before it is said to be none
        private const int AnswerSeconds = 4;

        private readonly Timer _timer = new Timer {Interval = 300};
        private SettingsCard _wifi, _state;
        private SettingsRow _save, _reset;
        private ActionCard _none;
        private MyButton _lookAgain;

        private void BuildPage()
        {
            _wifi = new SettingsCard("Wi-Fi");
            _wifi.Add(chk_mode.Text, Cell.Of(chk_mode)).WithHint("Off, it makes a network of its own for this computer to join.");
            _wifi.Add(label1, Cell.Of(txt_ssid)).WithHint("Up to 16 letters and digits.");
            _wifi.Add(label3, Cell.Of(txt_password)).WithHint("8 to 16 letters and digits.");
            Func<bool> joins = () => chk_mode.Checked;
            foreach (var row in new[] {_wifi.Add(label7, Cell.Of(txt_ip)), _wifi.Add(label8, Cell.Of(txt_subnet)), _wifi.Add(label9, Cell.Of(txt_gateway))})
                row.VisibleWhen = joins;
            _wifi.Add(label4, Cell.Of(cmb_channel, 120)).VisibleWhen = () => !chk_mode.Checked;
            _wifi.Add(label2, Cell.Of(cmb_baud, 120)).WithHint("As the flight controller's port has it, on Serial Ports.");

            Cell Press(MyButton button, ButtonTone tone)
            {
                var cell = (ButtonCell) Cell.Of(button);
                cell.Tone = tone;
                cell.EnabledWhen = () => !_busy;
                return cell;
            }

            _save = _wifi.Add("Save and restart the module", Press(BUT_espsettings, ButtonTone.Main));
            _reset = _wifi.Add("Back to how it came", Press(but_resetdefault, ButtonTone.Danger));

            _state = new SettingsCard("The module now");
            string Now(string name) => Param.ContainsKey(name) ? Param[name].ToString() : "–";
            _state.Add("Network", Cell.Value(() => Now("WIFI_MODE") == "0" ? "Its own" : "Joined"));
            _state.Add("Address", Cell.Value(() => Param.ContainsKey("WIFI_IPADDRESS") ? Address("WIFI_IPADDRESS") : "–"));
            _state.Add("UDP ports, this computer's and its own", Cell.Value(() => Now("WIFI_UDP_HPORT") + ", " + Now("WIFI_UDP_CPORT")));
            _state.Add("Debugging", Cell.Value(() => Now("DEBUG_ENABLED") == "0" ? "Off" : "On"));

            _lookAgain = ActionCard.Button<MyButton>("Look Again", Ask);
            _none = new ActionCard("", "", 0, _lookAgain);

            var page = new CardPage(label6.Text, "An ESP8266 Wi-Fi module on a telemetry port, running MAVESP8266, to connect to the vehicle without a cable.");
            page.Add(_none, 20);
            page.Add(_wifi, 20);
            page.Add(_state);
            Controls.Clear();
            Controls.Add(page);

            _timer.Tick += timer1_Tick;
            Disposed += (s, e) => _timer.Dispose();
        }

        private void ShowModule()
        {
            _has = ReadModule();
            _wifi.Visible = _state.Visible = _has;
            _none.Visible = !_has;
            if (_has)
            {
                _wifi.LayOut();
                _state.LayOut();
            }
            else if (IsConnected && (DateTime.UtcNow - _asked).TotalSeconds < AnswerSeconds)
                _none.Say("Looking for the module", "Asking it for its settings…", 0);
            else
                _none.Say("No module has answered", "Connect to the vehicle over it, or over another port while it is on a telemetry port of the vehicle.", 0,
                    _lookAgain);
        }

        private static void Say(SettingsRow row, string what, StatusTone tone)
        {
            row.Hint = what;
            row.Tone = tone;
        }
    }
}
