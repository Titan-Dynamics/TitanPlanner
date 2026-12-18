using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using GMap.NET;
using GMap.NET.WindowsForms;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// A corner of the PLAN map's selected polygon, to drag, and of a fence there: a dot in the theme's accent.
    /// </summary>
    public class GMapMarkerCorner : GMapMarker
    {
        private const int Diameter = 12;

        public GMapMarkerCorner(PointLatLng position) : base(position)
        {
            // a little larger than the dot, to be easy to grab
            Size = new Size(Diameter + 10, Diameter + 10);
            Offset = new Point(-Size.Width / 2, -Size.Height / 2);
        }

        public override void OnRender(IGraphics g)
        {
            var dot = new Rectangle(LocalPosition.X + (Size.Width - Diameter) / 2,
                LocalPosition.Y + (Size.Height - Diameter) / 2, Diameter, Diameter);
            var smoothing = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var fill = new SolidBrush(IsMouseOver ? Color.White : MapButton.Accent))
                g.FillEllipse(fill, dot);
            using (var ring = new Pen(IsMouseOver ? MapButton.Accent : Color.White, 2))
                g.DrawEllipse(ring, dot);
            g.SmoothingMode = smoothing;
        }
    }
}
