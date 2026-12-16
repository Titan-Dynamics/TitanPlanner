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
    /// <summary>
    /// A point of interest: a disc in its own color on the spot, with an outline and a dot in the middle that stand out from
    /// it, and more so under the pointer.
    /// </summary>
    [Serializable]
    public class GMapMarkerPOI : GMapMarker
    {
        private const float Radius = 10f;
        private const float Dot = 3.8f;
        // the disc with its outline, and the shadow round it
        private const int Across = 28;

        // by its color, and whether it is under the pointer
        private static readonly Dictionary<(int Color, bool Hover), Bitmap> Pictures =
            new Dictionary<(int Color, bool Hover), Bitmap>();

        /// <summary>The point of interest it stands for.</summary>
        public PointLatLngAlt Point { get; set; }

        public Color Color { get; set; } = Color.FromArgb(255, 145, 27);

        public GMapMarkerPOI(PointLatLng p)
            : base(p)
        {
            Size = new Size(Across, Across);
            Offset = new Point(-Across / 2, -Across / 2);
        }

        public override void OnRender(IGraphics g)
        {
            Bitmap picture;
            // each map is drawn on a thread of its own choosing
            lock (Pictures)
            {
                var key = (Color.ToArgb(), IsMouseOver);
                if (!Pictures.TryGetValue(key, out picture))
                    Pictures[key] = picture = Draw(Color, IsMouseOver);
            }

            g.DrawImageUnscaled(picture, LocalPosition.X, LocalPosition.Y);
        }

        private static Bitmap Draw(Color color, bool hover)
        {
            const float middle = Across / 2f;
            RectangleF Disc(float radius) => new RectangleF(middle - radius, middle - radius, radius * 2, radius * 2);

            // dark on a light one
            var ink = color.R * 0.299 + color.G * 0.587 + color.B * 0.114 > 200 ? Color.FromArgb(40, 44, 50) : Color.White;
            float line = hover ? 3f : 2f;
            var picture = new Bitmap(Across, Across, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(picture))
            using (var shadow = new SolidBrush(Color.FromArgb(60, 0, 0, 0)))
            using (var fill = new SolidBrush(color))
            using (var outline = new Pen(ink, line))
            using (var dot = new SolidBrush(ink))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.FillEllipse(shadow, Disc(Radius + line / 2 + 1));
                g.FillEllipse(fill, Disc(Radius));
                g.DrawEllipse(outline, Disc(Radius));
                g.FillEllipse(dot, Disc(Dot));
            }

            return picture;
        }
    }
}
