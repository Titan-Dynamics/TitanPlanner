#if LIB
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    /// <summary>Windows only: the Android and Mac builds keep their own controls.</summary>
    public static class ControlLook
    {
        public static bool Works => false;

        public static void Apply(Control control)
        {
        }
    }
}
#else
using System;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Drawing;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// Has the standard controls drawn in the app's look (<see cref="Look"/>): group boxes, tick boxes, buttons, text and number
    /// boxes, bars, sliders and lists, as <see cref="ComboLook"/> has the combo boxes. Each stays the control it was, of the
    /// size and in the place it was, with its events, its keys and what code does with it. The theme pass gives it to all of
    /// them (<see cref="ThemeManager.ApplyThemeTo(Control)"/>), however often it goes over them; <see cref="Apply"/> is for one
    /// it doesn't come to. One that is drawn by something else, a class or a handler of its own, is left to that.
    /// </summary>
    public static partial class ControlLook
    {
        private static readonly ConditionalWeakTable<Control, object> All = new ConditionalWeakTable<Control, object>();

        // in the table for one there is nothing to keep for
        private static readonly object Done = new object();

        /// <summary>Whether the controls have it: Mono draws them its own way.</summary>
        public static bool Works => NativeLook.IsWindows;

        /// <summary>Gives it to a control, once however often it is asked, and the theme's colors of the time.</summary>
        public static void Apply(Control control)
        {
            if (!Works)
                return;

            Recolor(control);
            if (All.TryGetValue(control, out var look))
            {
                (look as LookWindow)?.Follow();
                return;
            }

            look = Make(control);
            if (look != null)
                All.Add(control, look);
        }

        private static object Make(Control control)
        {
            switch (control)
            {
                case GroupBox group:
                    return new GroupWindow(group);
                case CheckBox _:
                case RadioButton _:
                    return PaintsItself(control, "OnPaint", typeof(PaintEventArgs)) ? null : new TickWindow((ButtonBase) control);
                // draws itself so
                case MyButton _:
                    return null;
                case Button button:
                    return PaintsItself(button, "OnPaint", typeof(PaintEventArgs)) ? null : new ButtonWindow(button);
                case UpDownBase number:
                    return new NumberWindow(number);
                case TextBoxBase text when text.GetType() == typeof(TextBox) || text is MaskedTextBox:
                    return text.BorderStyle == BorderStyle.None ? null : new TextWindow(text);
                case HorizontalProgressBar _:
                    return null;
                case ProgressBar bar:
                    return new BarWindow(bar);
                case TrackBar track:
                    return new TrackWindow(track);
                case ListBox list:
                    return PaintsItself(list, "OnDrawItem", typeof(DrawItemEventArgs)) ? null : new ListWindow(list);
                case Label label when label.GetType() == typeof(Label) || label.GetType() == typeof(LinkLabel):
                    label.Paint += DrawOffLabel;
                    return Done;
                default:
                    return null;
            }
        }

        // the bars that draw themselves, out of sight of the look, are given its colors
        private static void Recolor(Control control)
        {
            switch (control)
            {
                case HorizontalProgressBar bar:
                    bar.BackgroundColor = Look.BarTrack(Look.Behind(bar));
                    bar.ValueColor = Look.BarFill(Look.Behind(bar));
                    break;
                case HorizontalProgressBar2 bar:
                    bar.BackgroundColor = Look.BarTrack(Look.Behind(bar));
                    bar.ValueColor = Look.BarFill(Look.Behind(bar));
                    break;
                case MyProgressBar bar:
                    bar.BGGradTop = Look.BarFill(Look.Behind(bar));
                    break;
                case MaskedTextBox masked:
                    masked.BackColor = Look.FieldOn(Look.PageOf(masked));
                    masked.ForeColor = ThemeManager.TextColor;
                    break;
            }
        }

        #region Left alone

        private static readonly ConcurrentDictionary<(Type, string), bool> Own = new ConcurrentDictionary<(Type, string), bool>();

        // whether a class of the app's or a plugin's has drawing of its own
        private static bool PaintsItself(Control control, string method, Type args)
        {
            return Own.GetOrAdd((control.GetType(), method), a => a.Item1.GetMethod(method,
                BindingFlags.Instance | BindingFlags.NonPublic, null, new[] {args}, null)?.DeclaringType?.Assembly != typeof(Control).Assembly);
        }

        private static readonly PropertyInfo Events = typeof(Component).GetProperty("Events", BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly object
            PaintKey = typeof(Control).GetField("EventPaint", BindingFlags.Static | BindingFlags.NonPublic)?.GetValue(null),
            DrawItemKey = typeof(ListBox).GetField("EVENT_DRAWITEM", BindingFlags.Static | BindingFlags.NonPublic)?.GetValue(null);

        // whether a handler draws it, over what Windows Forms does (ToolBarRow.Tick)
        private static bool IsHandled(Control control, object key)
        {
            return key != null && ((EventHandlerList) Events.GetValue(control))[key] != null;
        }

        private static bool IsCustom(Control control)
        {
            return control.Tag is string tag && (tag == "custom" || tag == "IgnoreTheme");
        }

        #endregion

        /// <summary>A control's window, with all or some of it drawn here in the theme's colors.</summary>
        private abstract class LookWindow : NativeWindow
        {
            private (Color, Color, Color) _theme = Theme;

            private static (Color, Color, Color) Theme => (Look.Accent, Look.Ink, Look.Page);

            /// <summary>Draws it again if the theme's colors are others than they were.</summary>
            public void Follow()
            {
                if (_theme == Theme)
                    return;
                _theme = Theme;
                Redraw();
            }

            protected abstract void Redraw();
        }

        /// <summary>A control's window, drawn here in place of Windows' and Windows Forms' drawing of it.</summary>
        private abstract class DrawnWindow : LookWindow
        {
            private const int WM_ERASEBKGND = 0x0014, WM_PAINT = 0x000F, WM_PRINTCLIENT = 0x0318, WM_QUERYUISTATE = 0x0129;

            private readonly Control _control;

            protected DrawnWindow(Control control)
            {
                _control = control;
                control.HandleCreated += (s, e) => AssignHandle(control.Handle);
                if (!control.IsHandleCreated)
                    return;
                AssignHandle(control.Handle);
                control.Invalidate();
            }

            protected override void Redraw()
            {
                _control.Invalidate(true);
            }

            /// <summary>Whether it is drawn here now.</summary>
            protected virtual bool Ours => !IsHandled(_control, PaintKey) && !IsCustom(_control);

            /// <summary>Whether all of it is drawn each time, whatever part Windows asks for.</summary>
            protected virtual bool Whole => false;

            protected abstract void Paint(Graphics g);

            /// <summary>Its own color, or that of what it is on where it is see-through.</summary>
            protected Color Back => _control.BackColor.A == 255 ? _control.BackColor : Look.Behind(_control);

            /// <summary>Whether what has the keyboard is to be shown: once the keyboard has been used to get about.</summary>
            protected bool FocusShown => _control.Focused && ((long) SendMessage(Handle, WM_QUERYUISTATE, IntPtr.Zero, IntPtr.Zero) & 1) == 0;

            protected override void WndProc(ref Message m)
            {
                switch (m.Msg)
                {
                    case WM_ERASEBKGND when Ours:
                        m.Result = (IntPtr) 1;
                        return;
                    case WM_PRINTCLIENT when m.WParam != IntPtr.Zero && Ours:
                        using (var g = Graphics.FromHdc(m.WParam))
                            Paint(g);
                        return;
                    case WM_PAINT when Ours:
                        if (Whole)
                            InvalidateRect(Handle, IntPtr.Zero, false);
                        NativeLook.Paint(Handle, _control.ClientSize, Paint);
                        return;
                }

                base.WndProc(ref m);
            }
        }

        /// <summary>A group box: a card, with its heading in it where Windows has it. One in another, or as a line, is only an edge.</summary>
        private sealed class GroupWindow : DrawnWindow
        {
            private readonly GroupBox _box;

            public GroupWindow(GroupBox box) : base(box)
            {
                _box = box;
                // what is see-through in it has it drawn behind it this way
                box.Paint += (s, e) => Paint(e.Graphics);
            }

            protected override bool Ours => true;

            private bool Inner
            {
                get
                {
                    for (var on = _box.Parent; on != null; on = on.Parent)
                    {
                        if (on is GroupBox)
                            return true;
                    }

                    return false;
                }
            }

            protected override void Paint(Graphics g)
            {
                var r = _box.ClientRectangle;
                var name = Flat.Caption(_box.Text);
                bool card = r.Height >= 30 && !Inner;
                using (var around = new SolidBrush(card ? Look.Behind(_box.Parent) : Back))
                    g.FillRectangle(around, r);
                if (card)
                    Look.DrawGroupCard(g, r, name, Back, _box.Enabled);
                else
                    Look.DrawGroup(g, r, _box.Font.Height / 2, name, Back, _box.Enabled);
            }
        }

        /// <summary>A check box or a radio button, with its text where Windows has it.</summary>
        private sealed class TickWindow : DrawnWindow
        {
            private const ContentAlignment
                Left = ContentAlignment.TopLeft | ContentAlignment.MiddleLeft | ContentAlignment.BottomLeft,
                Right = ContentAlignment.TopRight | ContentAlignment.MiddleRight | ContentAlignment.BottomRight,
                Top = ContentAlignment.TopLeft | ContentAlignment.TopCenter | ContentAlignment.TopRight,
                Bottom = ContentAlignment.BottomLeft | ContentAlignment.BottomCenter | ContentAlignment.BottomRight;

            // the box, and the room from its start to the text's
            private const int Glyph = 14, Room = 18;

            private readonly ButtonBase _box;
            private readonly CheckBox _check;
            private readonly RadioButton _radio;

            public TickWindow(ButtonBase box) : base(box)
            {
                _box = box;
                _check = box as CheckBox;
                _radio = box as RadioButton;
                if (box.FlatStyle == FlatStyle.System)
                    box.FlatStyle = FlatStyle.Standard;
            }

            private Appearance Appearance => _check?.Appearance ?? _radio.Appearance;

            // the other way round in a language read from the right
            private ContentAlignment Turned(ContentAlignment at)
            {
                return _box.RightToLeft != RightToLeft.Yes || (at & (Left | Right)) == 0 ? at
                    : (ContentAlignment) ((at & Left) != 0 ? (int) at << 2 : (int) at >> 2);
            }

            protected override bool Ours => base.Ours && Appearance == Appearance.Normal && _box.Image == null;

            protected override void Paint(Graphics g)
            {
                var back = Back;
                using (var fill = new SolidBrush(back))
                    g.FillRectangle(fill, _box.ClientRectangle);

                var area = new Rectangle(_box.Padding.Left, _box.Padding.Top, _box.Width - _box.Padding.Horizontal,
                    _box.Height - _box.Padding.Vertical);
                var at = Turned(_check?.CheckAlign ?? _radio.CheckAlign);

                // level with the text's first or last line where it is at the top or the bottom
                int line = Math.Max(0, (_box.Font.Height - Glyph) / 2);
                var tick = new Rectangle(
                    (at & Left) != 0 ? area.X : (at & Right) != 0 ? area.Right - Glyph : area.X + (area.Width - Glyph) / 2,
                    (at & Top) != 0 ? area.Y + line : (at & Bottom) != 0 ? area.Bottom - Glyph - line : area.Y + (area.Height - Glyph) / 2,
                    Glyph, Glyph);
                var text = area;
                if ((at & Left) != 0)
                    text = Rectangle.FromLTRB(area.X + Room, area.Y, area.Right, area.Bottom);
                else if ((at & Right) != 0)
                    text = Rectangle.FromLTRB(area.X, area.Y, area.Right - Room, area.Bottom);
                else if ((at & Top) != 0)
                    text = Rectangle.FromLTRB(area.X, tick.Bottom, area.Right, area.Bottom);
                else if ((at & Bottom) != 0)
                    text = Rectangle.FromLTRB(area.X, area.Y, area.Right, tick.Top);

                if (_radio != null)
                    Look.DrawRadio(g, tick, _radio.Checked, back, _box.Enabled);
                else
                    Look.DrawTick(g, tick, _check.CheckState == CheckState.Indeterminate ? (bool?) null : _check.Checked, back, _box.Enabled);

                var flags = _box.UseMnemonic ? TextFormatFlags.HidePrefix : TextFormatFlags.NoPrefix;
                Flat.DrawText(g, _box.Text, _box.Font, _box.Enabled ? _box.ForeColor : Look.Off(back), text, Turned(_box.TextAlign), flags);
                if (!FocusShown)
                    return;

                int wide = _box.Text.Length == 0 ? 0 : Math.Min(text.Width, TextRenderer.MeasureText(g, _box.Text, _box.Font, Size.Empty,
                    flags | TextFormatFlags.NoPadding).Width);
                Look.DrawFocus(g, wide == 0 || (at & (Left | Right)) == 0 ? _box.ClientRectangle
                    : Rectangle.FromLTRB((at & Left) != 0 ? text.X - 3 : text.X, area.Y, Math.Min(_box.Width, text.X + wide + 3), area.Bottom), back);
            }
        }

        /// <summary>A plain button, as the app's own are (<see cref="MyButton"/>), in its back color.</summary>
        private sealed class ButtonWindow : DrawnWindow
        {
            private static readonly PropertyInfo
                Over = typeof(ButtonBase).GetProperty("MouseIsOver", BindingFlags.Instance | BindingFlags.NonPublic),
                Down = typeof(ButtonBase).GetProperty("MouseIsDown", BindingFlags.Instance | BindingFlags.NonPublic);

            private readonly Button _button;

            public ButtonWindow(Button button) : base(button)
            {
                _button = button;
                if (button.FlatStyle == FlatStyle.System)
                    button.FlatStyle = FlatStyle.Standard;
            }

            protected override bool Ours => base.Ours && _button.Image == null && _button.BackgroundImage == null;

            protected override void Paint(Graphics g)
            {
                var r = _button.ClientRectangle;
                var back = Look.Behind(_button);
                using (var fill = new SolidBrush(back))
                    g.FillRectangle(fill, r);

                var ink = Flat.DrawButton(g, r, _button.UseMnemonic ? Flat.Caption(_button.Text) : _button.Text, _button.Font,
                    _button.BackColor, _button.ForeColor, back, Equals(Over?.GetValue(_button), true), Equals(Down?.GetValue(_button), true),
                    _button.Enabled);
                if (FocusShown)
                    Flat.DrawEdge(g, Rectangle.Inflate(r, -2, -2), ink);
            }
        }

        /// <summary>Windows' progress bar, flat. Its own gliding asks for it to be drawn again, so a marquee moves by that.</summary>
        private sealed class BarWindow : DrawnWindow
        {
            // how long a marquee's piece takes to go along it, in ms
            private const int Lap = 2000;

            private readonly ProgressBar _bar;

            public BarWindow(ProgressBar bar) : base(bar)
            {
                _bar = bar;
            }

            protected override bool Whole => true;

            protected override void Paint(Graphics g)
            {
                var back = Look.Behind(_bar);
                if (_bar.Style == ProgressBarStyle.Marquee)
                {
                    double at = (Environment.TickCount & int.MaxValue) % Lap / (double) Lap * 1.3 - 0.3;
                    Flat.DrawBar(g, _bar.ClientRectangle, at, at + 0.3, Look.BarTrack(back), Look.BarFill(back));
                    return;
                }

                Look.DrawBar(g, _bar.ClientRectangle, (_bar.Value - _bar.Minimum) / (double) Math.Max(1, _bar.Maximum - _bar.Minimum),
                    null, back);
            }
        }

        #region Labels

        private static readonly MethodInfo LabelFlags =
            typeof(Label).GetMethod("CreateTextFormatFlags", BindingFlags.Instance | BindingFlags.NonPublic, null, Type.EmptyTypes, null);

        // Windows Forms has a disabled one's text in a shade darker than what it is on, or with a light edge: not to be read on a
        // dark theme
        private static void DrawOffLabel(object sender, PaintEventArgs e)
        {
            var label = (Label) sender;
            if (label.Enabled || label.UseCompatibleTextRendering || LabelFlags == null)
                return;

            var back = label.BackColor.A == 255 ? label.BackColor : Look.Behind(label);
            if (label is LinkLabel)
                e.Graphics.Clear(back);
            TextRenderer.DrawText(e.Graphics, label.Text, label.Font, new Rectangle(label.Padding.Left, label.Padding.Top,
                    label.ClientSize.Width - label.Padding.Horizontal, label.ClientSize.Height - label.Padding.Vertical), Look.Off(back),
                (TextFormatFlags) LabelFlags.Invoke(label, null));
        }

        #endregion

        #region Windows

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool InvalidateRect(IntPtr hWnd, IntPtr rect, bool erase);

        #endregion
    }
}
#endif
