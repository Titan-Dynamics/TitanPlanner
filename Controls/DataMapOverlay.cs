using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// What the DATA screen draws over its 2D map, in the style of the map's round buttons (<see cref="MapButton"/>):
    /// the settings button in the top-left corner (the 3D map's) with the Follow button under it, beside it along the
    /// top the mission's progress while there is a mission (its waypoints on a track filled as far as the vehicle has
    /// come), the zoom down the whole right edge (+ and − in its rounded ends, the level under the +, and a slider
    /// between), and, when shown, the wind at the bottom left of the zoom (a disc with its speed, and a marker on the
    /// rim where it blows to). As the map's <see cref="myGMAP.OverlayPanel"/> it takes the mouse over its buttons and
    /// the zoom, so clicks and drags there don't reach the map.
    /// </summary>
    public sealed class DataMapOverlay : IMapPanel
    {
        private const int Margin = 8;
        private const int ZoomWidth = 36;
        private const int ZoomReadout = 18;
        private const int GearSize = 30;
        private const int WindSize = 56;
        private const int ProgressHeight = 22;

        // a calm wind has no direction to show
        private const double Calm = 0.5;
        // the wind's marker grows to its full size at this speed
        private const double WindFullScale = 10;

        private static readonly Font SmallFont = new Font("Segoe UI", 8.25f, FontStyle.Bold);
        private static readonly Font WindFont = new Font("Segoe UI", 11f, FontStyle.Bold);
        private static readonly Font UnitFont = new Font("Segoe UI", 7f);
        private static readonly Color Fill = MapButton.Glass;
        private static readonly Color Ring = Color.FromArgb(55, 255, 255, 255);
        private static readonly Color Text = Color.FromArgb(235, 236, 240, 245);
        private static readonly Color Faint = Color.FromArgb(70, 255, 255, 255);

        private enum Part
        {
            None,
            Settings,
            Follow,
            ZoomIn,
            ZoomOut,
            Track
        }

        private readonly myGMAP _map;
        private readonly DistanceBar _progress;
        private readonly HoverTip _tip;

        private Part _hover;
        private Part _pressed;
        private bool _dragging;

        // the gear, drawn at twice its size as the 3D map's is, for the accent it was drawn in
        private Bitmap _gear, _gearHover;
        private Color _gearAccent;

        // where things were last drawn, for the mouse
        private Rectangle _settings, _follow, _wind, _progressBounds;
        private Rectangle _zoom, _zoomIn, _zoomOut, _readout, _track;

        public DataMapOverlay(myGMAP map, DistanceBar progress)
        {
            _map = map;
            _progress = progress;
            _tip = new HoverTip(map);
        }

        /// <summary>Whether the map follows the vehicle, which lights the Follow button.</summary>
        public Func<bool> Following { get; set; }

        /// <summary>The Follow button was clicked.</summary>
        public event EventHandler FollowClicked;

        /// <summary>
        /// The wind: the direction it blows from in degrees (as <see cref="CurrentState.wind_dir"/>) and its speed in
        /// the planner's units.
        /// </summary>
        public Func<(double Direction, double Speed)> Wind { get; set; }

        /// <summary>Whether the wind is drawn (<see cref="Map2DSettings.ShowWind"/>).</summary>
        public Func<bool> ShowWind { get; set; }

        /// <summary>
        /// Whether the mission's progress is drawn while there is a mission (<see cref="Map2DSettings.ShowMissionProgress"/>).
        /// </summary>
        public Func<bool> ShowProgress { get; set; }

        /// <summary>Zooms the map to a level (animated), keeping the screen's zoom controls in step.</summary>
        public Action<double> ZoomTo { get; set; }

        /// <summary>The settings button was clicked.</summary>
        public event EventHandler SettingsClicked;

        public void Draw(Graphics g)
        {
            var smoothing = g.SmoothingMode;
            var text = g.TextRenderingHint;
            var interpolation = g.InterpolationMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            // grayscale: ClearType fringes on the translucent fills
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            try
            {
                Layout();
                DrawSettings(g);
                DrawFollow(g);
                DrawProgress(g);
                DrawWind(g);
                DrawZoom(g);
            }
            finally
            {
                g.SmoothingMode = smoothing;
                g.TextRenderingHint = text;
                g.InterpolationMode = interpolation;
            }
        }

        #region Layout

        private void Layout()
        {
            var size = _map.ClientSize;

            _settings = new Rectangle(Margin, Margin, GearSize, GearSize);
            _follow = Following != null
                ? new Rectangle(Margin, _settings.Bottom + Margin, GearSize, GearSize)
                : Rectangle.Empty;

            // the zoom down the whole right edge: + and − are its rounded ends, the level under the +
            _zoom = new Rectangle(size.Width - Margin - ZoomWidth, Margin, ZoomWidth,
                Math.Max(ZoomWidth * 2 + ZoomReadout + 24, size.Height - Margin * 2));
            _zoomIn = new Rectangle(_zoom.X, _zoom.Y, ZoomWidth, ZoomWidth);
            _readout = new Rectangle(_zoom.X, _zoomIn.Bottom - 4, ZoomWidth, ZoomReadout);
            _zoomOut = new Rectangle(_zoom.X, _zoom.Bottom - ZoomWidth, ZoomWidth, ZoomWidth);
            _track = Rectangle.FromLTRB(_zoom.X, _readout.Bottom + 10, _zoom.Right, _zoomOut.Top - 8);

            // the mission's progress along the top from the settings button to the zoom, level with the button's middle
            _progressBounds = Rectangle.FromLTRB(_settings.Right + Margin,
                _settings.Top + (GearSize - ProgressHeight) / 2, _zoom.Left - Margin,
                _settings.Top + (GearSize - ProgressHeight) / 2 + ProgressHeight);

            // the wind left of the zoom, their bottoms level
            bool wind = Wind != null && (ShowWind?.Invoke() ?? true);
            _wind = wind
                ? new Rectangle(_zoom.Left - Margin - WindSize, _zoom.Bottom - WindSize, WindSize, WindSize)
                : Rectangle.Empty;
        }

        #endregion

        #region Drawing

        private static void DrawText(Graphics g, string text, Font font, Color color, RectangleF r)
        {
            using (var brush = new SolidBrush(color))
            using (var format = new StringFormat
                   {
                       Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center,
                       FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.EllipsisCharacter
                   })
                g.DrawString(text, font, brush, r, format);
        }

        // the 3D map's settings button, the same bitmap drawn the same size
        private void DrawSettings(Graphics g)
        {
            var accent = MapButton.Accent;
            if (_gear == null || accent != _gearAccent)
            {
                _gear?.Dispose();
                _gearHover?.Dispose();
                _gear = MapButton.GearBitmap(GearSize * 2, false, accent);
                _gearHover = MapButton.GearBitmap(GearSize * 2, true, accent);
                _gearAccent = accent;
            }

            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(_hover == Part.Settings ? _gearHover : _gear, _settings);
        }

        /// <summary>
        /// The Follow button under the settings button: a disc with a locate mark (a ring, four ticks and a dot), filled in
        /// the accent while the map follows the vehicle.
        /// </summary>
        private void DrawFollow(Graphics g)
        {
            if (_follow.IsEmpty)
                return;

            bool hover = _hover == Part.Follow;
            var disc = new RectangleF(_follow.X + 0.5f, _follow.Y + 0.5f, _follow.Width - 1, _follow.Height - 1);
            Color icon;
            if (Following())
            {
                using (var fill = new SolidBrush(Color.FromArgb(hover ? 255 : 225, MapButton.Accent)))
                    g.FillEllipse(fill, disc);
                using (var ring = new Pen(Color.FromArgb(hover ? 220 : 110, 255, 255, 255), 1f))
                    g.DrawEllipse(ring, disc);
                icon = Color.White;
            }
            else
            {
                icon = MapButton.DrawDisc(g, disc, hover, MapButton.Accent, 1f);
            }

            float cx = disc.X + disc.Width / 2, cy = disc.Y + disc.Height / 2;
            using (var pen = new Pen(icon, 1.8f) {StartCap = LineCap.Round, EndCap = LineCap.Round})
            {
                g.DrawEllipse(pen, cx - 6, cy - 6, 12, 12);
                g.DrawLine(pen, cx, cy - 10.5f, cx, cy - 7.5f);
                g.DrawLine(pen, cx, cy + 7.5f, cx, cy + 10.5f);
                g.DrawLine(pen, cx - 10.5f, cy, cx - 7.5f, cy);
                g.DrawLine(pen, cx + 7.5f, cy, cx + 10.5f, cy);
            }

            using (var brush = new SolidBrush(icon))
                g.FillEllipse(brush, cx - 2.5f, cy - 2.5f, 5, 5);
        }

        /// <summary>
        /// The mission's progress: a track with a dot for each waypoint, filled in the accent as far as the vehicle has
        /// come and each waypoint passed filled too, and the vehicle on it. Only while there is a mission.
        /// </summary>
        private void DrawProgress(Graphics g)
        {
            if (_progress == null || !(ShowProgress?.Invoke() ?? true) || _progressBounds.Width < 60 ||
                !_progress.GetProgress(out var total, out var traveled, out var waypoints))
                return;

            var r = _progressBounds;
            var rect = new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1);
            using (var path = MapButton.RoundedRect(rect, r.Height / 2f))
            {
                using (var fill = new SolidBrush(Fill))
                    g.FillPath(fill, path);
                using (var ring = new Pen(Ring, 1f))
                    g.DrawPath(ring, path);
            }

            float left = r.X + 12, right = r.Right - 12, cy = r.Y + r.Height / 2f;
            float along = Math.Max(0, Math.Min(1, traveled / total));
            using (var faint = new Pen(Faint, 4f) {StartCap = LineCap.Round, EndCap = LineCap.Round})
                g.DrawLine(faint, left, cy, right, cy);
            if (along > 0)
            {
                using (var done = new Pen(MapButton.Accent, 4f) {StartCap = LineCap.Round, EndCap = LineCap.Round})
                    g.DrawLine(done, left, cy, left + (right - left) * along, cy);
            }

            foreach (var at in waypoints)
            {
                float x = left + (right - left) * Math.Max(0, Math.Min(1, at / total));
                bool passed = at <= traveled;
                var dot = new RectangleF(x - 3.5f, cy - 3.5f, 7, 7);
                using (var brush = new SolidBrush(passed ? MapButton.Accent : Color.FromArgb(40, 44, 50)))
                    g.FillEllipse(brush, dot);
                using (var pen = new Pen(passed ? Color.White : Color.FromArgb(200, 255, 255, 255), 1.2f))
                    g.DrawEllipse(pen, dot);
            }

            float vx = left + (right - left) * along;
            using (var glow = new SolidBrush(Color.FromArgb(90, MapButton.Accent)))
                g.FillEllipse(glow, vx - 7, cy - 7, 14, 14);
            using (var brush = new SolidBrush(Color.White))
                g.FillEllipse(brush, vx - 4, cy - 4, 8, 8);
        }

        /// <summary>
        /// The wind: a disc with the speed and its units in the middle, and, unless it's calm, a marker on the rim
        /// where it blows to (a dot where it comes from), turned with the map, larger the stronger it is.
        /// </summary>
        private void DrawWind(Graphics g)
        {
            if (_wind.IsEmpty)
                return;

            var (from, speed) = Wind();
            var disc = new RectangleF(_wind.X + 0.5f, _wind.Y + 0.5f, _wind.Width - 1, _wind.Height - 1);
            using (var fill = new SolidBrush(Fill))
                g.FillEllipse(fill, disc);
            using (var ring = new Pen(Ring, 1f))
                g.DrawEllipse(ring, disc);

            float cx = disc.X + disc.Width / 2, cy = disc.Y + disc.Height / 2, rim = disc.Width / 2 - 5;
            using (var inner = new Pen(Faint, 1f) {DashStyle = DashStyle.Dot})
                g.DrawEllipse(inner, cx - rim, cy - rim, rim * 2, rim * 2);

            if (IsReal(speed) && speed >= Calm && IsReal(from))
            {
                // screen angle of where it blows to: north up, turned with the map
                double to = (from + 180 - _map.Bearing) * Math.PI / 180;
                float dx = (float) Math.Sin(to), dy = (float) -Math.Cos(to);
                float size = 6 + 4 * (float) Math.Min(1, speed / WindFullScale);

                // the head on the rim, pointing out
                var tip = new PointF(cx + dx * (rim + 3), cy + dy * (rim + 3));
                var back = new PointF(cx + dx * (rim + 3 - size * 1.5f), cy + dy * (rim + 3 - size * 1.5f));
                var head = new[]
                {
                    tip,
                    new PointF(back.X - dy * size * 0.8f, back.Y + dx * size * 0.8f),
                    new PointF(back.X + dy * size * 0.8f, back.Y - dx * size * 0.8f)
                };
                using (var brush = new SolidBrush(MapButton.Accent))
                    g.FillPolygon(brush, head);

                // the tail where it comes from
                using (var brush = new SolidBrush(Color.FromArgb(160, MapButton.Accent)))
                    g.FillEllipse(brush, cx - dx * rim - 2.5f, cy - dy * rim - 2.5f, 5, 5);
            }

            var value = IsReal(speed) ? speed.ToString(speed < 10 ? "0.0" : "0", CultureInfo.CurrentCulture) : "-";
            DrawText(g, value, WindFont, Text, new RectangleF(disc.X, cy - 12, disc.Width, 18));
            var unit = string.IsNullOrEmpty(CurrentState.SpeedUnit) ? "m/s" : CurrentState.SpeedUnit;
            DrawText(g, unit, UnitFont, Color.FromArgb(180, Text), new RectangleF(disc.X, cy + 5, disc.Width, 12));
        }

        private static bool IsReal(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        private void DrawZoom(Graphics g)
        {
            var rect = new RectangleF(_zoom.X + 0.5f, _zoom.Y + 0.5f, _zoom.Width - 1, _zoom.Height - 1);
            using (var path = MapButton.RoundedRect(rect, ZoomWidth / 2f))
            {
                using (var fill = new SolidBrush(Fill))
                    g.FillPath(fill, path);
                using (var ring = new Pen(Ring, 1f))
                    g.DrawPath(ring, path);
            }

            // + and − in the pill's rounded ends, a disc of the same round behind the one the pointer is on
            DrawZoomButton(g, _zoomIn, true, _hover == Part.ZoomIn);
            DrawZoomButton(g, _zoomOut, false, _hover == Part.ZoomOut);

            double min = _map.MinZoom, max = Math.Max(min + 1, _map.MaxZoom);
            double zoom = Math.Max(min, Math.Min(max, _map.ZoomTarget));
            DrawText(g, zoom.ToString("0.0", CultureInfo.CurrentCulture), SmallFont, Text, _readout);

            // the slider: the level filled from the bottom to the knob
            if (_track.Height <= 0)
                return;
            float cx = _track.X + _track.Width / 2f;
            float knobY = _track.Bottom - (float) ((zoom - min) / (max - min)) * _track.Height;
            using (var faint = new Pen(Faint, 4f) {StartCap = LineCap.Round, EndCap = LineCap.Round})
                g.DrawLine(faint, cx, _track.Top, cx, _track.Bottom);
            using (var fill = new Pen(MapButton.Accent, 4f) {StartCap = LineCap.Round, EndCap = LineCap.Round})
                g.DrawLine(fill, cx, knobY, cx, _track.Bottom);

            bool active = _hover == Part.Track || _dragging;
            float knob = active ? 16 : 13;
            using (var brush = new SolidBrush(Color.White))
                g.FillEllipse(brush, cx - knob / 2, knobY - knob / 2, knob, knob);
            using (var ring = new Pen(MapButton.Accent, 2f))
                g.DrawEllipse(ring, cx - knob / 2, knobY - knob / 2, knob, knob);
        }

        // a button in a rounded end of the zoom: its disc is the end's own round, inside the pill's ring
        private static void DrawZoomButton(Graphics g, Rectangle r, bool plus, bool hover)
        {
            float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
            if (hover)
            {
                using (var disc = new SolidBrush(Color.FromArgb(70, MapButton.Accent)))
                    g.FillEllipse(disc, r.X + 1.5f, r.Y + 1.5f, r.Width - 3, r.Height - 3);
            }

            using (var pen = new Pen(hover ? MapButton.Accent : Text, 2f)
                   {StartCap = LineCap.Round, EndCap = LineCap.Round})
            {
                g.DrawLine(pen, cx - 6, cy, cx + 6, cy);
                if (plus)
                    g.DrawLine(pen, cx, cy - 6, cx, cy + 6);
            }
        }

        #endregion

        #region Mouse

        private Part PartAt(Point p)
        {
            if (InCircle(_settings, p))
                return Part.Settings;
            if (!_follow.IsEmpty && InCircle(_follow, p))
                return Part.Follow;
            if (_zoomIn.Contains(p))
                return Part.ZoomIn;
            if (_zoomOut.Contains(p))
                return Part.ZoomOut;
            if (Rectangle.Inflate(_track, 0, 8).Contains(p) && _zoom.Contains(p))
                return Part.Track;
            return Part.None;
        }

        private static bool InCircle(Rectangle r, Point p)
        {
            float dx = p.X - (r.X + r.Width / 2f), dy = p.Y - (r.Y + r.Height / 2f);
            float radius = r.Width / 2f + 2;
            return dx * dx + dy * dy <= radius * radius;
        }

        public bool HitTest(Point location)
        {
            return PartAt(location) != Part.None || _zoom.Contains(location);
        }

        public void OnMouseMove(MouseEventArgs e)
        {
            if (_dragging)
            {
                ZoomAt(e.Y);
                return;
            }

            SetHover(PartAt(e.Location));
        }

        public void OnMouseDown(MouseEventArgs e)
        {
            _tip.Hide();

            if (e.Button != MouseButtons.Left)
                return;

            _pressed = PartAt(e.Location);
            if (_pressed == Part.Track)
            {
                _dragging = true;
                ZoomAt(e.Y);
            }

            Repaint();
        }

        public void OnMouseUp(MouseEventArgs e)
        {
            var pressed = _pressed;
            _pressed = Part.None;
            if (_dragging)
            {
                _dragging = false;
                SetHover(PartAt(e.Location));
                Repaint();
                return;
            }

            if (e.Button != MouseButtons.Left || pressed == Part.None || PartAt(e.Location) != pressed)
                return;

            switch (pressed)
            {
                case Part.Settings:
                    SetHover(Part.None);
                    SettingsClicked?.Invoke(this, EventArgs.Empty);
                    break;
                case Part.Follow:
                    FollowClicked?.Invoke(this, EventArgs.Empty);
                    break;
                case Part.ZoomIn:
                    Zoom(Math.Floor(_map.ZoomTarget + 1e-6) + 1);
                    break;
                case Part.ZoomOut:
                    Zoom(Math.Ceiling(_map.ZoomTarget - 1e-6) - 1);
                    break;
            }

            Repaint();
        }

        public void OnMouseWheel(MouseEventArgs e)
        {
            // over the zoom it zooms, as over the map; over the settings button it does nothing
            if (_zoom.Contains(e.Location))
                Zoom(_map.ZoomTarget + e.Delta / 120.0);
        }

        public void OnMouseLeave()
        {
            if (!_dragging)
                SetHover(Part.None);
        }

        // the level for a point on the slider
        private void ZoomAt(int y)
        {
            if (_track.Height <= 0)
                return;

            double min = _map.MinZoom, max = Math.Max(min + 1, _map.MaxZoom);
            double along = (_track.Bottom - y) / (double) _track.Height;
            Zoom(min + Math.Max(0, Math.Min(1, along)) * (max - min));
        }

        private void Zoom(double level)
        {
            level = Math.Max(_map.MinZoom, Math.Min(_map.MaxZoom, level));
            if (ZoomTo != null)
                ZoomTo(level);
            else
                _map.AnimateZoom(level);
            Repaint();
        }

        private void SetHover(Part part)
        {
            _map.Cursor = part == Part.None ? Cursors.Default : Cursors.Hand;
            if (part == _hover)
                return;
            _hover = part;
            ShowTip(part);
            Repaint();
        }

        // what the buttons do, once the pointer rests on them
        private void ShowTip(Part part)
        {
            switch (part)
            {
                case Part.Settings:
                    _tip.Set("2D map settings", _settings);
                    break;
                case Part.Follow:
                    _tip.Set(Following()
                        ? "Following the vehicle. Drag the map to look around."
                        : "Follow the vehicle", _follow);
                    break;
                default:
                    _tip.Set(null, Rectangle.Empty);
                    break;
            }
        }

        // straight away, not through the map's throttled Invalidate
        private void Repaint()
        {
            ((Control) _map).Invalidate();
        }

        #endregion
    }
}
