using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// Keeps the press that closes an open menu from a control: Windows Forms closes the menu and passes the press on, and a
    /// map would take it for a click on what is there. Any menu or list of the app's (a ToolStripDropDown) counts. The right
    /// button's is passed on, as it opens the control's own menu where it is.
    /// </summary>
    internal sealed class MenuDismissal
    {
        private const int WM_MOUSEMOVE = 0x200;
        private const int WM_LBUTTONDOWN = 0x201;
        private const int WM_LBUTTONUP = 0x202;
        private const int WM_LBUTTONDBLCLK = 0x203;
        private const int MK_LBUTTON = 1;
        private const int WH_GETMESSAGE = 3;

        private readonly Control _control;
        // kept for as long as Windows calls it
        private readonly HookProc _proc;
        private IntPtr _hook;

        // whether a menu was open as the press came, and whether the press held now, and the last one, was a menu's
        private bool _open, _held, _last;
        private int _time;

        public MenuDismissal(Control control)
        {
            _control = control;
            _proc = MessageTaken;
            control.HandleCreated += (s, e) => Start();
            control.HandleDestroyed += (s, e) => Stop();
        }

        private void Start()
        {
            Stop();
            try
            {
                // this thread's messages, as they are taken off its queue: an open menu's message filter goes before all
                // others, so by the time one of ours heard of the press the menu would have closed
                _hook = SetWindowsHookEx(WH_GETMESSAGE, _proc, IntPtr.Zero, GetCurrentThreadId());
            }
            catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException)
            {
                // not on Windows
            }
        }

        private void Stop()
        {
            if (_hook != IntPtr.Zero)
                UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
        }

        private IntPtr MessageTaken(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code >= 0)
            {
                // a MSG: the window, the message, its two parameters and the time
                int message = Marshal.ReadInt32(lParam, IntPtr.Size);
                if ((message == WM_LBUTTONDOWN || message == WM_LBUTTONDBLCLK) && _control.IsHandleCreated &&
                    Marshal.ReadIntPtr(lParam) == _control.Handle)
                {
                    // the same press can be taken twice, the second time with the menu closed
                    int time = Marshal.ReadInt32(lParam, IntPtr.Size * 4);
                    _open = IsMenuOpen() || (_open && time == _time);
                    _time = time;
                }
            }

            return CallNextHookEx(_hook, code, wParam, lParam);
        }

        /// <summary>
        /// Whether a message is of a press that closed a menu, from button down to up, so not for the control. For its
        /// window procedure.
        /// </summary>
        public bool Takes(ref Message m)
        {
            switch (m.Msg)
            {
                case WM_LBUTTONDOWN:
                case WM_LBUTTONDBLCLK:
                    bool after = _last;
                    _held = _last = _open;
                    _open = false;
                    // the first click on the control, as the one before was the menu's: not a double click
                    if (!_held && after && m.Msg == WM_LBUTTONDBLCLK)
                        m.Msg = WM_LBUTTONDOWN;
                    return _held;

                case WM_MOUSEMOVE:
                    // let go of somewhere else
                    if ((m.WParam.ToInt64() & MK_LBUTTON) == 0)
                        _held = false;
                    return _held;

                case WM_LBUTTONUP:
                    bool held = _held;
                    _held = false;
                    return held;

                default:
                    return false;
            }
        }

        private static bool IsMenuOpen()
        {
            bool open = false;
            EnumThreadWindows(GetCurrentThreadId(), (window, _) =>
            {
                open = Control.FromHandle(window) is ToolStripDropDown menu && menu.Visible && menu.AutoClose;
                return !open;
            }, IntPtr.Zero);
            return open;
        }

        private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

        private delegate bool EnumWindow(IntPtr window, IntPtr data);

        [DllImport("user32.dll")]
        private static extern IntPtr SetWindowsHookEx(int type, HookProc proc, IntPtr module, uint thread);

        [DllImport("user32.dll")]
        private static extern bool UnhookWindowsHookEx(IntPtr hook);

        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool EnumThreadWindows(uint thread, EnumWindow callback, IntPtr data);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();
    }
}
