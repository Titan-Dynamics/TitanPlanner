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
    /// come), the zoom down the whole right edge (<see cref="MapZoom"/>), when shown the wind at the bottom left of the zoom (a disc with its speed, and a marker on the rim
    /// where it blows to), and the vehicle's position in the bottom-left corner (<see cref="Readout"/>). As the map's
    /// panels (<see cref="MapPanels"/>) it and its zoom take the mouse over the buttons, the zoom and the position, so
    /// clicks and drags there don't reach the map.
    /// </summary>
    public sealed class DataMapOverlay : IMapPanel, IMapPanelCursor
    {
        private const int Margin = 8;
        private const int GearSize = 30;
        private const int WindSize = 56;
        private const int ProgressHeight = 22;
        private const int ReadoutHeight = 24;
        private const int ReadoutPadding = 10;
        private const int ReadoutGap = 8;

        /// <summary>How far up from the map's bottom the position reaches, for the scale bar to sit over it.</summary>
        public const int ReadoutSpace = Margin + ReadoutHeight;

        // a calm wind has no direction to show
        private const double Calm = 0.5;
        // the wind's marker grows to its full size at this speed
        private const double WindFullScale = 10;

        private static readonly Font WindFont = new Font("Segoe UI", 11f, FontStyle.Bold);
        private static readonly Font UnitFont = new Font("Segoe UI", 7f);
        // measured and drawn alike, without GDI+'s padding, so the position's parts sit where they were measured
        private static readonly StringFormat Typographic = StringFormat.GenericTypographic;
        private static readonly Color Fill = MapButton.Glass;
        private static readonly Color Ring = MapButton.Ring;
        private static readonly Color Text = MapButton.Text;
        private static readonly Color Faint = MapButton.Faint;

        private enum Part
        {
            None,
            Settings,
            Follow,
            Readout
        }

        private readonly myGMAP _map;
        private readonly DistanceBar _progress;
        private readonly HoverTip _tip;

        private Part _hover;
        private Part _pressed;

        // the gear, drawn at twice its size as the 3D map's is, for the accent it was drawn in
        private Bitmap _gear, _gearHover;
        private Color _gearAccent;

        // where things were last drawn, for the mouse
        private Rectangle _settings, _follow, _position, _wind, _progressBounds;
        private Rectangle _zoom;

        public DataMapOverlay(myGMAP map, DistanceBar progress)
        {
            _map = map;
            _progress = progress;
            _tip = new HoverTip(map);
            Zoom = new MapZoom(map);
        }

        /// <summary>The zoom, drawn with the rest; the mouse comes to it on its own.</summary>
        public MapZoom Zoom { get; }

        /// <summary>Whether the map follows the vehicle, which lights the Follow button.</summary>
        public Func<bool> Following { get; set; }

        /// <summary>The Follow button was clicked.</summary>
        public event EventHandler FollowClicked;

        /// <summary>
        /// The vehicle's position for the bottom-left corner: a tag in the accent (the coordinate system), the text (the
        /// position in it) and a note faded after it (the height above home), any of them null to leave out.
        /// </summary>
        public Func<(string Tag, string Text, string Note)> Readout { get; set; }

        /// <summary>The position's tooltip.</summary>
        public string ReadoutToolTip { get; set; }

        /// <summary>The position was clicked.</summary>
        public event EventHandler ReadoutClicked;

        /// <summary>The position was right-clicked.</summary>
        public event EventHandler ReadoutRightClicked;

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
                Zoom.Draw(g);
                DrawReadout(g);
                DrawAttribution(g);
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

            // the zoom down the whole right edge
            Zoom.Bounds = new Rectangle(size.Width - Margin - MapZoom.Width, Margin, MapZoom.Width, size.Height - Margin * 2);
            _zoom = Zoom.Bounds;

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
            var icon = MapButton.DrawDisc(g, _follow, hover, Following());

            float cx = _follow.X + _follow.Width / 2f, cy = _follow.Y + _follow.Height / 2f;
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
        /// The vehicle's position in the bottom-left corner: a rounded panel with the coordinate system in the accent, the
        /// position in it and the height faded after it, darker with an accent ring under the pointer. Without the height
        /// when it doesn't fit beside the wind and the zoom, and not at all when the position doesn't.
        /// </summary>
        private void DrawReadout(Graphics g)
        {
            _position = Rectangle.Empty;
            if (Readout == null)
                return;

            var size = _map.ClientSize;
            int left = Margin, top = size.Height - Margin - ReadoutHeight;
            int right = (_wind.IsEmpty ? _zoom.Left : _wind.Left) - Margin;
            if (right - left < 90 || top < _follow.Bottom + Margin)
                return;

            var (tag, text, note) = Readout();
            var parts = new[] {tag, text, Translations.Of(note)};
            var fonts = new[] {MapButton.BoldFont, MapButton.TextFont, MapButton.TextFont};
            var widths = new float[3];
            for (int i = 0; i < 3; i++)
                widths[i] = string.IsNullOrEmpty(parts[i]) ? 0 : g.MeasureString(parts[i], fonts[i], PointF.Empty, Typographic).Width;

            Func<float> width = () =>
            {
                float total = ReadoutPadding * 2;
                int count = 0;
                foreach (var w in widths)
                {
                    if (w <= 0)
                        continue;
                    total += w;
                    count++;
                }

                return count == 0 ? 0 : total + ReadoutGap * (count - 1);
            };

            // the height left out first, then the whole when it still doesn't fit
            if (width() > right - left)
                widths[2] = 0;
            if (width() <= 0 || width() > right - left)
                return;

            _position = new Rectangle(left, top, (int) Math.Ceiling(width()), ReadoutHeight);
            bool hover = _hover == Part.Readout;
            MapButton.DrawPanel(g, _position, ReadoutHeight / 2f, hover);

            var colors = new[] {MapButton.Accent, Text, Color.FromArgb(180, Text)};
            float x = _position.X + ReadoutPadding;
            for (int i = 0; i < 3; i++)
            {
                if (widths[i] <= 0)
                    continue;
                using (var brush = new SolidBrush(colors[i]))
                    g.DrawString(parts[i], fonts[i], brush, x, _position.Y + (ReadoutHeight - fonts[i].GetHeight(g)) / 2f,
                        Typographic);
                x += widths[i] + ReadoutGap;
            }
        }

        /// <summary>
        /// The imagery's attribution at the bottom, against the wind (or the zoom) and clear of the position.
        /// </summary>
        private void DrawAttribution(Graphics g)
        {
            int left = _position.IsEmpty ? Margin : _position.Right + Margin;
            int right = (_wind.IsEmpty ? _zoom.Left : _wind.Left) - Margin;
            MapButton.DrawAttribution(g, _map.MapProvider?.Copyright,
                RectangleF.FromLTRB(left, Margin, right, _map.ClientSize.Height - Margin));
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
            MapButton.DrawPanel(g, r, r.Height / 2f, false);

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
            MapButton.DrawText(g, value, WindFont, Text, new RectangleF(disc.X, cy - 12, disc.Width, 18));
            var unit = string.IsNullOrEmpty(CurrentState.SpeedUnit) ? "m/s" : CurrentState.SpeedUnit;
            MapButton.DrawText(g, unit, UnitFont, Color.FromArgb(180, Text), new RectangleF(disc.X, cy + 5, disc.Width, 12));
        }

        private static bool IsReal(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        #endregion

        #region Mouse

        private Part PartAt(Point p)
        {
            if (InCircle(_settings, p))
                return Part.Settings;
            if (!_position.IsEmpty && _position.Contains(p))
                return Part.Readout;
            if (!_follow.IsEmpty && InCircle(_follow, p))
                return Part.Follow;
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
            return PartAt(location) != Part.None;
        }

        public bool IsClickable(Point location)
        {
            return HitTest(location);
        }

        public void OnMouseMove(MouseEventArgs e)
        {
            SetHover(PartAt(e.Location));
        }

        public void OnMouseDown(MouseEventArgs e)
        {
            _tip.Hide();

            // the position takes a right-click too
            if (e.Button == MouseButtons.Right && PartAt(e.Location) == Part.Readout)
            {
                _pressed = Part.Readout;
                return;
            }

            if (e.Button != MouseButtons.Left)
                return;

            _pressed = PartAt(e.Location);
            Repaint();
        }

        public void OnMouseUp(MouseEventArgs e)
        {
            var pressed = _pressed;
            _pressed = Part.None;
            if (pressed == Part.None || PartAt(e.Location) != pressed)
                return;

            if (e.Button == MouseButtons.Right)
            {
                if (pressed == Part.Readout)
                    ReadoutRightClicked?.Invoke(this, EventArgs.Empty);
                return;
            }

            if (e.Button != MouseButtons.Left)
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
                case Part.Readout:
                    ReadoutClicked?.Invoke(this, EventArgs.Empty);
                    break;
            }

            Repaint();
        }

        public void OnMouseWheel(MouseEventArgs e)
        {
            // nothing, where over the map and the zoom it zooms
        }

        public void OnMouseLeave()
        {
            SetHover(Part.None);
        }

        private void SetHover(Part part)
        {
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
                case Part.Readout:
                    _tip.Set(ReadoutToolTip, _position);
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
