using System;
using System.Linq;
using System.Windows.Forms;
using MissionPlanner.Controls;
using MissionPlanner.Controls.Logs;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    // the page as a card: the designer's fields hold what is to be set, off the page
    public partial class ConfigHWBT
    {
        private readonly System.Windows.Forms.Timer _timer = new System.Windows.Forms.Timer {Interval = 500};
        private SettingsCard _module;
        private SettingsRow _save;
        // the port that what its row says is about
        private string _tried;

        private void BuildPage()
        {
            // some end in a space, so the one picked at first isn't one of them
            var speeds = cmb_baud.Items.Cast<string>().Select(a => a.Trim()).ToArray();
            var picked = cmb_baud.Text.Trim();
            cmb_baud.Items.Clear();
            cmb_baud.Items.AddRange(speeds);
            cmb_baud.DropDownStyle = ComboBoxStyle.DropDownList;
            cmb_baud.SelectedItem = picked;

            _module = new SettingsCard("Module",
                "Connect an HC-05 or HC-06 module to this computer by a USB serial adapter, not to the vehicle, and pick its port at the top right.");
            _module.Add("Port", Cell.Value(() => Port ?? "None picked"));
            _module.Add(label1, Cell.Of(txt_name)).WithHint("What it is called in the list of Bluetooth devices.");
            _module.Add(label2, Cell.Of(cmb_baud, 120)).WithHint("As the flight controller's port has it, on Serial Ports.");
            _module.Add(label3, Cell.Of(txt_pin, 120)).WithHint("What to type to pair with it.");
            var save = Cell.Of(BUT_btsettings);
            save.EnabledWhen = () => !_busy && Port != null && !IsConnected;
            save.Live = true;
            _save = _module.Add("Put them in the module", save);

            var page = new CardPage(label6.Text, "Sets up a Bluetooth module, to connect to the vehicle without a cable.");
            page.Add(_module, 20);
            Controls.Clear();
            Controls.Add(page);

            _timer.Tick += (s, e) => ShowPort();
            Disposed += (s, e) => _timer.Dispose();
        }

        // the one picked in the toolbar, or null where that isn't a serial one
        private static string Port
        {
            get
            {
                var name = MainV2.comPortName ?? "";
                return name.StartsWith("COM", StringComparison.OrdinalIgnoreCase) || name.StartsWith("/dev/") ? name : null;
            }
        }

        private static bool IsConnected => MainV2.comPort.BaseStream?.IsOpen == true;

        // why it can't be saved, or how it went with this port
        private void ShowPort()
        {
            var port = Port;
            var first = IsConnected ? "Disconnect from the vehicle first." : port == null ? "Pick the module's port first." : null;
            if (!_busy && (first != null || port != _tried))
            {
                _tried = null;
                Say(first, StatusTone.Info);
            }

            _module.RefreshLive();
        }

        private void Say(string what, StatusTone tone)
        {
            _save.Hint = what;
            _save.Tone = tone;
        }
    }
}
