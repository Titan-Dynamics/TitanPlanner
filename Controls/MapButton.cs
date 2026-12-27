using System.Drawing;
using System.Drawing.Drawing2D;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// The round, translucent buttons the maps draw on themselves (the 3D map's settings gear, the 2D map's legend):
    /// a dark disc with a faint ring, darker with an accent ring while hovered.
    /// </summary>
    public static class MapButton
    {
        static readonly Color Fallback = Color.FromArgb(255, 145, 27);

        /// <summary>
        /// The dark glass the maps draw their buttons and panels in (the gear, Follow, the zoom, the wind, the mission's
        /// progress, the position), and the darker glass under the pointer.
        /// </summary>
        public static readonly Color Glass = Color.FromArgb(175, 18, 20, 24);
        public static readonly Color GlassHover = Color.FromArgb(225, 18, 20, 24);

        /// <summary>The glass of what there is more to read on (the PLAN map's cards), as dense as the terrain profile's.</summary>
        public static readonly Color GlassCard = Color.FromArgb(205, 17, 19, 23);

        /// <summary>What is drawn on the glass: its edge, text, and what is behind a level or fades into it.</summary>
        public static readonly Color Ring = Color.FromArgb(55, 255, 255, 255);
        public static readonly Color Text = Color.FromArgb(235, 236, 240, 245);
        public static readonly Color Faint = Color.FromArgb(70, 255, 255, 255);

        public static readonly Font TextFont = new Font("Segoe UI", 9f);
        public static readonly Font BoldFont = new Font("Segoe UI", 8.25f, FontStyle.Bold);
        private static readonly Font AttributionFont = new Font("Segoe UI", 7f);

        /// <summary>A panel of the glass with round corners; darker with an accent ring under the pointer.</summary>
        public static void DrawPanel(Graphics g, Rectangle r, float radius, bool hover)
        {
            DrawPanel(g, r, radius, hover ? GlassHover : Glass, hover ? Color.FromArgb(210, Accent) : Ring);
        }

        public static void DrawPanel(Graphics g, Rectangle r, float radius, Color glass, Color edge)
        {
            using (var path = RoundedRect(new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1), radius))
            using (var fill = new SolidBrush(glass))
            using (var ring = new Pen(edge, 1f))
            {
                g.FillPath(fill, path);
                g.DrawPath(ring, path);
            }
        }

        /// <summary>Text in the middle of a rectangle (or at its left), cut short with an ellipsis where it doesn't fit.</summary>
        public static void DrawText(Graphics g, string text, Font font, Color color, RectangleF r, bool left = false)
        {
            using (var brush = new SolidBrush(color))
            using (var format = new StringFormat
                   {
                       Alignment = left ? StringAlignment.Near : StringAlignment.Center,
                       LineAlignment = StringAlignment.Center,
                       FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.EllipsisCharacter
                   })
                g.DrawString(Translations.Of(text), font, brush, r, format);
        }

        /// <summary>
        /// The imagery's attribution (its provider's copyright), which the map has to show: small and light in the
        /// bottom-right corner of an area clear of the rest, wrapping onto more lines where it doesn't fit on one. The map
        /// doesn't draw its own then (GMapControl.ShowCopyright), which goes in blue under whatever is drawn there.
        /// </summary>
        public static void DrawAttribution(Graphics g, string text, RectangleF area)
        {
            if (string.IsNullOrEmpty(text) || area.Width < 60 || area.Height < 8)
                return;

            using (var format = new StringFormat {Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Far})
            using (var shadow = new SolidBrush(Color.FromArgb(150, 0, 0, 0)))
            using (var brush = new SolidBrush(Color.FromArgb(200, Text)))
            {
                g.DrawString(text, AttributionFont, shadow, new RectangleF(area.X + 1, area.Y + 1, area.Width, area.Height),
                    format);
                g.DrawString(text, AttributionFont, brush, area, format);
            }
        }

        /// <summary>The theme's button color, as used by the Settings dialog's buttons.</summary>
        public static Color Accent
        {
            get
            {
                var color = MissionPlanner.Utilities.ThemeManager.ButBG;
                return color.A > 0 ? Color.FromArgb(255, color) : Fallback;
            }
        }

        /// <summary>Draws the disc and ring; returns the colour to draw the icon on it in.</summary>
        public static Color DrawDisc(Graphics g, RectangleF disc, bool hover, Color accent, float ringWidth)
        {
            using (var fill = new SolidBrush(hover ? GlassHover : Glass))
                g.FillEllipse(fill, disc);
            using (var ring = new Pen(hover ? Color.FromArgb(210, accent) : Color.FromArgb(55, 255, 255, 255), ringWidth))
                g.DrawEllipse(ring, disc);

            return hover ? accent : Color.FromArgb(225, 236, 240, 245);
        }

        /// <summary>
        /// Draws a round button's disc, filled in the accent while what it does is on (the DATA map's Follow); returns the
        /// color to draw its icon in.
        /// </summary>
        public static Color DrawDisc(Graphics g, Rectangle r, bool hover, bool on)
        {
            var disc = new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1);
            if (!on)
                return DrawDisc(g, disc, hover, Accent, 1f);

            using (var fill = new SolidBrush(Color.FromArgb(hover ? 255 : 225, Accent)))
                g.FillEllipse(fill, disc);
            using (var ring = new Pen(Color.FromArgb(hover ? 220 : 110, 255, 255, 255), 1f))
                g.DrawEllipse(ring, disc);
            return Color.White;
        }

        /// <summary>
        /// The maps' settings button (the 3D map's and the 2D map's, in their top-left corners): the disc with a gear,
        /// drawn into a square bitmap <paramref name="size"/> pixels across. They draw it at twice its size on screen,
        /// so the gear stays crisp scaled down.
        /// </summary>
        public static Bitmap GearBitmap(int size, bool hover, Color accent)
        {
            var bitmap = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bitmap))
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.AntiAlias;

                var disc = new RectangleF(1, 1, size - 2, size - 2);
                var gearColor = DrawDisc(g, disc, hover, accent, size / 30f);
                using (var gear = Gear(size / 2f, size / 2f, size * 0.30f, size * 0.235f, size * 0.10f, 8))
                using (var brush = new SolidBrush(gearColor))
                using (var soften = new Pen(gearColor, size / 40f) {LineJoin = LineJoin.Round})
                {
                    g.FillPath(brush, gear);
                    g.DrawPath(soften, gear);
                }
            }

            return bitmap;
        }

        /// <summary>A gear outline with a hole in the middle (filled with the alternate rule).</summary>
        static GraphicsPath Gear(float cx, float cy, float outer, float root, float hole, int teeth)
        {
            var points = new PointF[teeth * 5];
            double step = 2 * System.Math.PI / teeth;
            int o = 0;
            for (int i = 0; i < teeth; i++)
            {
                double a = i * step - System.Math.PI / 2;
                points[o++] = Polar(cx, cy, root, a - step * 0.27);
                points[o++] = Polar(cx, cy, outer, a - step * 0.16);
                points[o++] = Polar(cx, cy, outer, a + step * 0.16);
                points[o++] = Polar(cx, cy, root, a + step * 0.27);
                points[o++] = Polar(cx, cy, root, a + step * 0.5);
            }

            var path = new GraphicsPath(FillMode.Alternate);
            path.AddPolygon(points);
            path.AddEllipse(cx - hole, cy - hole, hole * 2, hole * 2);
            return path;
        }

        static PointF Polar(float cx, float cy, float radius, double angle)
        {
            return new PointF(cx + radius * (float) System.Math.Cos(angle), cy + radius * (float) System.Math.Sin(angle));
        }

        /// <summary>The arrow that folds a panel at the foot of a map, about a point: down while it is open, up to open it.</summary>
        public static void DrawFoldArrow(Graphics g, float cx, float cy, bool open, bool hover)
        {
            float dy = open ? 2.5f : -2.5f;
            using (var pen = new Pen(hover ? Accent : Color.FromArgb(200, 225, 230, 236), 2f)
                   {StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round})
                g.DrawLines(pen, new[] {new PointF(cx - 5, cy - dy), new PointF(cx, cy + dy), new PointF(cx + 5, cy - dy)});
        }

        /// <summary>A rectangle with round corners, for the panels drawn over the maps.</summary>
        public static GraphicsPath RoundedRect(RectangleF r, float radius)
        {
            var path = new GraphicsPath();
            float d = radius * 2;
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }
}
