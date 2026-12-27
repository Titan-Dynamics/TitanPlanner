using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// The polygon selected on the PLAN map: its size, and what there is to do with that one. While a fence is planned it can
    /// be made one or a plain polygon again with the two fence buttons: the one it is is lit, and clicked again it is neither.
    /// </summary>
    public sealed class PolygonPanel : UserControl
    {
        public enum Kind
        {
            Plain,
            Inclusion,
            Exclusion
        }

        public event Action InclusionClicked, ExclusionClicked, SurveyClicked, DeleteClicked, CloseClicked;

        /// <summary>To make it larger by so many meters, or smaller where negative.</summary>
        public event Action<double> OffsetClicked;

        private const int ButtonWidth = 112;

        private readonly Label _title, _area, _perimeter, _offsetUnit;
        private readonly SecondaryButton _inclusion, _exclusion, _survey;
        private readonly Control _fence;
        private readonly NumericUpDown _offset;
        private readonly ToolTip _tips = new ToolTip();

        public PolygonPanel()
        {
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(8);
            BorderStyle = BorderStyle.FixedSingle;

            var layout = new TableLayoutPanel
            {
                ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill
            };
            _title = new Label {AutoSize = true, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(3, 0, 3, 6)};
            Add(layout, _title);

            _area = AddReading(layout, "Area");
            _perimeter = AddReading(layout, "Perimeter");

            _inclusion = Button("Fence Inclusion", "The vehicle is to stay inside it", () => InclusionClicked?.Invoke());
            _exclusion = Button("Fence Exclusion", "The vehicle is to stay out of it", () => ExclusionClicked?.Invoke());
            _fence = Row(8, _inclusion, _exclusion);
            Add(layout, _fence);

            _offset = new NumericUpDown
            {
                Minimum = -100000, Maximum = 100000, Value = 10, Width = 70, TextAlign = HorizontalAlignment.Right,
                Margin = new Padding(3, 4, 3, 0)
            };
            _offsetUnit = new Label {AutoSize = true, Margin = new Padding(0, 7, 3, 0)};
            var offset = Button("Offset", "Moves its sides out by this much, or in where negative", Offset);
            Add(layout, Row(4, new Control[] {_offset, _offsetUnit, offset}));
            // the buttons' right edges in line
            _offsetUnit.SizeChanged += (s, e) => offset.Margin = new Padding(
                Math.Max(0, ButtonWidth + 9 - _offset.Width - 6 - _offsetUnit.Width - 3), 3, 3, 0);

            _survey = Button("Survey (Grid)", "Plans a survey of it, into the mission", () => SurveyClicked?.Invoke());
            var delete = Button("Delete", "Deletes it. Ctrl+Z brings it back.", () => DeleteClicked?.Invoke());
            delete.Danger = true;
            var done = new MyButton {Text = "Done", Width = ButtonWidth, Height = 24, Margin = new Padding(3, 3, 3, 0)};
            done.Click += (s, e) => CloseClicked?.Invoke();
            _survey.Margin = new Padding(3, 7, 3, 0);
            _survey.Width = ButtonWidth * 2 + 6;
            Add(layout, _survey);
            Add(layout, Row(8, delete, done));

            Controls.Add(layout);
            ThemeManager.ApplyThemeTo(this);
        }

        private static void Add(TableLayoutPanel layout, Control control)
        {
            layout.Controls.Add(control, 0, layout.RowCount);
            layout.SetColumnSpan(control, 2);
            layout.RowCount++;
        }

        private static Label AddReading(TableLayoutPanel layout, string name)
        {
            int row = layout.RowCount++;
            layout.Controls.Add(new Label {Text = name, AutoSize = true, Margin = new Padding(3, 2, 6, 0)}, 0, row);
            var value = new Label {AutoSize = true, Margin = new Padding(3, 2, 3, 0)};
            layout.Controls.Add(value, 1, row);
            return value;
        }

        private SecondaryButton Button(string text, string tip, Action click)
        {
            var button = new SecondaryButton {Text = text, Width = ButtonWidth, Height = 24, Margin = new Padding(3, 3, 3, 0)};
            button.Click += (s, e) => click();
            _tips.SetToolTip(button, Translations.Of(tip));
            return button;
        }

        private static FlowLayoutPanel Row(int above, params Control[] controls)
        {
            var row = new FlowLayoutPanel
            {
                AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false,
                Margin = new Padding(0, above, 0, 0)
            };
            row.Controls.AddRange(controls);
            return row;
        }

        private void Offset()
        {
            if (_offset.Value != 0)
                OffsetClicked?.Invoke((double) _offset.Value / CurrentState.multiplierdist);
        }

        /// <param name="area">In square meters.</param>
        /// <param name="perimeter">As text, in the planner's units.</param>
        /// <param name="fence">Whether a fence is being planned, so it can be made one.</param>
        /// <param name="survey">Whether a mission is, so one can survey it.</param>
        public void Show(Kind kind, double area, string perimeter, bool fence, bool survey)
        {
            Set(_title, kind == Kind.Inclusion ? "Inclusion Fence" : kind == Kind.Exclusion ? "Exclusion Fence" : "Polygon");
            Set(_area, MapPolygons.AreaText(area));
            Set(_perimeter, perimeter);
            Set(_offsetUnit, string.IsNullOrEmpty(CurrentState.DistanceUnit) ? "m" : CurrentState.DistanceUnit);
            _inclusion.On = kind == Kind.Inclusion;
            _exclusion.On = kind == Kind.Exclusion;
            _fence.Visible = fence;
            _survey.Visible = survey;

            if (!Visible)
            {
                Show();
                BringToFront();
            }
        }

        // as it is called with every move of a corner
        private static void Set(Label label, string text)
        {
            if (label.Text != text)
                label.Text = text;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                CloseClicked?.Invoke();
                return true;
            }

            // in the box, whose value is only typed until it is left
            if (keyData == Keys.Enter && _offset.ContainsFocus)
            {
                if (decimal.TryParse(_offset.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out var typed))
                    _offset.Value = Math.Max(_offset.Minimum, Math.Min(_offset.Maximum, typed));
                Offset();
                return true;
            }

            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _tips.Dispose();
            base.Dispose(disposing);
        }
    }
}
