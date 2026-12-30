using MissionPlanner.Utilities;
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// The look of the windows over something that takes a while: the parameter download's
    /// (<see cref="ParamLoadDialogue"/>), a mission read or written's (<see cref="MissionTransferDialog"/>), the update's and SITL's (<see cref="DownloadDialog"/>) and the rest's
    /// (<see cref="Loading"/>). A bold title, what it is at in dim text, a bar, and numbers under their names. It draws
    /// itself in the theme's colors.
    /// </summary>
    public abstract class ProgressWindow : Form
    {
        protected const int Pad = 18;
        protected const int Wide = 470;
        // without the numbers, and with them
        protected const int ShortHeight = 108;
        protected const int TallHeight = 140;

        protected static readonly Color Bad = Color.FromArgb(0xF0, 0x34, 0x4E);

        protected readonly Font TitleFont = new Font("Segoe UI", 12F, FontStyle.Bold);
        protected readonly Font BodyFont = new Font("Segoe UI", 9F);
        private readonly Font _smallFont = new Font("Segoe UI", 8.25F);
        private readonly Font _valueFont = new Font("Segoe UI Semibold", 10F);

        protected ProgressWindow()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint, true);
            AutoScaleMode = AutoScaleMode.None;
            Font = BodyFont;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            ControlBox = true;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowIcon = false;
            KeyPreview = true;
        }

        protected static Color Accent => ThemeManager.ButBG.A == 0 ? Color.FromArgb(0xFF, 0x91, 0x1B) : ThemeManager.ButBG;

        protected Color Dim => Blend(BackColor, ForeColor, 0.62);

        private Color Faint => Blend(BackColor, ForeColor, 0.14);

        private static Color Blend(Color from, Color to, double amount)
        {
            return Color.FromArgb(
                (int) (from.R + (to.R - from.R) * amount),
                (int) (from.G + (to.G - from.G) * amount),
                (int) (from.B + (to.B - from.B) * amount));
        }

        /// <summary>A number under its name, in one of four columns along the bottom of a tall window.</summary>
        protected void Stat(Graphics g, int column, string label, string value, Color color)
        {
            int width = (ClientSize.Width - Pad * 2) / 4;
            int x = Pad + column * width;
            Draw(g, label, _smallFont, Dim, new Rectangle(x, 88, width - 8, 15));
            Draw(g, value, _valueFont, color, new Rectangle(x, 104, width - 8, 20));
        }

        /// <summary>Text cut short with an ellipsis, on one line unless it may break over more.</summary>
        protected static void Draw(Graphics g, string text, Font font, Color color, Rectangle bounds,
            TextFormatFlags flags = TextFormatFlags.Left)
        {
            flags |= TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis;
            if ((flags & TextFormatFlags.WordBreak) == 0)
                flags |= TextFormatFlags.SingleLine;
            TextRenderer.DrawText(g, text ?? "", font, bounds, color, flags);
        }

        /// <summary>The bar: filled to <paramref name="percent"/>, or with a piece sweeping across while it is -1.</summary>
        protected void Bar(Graphics g, Rectangle bounds, int percent, Color fill)
        {
            var state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var track = Pill(bounds))
            using (var faint = new SolidBrush(Faint))
            using (var brush = new SolidBrush(fill))
            {
                g.FillPath(faint, track);
                if (percent >= 0)
                {
                    int width = (int) Math.Round(bounds.Width * Math.Min(100, percent) / 100.0);
                    if (width > 0)
                        using (var part = Pill(new Rectangle(bounds.X, bounds.Y, Math.Max(width, bounds.Height),
                                   bounds.Height)))
                            g.FillPath(brush, part);
                }
                else
                {
                    // eased, so it slows at the ends as it turns round
                    double t = (Environment.TickCount & int.MaxValue) % 1600 / 1600.0;
                    t = t < 0.5 ? 2 * t * t : 1 - 2 * (1 - t) * (1 - t);
                    int piece = bounds.Width / 4;
                    int x = bounds.X - piece + (int) ((bounds.Width + piece) * t);
                    // what of it is on the bar, a dot at least: the Mac build's drawing can't clip it to the bar's shape
                    int left = Math.Max(bounds.X, Math.Min(x, bounds.Right - bounds.Height));
                    int right = Math.Min(bounds.Right, Math.Max(x + piece, bounds.X + bounds.Height));
                    using (var part = Pill(new Rectangle(left, bounds.Y, right - left, bounds.Height)))
                        g.FillPath(brush, part);
                }
            }

            g.Restore(state);
        }

        private static GraphicsPath Pill(Rectangle r)
        {
            var path = new GraphicsPath();
            int d = r.Height;
            if (r.Width <= d)
            {
                path.AddEllipse(r);
                return path;
            }

            path.AddArc(r.X, r.Y, d, d, 90, 180);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 180);
            path.CloseFigure();
            return path;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                TitleFont.Dispose();
                _smallFont.Dispose();
                _valueFont.Dispose();
            }

            base.Dispose(disposing);

            // the window's own font, so after the window
            if (disposing)
                BodyFont.Dispose();
        }
    }
}
