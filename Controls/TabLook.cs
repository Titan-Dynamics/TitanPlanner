#if LIB
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    /// <summary>Windows only: the Android and Mac builds keep their own tabs.</summary>
    public static class TabLook
    {
        public static void Apply(TabControl tabs)
        {
        }
    }
}
#else
using System;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// Has a tab control show the app's tabs (<see cref="FlatTabs"/>) in place of Windows' own row of them and its border, the
    /// pages taking the rest of it. It stays the tab control it was: its pages, its selection and their events are as they
    /// were, and what code does with them shows in the tabs. The theme pass gives it to every tab control
    /// (<see cref="Utilities.ThemeManager.ApplyThemeTo(Control)"/>); <see cref="Apply"/> is for one it doesn't come to.
    /// </summary>
    public sealed class TabLook : NativeWindow
    {
        private const int WM_SIZE = 0x0005, WM_SETFOCUS = 0x0007, WM_KILLFOCUS = 0x0008, WM_PAINT = 0x000F, WM_ERASEBKGND = 0x0014,
            WM_KEYDOWN = 0x0100, WM_UPDATEUISTATE = 0x0128, WM_QUERYUISTATE = 0x0129, WM_PRINTCLIENT = 0x0318, WM_REFLECT_NOTIFY = 0x204E,
            TCM_SETITEMA = 0x1306, TCM_DELETEITEM = 0x1308, TCM_DELETEALLITEMS = 0x1309, TCM_SETCURSEL = 0x130C, TCM_ADJUSTRECT = 0x1328,
            TCM_SETITEMW = 0x133D;

        private const int UISF_HIDEFOCUS = 1;

        private static readonly ConditionalWeakTable<TabControl, TabLook> All = new ConditionalWeakTable<TabControl, TabLook>();

        // the message a tab control posts itself to lay its pages out again
        private static readonly FieldInfo LayOutAgain =
            typeof(TabControl).GetField("tabBaseReLayoutMessage", BindingFlags.Instance | BindingFlags.NonPublic);

        private readonly TabControl _tabs;
        // a window in the tab control's own, which as a control can only have pages in it
        private readonly FlatTabs _strip;
        private bool _following, _placing;

        private TabLook(TabControl tabs)
        {
            _tabs = tabs;
            _strip = new FlatTabs {DrawsIn = true, Enabled = tabs.Enabled};
            _strip.SelectedChanged += (s, e) => Picked();
            _strip.PreferredHeightChanged += (s, e) =>
            {
                if (!_placing && LayOutAgain != null && Handle != IntPtr.Zero)
                    PostMessage(Handle, (int) LayOutAgain.GetValue(_tabs), IntPtr.Zero, IntPtr.Zero);
            };

            foreach (TabPage page in tabs.TabPages)
                page.EnabledChanged += PageEnabledChanged;
            tabs.ControlAdded += (s, e) => e.Control.EnabledChanged += PageEnabledChanged;
            tabs.ControlRemoved += (s, e) => e.Control.EnabledChanged -= PageEnabledChanged;
            tabs.EnabledChanged += (s, e) => _strip.Enabled = tabs.Enabled;
            tabs.HandleCreated += (s, e) => Attach();
            tabs.Disposed += (s, e) => _strip.Dispose();
        }

        /// <summary>Gives it to a tab control, once however often it is asked.</summary>
        public static void Apply(TabControl tabs)
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT || Program.MONO || tabs.IsDisposed)
                return;

            if (All.TryGetValue(tabs, out var look))
            {
                // another theme's colors
                tabs.Invalidate();
                look._strip.Invalidate();
                return;
            }

            look = new TabLook(tabs);
            All.Add(tabs, look);
            // rows of its own tabs, unseen, rather than one with arrows to scroll it, which are a window over the page
            if (!tabs.Multiline)
                tabs.Multiline = true;
            if (look.Handle == IntPtr.Zero && tabs.IsHandleCreated)
                look.Attach(again: true);
        }

        private bool AtBottom => _tabs.Alignment == TabAlignment.Bottom;

        private void Attach(bool again = false)
        {
            AssignHandle(_tabs.Handle);
            _strip.AccentAtTop = AtBottom;
            SetParent(_strip.Handle, Handle);
            Place(_tabs.Width, _tabs.Height);
            if (again && LayOutAgain != null)
                SendMessage(Handle, (int) LayOutAgain.GetValue(_tabs), IntPtr.Zero, IntPtr.Zero);
        }

        private void PageEnabledChanged(object sender, EventArgs e)
        {
            Follow();
        }

        // the tabs as the pages are, with the one open
        private void Follow()
        {
            if (_following || _tabs.IsDisposed || Handle == IntPtr.Zero)
                return;

            _following = true;
            try
            {
                _strip.SetTabs(_tabs.TabPages.Cast<TabPage>().Select(a => new FlatTabs.Tab
                {
                    Text = a.Text.Trim(),
                    ToolTip = _tabs.ShowToolTips && a.ToolTipText.Length > 0 ? a.ToolTipText : null,
                    Enabled = a.Enabled,
                    Tag = a
                }).ToList(), _tabs.SelectedIndex);
            }
            finally
            {
                _following = false;
            }
        }

        private void Picked()
        {
            if (_following)
                return;

            // at once, as a page can take a while to show
            _strip.Update();
            _tabs.SelectedIndex = _strip.Selected;
            // it can have been refused
            Follow();
        }

        // puts the tabs along it, as many rows as they need in its width; how high that is
        private int Place(int width, int height)
        {
            _placing = true;
            try
            {
                Follow();
                _strip.Width = width;
                int high = _strip.PreferredHeight;
                _strip.SetBounds(0, AtBottom ? height - high : 0, width, high);
                return high;
            }
            finally
            {
                _placing = false;
            }
        }

        // the mark of where the keyboard is, where Windows shows those: once a key was used to get about
        private void ShowFocus()
        {
            _strip.ShowFocus = _tabs.Focused &&
                               ((int) SendMessage(Handle, WM_QUERYUISTATE, IntPtr.Zero, IntPtr.Zero) & UISF_HIDEFOCUS) == 0;
        }

        private void Fill(IntPtr dc)
        {
            using (var g = Graphics.FromHdc(dc))
            using (var page = new SolidBrush(Look.Page))
                g.FillRectangle(page, _tabs.ClientRectangle);
        }

        protected override void WndProc(ref Message m)
        {
            switch (m.Msg)
            {
                // it asks where its pages go, in what it takes up
                case TCM_ADJUSTRECT:
                    var r = (RECT) Marshal.PtrToStructure(m.LParam, typeof(RECT));
                    int high = Place(r.Right - r.Left, r.Bottom - r.Top);
                    // or the other way round, how large it is with pages there
                    if (m.WParam != IntPtr.Zero)
                        high = -high;
                    if (AtBottom)
                        r.Bottom -= high;
                    else
                        r.Top += high;
                    Marshal.StructureToPtr(r, m.LParam, false);
                    m.Result = IntPtr.Zero;
                    return;

                // the tabs and the page cover it, but for one without pages
                case WM_ERASEBKGND:
                    Fill(m.WParam);
                    m.Result = (IntPtr) 1;
                    return;
                case WM_PRINTCLIENT:
                    Fill(m.WParam);
                    return;
                case WM_PAINT:
                    var paint = new PAINTSTRUCT();
                    BeginPaint(Handle, ref paint);
                    EndPaint(Handle, ref paint);
                    return;

                // up and down go between the rows of its own tabs, which aren't these
                case WM_KEYDOWN when (Keys) m.WParam == Keys.Up || (Keys) m.WParam == Keys.Down:
                    return;

                case WM_KEYDOWN:
                case WM_REFLECT_NOTIFY:
                case TCM_SETCURSEL:
                case TCM_SETITEMA:
                case TCM_SETITEMW:
                case TCM_DELETEITEM:
                case TCM_DELETEALLITEMS:
                    base.WndProc(ref m);
                    Follow();
                    return;
                case WM_SIZE:
                    base.WndProc(ref m);
                    Place((short) (long) m.LParam, (short) ((long) m.LParam >> 16));
                    return;
                case WM_SETFOCUS:
                case WM_KILLFOCUS:
                case WM_UPDATEUISTATE:
                    base.WndProc(ref m);
                    ShowFocus();
                    return;
            }

            base.WndProc(ref m);
        }

        #region Windows

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left, Top, Right, Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PAINTSTRUCT
        {
            public IntPtr hdc;
            public bool fErase;
            public RECT rcPaint;
            public bool fRestore, fIncUpdate;

            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
            public byte[] rgbReserved;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr BeginPaint(IntPtr hWnd, ref PAINTSTRUCT lpPaint);

        [DllImport("user32.dll")]
        private static extern bool EndPaint(IntPtr hWnd, ref PAINTSTRUCT lpPaint);

        [DllImport("user32.dll")]
        private static extern IntPtr SetParent(IntPtr child, IntPtr parent);

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        #endregion
    }
}
#endif
