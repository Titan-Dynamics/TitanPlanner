using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using MissionPlanner.Controls;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    // the page as a card for each calibration, which have the designer's texts; the full one shows each position as the
    // vehicle asks for it
    public partial class ConfigAccelerometerCalibration
    {
        // in the order they come, with their pictures in Resources
        private static readonly Dictionary<MAVLink.ACCELCAL_VEHICLE_POS, (string Name, string Picture)> Positions =
            new Dictionary<MAVLink.ACCELCAL_VEHICLE_POS, (string, string)>
            {
                {MAVLink.ACCELCAL_VEHICLE_POS.LEVEL, ("level", "acc_flat.png")},
                {MAVLink.ACCELCAL_VEHICLE_POS.LEFT, ("on its left side", "acc_left.png")},
                {MAVLink.ACCELCAL_VEHICLE_POS.RIGHT, ("on its right side", "acc_right.png")},
                {MAVLink.ACCELCAL_VEHICLE_POS.NOSEDOWN, ("nose down", "acc_nose_down.png")},
                {MAVLink.ACCELCAL_VEHICLE_POS.NOSEUP, ("nose up", "acc_nose_up.png")},
                {MAVLink.ACCELCAL_VEHICLE_POS.BACK, ("on its back", "acc_upside_down.png")}
            };

        private ActionCard _full, _level, _simple;
        private string _start;
        private Image _picture;

        private void BuildPage()
        {
            // as wide as either of its texts
            _start = BUT_calib_accell.Text;
            BUT_calib_accell.Size = new Size(Math.Max(120, Math.Max(Look.ButtonWidth(_start), Look.ButtonWidth(Strings.Click_when_Done))), 28);
            // of less weight than the full one's
            BUT_level = Second(BUT_level, BUT_level_Click);
            BUT_simpleAccelCal = Second(BUT_simpleAccelCal, BUT_simpleAccelCal_Click);

            _full = new ActionCard(groupBoxAccelCal.Text, label4.Text, 0, BUT_calib_accell);
            _level = new ActionCard(groupBoxLevel.Text, label1.Text, 0, BUT_level);
            _simple = new ActionCard(groupBoxSimple.Text, label2.Text, 0, BUT_simpleAccelCal);

            var page = new CardPage(label5.Text,
                "The accelerometers tell the autopilot which way is down. The vehicle won't arm until they are calibrated.");
            page.Add(_full, 20);
            page.Add(_level);
            page.Add(_simple);
            Controls.Clear();
            Controls.Add(page);

            _watch.Tick += (s, e) => Watch();
            Disposed += (s, e) =>
            {
                _watch.Dispose();
                _picture?.Dispose();
            };
        }

        private static SecondaryButton Second(MyButton button, EventHandler click)
        {
            var second = ActionCard.Button<SecondaryButton>(button.Text, () => click(button, EventArgs.Empty));
            second.Width = Math.Max(second.Width, Look.ButtonWidth(button.Text));
            return second;
        }

        // one at a time: the others are off while one runs
        private void ShowRunning(ActionCard running)
        {
            foreach (var card in new[] {_full, _level, _simple})
                card.Enabled = running == null || card == running;
            BUT_calib_accell.Enabled = BUT_level.Enabled = BUT_simpleAccelCal.Enabled = running == null;
        }

        private void ShowPosition(MAVLink.ACCELCAL_VEHICLE_POS position, string how)
        {
            var (name, file) = Positions[position];
            ShowStep($"{(int) position} of {Positions.Count}: {name}", how, Path.Combine(Application.StartupPath, "Resources", file));
        }

        private void ShowStep(string name, string how = null, string picture = null)
        {
            var was = _picture;
            _picture = null;
            try
            {
                if (picture != null && File.Exists(picture))
                    _picture = Image.FromFile(picture);
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }

            _full.SetStep(name, how, _picture);
            was?.Dispose();
        }
    }
}
