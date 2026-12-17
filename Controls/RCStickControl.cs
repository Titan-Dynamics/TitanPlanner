using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    /// <summary>One of the two ways a transmitter's stick goes: a channel, in microseconds.</summary>
    public struct StickAxis
    {
        public string Name;

        /// <summary>Where it is, or 0 while the channel isn't received.</summary>
        public double Value;

        /// <summary>How far it goes; the same for not known.</summary>
        public double Least, Most;

        /// <summary>Whether it gets less, not more, as the stick goes up or to the right.</summary>
        public bool Falls;
    }

    /// <summary>
    /// A transmitter's stick, as a card on a <see cref="CardPage"/>: a dot where it is, and a box around as far as it goes.
    /// </summary>
    public sealed class RCStickControl : Control, ICardRow
    {
        private const int Pad = 14, Line = 18, Gap = 6, View = 176;
        // the channels from one side of the view to the other
        private const double Least = 800, Most = 2200;

        private StickAxis _across, _up;

        public RCStickControl()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
        }

        /// <summary>Where the stick is now, from side to side and up and down.</summary>
        public void Set(StickAxis across, StickAxis up)
        {
            if (across.Equals(_across) && up.Equals(_up))
                return;
            _across = across;
            _up = up;
            Invalidate();
        }

        public int HeightFor(int width)
        {
            return Math.Min(View, width - Pad * 2) + (Pad + Line + Gap) * 2;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent?.BackColor ?? Look.Page);
            Look.DrawCard(g, ClientRectangle);

            int size = Math.Min(Width - Pad * 2, Height - (Pad + Line + Gap) * 2);
            var view = new Rectangle((Width - size) / 2, (Height - size) / 2, size, size);
            DrawName(g, _up, Pointing.Up, new Rectangle(view.X, view.Y - Gap - Line, size, Line));
            DrawName(g, _across, Pointing.Right, new Rectangle(view.X, view.Bottom + Gap, size, Line));

            Color back = Look.Page, accent = Look.AccentOn(back);
            Look.DrawField(g, view, back, false, false);
            float X(double value) => view.X + size * Part(_across, value);
            float Y(double value) => view.Bottom - size * Part(_up, value);

            bool known = _across.Most > _across.Least && _up.Most > _up.Least;
            var box = !known ? RectangleF.Empty : RectangleF.FromLTRB(Math.Min(X(_across.Least), X(_across.Most)),
                Math.Min(Y(_up.Least), Y(_up.Most)), Math.Max(X(_across.Least), X(_across.Most)), Math.Max(Y(_up.Least), Y(_up.Most)));
            if (known)
            {
                using (var fill = new SolidBrush(Look.Blend(back, Look.Accent, 0.12)))
                    g.FillRectangle(fill, box);
            }

            using (var line = new Pen(Look.Line(back)))
            {
                g.DrawLine(line, view.X + size / 2, view.Y + 1, view.X + size / 2, view.Bottom - 2);
                g.DrawLine(line, view.X + 1, view.Y + size / 2, view.Right - 2, view.Y + size / 2);
            }

            if (known)
            {
                using (var edge = new Pen(Look.Blend(back, accent, 0.6)))
                    g.DrawRectangle(edge, box.X, box.Y, box.Width, box.Height);
            }

            if (_across.Value <= 0 || _up.Value <= 0)
            {
                Look.DrawText(g, "No signal", Look.Text, Look.Off(back), view, TextFormatFlags.HorizontalCenter);
                return;
            }

            // clear of the lines it is on
            g.SmoothingMode = SmoothingMode.AntiAlias;
            DrawDot(g, back, X(_across.Value), Y(_up.Value), 10);
            DrawDot(g, accent, X(_across.Value), Y(_up.Value), 8);
        }

        private static void DrawDot(Graphics g, Color color, float x, float y, float radius)
        {
            using (var fill = new SolidBrush(color))
                g.FillEllipse(fill, x - radius, y - radius, radius * 2, radius * 2);
        }

        // how far along the view a value is, from its left or its bottom
        private static float Part(StickAxis axis, double value)
        {
            double part = Math.Max(0, Math.Min(1, (value - Least) / (Most - Least)));
            return (float) (axis.Falls ? 1 - part : part);
        }

        // the two ways it goes, its name, and where it is at the other end
        private static void DrawName(Graphics g, StickAxis axis, Pointing way, Rectangle at)
        {
            var back = Look.Surface;
            var dim = Look.Dim(back);
            float x = at.X + 6, y = at.Y + at.Height / 2f;
            if (way == Pointing.Up)
            {
                Look.DrawArrow(g, dim, x, y - 3.5f, Pointing.Up, 3);
                Look.DrawArrow(g, dim, x, y + 3.5f, Pointing.Down, 3);
            }
            else
            {
                Look.DrawArrow(g, dim, x - 3.5f, y, Pointing.Left, 3);
                Look.DrawArrow(g, dim, x + 3.5f, y, Pointing.Right, 3);
            }

            Look.DrawText(g, axis.Name, Look.Strong, Look.Ink, Rectangle.FromLTRB(at.X + 18, at.Y, at.Right, at.Bottom), pad: 0);
            if (axis.Value > 0)
                Look.DrawText(g, axis.Value.ToString("0"), Look.Text, dim, at, TextFormatFlags.Right, 0);
        }
    }
}
