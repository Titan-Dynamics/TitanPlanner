using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using MissionPlanner.Controls.Logs;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// A setting in a rounded box, its name small over its value: a text box to type in (<see cref="Of(string,TextBox)"/>)
    /// or one of a combo box's items (<see cref="Of(string,ComboBox)"/>), which it draws and opens a list of
    /// (<see cref="DropList"/>), the combo box staying hidden to hold the choice. The box is outlined in the accent while
    /// it has the keyboard.
    /// </summary>
    public sealed class FieldBox : Control
    {
        /// <summary>Every field's height, for what goes beside them.</summary>
        public const int FieldHeight = 36;

        private const int Pad = 8;
        private const int NameTop = 4;
        private const int ValueTop = 17;

        private static readonly Font NameFont = new Font("Segoe UI", 7.5F);

        private readonly string _name;
        private readonly TextBox _box;
        private readonly ComboBox _choice;
        private bool _hover;

        /// <summary>The text box in a field of its own, which it moves into.</summary>
        public static FieldBox Of(string name, TextBox box)
        {
            return new FieldBox(name, box, null);
        }

        /// <summary>The combo box's choice as a field; the combo box itself is left hidden.</summary>
        public static FieldBox Of(string name, ComboBox choice)
        {
            return new FieldBox(name, null, choice);
        }

        private FieldBox(string name, TextBox box, ComboBox choice)
        {
            _name = name;
            _box = box;
            _choice = choice;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                     ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, choice != null);
            TabStop = choice != null;
            Font = MapButton.TextFont;
            Margin = new Padding(0, 0, 6, 0);

            int wide = TextRenderer.MeasureText(name, NameFont, Size.Empty, TextFormatFlags.NoPadding).Width;
            if (box != null)
            {
                Size = new Size(Math.Max(wide, 42) + Pad * 2, FieldHeight);
                Cursor = Cursors.IBeam;
                box.Parent = this;
                box.Anchor = AnchorStyles.None;
                box.AutoSize = false;
                box.BorderStyle = BorderStyle.None;
                box.Font = Font;
                box.TextAlign = HorizontalAlignment.Left;
                box.Bounds = new Rectangle(Pad, ValueTop, Width - Pad * 2, 16);
                box.GotFocus += (s, e) => Invalidate();
                box.LostFocus += (s, e) => Invalidate();
                box.EnabledChanged += (s, e) => Invalidate();
                box.BackColorChanged += (s, e) => Invalidate();
            }
            else
            {
                foreach (var item in choice.Items)
                    wide = Math.Max(wide, TextRenderer.MeasureText(choice.GetItemText(item), Font, Size.Empty, TextFormatFlags.NoPadding).Width + 16);
                Size = new Size(wide + Pad * 2, FieldHeight);
                choice.Visible = false;
                choice.SelectedIndexChanged += (s, e) => Invalidate();
            }
        }

        private Color Back => _box?.BackColor ?? ThemeManager.BGColorTextBox;

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Color ink = ThemeManager.TextColor, back = Back;
            bool active = _box != null ? _box.Focused : Focused;
            g.Clear(Parent?.BackColor ?? ThemeManager.BGColor);

            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = LogStyle.Rounded(new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), 6))
            using (var fill = new SolidBrush(back))
            using (var edge = new Pen(active ? MapButton.Accent : LogStyle.Blend(back, ink, _hover ? 0.35 : 0.12)))
            {
                g.FillPath(fill, path);
                g.DrawPath(edge, path);
            }

            const TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine |
                                          TextFormatFlags.EndEllipsis;
            TextRenderer.DrawText(g, _name, NameFont, new Rectangle(Pad, NameTop, Width - Pad, 13),
                active ? MapButton.Accent : LogStyle.Blend(back, ink, 0.66), flags);
            if (_choice == null)
                return;

            TextRenderer.DrawText(g, _choice.GetItemText(_choice.SelectedItem), Font,
                new Rectangle(Pad, ValueTop, Width - Pad * 2 - 14, 16), ink, flags);
            float cx = Width - Pad - 4.5f, cy = ValueTop + 8;
            using (var pen = new Pen(LogStyle.Blend(back, ink, _hover ? 0.9 : 0.6), 1.6f)
                   {StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round})
                g.DrawLines(pen, new[] {new PointF(cx - 3.5f, cy - 2), new PointF(cx, cy + 1.8f), new PointF(cx + 3.5f, cy - 2)});
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            SetHover(true);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            SetHover(ClientRectangle.Contains(PointToClient(MousePosition)));
        }

        private void SetHover(bool hover)
        {
            if (hover == _hover)
                return;
            _hover = hover;
            Invalidate();
        }

        // anywhere on it is the text box's, or opens the list
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left)
                return;

            if (_box != null)
            {
                _box.Focus();
                _box.SelectAll();
                return;
            }

            Focus();
            OpenList();
        }

        private void OpenList()
        {
            if (_choice.Items.Count == 0 || DropList.IsOpen)
                return;

            // over or under it on its screen, not only on this bar
            var screen = RectangleToClient(Screen.FromControl(this).WorkingArea);
            DropList.Show(this, ClientRectangle, screen, _choice.Items, _choice.SelectedItem, _choice.GetItemText,
                a => _choice.SelectedItem = a);
        }

        protected override bool IsInputKey(Keys keyData)
        {
            return _choice != null && (keyData == Keys.Up || keyData == Keys.Down) || base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (_choice == null)
                return;

            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.F4)
                OpenList();
            else if (e.KeyCode == Keys.Up && _choice.SelectedIndex > 0)
                _choice.SelectedIndex--;
            else if (e.KeyCode == Keys.Down && _choice.SelectedIndex < _choice.Items.Count - 1)
                _choice.SelectedIndex++;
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
