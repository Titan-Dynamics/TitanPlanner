using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// The plan's home, typed in: its position and altitude, or the vehicle's position, or a click on the map. It opens
    /// on the PLAN map beside the home its tools show; Enter sets the home, Escape leaves it as it was.
    /// </summary>
    public sealed class HomeEditor : UserControl
    {
        private readonly TextBox _lat, _lng, _alt;
        private readonly Label _problem;

        /// <summary>The values to set, checked.</summary>
        public event Action<double, double, double> Accepted;

        /// <summary>Set home where the vehicle is.</summary>
        public event Action VehicleClicked;

        /// <summary>Set home where the map is clicked next.</summary>
        public event Action PickClicked;

        public HomeEditor(string title, string latName, string lngName, string altName)
        {
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(8);
            BorderStyle = BorderStyle.FixedSingle;

            var layout = new TableLayoutPanel
            {
                ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill
            };
            var heading = new Label
            {
                Text = title, AutoSize = true, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(3, 0, 3, 6)
            };
            layout.Controls.Add(heading, 0, 0);
            layout.SetColumnSpan(heading, 2);
            layout.RowCount = 1;

            _lat = AddRow(layout, latName);
            _lng = AddRow(layout, lngName);
            _alt = AddRow(layout, altName);

            _problem = new Label {AutoSize = true, Margin = new Padding(3, 4, 3, 0), Visible = false};
            layout.Controls.Add(_problem, 0, layout.RowCount++);
            layout.SetColumnSpan(_problem, 2);

            AddButtons(layout, Button("Vehicle's Position", 122, () => VehicleClicked?.Invoke()),
                Button("Pick on Map", 92, () => PickClicked?.Invoke()));
            AddButtons(layout, Button("Set Home", 122, Accept), Button("Cancel", 92, Hide));

            Controls.Add(layout);
            ThemeManager.ApplyThemeTo(this);
            _problem.ForeColor = Color.Orange;
        }

        private static TextBox AddRow(TableLayoutPanel layout, string name)
        {
            int row = layout.RowCount++;
            layout.Controls.Add(new Label
            {
                Text = name, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 4, 6, 0)
            }, 0, row);
            var box = new TextBox {Width = 150, Margin = new Padding(0, 2, 3, 2), Anchor = AnchorStyles.Left | AnchorStyles.Right};
            layout.Controls.Add(box, 1, row);
            return box;
        }

        private static MyButton Button(string text, int width, Action click)
        {
            var button = new MyButton {Text = text, Width = width, Height = 24, Margin = new Padding(3, 3, 3, 0)};
            button.Click += (s, e) => click();
            return button;
        }

        private static void AddButtons(TableLayoutPanel layout, params Control[] buttons)
        {
            var row = new FlowLayoutPanel
            {
                AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(0, 4, 0, 0)
            };
            row.Controls.AddRange(buttons);
            layout.Controls.Add(row, 0, layout.RowCount++);
            layout.SetColumnSpan(row, 2);
        }

        /// <summary>Opens with the home as it is.</summary>
        public void Open(string lat, string lng, string alt)
        {
            _lat.Text = lat;
            _lng.Text = lng;
            _alt.Text = alt;
            _problem.Visible = false;
            Show();
            BringToFront();
            _lat.Focus();
            _lat.SelectAll();
        }

        /// <summary>A number as typed: in the planner's culture, else with a point.</summary>
        public static bool TryParse(string text, double limit, out double value)
        {
            return (double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value) ||
                    double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) &&
                   Math.Abs(value) <= limit;
        }

        private void Accept()
        {
            if (!TryParse(_lat.Text, 90, out var lat))
                Reject(_lat, "The latitude is a number from -90 to 90.");
            else if (!TryParse(_lng.Text, 180, out var lng))
                Reject(_lng, "The longitude is a number from -180 to 180.");
            else if (!TryParse(_alt.Text, 1e5, out var alt))
                Reject(_alt, "The altitude is a number.");
            else
                Accepted?.Invoke(lat, lng, alt);
        }

        private void Reject(TextBox box, string why)
        {
            _problem.Text = why;
            _problem.Visible = true;
            box.Focus();
            box.SelectAll();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                Hide();
                return true;
            }

            // on a button it is the button's
            if (keyData == Keys.Enter && (_lat.Focused || _lng.Focused || _alt.Focused))
            {
                Accept();
                return true;
            }

            return base.ProcessCmdKey(ref msg, keyData);
        }
    }
}
