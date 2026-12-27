#if !LIB
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    // Text boxes and number boxes, as fields (Look.DrawField).
    public static partial class ControlLook
    {
        /// <summary>
        /// A field's text, which Windows goes on editing and drawing, but for one that is disabled: it has that in a gray of its
        /// own that is hard to read on a dark theme.
        /// </summary>
        private class EditWindow : LookWindow
        {
            private const int WM_PAINT = 0x000F, WM_ERASEBKGND = 0x0014, WM_SETFONT = 0x0030, WM_SETFOCUS = 0x0007, WM_KILLFOCUS = 0x0008,
                EM_SETMARGINS = 0x00D3;

            // the text starts where a combo box's does, with Windows' border
            private const int Pad = 4;

            private readonly TextBoxBase _edit;
            private readonly Control _field;
            private readonly Action _redraw;

            /// <param name="field">The field it is in: itself, or the number box.</param>
            /// <param name="redraw">Draws the field's edge again, as it got the keyboard or lost it.</param>
            protected EditWindow(TextBoxBase edit, Control field, Action redraw)
            {
                _edit = edit;
                _field = field;
                _redraw = redraw ?? (Action) Redraw;
                edit.HandleCreated += (s, e) => Take();
                if (edit.IsHandleCreated)
                    Take();
            }

            /// <summary>In a number box, whose edge is drawn by that.</summary>
            public static void In(UpDownBase number, TextBoxBase edit, Action redraw)
            {
                var window = new EditWindow(edit, number, redraw);
                // its line is at the top of the field otherwise
                window._centered = true;
                window.Reframe();
                // what is over it isn't the text's, which is all Windows draws again as these change
                edit.EnabledChanged += (s, e) => window.PaintOverText();
                edit.BackColorChanged += (s, e) => window.PaintOverText();
            }

            private bool _centered;

            private void Take()
            {
                AssignHandle(_edit.Handle);
                SetMargins();
                Reframe();
            }

            // has Windows work out again how much of it is over the text
            private void Reframe()
            {
                if (_centered && Handle != IntPtr.Zero)
                    SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0, 0x0037);
            }

            // none in the narrowest, laid out for just the digits they hold
            private void SetMargins()
            {
                int wide = _edit.ClientSize.Width, pad = wide < 34 ? 0 : wide < 44 ? Pad / 2 : Pad;
                SendMessage(Handle, EM_SETMARGINS, (IntPtr) 3, (IntPtr) (pad | pad / 2 << 16));
            }

            protected override void Redraw()
            {
            }

            protected Color Fill => FillOf(_field);

            protected override void WndProc(ref Message m)
            {
                switch (m.Msg)
                {
                    case WM_ERASEBKGND when !_edit.Enabled:
                        m.Result = (IntPtr) 1;
                        return;
                    case WM_PAINT when !_edit.Enabled:
                        NativeLook.Paint(Handle, _edit.ClientSize, g => PaintOff(g, Handle, Shown, _edit.Font, Fill, _edit.Multiline));
                        return;
                    case WM_NCCALCSIZE when _centered:
                        base.WndProc(ref m);
                        // the rectangle it is to have comes first, whichever of the two ways it is asked
                        var room = (RECT) Marshal.PtrToStructure(m.LParam, typeof(RECT));
                        Marshal.WriteInt32(m.LParam, 4, room.Top + OverText(room.Bottom - room.Top));
                        return;
                    case WM_NCPAINT when _centered:
                        PaintOverText();
                        m.Result = IntPtr.Zero;
                        return;
                }

                base.WndProc(ref m);
                if (m.Msg == WM_SETFONT)
                {
                    SetMargins();
                    Reframe();
                }
                else if (m.Msg == WM_SETFOCUS || m.Msg == WM_KILLFOCUS)
                    _redraw();
            }

            private string Shown => _edit is TextBox box && !box.Multiline && (box.UseSystemPasswordChar || box.PasswordChar != '\0')
                ? new string('\u25CF', box.TextLength) : _edit.Text;

            // what is over the text in its height, for it to be in the middle of the field
            private int OverText(int height)
            {
                return Math.Max(0, (height - LineOf(_edit.Font)) / 2);
            }

            private void PaintOverText()
            {
                var dc = Handle == IntPtr.Zero ? IntPtr.Zero : GetWindowDC(Handle);
                if (dc == IntPtr.Zero)
                    return;
                try
                {
                    using (var g = Graphics.FromHdc(dc))
                    using (var fill = new SolidBrush(Fill))
                        g.FillRectangle(fill, 0, 0, _edit.Width, OverText(_edit.Height));
                }
                finally
                {
                    ReleaseDC(Handle, dc);
                }
            }
        }

        /// <summary>Draws the text of a disabled edit window, line by line as Windows has it laid out.</summary>
        /// <param name="lines">Whether it has more than one.</param>
        internal static void PaintOff(Graphics g, IntPtr edit, string text, Font font, Color fill, bool lines)
        {
            const int EM_LINEINDEX = 0x00BB, EM_LINELENGTH = 0x00C1, EM_GETFIRSTVISIBLELINE = 0x00CE, EM_POSFROMCHAR = 0x00D6;
            int Ask(int msg, int with = 0) => (int) (long) SendMessage(edit, msg, (IntPtr) with, IntPtr.Zero);

            g.Clear(fill);
            for (int line = lines ? Ask(EM_GETFIRSTVISIBLELINE) : 0;; line++)
            {
                int start = lines ? Ask(EM_LINEINDEX, line) : 0;
                if (start < 0 || start >= text.Length)
                    return;
                int at = Ask(EM_POSFROMCHAR, start), x = (short) at, y = (short) (at >> 16);
                if (at == -1 || y >= g.VisibleClipBounds.Bottom)
                    return;
                int length = lines ? Math.Min(Ask(EM_LINELENGTH, start), text.Length - start) : text.Length;
                using (TextRenderer.AsIs())
                    TextRenderer.DrawText(g, text.Substring(start, length), font, new Point(x, y), Look.Off(fill),
                        TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.ExpandTabs);
                if (!lines)
                    return;
            }
        }

        /// <summary>A line of text's height as Windows has it, which a font's own can be a pixel over.</summary>
        private static int LineOf(Font font)
        {
            return TextRenderer.MeasureText("0", font, Size.Empty, TextFormatFlags.NoPadding).Height;
        }

        // a field's color: its own, which says something on some pages (a value not written yet), and half of it where it is disabled
        private static Color FillOf(Control field)
        {
            return field.Enabled ? field.BackColor : Look.Blend(Look.Behind(field), field.BackColor, 0.5);
        }

        /// <summary>A text box, with a field's edge in the room of Windows' own.</summary>
        private sealed class TextWindow : EditWindow
        {
            // as wide as Windows' own, and enough for the edge's corners
            private const int Edge = 2;

            private readonly TextBoxBase _box;
            private bool _hover;

            public TextWindow(TextBoxBase box) : base(box, box, null)
            {
                _box = box;
                // the other one has no room for the edge
                if (box.BorderStyle == BorderStyle.FixedSingle)
                    box.BorderStyle = BorderStyle.Fixed3D;
                box.MouseEnter += (s, e) => SetHover(true);
                box.MouseLeave += (s, e) => SetHover(false);
                box.EnabledChanged += (s, e) => Redraw();
                box.BackColorChanged += (s, e) => Redraw();
            }

            // none once something puts it in a field of its own (FieldBox)
            private bool Ours => _box != null && _box.BorderStyle != BorderStyle.None;

            private void SetHover(bool hover)
            {
                _hover = hover;
                Redraw();
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg != WM_NCPAINT || !Ours)
                {
                    base.WndProc(ref m);
                    return;
                }

                // Windows has its scroll bars to draw
                if (_box is TextBox text && text.Multiline && text.ScrollBars != ScrollBars.None)
                    base.WndProc(ref m);
                Redraw();
                m.Result = IntPtr.Zero;
            }

            protected override void Redraw()
            {
                if (Handle == IntPtr.Zero || !Ours)
                    return;

                var dc = GetWindowDC(Handle);
                if (dc == IntPtr.Zero)
                    return;
                try
                {
                    using (var g = Graphics.FromHdc(dc))
                    {
                        var r = new Rectangle(0, 0, _box.Width, _box.Height);
                        g.ExcludeClip(Rectangle.Inflate(r, -Edge, -Edge));
                        g.Clear(Look.Behind(_box));
                        Look.DrawField(g, r, Fill, _hover, _box.Focused, _box.Enabled);
                    }
                }
                finally
                {
                    ReleaseDC(Handle, dc);
                }
            }
        }

        /// <summary>A number box: a field with two arrows in place of Windows' buttons.</summary>
        private sealed class NumberWindow : DrawnWindow
        {
            private readonly UpDownBase _box;
            private bool _hover;

            public NumberWindow(UpDownBase box) : base(box)
            {
                _box = box;
                // the arrows are drawn on it
                box.BackColorChanged += (s, e) => Redraw();
                box.EnabledChanged += (s, e) => Redraw();
                foreach (Control part in box.Controls)
                {
                    part.MouseEnter += (s, e) => SetHover();
                    part.MouseLeave += (s, e) => SetHover();
                    if (part is TextBoxBase edit)
                        EditWindow.In(box, edit, Redraw);
                    else
                        new ArrowsWindow(part, this);
                }
            }

            // it is in its parts that the pointer goes about
            private void SetHover()
            {
                bool hover = _box.ClientRectangle.Contains(_box.PointToClient(Control.MousePosition));
                if (hover == _hover)
                    return;
                _hover = hover;
                Redraw();
            }

            protected override void Paint(Graphics g)
            {
                PaintField(g, Point.Empty);
            }

            private Color PaintField(Graphics g, Point from)
            {
                var fill = FillOf(_box);
                g.Clear(Look.Behind(_box));
                Look.DrawField(g, new Rectangle(-from.X, -from.Y, _box.Width, _box.Height), fill, _hover, _box.ContainsFocus, _box.Enabled);
                return fill;
            }

            private sealed class ArrowsWindow : DrawnWindow
            {
                private readonly Control _arrows;
                private readonly NumberWindow _number;

                public ArrowsWindow(Control arrows, NumberWindow number) : base(arrows)
                {
                    _arrows = arrows;
                    _number = number;
                }

                protected override void Paint(Graphics g)
                {
                    var fill = _number.PaintField(g, _arrows.Location);
                    var r = _arrows.ClientRectangle;
                    var at = _arrows.PointToClient(Control.MousePosition);
                    bool over = _arrows.Enabled && r.Contains(at), up = at.Y < r.Height / 2;
                    Look.DrawSteppers(g, r, fill, over && up, over && !up, _arrows.Enabled);
                }
            }
        }

        private const int WM_NCCALCSIZE = 0x0083, WM_NCPAINT = 0x0085;

        [DllImport("user32.dll")]
        private static extern IntPtr GetWindowDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr dc);

        // SWP_NOSIZE, NOMOVE, NOZORDER, NOACTIVATE and FRAMECHANGED
        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int width, int height, int flags);
    }
}
#endif
