using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using GMap.NET;
using GMap.NET.WindowsForms;
using MissionPlanner.Utilities;

namespace MissionPlanner.Maps
{
    /// <summary>A rally point: a purple disc with a white R, on the spot.</summary>
    [Serializable]
    public class GMapMarkerRallyPt : GMapMarker
    {
        /// <summary>Its color, which the 3D map draws it in too.</summary>
        public static readonly Color Purple = Color.FromArgb(156, 39, 176);

        private const float Radius = 11f;
        // the disc with its outline, and the shadow round it
        private const int Across = 30;

        // the picture at the map's size; maps draw on threads of their own
        private static readonly Dictionary<int, Bitmap> Pictures = new Dictionary<int, Bitmap>();

        public float? Bearing;

        public int Alt { get; set; }

        public GMapMarkerRallyPt(PointLatLng p)
            : base(p)
        {
            Size = new Size(Across, Across);
            Offset = new Point(-Across / 2, -Across / 2);
        }

        public GMapMarkerRallyPt(PointLatLngAlt plla, double altmultiplier = 1)
            : this(new PointLatLng(plla.Lat, plla.Lng))
        {
            Alt = (int)plla.Alt;
            ToolTipMode = MarkerTooltipMode.OnMouseOver;
            ToolTipText = "Rally Point" + "\nAlt: " + (int)(plla.Alt * altmultiplier);
        }

        public override void OnRender(IGraphics g)
        {
            g.DrawImageUnscaled(Picture(1), LocalPosition.X, LocalPosition.Y);
        }

        /// <summary>Its picture at a scale, as large as the map's times that, for what draws it elsewhere (the 3D map).</summary>
        public static Bitmap Picture(int scale)
        {
            lock (Pictures)
            {
                if (!Pictures.TryGetValue(scale, out var picture))
                    Pictures[scale] = picture = Draw(scale);
                return picture;
            }
        }

        private static Bitmap Draw(int scale)
        {
            float middle = Across * scale / 2f;
            RectangleF Disc(float radius) =>
                new RectangleF(middle - radius * scale, middle - radius * scale, radius * 2 * scale, radius * 2 * scale);

            var picture = new Bitmap(Across * scale, Across * scale, PixelFormat.Format32bppArgb);
            // not one to dispose of in the mobile apps' drawing
            var family = new FontFamily("Segoe UI");
            using (var g = Graphics.FromImage(picture))
            using (var shadow = new SolidBrush(Color.FromArgb(60, 0, 0, 0)))
            using (var fill = new SolidBrush(Purple))
            using (var outline = new Pen(Color.White, 2f * scale))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.FillEllipse(shadow, Disc(Radius + 2));
                g.FillEllipse(fill, Disc(Radius));
                g.DrawEllipse(outline, Disc(Radius));

                // the letter's own shape in the middle, not its line's, which has room over it for accents and under it
                // for descenders
                float size = 11f * scale;
                RectangleF bounds;
                using (var measured = new GraphicsPath())
                {
                    measured.AddString("R", family, (int) FontStyle.Bold, size, new PointF(0, 0), StringFormat.GenericTypographic);
                    bounds = measured.GetBounds();
                }

                using (var letter = new GraphicsPath())
                {
                    letter.AddString("R", family, (int) FontStyle.Bold, size,
                        new PointF(middle - bounds.X - bounds.Width / 2, middle - bounds.Y - bounds.Height / 2),
                        StringFormat.GenericTypographic);
                    g.FillPath(Brushes.White, letter);
                }
            }

            (family as IDisposable)?.Dispose();

            return picture;
        }
    }
}
