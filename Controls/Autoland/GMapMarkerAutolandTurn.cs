using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using GMap.NET;
using GMap.NET.WindowsForms;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls.Autoland
{
    /// <summary>
    /// The handle that turns a fixed wing autoland sequence: a disc with a round arrow on a stem out of the landing box's
    /// far end, the landing heading beside it. It stays the same distance from the box on the screen, so it is in reach at
    /// any zoom, where the base leg's end, which turns it too, is usually off the map.
    /// </summary>
    public class GMapMarkerAutolandTurn : GMapMarkerAutolandHandle
    {
        const int Disc = 24;
        const int Reach = Disc + 8;
        const int Stem = 40;
        const int TagHeight = 18;

        static readonly Font TextFont = new Font("Segoe UI", 8f, FontStyle.Bold);
        static readonly Color Green = Color.FromArgb(0, 170, 0);

        readonly PointF _direction;
        readonly string _heading;
        readonly bool _dragged;

        /// <param name="boxEnd">The middle of the landing box's far end, which the stem comes out of.</param>
        /// <param name="sequenceStart">The index of the sequence's DO_LAND_START row.</param>
        /// <param name="direction">The landing's direction on the screen, a unit vector.</param>
        /// <param name="headingDeg">The landing heading, to show.</param>
        /// <param name="dragged">Whether it is being dragged, which its redraws would otherwise not know.</param>
        public GMapMarkerAutolandTurn(PointLatLng boxEnd, int sequenceStart, PointF direction, double headingDeg, bool dragged)
            : base(boxEnd, sequenceStart, AutolandHandle.Turn)
        {
            _direction = direction;
            _heading = (Math.Round(headingDeg) % 360).ToString("000") + "°";
            _dragged = dragged;
            Size = new Size(Reach, Reach);
            Offset = new Point((int) Math.Round(direction.X * Stem) - Reach / 2, (int) Math.Round(direction.Y * Stem) - Reach / 2);
        }

        public override void OnRender(IGraphics g)
        {
            float cx = LocalPosition.X + Reach / 2f, cy = LocalPosition.Y + Reach / 2f;
            bool lit = IsMouseOver || _dragged;
            var smoothing = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            using (var dark = new Pen(Color.FromArgb(120, 0, 0, 0), 4))
            using (var stem = new Pen(Color.White, 2))
            {
                var box = new PointF(LocalPosition.X - Offset.X, LocalPosition.Y - Offset.Y);
                g.DrawLine(dark, box.X, box.Y, cx, cy);
                g.DrawLine(stem, box.X, box.Y, cx, cy);
            }

            using (var fill = new SolidBrush(lit ? Color.White : Green))
                g.FillEllipse(fill, cx - Disc / 2f, cy - Disc / 2f, Disc, Disc);
            using (var ring = new Pen(lit ? Green : Color.White, 2))
                g.DrawEllipse(ring, cx - Disc / 2f, cy - Disc / 2f, Disc, Disc);

            // most of a circle, with a head at its end
            var ink = lit ? Green : Color.White;
            const float r = 5.5f;
            using (var pen = new Pen(ink, 2))
                g.DrawArc(pen, cx - r, cy - r, r * 2, r * 2, 0, 270);
            using (var head = new SolidBrush(ink))
                g.FillPolygon(head, new[]
                    {new PointF(cx - 0.5f, cy - r - 4f), new PointF(cx - 0.5f, cy - r + 4f), new PointF(cx + 5f, cy - r)});

            var size = g.MeasureString(_heading, TextFont, new SizeF(100, TagHeight));
            var tag = AutolandTag.Place(cx, cy, _direction, size.Width + 10, TagHeight, Disc / 2f + 6);
            using (var path = MapButton.RoundedRect(tag, 4))
            using (var back = new SolidBrush(Color.FromArgb(200, 18, 20, 24)))
            using (var border = new Pen(Color.FromArgb(150, 255, 255, 255), 1f))
            {
                g.FillPath(back, path);
                g.DrawPath(border, path);
            }

            using (var text = new SolidBrush(Color.White))
                g.DrawString(_heading, TextFont, text, tag.X + 5, tag.Y + (TagHeight - size.Height) / 2);

            g.SmoothingMode = smoothing;
        }
    }
}
