using MissionPlanner.Maps;
using MissionPlanner.Utilities;
using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// What the DATA map's propagation layers draw (Ctrl+W, or the 2D map's settings): the terrain colored around the
    /// vehicle (its height above the ground, or the ground's own), the RF coverage from home, and rings for the range
    /// the battery has left. Every change applies at once.
    /// </summary>
    public class PropagationSettings : Form
    {
        private const int InputWidth = 90;

        private static PropagationSettings _open;

        /// <summary>Opens the window, or brings it forward if it is open.</summary>
        public static void ShowWindow()
        {
            if (_open == null || _open.IsDisposed)
            {
                _open = new PropagationSettings();
                _open.Show();
                return;
            }

            if (_open.WindowState == FormWindowState.Minimized)
                _open.WindowState = FormWindowState.Normal;
            _open.Activate();
        }

        private readonly TableLayoutPanel _layout;

        public PropagationSettings()
        {
            Text = "Propagation";
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(10);
            Icon = MainV2.instance?.Icon;

            _layout = new TableLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 2,
                Dock = DockStyle.Fill,
                Padding = new Padding(4)
            };
            _layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            AddTerrain();
            AddRf();
            AddRangeLeft();

            var close = new MyButton {Text = "Close", Width = 90, Height = 26, Anchor = AnchorStyles.Right};
            close.Click += (s, e) => Close();
            close.Margin = new Padding(3, 14, 3, 3);
            CancelButton = close;
            AddSpanning(close);

            Controls.Add(_layout);
            ThemeManager.ApplyThemeTo(this);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (_open == this)
                _open = null;
            base.OnFormClosed(e);
        }

        #region Sections

        private void AddTerrain()
        {
            AddHeading("Terrain Colors");
            AddNote("Colors the ground around the vehicle.");

            // one of them: the elevation map wins where both were on
            var off = AddRadio("Off", !Propagation.ele_run && !Propagation.ter_run);
            var elevation = AddRadio("Height above the ground (the vehicle's clearance)", Propagation.ele_run);
            var terrain = AddRadio("Height of the ground (above sea level)",
                Propagation.ter_run && !Propagation.ele_run);
            EventHandler chosen = (s, e) =>
            {
                Propagation.ele_run = elevation.Checked;
                Propagation.ter_run = terrain.Checked;
            };
            off.CheckedChanged += chosen;
            elevation.CheckedChanged += chosen;
            terrain.CheckedChanged += chosen;

            var detail = new ComboBox {DropDownStyle = ComboBoxStyle.DropDownList, Width = InputWidth};
            detail.Items.AddRange(new object[] {"2", "4", "6", "8", "10"});
            detail.SelectedItem = Settings.Instance.GetInt32("Propagation_Resolution", 4).ToString(CultureInfo.InvariantCulture);
            detail.SelectedIndexChanged += (s, e) => Settings.Instance["Propagation_Resolution"] = detail.Text;
            AddRow("Cell size [px]", detail, "Smaller cells are finer and slower.");

            var band = AddCheck("Color only between these altitudes", Propagation.set_alt_min_max);
            band.CheckedChanged += (s, e) => Propagation.set_alt_min_max = band.Checked;
            var min = AddNumber("Lowest [m]", "Propagation_Minalt", 100, 0, 2000, 1m);
            var max = AddNumber("Highest [m]", "Propagation_Maxalt", 400, 0, 2000, 1m);
            min.Enabled = max.Enabled = band.Checked;
            band.CheckedChanged += (s, e) => min.Enabled = max.Enabled = band.Checked;

            var scale = AddCheck("Show the color scale", Propagation.showScale);
            scale.CheckedChanged += (s, e) => Propagation.showScale = scale.Checked;
        }

        private void AddRf()
        {
            AddHeading("RF Coverage");
            AddNote("Where the vehicle can see the ground antenna at home, by line of sight.");

            var rf = AddCheck("Show the RF coverage", Propagation.rf_run);
            rf.CheckedChanged += (s, e) => Propagation.rf_run = rf.Checked;

            AddNumber("Antenna height [m]", "Propagation_Height", 2, 0, 2000, 0.1m);
            AddNumber("Range [km]", "Propagation_Range", 2, 0, 2000, 0.1m);
            AddNumber("Clearance [m]", "Propagation_Clearance", 5, 0, 2000, 0.1m,
                "Height the line of sight must clear the ground by. Also the top of the clearance colors.");

            var step = new ComboBox {DropDownStyle = ComboBoxStyle.DropDownList, Width = InputWidth};
            step.Items.AddRange(new object[] {"0.5", "1", "2", "5", "10"});
            step.SelectedItem = SightGen.AzimuthStep.ToString(CultureInfo.InvariantCulture);
            step.SelectedIndexChanged += (s, e) => Settings.Instance["Propagation_Rotational"] = step.Text;
            AddRow("Azimuth step [°]", step, "Smaller steps are finer and slower.");
        }

        private void AddRangeLeft()
        {
            AddHeading("Range Left");
            AddNote("Rings at the distance the battery has left.");

            var home = AddCheck("Around home", Propagation.home_kmleft);
            home.CheckedChanged += (s, e) => Propagation.home_kmleft = home.Checked;
            var vehicle = AddCheck("Around the vehicle", Propagation.drone_kmleft);
            vehicle.CheckedChanged += (s, e) => Propagation.drone_kmleft = vehicle.Checked;

            AddNumber("Margin ring (0 to 1)", "Propagation_Tolerance", 0.8f, 0, 1, 0.1m,
                "A second ring, this share of the range in. 0 for none.");
        }

        #endregion

        #region Building

        private void AddSpanning(Control control)
        {
            int row = _layout.RowCount++;
            _layout.Controls.Add(control, 0, row);
            _layout.SetColumnSpan(control, 2);
        }

        private void AddHeading(string text)
        {
            AddSpanning(new Label
            {
                Text = text,
                AutoSize = true,
                Font = new Font("Segoe UI", 10f, FontStyle.Bold),
                Margin = new Padding(0, _layout.Controls.Count == 0 ? 0 : 14, 3, 2)
            });
        }

        private void AddNote(string text)
        {
            AddSpanning(new Label
            {
                Text = text,
                AutoSize = true,
                MaximumSize = new Size(360, 0),
                ForeColor = Color.Gray,
                Tag = "custom",
                Margin = new Padding(3, 0, 3, 6)
            });
        }

        private CheckBox AddCheck(string text, bool value)
        {
            var check = new CheckBox {Text = text, Checked = value, AutoSize = true, Margin = new Padding(3)};
            AddSpanning(check);
            return check;
        }

        private RadioButton AddRadio(string text, bool value)
        {
            var radio = new RadioButton {Text = text, Checked = value, AutoSize = true, Margin = new Padding(3, 2, 3, 2)};
            AddSpanning(radio);
            return radio;
        }

        private void AddRow(string label, Control input, string tip = null)
        {
            int row = _layout.RowCount++;
            var name = new Label
            {
                Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 12, 3)
            };
            _layout.Controls.Add(name, 0, row);
            input.Anchor = AnchorStyles.Left;
            _layout.Controls.Add(input, 1, row);

            if (tip != null)
            {
                var tips = new ToolTip();
                tips.SetToolTip(name, Translations.Of(tip));
                tips.SetToolTip(input, Translations.Of(tip));
                Disposed += (s, e) => tips.Dispose();
            }
        }

        // a number kept in a setting, saved as it changes
        private NumericUpDown AddNumber(string label, string setting, float fallback, decimal minimum,
            decimal maximum, decimal step, string tip = null)
        {
            var value = (decimal) Settings.Instance.GetFloat(setting, fallback);
            var number = new NumericUpDown
            {
                Minimum = minimum,
                Maximum = maximum,
                Increment = step,
                DecimalPlaces = step < 1 ? 1 : 0,
                Width = InputWidth,
                Value = Math.Max(minimum, Math.Min(maximum, value))
            };
            // in the current culture, as Settings.GetFloat reads it
            number.ValueChanged += (s, e) => Settings.Instance[setting] = number.Value.ToString();
            AddRow(label, number, tip);
            return number;
        }

        #endregion
    }
}
