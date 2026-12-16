using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using GMap.NET;

namespace MissionPlanner.Utilities
{
    /// <summary>
    /// What there is to work out of a polygon on the map, its corners in order and not closed: its size, one around it or
    /// in it, and whether a click is on it. And the .poly files they are kept in.
    /// </summary>
    public static class MapPolygons
    {
        // what a file with several has before each; one that doesn't know of it reads a comment
        private const string Separator = "#polygon";

        /// <summary>The area in square meters.</summary>
        public static double Area(IList<PointLatLng> corners)
        {
            var points = ToUtm(corners, out _);
            double twice = 0;
            for (int i = 0; i < points.Count; i++)
            {
                var a = points[i];
                var b = points[(i + 1) % points.Count];
                twice += a[0] * b[1] - a[1] * b[0];
            }

            return Math.Abs(twice) / 2;
        }

        /// <summary>The length of all its sides in meters.</summary>
        public static double Perimeter(IList<PointLatLng> corners)
        {
            double meters = 0;
            for (int i = 0; i < corners.Count; i++)
                meters += new PointLatLngAlt(corners[i]).GetDistance(new PointLatLngAlt(corners[(i + 1) % corners.Count]));
            return meters;
        }

        /// <summary>
        /// The polygon with its sides moved out by so many meters, or in where negative: more than one where that takes it
        /// apart, and none where nothing is left of it.
        /// </summary>
        public static List<List<PointLatLng>> Offset(IList<PointLatLng> corners, double meters)
        {
            var points = ToUtm(corners, out int zone);
            if (points.Count < 3)
                return new List<List<PointLatLng>>();

            // Clipper's are whole numbers: in millimeters, from a corner as it keeps them the more exact the smaller they are
            const double scale = 1000;
            double x0 = points[0][0], y0 = points[0][1];
            var path = points.Select(a => new ClipperLib.IntPoint((a[0] - x0) * scale, (a[1] - y0) * scale)).ToList();
            // out is out whichever way round it was drawn
            if (!ClipperLib.Clipper.Orientation(path))
                path.Reverse();

            var offset = new ClipperLib.ClipperOffset();
            offset.AddPath(path, ClipperLib.JoinType.jtMiter, ClipperLib.EndType.etClosedPolygon);
            var tree = new ClipperLib.PolyTree();
            offset.Execute(ref tree, meters * scale);
            return tree.Childs.Select(a => a.Contour
                    .Select(b => (PointLatLng) new utmpos(b.X / scale + x0, b.Y / scale + y0, zone).ToLLA()).ToList())
                .Where(a => a.Count >= 3).ToList();
        }

        /// <summary>Whether a point is on one of the sides, as they are drawn, or within so many pixels of one.</summary>
        public static bool IsOnOutline(IList<PointF> corners, PointF at, float reach)
        {
            for (int i = 0; i < corners.Count; i++)
            {
                var a = corners[i];
                var b = corners[(i + 1) % corners.Count];
                float dx = b.X - a.X, dy = b.Y - a.Y, length = dx * dx + dy * dy;
                float along = length <= 0 ? 0 : Math.Max(0, Math.Min(1, ((at.X - a.X) * dx + (at.Y - a.Y) * dy) / length));
                float x = a.X + along * dx - at.X, y = a.Y + along * dy - at.Y;
                if (x * x + y * y <= reach * reach)
                    return true;
            }

            return false;
        }

        /// <summary>An area as text: hectares and acres, then square meters and square feet.</summary>
        public static string AreaText(double squareMeters, CultureInfo culture = null)
        {
            culture = culture ?? CultureInfo.CurrentCulture;
            double hectares = squareMeters * 1e-4, acres = squareMeters * 0.000247105;
            return hectares.ToString(Digits(hectares), culture) + " ha (" + acres.ToString(Digits(acres), culture) + " acres)\n" +
                   squareMeters.ToString("N0", culture) + " m² (" + (squareMeters * 10.7639).ToString("N0", culture) + " ft²)";
        }

        private static string Digits(double value)
        {
            return value < 10 ? "0.00" : value < 100 ? "0.0" : "N0";
        }

        /// <summary>The lines of a .poly file: each corner's latitude and longitude, the first again at the end.</summary>
        public static IEnumerable<string> ToFile(IList<List<PointLatLng>> polygons, string header)
        {
            yield return header;
            foreach (var polygon in polygons)
            {
                // one alone as it always was
                if (polygons.Count > 1)
                    yield return Separator;
                foreach (var corner in polygon.Concat(polygon.Take(1)))
                    yield return corner.Lat.ToString("R", CultureInfo.InvariantCulture) + " " +
                                 corner.Lng.ToString("R", CultureInfo.InvariantCulture);
            }
        }

        /// <exception cref="FormatException">A line isn't two numbers.</exception>
        public static List<List<PointLatLng>> FromFile(IEnumerable<string> lines)
        {
            var polygons = new List<List<PointLatLng>> {new List<PointLatLng>()};
            foreach (var line in lines)
            {
                if (line.StartsWith("#"))
                {
                    if (line.Trim() == Separator)
                        polygons.Add(new List<PointLatLng>());
                    continue;
                }

                var items = line.Split(new[] {' ', '\t'}, StringSplitOptions.RemoveEmptyEntries);
                if (items.Length >= 2)
                    polygons[polygons.Count - 1].Add(new PointLatLng(double.Parse(items[0], CultureInfo.InvariantCulture),
                        double.Parse(items[1], CultureInfo.InvariantCulture)));
            }

            return polygons.Select(Open).Where(a => a.Count >= 3).ToList();
        }

        /// <summary>The corners without the first again at the end.</summary>
        public static List<PointLatLng> Open(IEnumerable<PointLatLng> corners)
        {
            var open = corners.ToList();
            while (open.Count > 1 && open[0] == open[open.Count - 1])
                open.RemoveAt(open.Count - 1);
            return open;
        }

        private static List<double[]> ToUtm(IList<PointLatLng> corners, out int zone)
        {
            var points = corners.Select(a => new PointLatLngAlt(a)).ToList();
            zone = points.Count == 0 ? 0 : points[0].GetUTMZone();
            return points.Count == 0 ? new List<double[]>() : PointLatLngAlt.ToUTM(zone, points);
        }
    }
}
