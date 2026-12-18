using System;
using System.Collections.Generic;
using System.Linq;
using MissionPlanner.Utilities;
using OpenTK;
using OpenTK.Graphics.ES20;

namespace MissionPlanner.Controls.Scene3D
{
    /// <summary>
    /// The vehicle's fence exclusions, its polygons and circles, as walls: red at the foot, fading out as they rise. Each
    /// stands on a level 5 m under the lowest ground along it, so it comes out of the terrain all the way round, and goes up
    /// to twice the vehicle's height over that ground, or 200 m, whichever is more. The vehicle stays out of them at any
    /// height, so the walls are only to see where they are. Drawn among the terrain, which hides them behind hills.
    /// </summary>
    public sealed class FenceOverlay
    {
        // under the lowest ground, the least height, and where a wall is half as strong as at its foot
        const double Under = 5;
        const double LeastHeight = 200;
        const double Middle = 0.3;

        // a side is sampled for its ground this often, at most this many times; a circle has this many sides
        const double Spacing = 30;
        const int MaxSteps = 200;
        const int CircleSides = 72;

        const float Red = 0.92f, Green = 0.16f, Blue = 0.16f;
        const float FootAlpha = 0.6f, MiddleAlpha = 0.28f;

        /// <summary>A wall's outline, closed, and the lowest ground along it.</summary>
        sealed class Wall
        {
            public readonly List<(double X, double Y)> Points = new List<(double X, double Y)>();
            public double Lowest = double.MaxValue;
        }

        readonly List<Wall> _shapes = new List<Wall>();
        readonly VertexList _walls = new VertexList();
        int _hash;
        int _frameVersion = -1;
        bool _needsTerrain;
        DateTime _built;
        // the height the walls were made with, and whether they are to be made again
        double _madeHeight = double.NaN;
        bool _stale;

        /// <param name="ground">The ground where its own isn't known yet: under the view.</param>
        /// <param name="vehicleZ">The vehicle's height above sea level, or NaN without one.</param>
        public void Draw(LineRenderer lines, WorldFrame frame, double ground, double vehicleZ, ref Matrix4 projection,
            ref Matrix4 view)
        {
            List<MAVLink.mavlink_mission_item_int_t> items;
            try
            {
                items = MainV2.comPort?.MAV?.fencepoints?.Values.OrderBy(a => a.seq).ToList();
            }
            catch
            {
                return;
            }

            if (items == null)
                return;

            int hash = Hash(items);
            // again where the ground has come in since, every second
            bool retry = _needsTerrain && DateTime.Now - _built > TimeSpan.FromSeconds(1);
            if (hash != _hash || _frameVersion != frame.Version || retry)
            {
                Build(items, frame, ground);
                _hash = hash;
                _frameVersion = frame.Version;
                _built = DateTime.Now;
                _stale = true;
            }

            if (_shapes.Count == 0)
                return;

            // made again as the vehicle climbs or descends by a meter
            var lowest = _shapes.Min(a => a.Lowest);
            double height = Math.Max(LeastHeight, double.IsNaN(vehicleZ) ? 0 : 2 * (vehicleZ - lowest));
            if (_stale || double.IsNaN(_madeHeight) || Math.Abs(height - _madeHeight) >= 1)
            {
                Make(height);
                _madeHeight = height;
                _stale = false;
            }

            GL.Enable(EnableCap.Blend);
            GL.BlendFunc(BlendingFactorSrc.SrcAlpha, BlendingFactorDest.OneMinusSrcAlpha);
            GL.Disable(EnableCap.CullFace);
            GL.Enable(EnableCap.DepthTest);
            // seen through each other, and what is behind them through them
            GL.DepthMask(false);
            lines.Draw(_walls, PrimitiveType.Triangles, 1, ref projection, ref view);
            GL.DepthMask(true);
            GL.Disable(EnableCap.Blend);
        }

        static int Hash(List<MAVLink.mavlink_mission_item_int_t> items)
        {
            unchecked
            {
                int hash = 17;
                foreach (var item in items)
                {
                    hash = hash * 31 + item.seq.GetHashCode();
                    hash = hash * 31 + item.command.GetHashCode();
                    hash = hash * 31 + item.x.GetHashCode();
                    hash = hash * 31 + item.y.GetHashCode();
                    hash = hash * 31 + item.param1.GetHashCode();
                }

                return hash;
            }
        }

