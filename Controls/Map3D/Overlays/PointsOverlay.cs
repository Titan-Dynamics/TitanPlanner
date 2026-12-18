using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using MissionPlanner.Maps;
using MissionPlanner.Utilities;
using OpenTK;
using OpenTK.Graphics.ES20;

namespace MissionPlanner.Controls.Scene3D
{
    /// <summary>
    /// The POIs, standing on the ground, and the vehicle's rally points, at their altitudes, in the pictures the 2D maps
    /// draw them with: square to the camera, however it looks down on them, and fading near the vehicle as the waypoints do.
    /// Under the pointer, one says what it is, as on the 2D maps.
    /// </summary>
    public sealed class PointsOverlay : IDisposable
    {
        /// <summary>Where one was drawn on the screen, and what it says under the pointer.</summary>
        public struct ScreenPoint
        {
            public float X, Y, Radius;
            public string Text;
        }

        /// <summary>Where each was drawn last frame, the nearest last.</summary>
        public readonly List<ScreenPoint> ScreenPositions = new List<ScreenPoint>();

        // the pictures at this many times the 2D map's size, and how large they are against the waypoints' Marker Size
        const int PictureScale = 4;
        const double PoiSize = 0.45, RallySize = 0.55;

        readonly QuadRenderer _quads = new QuadRenderer();
        // a POI's picture by its color
        readonly Dictionary<int, int> _poiTextures = new Dictionary<int, int>();
        readonly EventHandler _poisChanged;
        int _rallyTexture;

        // taken as the POIs change, on the thread that changes them
        volatile List<(PointLatLngAlt Point, Color Color)> _pois = new List<(PointLatLngAlt Point, Color Color)>();

        public PointsOverlay()
        {
            _poisChanged = (s, e) => _pois = POI.Snapshot();
            POI.POIModified += _poisChanged;
        }

        /// <param name="vehicleX">Where the vehicle is drawn, or the view's center without one: they fade near it.</param>
        /// <param name="vehicleZ">Its height, or NaN without one, for which they fade by how far they are across.</param>
        public void Draw(MissionOverlay mission, WorldFrame frame, double vehicleX, double vehicleY, double vehicleZ,
            double cameraX, double cameraY, double markerHalfSize, int viewportWidth, int viewportHeight,
            ref Matrix4 projection, ref Matrix4 view)
        {
            ScreenPositions.Clear();
            var points = new List<(double X, double Y, double Z, double Half, int Texture, string Text)>();

            foreach (var (point, color) in _pois)
            {
                double ground = mission.GroundAt(point.Lat, point.Lng);
                // where it stands, once that is known
                if (double.IsNaN(ground))
                    continue;
                double x, y, half = markerHalfSize * PoiSize;
                frame.ToLocal(point.Lat, point.Lng, out x, out y);
                points.Add((x, y, ground + half, half, PoiTexture(color), point.Tag));
            }

            try
            {
                foreach (var rally in MainV2.comPort.MAV.rallypoints.Values)
                {
                    if (rally.x == 0 && rally.y == 0)
                        continue;
                    double lat = rally.x / 1e7, lng = rally.y / 1e7, x, y;
                    frame.ToLocal(lat, lng, out x, out y);
                    points.Add((x, y, mission.AltitudeAt(lat, lng, rally.z, (MAVLink.MAV_FRAME)rally.frame),
                        markerHalfSize * RallySize, RallyTexture(), "Rally Point\nAlt: " + (int)(rally.z * CurrentState.multiplieralt)));
                }
            }
            catch
            {
                // changed as it was read
            }

            if (points.Count == 0)
                return;

            // the camera's right and up, from its view (looking along -Z with Z up in the world)
            var right = new Vector3d(view.M11, view.M21, view.M31);
            var up = new Vector3d(view.M12, view.M22, view.M32);
            var viewProjection = view * projection;

            _quads.Begin();
            // far to near, so the nearer blend over the farther
            foreach (var p in points.OrderByDescending(a => (a.X - cameraX) * (a.X - cameraX) + (a.Y - cameraY) * (a.Y - cameraY)))
            {
                double across = Math.Sqrt((p.X - vehicleX) * (p.X - vehicleX) + (p.Y - vehicleY) * (p.Y - vehicleY));
                float opacity = MissionOverlay.MarkerOpacity(double.IsNaN(vehicleZ)
                    ? across
                    : Math.Sqrt(across * across + (p.Z - vehicleZ) * (p.Z - vehicleZ)));
                if (opacity <= 0)
                    continue;

                var centre = new Vector3d(p.X, p.Y, p.Z);
                Vector3d side = right * p.Half, upward = up * p.Half;
                _quads.Add(p.Texture, centre - side + upward, centre + side + upward, centre - side - upward,
                    centre + side - upward, opacity: opacity);

                // where it is on the screen, and how large: the projection's scale over its distance along the view
                var clip = Vector4.Transform(new Vector4((float)p.X, (float)p.Y, (float)p.Z, 1), viewProjection);
                if (clip.W > 0 && !string.IsNullOrEmpty(p.Text))
                    ScreenPositions.Add(new ScreenPoint
                    {
                        X = (clip.X / clip.W + 1) * 0.5f * viewportWidth,
                        Y = (1 - clip.Y / clip.W) * 0.5f * viewportHeight,
                        Radius = Math.Max(8, (float)(p.Half * projection.M22 / clip.W * viewportHeight / 2)),
                        Text = p.Text
                    });
            }

            GL.Enable(EnableCap.Blend);
            GL.BlendFunc(BlendingFactorSrc.SrcAlpha, BlendingFactorDest.OneMinusSrcAlpha);
            GL.Disable(EnableCap.CullFace);
            GL.Enable(EnableCap.DepthTest);
            GL.DepthMask(false);
            _quads.Draw(ref projection, ref view);
            GL.DepthMask(true);
            GL.Disable(EnableCap.Blend);
        }

        /// <summary>What the one under a screen point says, the nearest first, or null for none.</summary>
        public string HitTest(int x, int y)
        {
            for (int i = ScreenPositions.Count - 1; i >= 0; i--)
            {
                var p = ScreenPositions[i];
                float dx = x - p.X, dy = y - p.Y;
                if (dx * dx + dy * dy <= p.Radius * p.Radius)
                    return p.Text;
            }

            return null;
        }

        int PoiTexture(Color color)
        {
            int texture;
            if (!_poiTextures.TryGetValue(color.ToArgb(), out texture))
            {
                using (var picture = GMapMarkerPOI.Picture(color, PictureScale))
                    texture = GLTextures.CreateFromImage(picture, true);
                _poiTextures[color.ToArgb()] = texture;
            }

            return texture;
        }

        int RallyTexture()
        {
            // the map's own picture, which it keeps
            if (_rallyTexture == 0)
                _rallyTexture = GLTextures.CreateFromImage(GMapMarkerRallyPt.Picture(PictureScale), true);
            return _rallyTexture;
        }

        public void Dispose()
        {
            POI.POIModified -= _poisChanged;
            foreach (var key in _poiTextures.Keys.ToList())
            {
                int texture = _poiTextures[key];
                GLTextures.Delete(ref texture);
            }

            _poiTextures.Clear();
            GLTextures.Delete(ref _rallyTexture);
            _quads.Dispose();
        }
    }
}
