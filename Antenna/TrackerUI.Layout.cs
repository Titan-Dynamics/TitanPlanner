using System;
using System.Linq;
using System.Windows.Forms;
using MissionPlanner.Controls;

namespace MissionPlanner.Antenna
{
    // the page as cards: what turns the antenna, and how far each way it goes. The designer's controls hold the values, off the
    // page.
    public partial class TrackerUI
    {
        private readonly Timer _timer = new Timer {Interval = 250};
        private CardWarning _warning;
        private SettingsRow _port;
        private SettingsCard _controller;
        private SettingsCard[] _axes;

        /// <summary>What the designer has on the page. Its settings are kept by their names.</summary>
        internal Control[] Fields { get; private set; }

        private bool ByAngles => CMB_interface.Text == "DegreeTracker";

        private void BuildPage()
        {
            Fields = Controls.Cast<Control>().ToArray();
            Controls.Clear();

            CMB_interface.Items.Add("DegreeTracker");
            CMB_interface.DropDownStyle = ComboBoxStyle.DropDownList;
            var kind = (ChoiceCell) Cell.Of(CMB_interface, 220);
            kind.TextOf = a => (string) a == "Maestro" ? "Pololu Maestro" : a + ((string) a == "DegreeTracker" ? " (angles)" : " (pulses)");
            var connect = (ButtonCell) Cell.Of(BUT_connect, 106);
            connect.Tone = ButtonTone.Main;
            connect.EnabledWhen = () => TrackerGeneric.Running || CMB_serialport.SelectedIndex >= 0;
            connect.ToolTipWhen = () => connect.Enabled ? null : "Pick the serial port first";

            _controller = new SettingsCard("Controller");
            _controller.Add(label1, kind).WithHint("A Pololu Maestro, or a controller that is sent the pulses or the angles as text");
            _port = _controller.Add("Serial port", Cell.Of(CMB_serialport, 220));
            _controller.Add("Baud rate", Cell.Of(CMB_baudrate, 106));
            _controller.Add("The vehicle from here", Cell.Value(Where)).WithHint("From home, or from Tracker Home where it is set on the PLAN map");
            _controller.Add(() => TrackerGeneric.Running ? "The antenna follows the vehicle" : "Turn the antenna to the vehicle", connect);

            _axes = new[]
            {
                Axis(label2, "Its heading at the center", (label4, TXT_panrange), (label8, TXT_pwmrangepan), (label13, TXT_centerpan),
                    label3, TRK_pantrim, CHK_revpan, (label15, TXT_panspeed), (label16, TXT_panaccel)),
                Axis(label7, "Its angle at the center", (label5, TXT_tiltrange), (label9, TXT_pwmrangetilt), (label14, TXT_centertilt),
                    label6, TRK_tilttrim, CHK_revtilt, (label18, TXT_tiltspeed), (label17, TXT_tiltaccel))
            };

            var page = new CardPage("Antenna Tracker", "Turns an antenna to the vehicle, through a servo controller on one of this computer's serial ports.");
            _warning = new CardWarning {Mild = true, Text = label12.Text};
            page.Add(_warning, 16);
            page.Add(_controller);
            page.Add(new CardGrid(400, _axes.ToArray<Control>()));
            Controls.Add(page);

            // the angles are all that one that takes them needs
            CMB_interface.SelectedIndexChanged += (s, e) => ShowAxes();
            CMB_serialport.DropDown += (s, e) =>
            {
                TrackerGeneric.FindPorts();
                ShowPorts();
            };
            _timer.Tick += (s, e) => _controller.RefreshLive();
            Disposed += (s, e) =>
            {
                _timer.Dispose();
                foreach (var field in Fields)
                    field.Dispose();
            };
        }

        private SettingsCard Axis(Label name, string trimmed, (Label Name, TextBox Box) range, (Label Name, TextBox Box) pulses,
            (Label Name, TextBox Box) center, Label trim, TrackBar slider, CheckBox reversed, (Label Name, TextBox Box) speed, (Label Name, TextBox Box) acceleration)
        {
            var card = new SettingsCard(name.Text);

            // a number in a text box, which goes on holding it
            NumberCell Number(TextBox box, string units, double most, double step)
            {
                box.TextChanged += (s, e) => card.Invalidate();
                box.EnabledChanged += (s, e) => card.Invalidate();
                return new NumberCell(() => int.TryParse(box.Text, out int value) ? value : 0, a => box.Text = ((int) a).ToString(),
                    () => 0, () => most, step) {Width = 106, Units = units, EnabledWhen = () => box.Enabled};
            }

            card.Add(range.Name, Number(range.Box, "°", 360, 5));
            card.Add(pulses.Name, Number(pulses.Box, "µs", 2000, 10)).WithHint("What the pulse goes through from one end to the other");
            card.Add(center.Name, Number(center.Box, "µs", 2500, 10));
            card.Add(trim, Cell.Of(slider, 180),
                new NumberCell(() => slider.Value, a => slider.Value = (int) a, () => slider.Minimum, () => slider.Maximum, 1)
                    {Width = 106, Units = "°"}).WithHint(trimmed);
            card.Add(reversed.Text, Cell.Of(reversed));
            bool Maestro() => CMB_interface.Text == "Maestro";
            card.Add(speed.Name, Number(speed.Box, null, 16383, 10)).WithHint("In the Maestro's units, 0 for no limit").VisibleWhen = Maestro;
            card.Add(acceleration.Name, Number(acceleration.Box, null, 255, 1)).WithHint("In the Maestro's units, 0 for no limit").VisibleWhen = Maestro;
            return card;
        }

        private static string Where()
        {
            var cs = MainV2.comPort.MAV.cs;
            return cs.DistToHome == 0 ? "–" : $"{cs.AZToMAV:0}°, {Math.Abs(cs.ELToMAV):0}° {(cs.ELToMAV < 0 ? "down" : "up")}";
        }

        private void ShowPorts()
        {
            _port.Hint = CMB_serialport.Items.Count == 0 ? "None was found. Plug the controller in, then open this list." : null;
        }

        private void ShowAxes()
        {
            _warning.Visible = !ByAngles;
            foreach (var axis in _axes)
            {
                axis.Visible = !ByAngles;
                axis.LayOut();
            }
        }
    }
}