        // the outlines, and the ground along them
        void Build(List<MAVLink.mavlink_mission_item_int_t> items, WorldFrame frame, double fallback)
        {
            _shapes.Clear();
            _needsTerrain = false;

            // a polygon's corners come one item each, the first saying how many there are
            var corners = new List<PointLatLngAlt>();
            int count = 0;
            foreach (var item in items)
            {
                if (item.command == (ushort)MAVLink.MAV_CMD.FENCE_POLYGON_VERTEX_EXCLUSION)
                {
                    if (corners.Count == 0)
                        count = (int)item.param1;
                    corners.Add(new PointLatLngAlt(item.x / 1e7, item.y / 1e7));
                    if (corners.Count >= count)
                    {
                        if (corners.Count >= 3)
                            _shapes.Add(Outline(corners, frame, fallback));
                        corners.Clear();
                    }

                    continue;
                }

                corners.Clear();
                if (item.command == (ushort)MAVLink.MAV_CMD.FENCE_CIRCLE_EXCLUSION && item.param1 > 0)
                {
                    var centre = new PointLatLngAlt(item.x / 1e7, item.y / 1e7);
                    var circle = Enumerable.Range(0, CircleSides)
                        .Select(i => centre.newpos(360.0 * i / CircleSides, item.param1)).ToList();
                    _shapes.Add(Outline(circle, frame, fallback));
                }
            }
        }

        // a closed outline through its corners, and the lowest ground along its sides
        Wall Outline(List<PointLatLngAlt> corners, WorldFrame frame, double fallback)
        {
            var wall = new Wall();
            for (int i = 0; i < corners.Count; i++)
            {
                var from = corners[i];
                var to = corners[(i + 1) % corners.Count];
                double fromX, fromY, toX, toY;
                frame.ToLocal(from.Lat, from.Lng, out fromX, out fromY);
                frame.ToLocal(to.Lat, to.Lng, out toX, out toY);
                wall.Points.Add((fromX, fromY));

                double length = Math.Sqrt((toX - fromX) * (toX - fromX) + (toY - fromY) * (toY - fromY));
                int steps = (int)Math.Max(1, Math.Min(MaxSteps, Math.Ceiling(length / Spacing)));
                for (int k = 0; k < steps; k++)
                {
                    double t = (double)k / steps;
                    wall.Lowest = Math.Min(wall.Lowest,
                        Ground(from.Lat + (to.Lat - from.Lat) * t, from.Lng + (to.Lng - from.Lng) * t, fallback));
                }
            }

            return wall;
        }

        // the walls, from each one's level to the height, fading out as they rise
        void Make(double height)
        {
            _walls.Clear();
            foreach (var wall in _shapes)
            {
                double foot = wall.Lowest - Under, middle = wall.Lowest + Middle * height, top = wall.Lowest + height;
                for (int i = 0; i < wall.Points.Count; i++)
                {
                    var a = wall.Points[i];
                    var b = wall.Points[(i + 1) % wall.Points.Count];
                    Band(a, b, foot, middle, FootAlpha, MiddleAlpha);
                    Band(a, b, middle, top, MiddleAlpha, 0);
                }
            }
        }

        // two triangles between two heights, from one corner to the next
        void Band((double X, double Y) a, (double X, double Y) b, double low, double high, float lowAlpha, float highAlpha)
        {
            _walls.AddColored(a.X, a.Y, low, Red, Green, Blue, lowAlpha);
            _walls.AddColored(b.X, b.Y, low, Red, Green, Blue, lowAlpha);
            _walls.AddColored(a.X, a.Y, high, Red, Green, Blue, highAlpha);

            _walls.AddColored(a.X, a.Y, high, Red, Green, Blue, highAlpha);
            _walls.AddColored(b.X, b.Y, low, Red, Green, Blue, lowAlpha);
            _walls.AddColored(b.X, b.Y, high, Red, Green, Blue, highAlpha);
        }

        double Ground(double lat, double lng, double fallback)
        {
            double ground;
            if (srtm.TryGetLoadedAltitude(lat, lng, out ground))
                return ground;
            _needsTerrain = true;
            return fallback;
        }
    }
}
