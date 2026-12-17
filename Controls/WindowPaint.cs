#if !LIB
using System;
using System.Drawing;
using System.Runtime.InteropServices;

namespace MissionPlanner.Controls
{
    /// <summary>Draws a window as Windows asks for it (WM_PAINT), in place of what its class would draw, all at once.</summary>
    internal static class WindowPaint
    {
        public static void Buffered(IntPtr window, Size size, Action<Graphics> draw)
        {
            var paint = new PAINTSTRUCT();
            var dc = BeginPaint(window, ref paint);
            try
            {
                if (dc != IntPtr.Zero)
                    Buffered(dc, new Rectangle(Point.Empty, size), draw);
            }
            finally
            {
                EndPaint(window, ref paint);
            }
        }

        /// <param name="dc">What to draw on, as Windows hands it.</param>
        public static void Buffered(IntPtr dc, Rectangle r, Action<Graphics> draw)
        {
            if (r.Width <= 0 || r.Height <= 0)
                return;

            using (var buffer = BufferedGraphicsManager.Current.Allocate(dc, r))
            {
                draw(buffer.Graphics);
                buffer.Render();
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PAINTSTRUCT
        {
            public IntPtr hdc;
            public bool fErase;
            public int Left, Top, Right, Bottom;
            public bool fRestore, fIncUpdate;

            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
            public byte[] rgbReserved;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr BeginPaint(IntPtr hWnd, ref PAINTSTRUCT lpPaint);

        [DllImport("user32.dll")]
        private static extern bool EndPaint(IntPtr hWnd, ref PAINTSTRUCT lpPaint);
    }
}
#endif
