using System;
using System.Linq;
using System.Windows.Forms;
using MissionPlanner.Controls;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    // the page as cards: a servo and its gains for each way the antenna turns. The designer's controls hold the values, off
    // the page.
    public partial class ConfigAntennaTracker
    {
        private SettingsCard[] _cards;

        private void BuildPage()
        {
            SettingsCard NewCard(Control group) => new SettingsCard(group.Text) {Tight = true};

            // what the vehicle has, with what its parameter does for a tooltip
            Cell Setting(Control field, Func<string> param, string units = null)
            {
                var cell = Cell.Of(field);
                if (cell is NumberCell number)
                    number.Units = units;
                cell.VisibleWhen = () => field.Enabled;
                cell.ToolTipWhen = () => Cell.Description(param(), MainV2.comPort.MAV.cs.firmware.ToString());
                return cell;
            }

            Cell Number(MavlinkNumericUpDown field, string units = null) => Setting(field, () => field.ParamName, units);
            Cell Choice(MavlinkComboBox field) => Setting(field, () => field.ParamName);

            SettingsCard Servo(Control group, (Label Name, MavlinkComboBox Field) type, (Label Name, MavlinkNumericUpDown Field)[] pulses,
                MavlinkCheckBox reversed, (Label Name, MavlinkNumericUpDown Field)[] angles, Label output, MyTrackBar slider, MyButton test)
            {
                var card = NewCard(group);
                card.Add(type.Name, Choice(type.Field));
                foreach (var (name, field) in pulses)
                    card.Add(name, Number(field, "µs"));
                card.Add(reversed.Text, Setting(reversed, () => reversed.ParamName));
                foreach (var (name, field) in angles)
                    card.Add(name, Number(field, "°"));
                card.Add("Output now", Cell.Value(() => output.Text + " µs"));
                card.Add(() => "Move it to " + TestPulse(slider, pulses[0].Field, pulses[1].Field, reversed).ToString("0") + " µs", Cell.Of(test))
                    .WithHint("It stays there until the tracker's mode is changed");
                card.AddAcross(Cell.Of(slider));
                return card;
            }

            SettingsCard Gains(Control group, (Label Name, MavlinkNumericUpDown Field) slew, params (Label Name, MavlinkNumericUpDown Field)[] gains)
            {
                var card = NewCard(group);
                foreach (var (name, field) in gains)
                    card.Add(name, Number(field));
                card.Add(slew.Name, Number(slew.Field, "s")).WithHint("0 for as fast as it goes");
                return card;
            }

            var tracker = new SettingsCard("Tracker") {Tight = true};
            tracker.Add(groupBox22.Text, Choice(mavlinkComboBox1));
            tracker.Add(groupBox1.Text, Choice(mavlinkComboBoxalt_source));

            _cards = new[]
            {
                Servo(groupBox25, (label16, mavlinkComboBoxservo_yaw_type),
                    new[] {(label91, mavlinkNumericUpDown1), (label90, mavlinkNumericUpDown2), (label17, mavlinkNumericUpDown3)}, mavlinkCheckBox1,
                    new[] {(label4, mavlinkNumericUpDown7)}, lbl_yawpwm, myTrackBar1, BUT_test_yaw),
                Servo(groupBox3, (label15, mavlinkComboBoxservo_pitch_type),
                    new[] {(label3, mavlinkNumericUpDown6), (label2, mavlinkNumericUpDown5), (label1, mavlinkNumericUpDown4)}, mavlinkCheckBox2,
                    new[] {(label5, mavlinkNumericUpDown8), (label18, mavlinkNumericUpDown19)}, lbl_pitchpwm, myTrackBar2, BUT_test_pitch),
                Gains(groupBox6, (label9, mavlinkNumericUpDown13), (label8, mavlinkNumericUpDown9), (label7, mavlinkNumericUpDown10),
                    (label6, mavlinkNumericUpDown11), (label88, mavlinkNumericUpDown12)),
                Gains(groupBox7, (label10, mavlinkNumericUpDown18), (label14, mavlinkNumericUpDown14), (label13, mavlinkNumericUpDown15),
                    (label11, mavlinkNumericUpDown16), (label12, mavlinkNumericUpDown17)),
                tracker
            };

            var page = new CardPage("Antenna Tracker", "How the tracker turns its antenna, and how quickly it follows the vehicle.");
            page.Add(new CardGrid(290, _cards.ToArray<Control>()) {Tight = true, Packed = true}, 20);
            Controls.Clear();
            Controls.Add(page);
        }
    }
}
