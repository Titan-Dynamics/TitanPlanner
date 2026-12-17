using System.Linq;
using MissionPlanner.Controls;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    // the page as cards: the designer's controls hold the values, off the page
    public partial class ConfigESCCalibration
    {
        private ActionCard _calibrate;
        private SettingsCard _motors;
        private CardText _none;

        private void BuildPage()
        {
            buttonStart.Size = new System.Drawing.Size(120, 28);
            _calibrate = new ActionCard(buttonStart.Text, label2.Text, 0, buttonStart);

            _motors = new SettingsCard("Motors", "How the ESCs are driven, and how slow and fast the motors turn.");
            var cells = new[] {mavlinkComboBox1, (System.Windows.Forms.Control) mavlinkNumericUpDown1, mavlinkNumericUpDown2,
                mavlinkNumericUpDown3, mavlinkNumericUpDown4, mavlinkNumericUpDown5}.Select(a => Cell.Of(a)).ToArray();
            // only what the vehicle has
            foreach (var cell in cells)
                cell.VisibleWhen = () => cell.Control.Enabled;
            foreach (var cell in cells.OfType<NumberCell>().Take(2))
                cell.Units = "µs";
            _motors.Add(label3, cells[0]);
            _motors.Add(label4, cells[1]).WithHint(label9.Text);
            _motors.Add(label5, cells[2]).WithHint(label10.Text);
            _motors.Add(label6, cells[3]).WithHint(label11.Text);
            _motors.Add(label7, cells[4]).WithHint(label12.Text);
            _motors.Add(label8, cells[5]).WithHint(label13.Text);

            _none = new CardText("This vehicle has no multirotor motors. Its throttle output's range is set on Servo Output.", 9.5F);

            var page = new CardPage(label1.Text, "The range of throttle the motors' speed controllers go by.");
            page.Add(_calibrate, 20);
            page.Add(_motors);
            page.Add(_none, 20);
            Controls.Clear();
            Controls.Add(page);
        }

        private void ShowPresent()
        {
            bool motors = mavlinkNumericUpDown1.Enabled || mavlinkNumericUpDown3.Enabled;
            _calibrate.Visible = MainV2.comPort.MAV.param.ContainsKey("ESC_CALIBRATION");
            _motors.Visible = motors;
            _none.Visible = !motors;
        }
    }
}
