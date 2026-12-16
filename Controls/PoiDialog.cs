using System;
using System.Drawing;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls
{
    /// <summary>A point of interest's name, position and color, to place one or change it. Enter saves, Escape leaves it.</summary>
    public sealed class PoiDialog : Form
    {
        // as a map or a chat gives a position
        private static readonly Regex Pair = new Regex(@"^\s*(-?\d+\.\d+)\s*[,;\s]\s*(-?\d+\.\d+)\s*$");

        private readonly TextBox _name, _lat, _lng;
        private readonly Label _problem;
        private readonly double _wasLat, _wasLng;
        private readonly string _latText, _lngText;

        public string PoiName => _name.Text.Trim();

        public double Lat { get; private set; }

        public double Lng { get; private set; }

        public Color PoiColor { get; private set; }

        public PoiDialog(string title, string name, double lat, double lng, Color color)
        {
            PoiColor = color;
            _wasLat = lat;
            _wasLng = lng;

            Text = title;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(12);

            var layout = new TableLayoutPanel
            {
                ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill
            };
            _name = AddRow(layout, "Name", name);
            _lat = AddRow(layout, "Latitude", _latText = lat.ToString("0.0######"));
            _lng = AddRow(layout, "Longitude", _lngText = lng.ToString("0.0######"));
            // both pasted in one go
            _lat.TextChanged += (s, e) =>
            {
                var pair = Pair.Match(_lat.Text);
                if (!pair.Success)
                    return;
                _lng.Text = pair.Groups[2].Value;
                _lat.Text = pair.Groups[1].Value;
            };

            // as the 3D map's settings have the model's
            var swatch = new Panel
            {
                Height = 23, Width = 220, BorderStyle = BorderStyle.FixedSingle, Cursor = Cursors.Hand, Tag = "IgnoreTheme",
                BackColor = color, Margin = new Padding(0, 3, 3, 3)
            };
            swatch.Click += (s, e) =>
            {
                using (var picker = new ColorDialog {Color = PoiColor, FullOpen = true})
                {
                    if (picker.ShowDialog() == DialogResult.OK)
                        swatch.BackColor = PoiColor = picker.Color;
                }
            };
            AddRow(layout, "Color", swatch);

            _problem = new Label {AutoSize = true, Margin = new Padding(3, 6, 3, 0), Visible = false};
            layout.Controls.Add(_problem, 0, layout.RowCount++);
            layout.SetColumnSpan(_problem, 2);

            var save = Button("Save");
            save.Click += (s, e) => Accept();
            var cancel = Button("Cancel");
            cancel.DialogResult = DialogResult.Cancel;
            var buttons = new FlowLayoutPanel
            {
                AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Anchor = AnchorStyles.Right,
                Margin = new Padding(0, 10, 0, 0)
            };
            buttons.Controls.AddRange(new Control[] {save, cancel});
            layout.Controls.Add(buttons, 0, layout.RowCount++);
            layout.SetColumnSpan(buttons, 2);

            Controls.Add(layout);
            AcceptButton = save;
            CancelButton = cancel;
            ThemeManager.ApplyThemeTo(this);
            _problem.ForeColor = Color.Orange;
        }

        private static TextBox AddRow(TableLayoutPanel layout, string name, string value)
        {
            var box = new TextBox {Text = value, Width = 220, Margin = new Padding(0, 3, 3, 3)};
            AddRow(layout, name, box);
            return box;
        }

        private static void AddRow(TableLayoutPanel layout, string name, Control control)
        {
            int row = layout.RowCount++;
            layout.Controls.Add(new Label
            {
                Text = name, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 5, 12, 0)
            }, 0, row);
            layout.Controls.Add(control, 1, row);
        }

        private static MyButton Button(string text)
        {
            return new MyButton {Text = text, Width = 80, Height = 25, Margin = new Padding(6, 0, 0, 0)};
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            _name.Focus();
            _name.SelectAll();
        }

        private void Accept()
        {
            if (!HomeEditor.TryParse(_lat.Text, 90, out var lat))
                Reject(_lat, "The latitude is a number from -90 to 90.");
            else if (!HomeEditor.TryParse(_lng.Text, 180, out var lng))
                Reject(_lng, "The longitude is a number from -180 to 180.");
            else
            {
                // exactly where it was, unless it was typed over
                Lat = _lat.Text == _latText ? _wasLat : lat;
                Lng = _lng.Text == _lngText ? _wasLng : lng;
                DialogResult = DialogResult.OK;
            }
        }

        private void Reject(TextBox box, string why)
        {
            _problem.Text = why;
            _problem.Visible = true;
            box.Focus();
            box.SelectAll();
        }
    }
}
