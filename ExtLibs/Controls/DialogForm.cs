using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// The app's small window that says or asks something: its text, what is filled in under it, and a bar of buttons at its
    /// foot with the main one filled. The message boxes, the prompts and the messages that can be turned off are all one. Fill
    /// it, give it the theme, and <see cref="LayOut"/> sizes it to what is in it.
    /// </summary>
    public sealed class DialogForm : Form
    {
        private const int Edge = 20, Gap = 12, IconSize = 28, ButtonHeight = 28, LeastButton = 84, ButtonGap = 8;

        // the text's least width, the most where it is short, and where it is long
        private const int LeastWidth = 300, MostWidth = 460, LongWidth = 640;

        private static readonly Font TextFont = new Font("Segoe UI", 9.5F), ButtonFont = new Font("Segoe UI", 9F);

        private readonly string _said;
        private readonly DialogIcon _icon;
        private readonly DialogFoot _foot = new DialogFoot();
        private readonly List<Control> _content = new List<Control>(), _atLeft = new List<Control>();
        private readonly List<MyButton> _buttons = new List<MyButton>();
        private Control _text;

        /// <param name="scrolls">Whether the text is in a box that scrolls and can be copied from; a very long one is anyway.</param>
        public DialogForm(string title, string text, MessageBoxIcon icon = MessageBoxIcon.None, bool scrolls = false)
        {
            _said = (text ?? "").Trim();
            Text = title;
            Font = TextFont;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.None;
            KeyPreview = true;

            _text = scrolls ? ScrolledText() : new Label {AutoSize = false, UseMnemonic = false, Text = _said};
            Controls.Add(_text);
            if (icon != MessageBoxIcon.None)
                Controls.Add(_icon = new DialogIcon(icon, this));
            Controls.Add(_foot);
        }

        private Control ScrolledText()
        {
            return new TextBox
            {
                ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical, TabStop = false,
                Text = _said.Replace("\r\n", "\n").Replace("\n", Environment.NewLine)
            };
        }

        /// <summary>Something under the text, as wide as it: a box to type in, a link. One after another, downward.</summary>
        public void AddContent(Control control)
        {
            control.Font = TextFont;
            _content.Add(control);
            Controls.Add(control);
        }

        /// <summary>A button at the right of the foot, after those added before it.</summary>
        /// <param name="main">What Enter does, filled in the theme's button color.</param>
        public MyButton AddButton(string text, DialogResult result, bool main = false)
        {
            var button = new MyButton {Text = text, DialogResult = result, Font = ButtonFont, Quiet = !main};
            _buttons.Add(button);
            _foot.Controls.Add(button);
            if (main)
                AcceptButton = button;
            return button;
        }

        /// <summary>Something at the left of the foot: a tick, a button that doesn't close it.</summary>
        public void AddAtLeft(Control control)
        {
            control.Font = ButtonFont;
            _atLeft.Add(control);
            _foot.Controls.Add(control);
        }

        private static int WidthOf(string text, Font font)
        {
            return TextRenderer.MeasureText(text, font, Size.Empty, TextFormatFlags.NoPrefix).Width;
        }

        private int HeightOf(int width)
        {
            return TextRenderer.MeasureText(_said, TextFont, new Size(width, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;
        }

        // a label has its text a little in, where the rest start at their edge
        private static int InsetOf(Control control, int left)
        {
            return control is Label ? left - 3 : left;
        }

        /// <summary>Puts everything in its place, once it has the theme, whose colors it goes by.</summary>
        public void LayOut()
        {
            foreach (var button in _buttons.Concat(_atLeft.OfType<MyButton>()))
                button.Size = new Size(Math.Max(LeastButton, WidthOf(button.Text, ButtonFont) + 28), ButtonHeight);

            int foot = _buttons.Sum(a => a.Width + ButtonGap) + _atLeft.Sum(a => a.Width + ButtonGap) + Gap;
            int left = Edge + (_icon == null ? 0 : IconSize + 14);
            int wide = Math.Max(LeastWidth, Math.Min(MostWidth, WidthOf(_said, TextFont) + 4));
            // a long one is wider, so it isn't a column of text
            if (HeightOf(wide) > 240)
                wide = LongWidth;
            wide = Math.Max(wide, Edge + foot - left);

            int most = Screen.FromPoint(MousePosition).WorkingArea.Height * 6 / 10, high = HeightOf(wide);
            if (high > most && _text is Label)
            {
                Controls.Remove(_text);
                _text.Dispose();
                Controls.Add(_text = ScrolledText());
                _text.BackColor = BackColor;
                _text.ForeColor = ForeColor;
            }

            int y = Edge;
            if (_said.Length > 0)
            {
                high = _text is Label ? high + 2 : Math.Min(most, high + 24);
                // a line of it is level with the middle of the icon
                int lower = _icon != null && high < IconSize ? (IconSize - high) / 2 : 0;
                _text.SetBounds(InsetOf(_text, left), y + lower, wide + 4, high);
                y += Math.Max(high + lower, _icon == null ? 0 : IconSize);
            }

            _icon?.SetBounds(Edge, Edge, IconSize, IconSize);
            foreach (var control in _content)
            {
                y += y == Edge ? 0 : Gap;
                control.SetBounds(InsetOf(control, left), y, wide, control.Height);
                y += control.Height;
            }

            ClientSize = new Size(left + wide + Edge, y + Edge + ButtonHeight + Gap * 2);
            _foot.BackColor = FootColor;
            _foot.SetBounds(0, ClientSize.Height - ButtonHeight - Gap * 2, ClientSize.Width, ButtonHeight + Gap * 2);

            int x = ClientSize.Width - Edge;
            foreach (var button in Enumerable.Reverse(_buttons))
            {
                x -= button.Width;
                button.Location = new Point(x, Gap);
                x -= ButtonGap;
            }

            x = Edge;
            foreach (var control in _atLeft)
            {
                control.Location = new Point(x, Gap + (ButtonHeight - control.Height) / 2);
                x += control.Width + ButtonGap;
            }
        }

        private Color FootColor => Flat.Blend(BackColor, Flat.InkOn(BackColor), 0.05);

        protected override void OnBackColorChanged(EventArgs e)
        {
            base.OnBackColorChanged(e);
            _foot.BackColor = FootColor;
        }

        // as Windows' own message boxes do
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyData != (Keys.Control | Keys.C) || ActiveControl is TextBoxBase || _said.Length == 0)
                return;

            try
            {
                Clipboard.SetText(_said);
            }
            catch (Exception)
            {
                // another program can be holding the clipboard open
            }

            e.Handled = true;
        }

        private Color Accent => _buttons.FirstOrDefault(a => !a.Quiet)?.BGGradTop ?? Flat.InkOn(BackColor);

        /// <summary>The bar the buttons are on, a little off the window's color, which what is put on it keeps.</summary>
        private sealed class DialogFoot : Panel
        {
            protected override void OnControlAdded(ControlEventArgs e)
            {
                base.OnControlAdded(e);
                e.Control.BackColorChanged += Keep;
            }

            protected override void OnBackColorChanged(EventArgs e)
            {
                base.OnBackColorChanged(e);
                foreach (Control control in Controls)
                    Keep(control, e);
            }

            // the theme gives a tick the page's color, and is given again to a dialog as it opens
            private void Keep(object sender, EventArgs e)
            {
                var control = (Control) sender;
                if (control.BackColor != BackColor)
                    control.BackColor = BackColor;
            }
        }

        /// <summary>What kind of message it is: a disc with a mark on it.</summary>
        private sealed class DialogIcon : Control
        {
            private readonly MessageBoxIcon _kind;
            private readonly DialogForm _form;

            public DialogIcon(MessageBoxIcon kind, DialogForm form)
            {
                _kind = kind;
                _form = form;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
                SetStyle(ControlStyles.Selectable, false);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.Clear(_form.BackColor);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                var color = _kind == MessageBoxIcon.Error ? Color.FromArgb(0xF0, 0x34, 0x4E)
                    : _kind == MessageBoxIcon.Warning ? Color.FromArgb(0xE8, 0x9A, 0x1C) : _form.Accent;
                using (var disc = new SolidBrush(Flat.Blend(_form.BackColor, color, 0.2)))
                    g.FillEllipse(disc, 0, 0, Width - 1, Height - 1);

                float x = (Width - 1) / 2f, y = (Height - 1) / 2f;
                using (var pen = new Pen(color, 2.2f) {StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round})
                using (var dot = new SolidBrush(color))
                {
                    switch (_kind)
                    {
                        case MessageBoxIcon.Error:
                            g.DrawLine(pen, x - 4, y - 4, x + 4, y + 4);
                            g.DrawLine(pen, x + 4, y - 4, x - 4, y + 4);
                            break;
                        case MessageBoxIcon.Warning:
                            g.DrawLine(pen, x, y - 6, x, y + 1.5f);
                            g.FillEllipse(dot, x - 1.5f, y + 4.5f, 3, 3);
                            break;
                        case MessageBoxIcon.Question:
                            g.DrawCurve(pen, new[]
                            {
                                new PointF(x - 3.6f, y - 3.6f), new PointF(x, y - 6.6f), new PointF(x + 3.6f, y - 3.4f), new PointF(x + 0.6f, y),
                                new PointF(x, y + 2)
                            }, 0.6f);
                            g.FillEllipse(dot, x - 1.5f, y + 5, 3, 3);
                            break;
                        default:
                            g.FillEllipse(dot, x - 1.6f, y - 7, 3.2f, 3.2f);
                            g.DrawLine(pen, x, y - 1, x, y + 6);
                            break;
                    }
                }
            }
        }
    }
}
