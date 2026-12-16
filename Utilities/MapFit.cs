using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using GMap.NET;

namespace MissionPlanner.Utilities
{
    /// <summary>
    /// Where a 2D map has to be, and how far in, for points to fill a part of it: the part that isn't under something drawn
    /// over it, where the map's own zoom to fit uses all of it, at whole levels.
    /// </summary>
    public static class MapFit
    {
        /// <summary>
        /// The zoom and the map's center that fit the points in <paramref name="area"/>, as large as they go.
        /// </summary>
        /// <param name="map">The map's size.</param>
        /// <param name="area">The part of it to fit them in, in its pixels.</param>
        /// <param name="bearing">What is up on the map, in degrees.</param>
        /// <param name="most">The closest to zoom in, as to a point or a few close together.</param>
        /// <returns>False without points, or room for them.</returns>
        public static bool Fit(PureProjection projection, IReadOnlyCollection<PointLatLng> points, Size map, Rectangle area,
            double bearing, double least, double most, out double zoom, out PointLatLng center)
        {
            zoom = least;
            center = PointLatLng.Empty;
            if (points.Count == 0 || area.Width < 1 || area.Height < 1)
                return false;

            // the closest whole level they fit at, measured there, as the pixels of one far from it are too coarse
            int level = (int) Math.Ceiling(least);
            var box = BoundsOf(projection, points, level, bearing);
            for (int next = level + 1; next <= most; next++)
            {
                var closer = BoundsOf(projection, points, next, bearing);
                if (closer.Width > area.Width || closer.Height > area.Height)
                    break;
                level = next;
                box = closer;
            }

            // and the part of a level more (or less, where they don't fit at the least) that fills the area
            double scale = Math.Min(area.Width / Math.Max(1, box.Width), area.Height / Math.Max(1, box.Height));
            // down to a tenth, as the zoom shows it
            zoom = Math.Max(least, Math.Min(most, Math.Floor((level + Math.Log(scale, 2)) * 10 + 1e-6) / 10));

            center = CenterFor(projection, new PointD(box.X + box.Width / 2, box.Y + box.Height / 2), level, zoom, map, area, bearing);
            return true;
        }

        /// <summary>The map's center that has a point in the middle of <paramref name="area"/>.</summary>
        public static PointLatLng CenterOn(PureProjection projection, PointLatLng point, double zoom, Size map, Rectangle area,
            double bearing)
        {
            int level = (int) zoom;
            var box = BoundsOf(projection, new[] {point}, level, bearing);
            return CenterFor(projection, new PointD(box.X, box.Y), level, zoom, map, area, bearing);
        }

        /// <summary>Where a point is on a map at that center and zoom, in its pixels.</summary>
        public static PointF OnMap(PureProjection projection, PointLatLng point, PointLatLng center, double zoom, Size map,
            double bearing)
        {
            int level = (int) zoom;
            double scale = Math.Pow(2, zoom - level);
            var p = Turn(projection.FromLatLngToPixel(point, level), bearing);
            var c = Turn(projection.FromLatLngToPixel(center, level), bearing);
            return new PointF((float) (map.Width / 2.0 + (p.X - c.X) * scale), (float) (map.Height / 2.0 + (p.Y - c.Y) * scale));
        }

        private struct PointD
        {
            public readonly double X, Y;

            public PointD(double x, double y)
            {
                X = x;
                Y = y;
            }
        }

        private struct Box
        {
            public double X, Y, Width, Height;
        }

        // `at` is the point to have in the middle of the area, in the level's pixels, turned with the map
        private static PointLatLng CenterFor(PureProjection projection, PointD at, int level, double zoom, Size map, Rectangle area,
            double bearing)
        {
            double scale = Math.Pow(2, zoom - level);
            double x = at.X + (map.Width / 2.0 - (area.X + area.Width / 2.0)) / scale;
            double y = at.Y + (map.Height / 2.0 - (area.Y + area.Height / 2.0)) / scale;
            var pixel = Turn(x, y, -bearing);
            return projection.FromPixelToLatLng(new GPoint((long) Math.Round(pixel.X), (long) Math.Round(pixel.Y)), level);
        }

        private static Box BoundsOf(PureProjection projection, IEnumerable<PointLatLng> points, int level, double bearing)
        {
            var pixels = points.Select(a => Turn(projection.FromLatLngToPixel(a, level), bearing)).ToList();
            double left = pixels.Min(a => a.X), top = pixels.Min(a => a.Y);
            return new Box {X = left, Y = top, Width = pixels.Max(a => a.X) - left, Height = pixels.Max(a => a.Y) - top};
        }

        private static PointD Turn(GPoint pixel, double bearing)
        {
            return Turn(pixel.X, pixel.Y, bearing);
        }

        // the map turned so that the bearing is up
        private static PointD Turn(double x, double y, double bearing)
        {
            double a = bearing * Math.PI / 180, cos = Math.Cos(a), sin = Math.Sin(a);
            return new PointD(x * cos + y * sin, y * cos - x * sin);
        }
    }
}
