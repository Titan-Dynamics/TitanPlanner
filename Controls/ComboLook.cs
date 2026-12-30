#if LIB
using System;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    /// <summary>Windows only: the Android and Mac builds keep their own combo boxes.</summary>
    public static class ComboLook
    {
        public static void Apply(ComboBox combo, Func<object, string> text = null)
        {
        }

        public static void SetHeight(ComboBox combo, int height)
        {
        }

        public static void Hint(ComboBox combo, string hint)
        {
        }
    }
}
#else
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// Has a combo box drawn as the app's fields are (<see cref="Look.DrawField"/>) and open the app's drop-down list
    /// (<see cref="DropList"/>) in place of Windows' own. It stays the combo box it was: its items, events, keys and what code
    /// does with it (DroppedDown too) are as they were. The theme pass gives it to every combo box
    /// (<see cref="Utilities.ThemeManager.ApplyThemeTo(Control)"/>); <see cref="Apply"/> is for one it doesn't come to.
    /// </summary>
    public sealed class ComboLook : NativeWindow
    {
        private const int WM_PRINTCLIENT = 0x0318, WM_SETFOCUS = 0x0007, WM_KILLFOCUS = 0x0008, WM_ENABLE = 0x000A,
            WM_SETTEXT = 0x000C, WM_CHAR = 0x0102, WM_SYSKEYDOWN = 0x0104, WM_LBUTTONUP = 0x0202,
            WM_SETREDRAW = 0x000B, EM_SETMARGINS = 0x00D3, CB_RESETCONTENT = 0x014B, CB_SETCURSEL = 0x014E, CB_SHOWDROPDOWN = 0x014F,
            CB_GETDROPPEDSTATE = 0x0157;

        private static readonly ConditionalWeakTable<ComboBox, ComboLook> All = new ConditionalWeakTable<ComboBox, ComboLook>();

        // what the boxes that are typed in are for, given them
        private static readonly ConditionalWeakTable<ComboBox, string> Hints = new ConditionalWeakTable<ComboBox, string>();

        private readonly ComboBox _combo;
        private readonly Func<object, string> _text;
        private readonly Timer _watch = new Timer {Interval = 250};
        private DropList _list;
        private List<string> _shown;
        private bool _hover;
        private TypedWindow _typed;

        private ComboLook(ComboBox combo, Func<object, string> text)
        {
            _combo = combo;
            _text = text ?? combo.GetItemText;
            combo.HandleCreated += (s, e) => Take();
            combo.MouseEnter += (s, e) => SetHover(true);
            combo.MouseLeave += (s, e) => SetHover(false);
            combo.Disposed += (s, e) => _watch.Dispose();
            // ones that come and go while it is open, as the serial ports do
            _watch.Tick += (s, e) => Follow();
            if (combo.IsHandleCreated)
                Take();
        }

        private void Take()
        {
            AssignHandle(_combo.Handle);
            // kept here, as it lets go of its window once nothing has it
            _typed = Typed ? new TypedWindow(this, PartsOf(Handle).hwndItem) : null;
        }

        /// <summary>Gives it to a combo box, once however often it is asked.</summary>
        /// <param name="text">What to show an item as in the list, where that isn't its text: a port with its device's name. The
        /// box shows the item's text.</param>
        public static void Apply(ComboBox combo, Func<object, string> text = null)
        {
            if (combo.DropDownStyle == ComboBoxStyle.Simple || !NativeLook.IsWindows || All.TryGetValue(combo, out _))
                return;
            All.Add(combo, new ComboLook(combo, text));
        }

        /// <summary>
        /// What a box that is typed in is for ("Baud rate"), shown dim in it while it is empty and not being typed in, as a text
        /// field's is.
        /// </summary>
        public static void Hint(ComboBox combo, string hint)
        {
            Hints.Remove(combo);
            if (!string.IsNullOrEmpty(hint))
                Hints.Add(combo, hint);
            combo.Invalidate(true);
        }

        /// <summary>Makes a combo box this high, where it is otherwise as high as its font.</summary>
        public static void SetHeight(ComboBox combo, int height)
        {
            // Windows' own look is as high as its font, and has no items where it is to draw them itself
            if (Program.MONO)
                return;
            combo.DrawMode = DrawMode.OwnerDrawFixed;
            combo.ItemHeight = height - 6;
        }

        private bool Typed => _combo.DropDownStyle == ComboBoxStyle.DropDown;

        private void SetHover(bool hover)
        {
            _hover = hover;
            _combo.Invalidate();
        }

        #region The list

        private static readonly MethodInfo
            Opening = typeof(ComboBox).GetMethod("OnDropDown", BindingFlags.Instance | BindingFlags.NonPublic),
            Closing = typeof(ComboBox).GetMethod("OnDropDownClosed", BindingFlags.Instance | BindingFlags.NonPublic),
            Committed = typeof(ComboBox).GetMethod("OnSelectionChangeCommitted", BindingFlags.Instance | BindingFlags.NonPublic),
            Drawing = typeof(ComboBox).GetMethod("OnDrawItem", BindingFlags.Instance | BindingFlags.NonPublic),
            Clicking = typeof(Control).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic),
            Pressing = typeof(Control).GetMethod("OnMouseDown", BindingFlags.Instance | BindingFlags.NonPublic),
            Releasing = typeof(Control).GetMethod("OnMouseUp", BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly PropertyInfo Events =
            typeof(System.ComponentModel.Component).GetProperty("Events", BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly object DrawKey =
            typeof(ComboBox).GetField("EVENT_DRAWITEM", BindingFlags.Static | BindingFlags.NonPublic)?.GetValue(null);

        // whether it draws its items itself, such as colors
        private bool DrawsOwn => _combo.DrawMode != DrawMode.Normal && DrawKey != null &&
                                 ((System.ComponentModel.EventHandlerList) Events.GetValue(_combo))[DrawKey] != null;

        private void Raise(MethodInfo what)
        {
            Utilities.Extensions.InvokeUnwrapped(what, _combo, EventArgs.Empty);
        }

        private void RaiseMouse(MethodInfo what, IntPtr at)
        {
            Utilities.Extensions.InvokeUnwrapped(what, _combo,
                new MouseEventArgs(MouseButtons.Left, 1, (short) (long) at, (short) ((long) at >> 16), 0));
        }

        private void Open(bool clicked = false)
        {
            if (_list != null || !_combo.Enabled)
                return;

            // what fills it as it opens, or is clicked
            Raise(Opening);
            if (clicked)
                Raise(Clicking);
            if (_combo.IsDisposed)
                return;

            var items = Items();
            _shown = items.Select(a => a.Text).ToList();
            _list = items.Count == 0 ? null
                : DropList.Open(_combo, _combo.ClientRectangle, items, _combo.SelectedIndex, a => Pick((int) a.Value),
                    typedTo: Typed ? TypeInto : (Action<char>) null);
            if (_list == null)
            {
                Raise(Closing);
                return;
            }

            _list.Closed += () =>
            {
                _list = null;
                _watch.Stop();
                if (_combo.IsDisposed)
                    return;
                Raise(Closing);
                _combo.Invalidate();
            };
            _watch.Start();
            _combo.Invalidate();
        }

        private List<DropItem> Items()
        {
            bool own = DrawsOwn;
            return Enumerable.Range(0, _combo.Items.Count).Select(i => new DropItem(_text(_combo.Items[i]), i)
            {
                Draw = own ? (g, r, back, ink) => DrawOwn(g, r, i, back, ink, DrawItemState.None) : (Action<Graphics, Rectangle, Color, Color>) null
            }).ToList();
        }

        private void Follow()
        {
            if (_list == null || _combo.IsDisposed)
                return;

            var now = Items();
            var texts = now.Select(a => a.Text).ToList();
            if (texts.SequenceEqual(_shown))
                return;
            _shown = texts;
            _list.SetItems(now, _combo.SelectedIndex);
        }

        private void Pick(int index)
        {
            if (_combo.IsDisposed || index >= _combo.Items.Count)
                return;

            _combo.SelectedIndex = index;
            Raise(Committed);
            _combo.Invalidate();
        }

        // one typed in takes what is typed while its list is open, which closes: a value the list hasn't, such as a baud rate.
        // What was in it is selected as the list opens, so what is typed replaces it, as in the box itself
        private void TypeInto(char typed)
        {
            if (_combo.IsDisposed)
                return;
            _combo.Focus();
            _combo.Text = typed == '\b' ? "" : typed.ToString();
            _combo.SelectionStart = _combo.Text.Length;
            _combo.SelectionLength = 0;
        }

        private void DrawOwn(Graphics g, Rectangle r, int index, Color back, Color ink, DrawItemState state)
        {
            var clip = g.Save();
            g.SetClip(r);
            try
            {
                Utilities.Extensions.InvokeUnwrapped(Drawing, _combo, new DrawItemEventArgs(g, _combo.Font, r, index, state, ink, back));
            }
            finally
            {
                g.Restore(clip);
            }
        }

        #endregion

        protected override void WndProc(ref Message m)
        {
            switch (m.Msg)
            {
                // the text box of one that is typed in has a window of its own, and its own presses
                case NativeLook.WM_LBUTTONDOWN:
                case NativeLook.WM_LBUTTONDBLCLK:
                    _combo.Focus();
                    RaiseMouse(Pressing, m.LParam);
                    Open(clicked: true);
                    return;
                case WM_LBUTTONUP:
                    RaiseMouse(Releasing, m.LParam);
                    return;
                case NativeLook.WM_KEYDOWN when (Keys) m.WParam == Keys.F4:
                case WM_SYSKEYDOWN when (Keys) m.WParam == Keys.Down || (Keys) m.WParam == Keys.Up:
                    Open();
                    return;
                case CB_SHOWDROPDOWN:
                    if (m.WParam == IntPtr.Zero)
                    {
                        if (_list != null)
                            DropList.Close();
                    }
                    else
                    {
                        Open();
                    }

                    m.Result = (IntPtr) 1;
                    return;
                case CB_GETDROPPEDSTATE:
                    m.Result = (IntPtr) (_list != null ? 1 : 0);
                    return;

                case NativeLook.WM_ERASEBKGND:
                    m.Result = (IntPtr) 1;
                    return;
                case WM_PRINTCLIENT:
                    if (m.WParam != IntPtr.Zero)
                    {
                        using (var g = Graphics.FromHdc(m.WParam))
                            Paint(g);
                        return;
                    }

                    break;
                case NativeLook.WM_PAINT:
                    // all of it drawn here: where Windows drew one that is typed in first, its own look showed for a moment as
                    // the pointer came over it. The text box in that one is a window of its own, left to draw itself
                    NativeLook.Paint(Handle, _combo.ClientSize, Paint, Typed ? TextArea() : Rectangle.Empty);
                    return;

                // Windows draws it at once as these change it, not as it is asked to paint
                case WM_SETFOCUS:
                case WM_KILLFOCUS:
                case WM_ENABLE:
                case WM_SETTEXT:
                case NativeLook.WM_KEYDOWN:
                case WM_CHAR:
                case CB_SETCURSEL:
                case CB_RESETCONTENT:
                    bool shown = _combo.Visible && !Typed;
                    if (shown)
                        NativeLook.SendMessage(Handle, WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
                    base.WndProc(ref m);
                    if (shown && Handle != IntPtr.Zero)
                        NativeLook.SendMessage(Handle, WM_SETREDRAW, (IntPtr) 1, IntPtr.Zero);
                    _combo.Invalidate();
                    return;
            }

            base.WndProc(ref m);
        }

        private Color Fill => _combo.Enabled ? _combo.BackColor : Look.Blend(Around, _combo.BackColor, 0.5);

        private void Paint(Graphics g)
        {
            var r = _combo.ClientRectangle;
            var fill = Fill;
            if (Typed)
                g.ExcludeClip(TextArea());

            using (var around = new SolidBrush(Around))
                g.FillRectangle(around, r);
            bool active = _combo.ContainsFocus || _list != null;
            Look.DrawField(g, r, fill, _hover, active, _combo.Enabled);
            Look.DrawListArrow(g, r, fill, _hover || active, _combo.Enabled);
            if (Typed)
                return;

            var text = new Rectangle(r.X + 6, r.Y, Math.Max(0, r.Width - 6 - Look.ArrowRoom), r.Height);
            var ink = _combo.Enabled ? _combo.ForeColor : Look.Off(fill);
            if (_combo.SelectedIndex >= 0 && DrawsOwn)
                DrawOwn(g, Rectangle.Inflate(text, 0, -2), _combo.SelectedIndex, fill, ink, DrawItemState.ComboBoxEdit);
            else
                TextRenderer.DrawText(g, _combo.SelectedIndex >= 0 ? _combo.GetItemText(_combo.SelectedItem) : _combo.Text, _combo.Font, text, ink,
                    Look.OneLine);
        }

        // what it is on, at its corners
        private Color Around => Look.Behind(_combo);

        private Rectangle TextArea()
        {
            var at = PartsOf(Handle).rcItem;
            return Rectangle.FromLTRB(at.Left, at.Top, at.Right, at.Bottom);
        }

        private static COMBOBOXINFO PartsOf(IntPtr combo)
        {
            var info = new COMBOBOXINFO {cbSize = Marshal.SizeOf(typeof(COMBOBOXINFO))};
            GetComboBoxInfo(combo, ref info);
            return info;
        }

        /// <summary>The text box in one that is typed in. Windows has it white once it is disabled.</summary>
        private sealed class TypedWindow : NativeWindow
        {
            private readonly ComboLook _look;

            public TypedWindow(ComboLook look, IntPtr edit)
            {
                _look = look;
                if (edit == IntPtr.Zero)
                    return;
                AssignHandle(edit);
                // its text starts where the others' does
                NativeLook.SendMessage(edit, EM_SETMARGINS, (IntPtr) 1, (IntPtr) 3);
            }

            protected override void WndProc(ref Message m)
            {
                var combo = _look._combo;
                if (m.Msg == NativeLook.WM_PAINT && !combo.Enabled)
                {
                    NativeLook.Paint(Handle, _look.TextArea().Size, g => ControlLook.PaintOff(g, Handle, combo.Text, combo.Font, _look.Fill, false));
                    return;
                }

                // empty and not typed in: its hint where its text would start
                if (m.Msg == NativeLook.WM_PAINT && combo.Text.Length == 0 && !combo.ContainsFocus && Hints.TryGetValue(combo, out var hint))
                {
                    var size = _look.TextArea().Size;
                    NativeLook.Paint(Handle, size, g =>
                    {
                        var fill = _look.Fill;
                        g.Clear(fill);
                        TextRenderer.DrawText(g, hint, combo.Font, new Rectangle(3, 0, Math.Max(0, size.Width - 3), size.Height), Look.Dim(fill),
                            Look.OneLine);
                    });
                    return;
                }

                base.WndProc(ref m);
                // the hint goes as it is typed in, and comes back after
                if ((m.Msg == WM_SETFOCUS || m.Msg == WM_KILLFOCUS) && Hints.TryGetValue(combo, out _))
                    combo.Invalidate(true);
            }
        }

        #region Windows

        [StructLayout(LayoutKind.Sequential)]
        private struct COMBOBOXINFO
        {
            public int cbSize;
            public NativeLook.RECT rcItem;
            public NativeLook.RECT rcButton;
            public int stateButton;
            public IntPtr hwndCombo;
            public IntPtr hwndItem;
            public IntPtr hwndList;
        }

        [DllImport("user32.dll")]
        private static extern bool GetComboBoxInfo(IntPtr hWnd, ref COMBOBOXINFO pcbi);

        #endregion
    }
}
#endif
