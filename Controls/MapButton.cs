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

        /// <summary>The theme's button colour, as used by the Settings dialog's buttons.</summary>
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
