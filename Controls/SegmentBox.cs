using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using MissionPlanner.Controls.Logs;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// A combo box's items side by side in a box like <see cref="FieldBox"/>'s, the chosen one in the accent. The combo box
    /// stays hidden to hold the choice.
    /// </summary>
    public sealed class SegmentBox : Control
    {
        private const int Inset = 3;
        private const int Pad = 12;

        private readonly ComboBox _choice;
        private readonly string[] _names;
        private readonly Rectangle[] _segments;
        private int _hover = -1;

        /// <param name="names">What to call its items, in their order.</param>
        public SegmentBox(ComboBox choice, params string[] names)
        {
            _choice = choice;
            _names = names;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                     ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            TabStop = true;
            Font = MapButton.TextFont;
            Margin = new Padding(0, 0, 12, 0);

            _segments = new Rectangle[names.Length];
            int x = Inset;
            for (int i = 0; i < names.Length; i++)
            {
                int wide = TextRenderer.MeasureText(names[i], Font, Size.Empty, TextFormatFlags.NoPadding).Width + Pad * 2;
                _segments[i] = new Rectangle(x, Inset, wide, FieldBox.FieldHeight - Inset * 2);
                x += wide;
            }

            Size = new Size(x + Inset, FieldBox.FieldHeight);
            choice.Visible = false;
            choice.SelectedIndexChanged += (s, e) => Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Color ink = ThemeManager.TextColor, back = ThemeManager.BGColorTextBox;
            g.Clear(Parent?.BackColor ?? ThemeManager.BGColor);

            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = LogStyle.Rounded(new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), 6))
            using (var fill = new SolidBrush(back))
            using (var edge = new Pen(Focused && ShowFocusCues ? MapButton.Accent : LogStyle.Blend(back, ink, 0.12)))
            {
                g.FillPath(fill, path);
                g.DrawPath(edge, path);
            }

            for (int i = 0; i < _segments.Length; i++)
            {
                bool on = i == _choice.SelectedIndex, hover = i == _hover;
                if (on || hover)
                {
                    using (var path = LogStyle.Rounded(_segments[i], 4))
                    using (var fill = new SolidBrush(on ? MapButton.Accent : LogStyle.Blend(back, ink, 0.1)))
                        g.FillPath(fill, path);
                }

                TextRenderer.DrawText(g, _names[i], Font, _segments[i],
                    on ? Color.White : LogStyle.Blend(back, ink, hover ? 1 : 0.75),
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                    TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            }
        }

        // the whole height of the box, over its edge too
        private int At(Point point)
        {
            return Array.FindIndex(_segments, a => point.X >= a.Left && point.X < a.Right);
        }

        private void SetHover(int segment)
        {
            if (segment == _hover)
                return;
            _hover = segment;
            Cursor = segment >= 0 ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            SetHover(At(e.Location));
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            SetHover(-1);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left)
                return;

            // what is being typed in the table or a field is entered before its plan is put away
            Focus();
            Choose(At(e.Location));
        }

        private void Choose(int segment)
        {
            if (segment >= 0 && segment < Math.Min(_segments.Length, _choice.Items.Count))
                _choice.SelectedIndex = segment;
        }

        protected override bool IsInputKey(Keys keyData)
        {
            return keyData == Keys.Left || keyData == Keys.Right || base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Right)
                Choose(_choice.SelectedIndex + (e.KeyCode == Keys.Left ? -1 : 1));
        }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            Invalidate();
        }

        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            Invalidate();
        }
    }
}
