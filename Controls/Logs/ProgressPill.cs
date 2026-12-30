using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls.Logs
{
    /// <summary>
    /// A bar as the update's window has it (<see cref="DownloadDialog"/>): a pill filled in the accent as far as
    /// something has got, or a piece sweeping across while how far isn't known, and nothing at all in between.
    /// </summary>
    public sealed class ProgressPill : Control
    {
        private const int BarHeight = 6;

        private readonly Timer _sweep = new Timer {Interval = 30};
        private double? _value;

        public ProgressPill()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            _sweep.Tick += (s, e) => Invalidate();
        }

        /// <summary>How far, 0 to 1; below 0 sweeping; null for no bar.</summary>
        public double? Value
        {
            get { return _value; }
            set
            {
                if (value == _value)
                    return;
                _value = value;
                _sweep.Enabled = value < 0;
                Invalidate();
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _sweep.Dispose();
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            using (var back = new SolidBrush(BackColor))
                g.FillRectangle(back, ClientRectangle);
            if (_value == null || Width <= BarHeight)
                return;

            var bounds = new Rectangle(0, (Height - BarHeight) / 2, Width, BarHeight);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var track = LogStyle.Pill(bounds))
            using (var faint = new SolidBrush(LogStyle.Blend(BackColor, ThemeManager.TextColor, 0.14)))
            using (var fill = new SolidBrush(MapButton.Accent))
            {
                g.FillPath(faint, track);
                if (_value >= 0)
                {
                    int width = (int) Math.Round(bounds.Width * Math.Min(1, _value.Value));
                    if (width > 0)
                    {
                        using (var part = LogStyle.Pill(new Rectangle(bounds.X, bounds.Y,
                                   Math.Max(width, bounds.Height), bounds.Height)))
                            g.FillPath(fill, part);
                    }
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
                    using (var part = LogStyle.Pill(new Rectangle(left, bounds.Y, right - left, bounds.Height)))
                        g.FillPath(fill, part);
                }
            }
        }
    }
}
