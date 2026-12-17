using System;
using System.Drawing;
using System.Windows.Forms;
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
                // what can't be changed for now
                Enabled = choice.Enabled;
                choice.EnabledChanged += (s, e) => Enabled = choice.Enabled;
            }
        }

        private Color Back => _box?.BackColor ?? ThemeManager.BGColorTextBox;

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Color ink = ThemeManager.TextColor, back = Back;
            bool active = _box != null ? _box.Focused : Focused;
            g.Clear(Parent?.BackColor ?? ThemeManager.BGColor);

            Look.DrawField(g, ClientRectangle, back, _hover, active, Enabled);
            TextRenderer.DrawText(g, _name, NameFont, new Rectangle(Pad, NameTop, Width - Pad, 13),
                active ? Look.AccentOn(back) : Look.Dim(back), Look.OneLine);
            if (_choice == null)
                return;

            var value = new Rectangle(0, ValueTop, Width, 16);
            TextRenderer.DrawText(g, _choice.GetItemText(_choice.SelectedItem), Font,
                new Rectangle(Pad, value.Y, Width - Pad - Look.ArrowRoom, value.Height), Enabled ? ink : Look.Off(back), Look.OneLine);
            Look.DrawListArrow(g, value, back, _hover || active, Enabled);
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
            if (_choice.Items.Count == 0)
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

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            Invalidate();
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
