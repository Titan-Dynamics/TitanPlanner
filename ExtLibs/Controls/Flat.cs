using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Text;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// The flat shapes the buttons and bars of this library draw themselves with. They are the app's (Look draws its own with
    /// them), which is out of this library's sight, so their colors are given to them by its theme pass.
    /// </summary>
    public static class Flat
    {
        /// <summary>The line over a bar at one of its limits.</summary>
        public static readonly Color Mark = Color.FromArgb(0xF0, 0x34, 0x4E);

        public static Color Blend(Color from, Color to, double amount)
        {
            return Color.FromArgb(
                (int) (from.R + (to.R - from.R) * amount),
                (int) (from.G + (to.G - from.G) * amount),
                (int) (from.B + (to.B - from.B) * amount));
        }

        /// <summary>White or black, whichever is read on a color.</summary>
        public static Color InkOn(Color back)
        {
            return 0.299 * back.R + 0.587 * back.G + 0.114 * back.B < 128 ? Color.White : Color.Black;
        }

        /// <summary>What a control is on: the color of its nearest parent that isn't see-through.</summary>
        public static Color Behind(Control control)
        {
            for (var on = control.Parent; on != null; on = on.Parent)
            {
                if (on.BackColor.A == 255)
                    return on.BackColor;
            }

            return control.BackColor.A == 255 ? control.BackColor : SystemColors.Control;
        }

        /// <summary>
        /// A button in a color of its own, as the app's main ones are: lighter under the pointer, darker pressed, and a faint
        /// chip of what it is on where it can't be used. Returns the color its text is in, for what else goes on it.
        /// </summary>
        /// <param name="back">What it is on.</param>
        public static Color DrawButton(Graphics g, Rectangle r, string text, Font font, Color color, Color ink, Color back,
            bool hover, bool pressed, bool enabled)
        {
            var fill = !enabled ? Blend(back, InkOn(back), 0.05)
                : pressed ? Blend(color, Color.Black, 0.2) : hover ? Blend(color, Color.White, 0.18) : Color.FromArgb(255, color);
            if (!enabled)
                ink = Blend(back, InkOn(back), 0.3);
            FillFace(g, r, fill);
            DrawText(g, text, font, ink, r, pad: 3);
            return ink;
        }

        /// <summary>A button's or a heading's text as it is read: without the &amp; of its access key, and one for two.</summary>
        public static string Caption(string text)
        {
            if (text == null || text.IndexOf('&') < 0)
                return text;

            var caption = new StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '&' && ++i == text.Length)
                    break;
                caption.Append(text[i]);
            }

            return caption.ToString();
        }

        /// <summary>A button's face, its corners rounded a little.</summary>
        public static void FillFace(Graphics g, Rectangle r, Color color)
        {
            using (var path = Face(r))
            using (var brush = new SolidBrush(color))
                Smoothly(g, () => g.FillPath(brush, path));
        }

        /// <summary>A line just inside a button's face, all round it.</summary>
        public static void DrawEdge(Graphics g, Rectangle r, Color color, float width = 1)
        {
            using (var path = Face(new RectangleF(r.X + width / 2, r.Y + width / 2, r.Width - width, r.Height - width)))
            using (var pen = new Pen(color, width))
                Smoothly(g, () => g.DrawPath(pen, path));
        }

        // less rounded where there is little of it
        private static GraphicsPath Face(RectangleF r)
        {
            float d = Math.Max(1, Math.Min(8, Math.Min(r.Width, r.Height) / 2));
            var path = new GraphicsPath();
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        // without the offset, an edge on a line of pixels is drawn over two, half as strong
        private static void Smoothly(Graphics g, Action draw)
        {
            var smoothing = g.SmoothingMode;
            var offset = g.PixelOffsetMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            draw();
            g.SmoothingMode = smoothing;
            g.PixelOffsetMode = offset;
        }

        /// <summary>
        /// Text in a rectangle, on as many lines as it takes where there is room for more than one, and cut short with dots
        /// where there isn't.
        /// </summary>
        /// <param name="pad">What to keep clear at each side where it can go on another line.</param>
        public static void DrawText(Graphics g, string text, Font font, Color color, Rectangle r,
            ContentAlignment at = ContentAlignment.MiddleCenter, TextFormatFlags flags = TextFormatFlags.NoPrefix, int pad = 0)
        {
            if (string.IsNullOrEmpty(text) || r.Width <= 0 || r.Height <= 0)
                return;

            const ContentAlignment right = ContentAlignment.TopRight | ContentAlignment.MiddleRight | ContentAlignment.BottomRight,
                center = ContentAlignment.TopCenter | ContentAlignment.MiddleCenter | ContentAlignment.BottomCenter,
                top = ContentAlignment.TopLeft | ContentAlignment.TopCenter | ContentAlignment.TopRight,
                bottom = ContentAlignment.BottomLeft | ContentAlignment.BottomCenter | ContentAlignment.BottomRight;
            flags |= TextFormatFlags.NoPadding | ((at & right) != 0 ? TextFormatFlags.Right
                : (at & center) != 0 ? TextFormatFlags.HorizontalCenter : TextFormatFlags.Left);

            // given what it is drawn on: without that it leaves room at the sides, whatever it is told
            var line = TextRenderer.MeasureText(g, text, font, new Size(int.MaxValue, int.MaxValue), flags | TextFormatFlags.SingleLine);
            // two lines take a little less than twice one's height, which has room over and under the letters
            if (text.IndexOf('\n') < 0 && (line.Width <= r.Width - pad * 2 || r.Height < line.Height * 2 - 4))
            {
                TextRenderer.DrawText(g, text, font, r, color, flags | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis |
                    ((at & top) != 0 ? TextFormatFlags.Top : (at & bottom) != 0 ? TextFormatFlags.Bottom : TextFormatFlags.VerticalCenter));
                return;
            }

            flags |= TextFormatFlags.WordBreak;
            int wide = r.Width - pad * 2;
            int high = TextRenderer.MeasureText(g, text, font, new Size(wide, int.MaxValue), flags).Height;
            int y = (at & top) != 0 ? r.Y : (at & bottom) != 0 ? r.Bottom - high : r.Y + (r.Height - high) / 2;
            TextRenderer.DrawText(g, text, font, new Rectangle(r.X + pad, y, wide, high), color, flags);
        }

        /// <summary>An arrow, as the app's lists have theirs.</summary>
        /// <summary>An arrow, or a menu's lines, in the middle of a button and as large as suits it.</summary>
        public static void DrawArrow(Graphics g, Color color, Rectangle r, ButtonArrow way)
        {
            if (way != ButtonArrow.None)
                DrawArrow(g, color, r.X + r.Width / 2f, r.Y + r.Height / 2f, way, Math.Max(2.5f, Math.Min(5, Math.Min(r.Width, r.Height) / 4f)));
        }

        public static void DrawArrow(Graphics g, Color color, float x, float y, ButtonArrow way, float size)
        {
            if (way == ButtonArrow.Menu)
            {
                // on whole pixels, so its lines are sharp
                float half = (float) Math.Round(size * 1.4f), apart = (float) Math.Round(size);
                x = (float) Math.Round(x);
                y = (float) Math.Round(y);
                using (var pen = new Pen(color, 2) {StartCap = LineCap.Round, EndCap = LineCap.Round})
                    Smoothly(g, () =>
                    {
                        for (int line = -1; line <= 1; line++)
                            g.DrawLine(pen, x - half, y + line * apart, x + half, y + line * apart);
                    });
                return;
            }

            float tip = size * 0.55f;
            var points = way == ButtonArrow.Left ? new[] {new PointF(x + tip, y - size), new PointF(x - tip, y), new PointF(x + tip, y + size)}
                : way == ButtonArrow.Right ? new[] {new PointF(x - tip, y - size), new PointF(x + tip, y), new PointF(x - tip, y + size)}
                : way == ButtonArrow.Up ? new[] {new PointF(x - size, y + tip), new PointF(x, y - tip), new PointF(x + size, y + tip)}
                : new[] {new PointF(x - size, y - tip), new PointF(x, y + tip), new PointF(x + size, y - tip)};
            using (var pen = new Pen(color, 1.6f) {StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round})
                Smoothly(g, () => g.DrawLines(pen, points));
        }

        /// <summary>A bar filled from one part of it to another, from its start (0) to its end (1), which is up where it stands.</summary>
        public static void DrawBar(Graphics g, Rectangle r, double from, double to, Color track, Color fill, bool upright = false)
        {
            using (var brush = new SolidBrush(track))
                g.FillRectangle(brush, r);

            int length = upright ? r.Height : r.Width;
            int start = (int) Math.Round(length * Part(from)), end = (int) Math.Round(length * Part(to));
            if (end <= start)
                return;

            using (var brush = new SolidBrush(fill))
                g.FillRectangle(brush, upright ? new Rectangle(r.X, r.Bottom - end, r.Width, end - start)
                    : new Rectangle(r.X + start, r.Y, end - start, r.Height));
        }

        /// <summary>A line across a bar at one of its limits, with its number on the side away from the other where it fits.</summary>
        /// <param name="upper">Whether it is the upper one, whose number goes after it.</param>
        public static void DrawLimit(Graphics g, Rectangle r, double at, bool upper, string number, Font font, Color ink, bool upright = false)
        {
            var size = TextRenderer.MeasureText(g, number, font, Size.Empty, TextFormatFlags.NoPadding);
            int length = upright ? r.Height : r.Width, run = upright ? size.Height : size.Width;
            int line = (int) Math.Round((length - 2) * Part(at));
            int before = line - 3 - run, after = line + 5;
            int gap = upper && after + run < length || before < 1 ? after : before;

            using (var brush = new SolidBrush(Mark))
                g.FillRectangle(brush, upright ? new Rectangle(r.X, r.Bottom - line - 2, r.Width, 2) : new Rectangle(r.X + line, r.Y, 2, r.Height));
            var place = upright ? new Point(r.X + (r.Width - size.Width) / 2, r.Bottom - gap - size.Height)
                : new Point(r.X + gap, r.Y + (r.Height - size.Height) / 2);
            TextRenderer.DrawText(g, number, font, place, ink, TextFormatFlags.NoPadding);
        }

        private static double Part(double part)
        {
            return double.IsNaN(part) ? 0 : Math.Max(0, Math.Min(1, part));
        }
    }
}
