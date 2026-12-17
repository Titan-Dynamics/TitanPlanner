using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// What the looks of Windows' own controls share (<see cref="ComboLook"/>, <see cref="ControlLook"/>, <see cref="TreeLook"/>):
    /// painting one of its windows in its place, and the colors of the box a row's name is typed in.
    /// </summary>
    internal static class NativeLook
    {
        /// <summary>Whether the controls are Windows' own: Mono draws them itself.</summary>
        public static bool IsWindows => Environment.OSVersion.Platform == PlatformID.Win32NT && !Program.MONO;

#if !LIB
        public const int WM_PAINT = 0x000F, WM_ERASEBKGND = 0x0014, WM_NCPAINT = 0x0085, WM_KEYDOWN = 0x0100, WM_CTLCOLOREDIT = 0x0133,
            WM_VSCROLL = 0x0115, WM_MOUSEMOVE = 0x0200, WM_LBUTTONDOWN = 0x0201, WM_LBUTTONDBLCLK = 0x0203, WM_MOUSEWHEEL = 0x020A,
            WM_MOUSELEAVE = 0x02A3;

        /// <summary>Answers a window's WM_PAINT with what draws all of it, through a buffer.</summary>
        /// <param name="keep">A part left as it is, such as a child window's that isn't clipped from it.</param>
        public static void Paint(IntPtr window, Size size, Action<Graphics> draw, Rectangle keep = default(Rectangle))
        {
            var paint = new PAINTSTRUCT();
            var dc = BeginPaint(window, ref paint);
            try
            {
                if (dc == IntPtr.Zero)
                    return;
                if (keep.Width > 0 && keep.Height > 0)
                    ExcludeClipRect(dc, keep.Left, keep.Top, keep.Right, keep.Bottom);
                Paint(dc, new Rectangle(Point.Empty, size), draw);
            }
            finally
            {
                EndPaint(window, ref paint);
            }
        }

        [DllImport("gdi32.dll")]
        private static extern int ExcludeClipRect(IntPtr dc, int left, int top, int right, int bottom);

        /// <param name="dc">What to draw on, as Windows hands it.</param>
        public static void Paint(IntPtr dc, Rectangle r, Action<Graphics> draw)
        {
            if (r.Width <= 0 || r.Height <= 0)
                return;

            using (var buffer = BufferedGraphicsManager.Current.Allocate(dc, r))
            {
                draw(buffer.Graphics);
                buffer.Render();
            }
        }

        /// <summary>Fills the corner between a window's two scroll bars, which Windows leaves light, after its WM_NCPAINT.</summary>
        public static void PaintCorner(IntPtr window, Color color)
        {
            GetWindowRect(window, out var all);
            GetClientRect(window, out var inside);
            var corner = Rectangle.FromLTRB(inside.Right, inside.Bottom, all.Right - all.Left, all.Bottom - all.Top);
            if (corner.Width <= 0 || corner.Height <= 0)
                return;

            var dc = GetWindowDC(window);
            if (dc == IntPtr.Zero)
                return;
            using (var g = Graphics.FromHdc(dc))
            using (var fill = new SolidBrush(color))
                g.FillRectangle(fill, corner);
            ReleaseDC(window, dc);
        }

        /// <summary>Answers the WM_CTLCOLOREDIT a tree or a list gets for the box a row's name is typed in.</summary>
        public static void ColorEditor(ref Message m)
        {
            const int DC_BRUSH = 18;
            int back = ColorTranslator.ToWin32(Look.Surface);
            SetTextColor(m.WParam, ColorTranslator.ToWin32(Look.Ink));
            SetBkColor(m.WParam, back);
            SetDCBrushColor(m.WParam, back);
            m.Result = GetStockObject(DC_BRUSH);
        }

        /// <summary>Where a mouse message's pointer is.</summary>
        public static Point PointOf(Message m)
        {
            long at = (long) m.LParam;
            return new Point((short) at, (short) (at >> 16));
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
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
        public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, ref RECT lParam);

        [DllImport("user32.dll")]
        public static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        private static extern IntPtr GetWindowDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hdc);

        [DllImport("user32.dll")]
        private static extern IntPtr BeginPaint(IntPtr hWnd, ref PAINTSTRUCT lpPaint);

        [DllImport("user32.dll")]
        private static extern bool EndPaint(IntPtr hWnd, ref PAINTSTRUCT lpPaint);

        [DllImport("gdi32.dll")]
        private static extern int SetTextColor(IntPtr hdc, int color);

        [DllImport("gdi32.dll")]
        private static extern int SetBkColor(IntPtr hdc, int color);

        [DllImport("gdi32.dll")]
        private static extern int SetDCBrushColor(IntPtr hdc, int color);

        [DllImport("gdi32.dll")]
        private static extern IntPtr GetStockObject(int index);
#endif
    }
}
