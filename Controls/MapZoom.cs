using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// The zoom the DATA and PLAN maps draw down their right edge: a pill with + and − in its rounded ends, the level
    /// under the +, and a slider between. The wheel over it zooms too. The overlay that has it places it
    /// (<see cref="Bounds"/>) and draws it; the mouse comes to it through the map's <see cref="MapPanels"/>.
    /// </summary>
    public sealed class MapZoom : IMapPanel, IMapPanelCursor
    {
        /// <summary>How wide it is drawn.</summary>
        public const int Width = 36;

        private const int LevelHeight = 18;

        private enum Part
        {
            None,
            ZoomIn,
            ZoomOut,
            Track
        }

        private readonly myGMAP _map;
        private Part _hover;
        private Part _pressed;
        private Rectangle _bounds, _zoomIn, _zoomOut, _level, _track;

        public MapZoom(myGMAP map)
        {
            _map = map;
        }

        /// <summary>Zooms the map to a level (animated), keeping the screen's zoom controls in step.</summary>
        public Action<double> ZoomTo { get; set; }

        /// <summary>Where it is on the map; never shorter than its buttons and some of the slider.</summary>
        public Rectangle Bounds
        {
            get => _bounds;
            set
            {
                _bounds = new Rectangle(value.X, value.Y, Width, Math.Max(Width * 2 + LevelHeight + 24, value.Height));
                _zoomIn = new Rectangle(_bounds.X, _bounds.Y, Width, Width);
                _level = new Rectangle(_bounds.X, _zoomIn.Bottom - 4, Width, LevelHeight);
                _zoomOut = new Rectangle(_bounds.X, _bounds.Bottom - Width, Width, Width);
                _track = Rectangle.FromLTRB(_bounds.X, _level.Bottom + 10, _bounds.Right, _zoomOut.Top - 8);
            }
        }

        public void Draw(Graphics g)
        {
            MapButton.DrawPanel(g, _bounds, Width / 2f, false);

            // + and − in the pill's rounded ends, a disc of the same round behind the one the pointer is on
            DrawButton(g, _zoomIn, true, _hover == Part.ZoomIn);
            DrawButton(g, _zoomOut, false, _hover == Part.ZoomOut);

            double min = _map.MinZoom, max = Math.Max(min + 1, _map.MaxZoom);
            double zoom = Math.Max(min, Math.Min(max, _map.ZoomTarget));
            MapButton.DrawText(g, zoom.ToString("0.0", CultureInfo.CurrentCulture), MapButton.BoldFont, MapButton.Text, _level);

            // the slider: the level filled from the bottom to the knob
            if (_track.Height <= 0)
                return;
            float cx = _track.X + _track.Width / 2f;
            float knobY = _track.Bottom - (float) ((zoom - min) / (max - min)) * _track.Height;
            using (var faint = new Pen(MapButton.Faint, 4f) {StartCap = LineCap.Round, EndCap = LineCap.Round})
                g.DrawLine(faint, cx, _track.Top, cx, _track.Bottom);
            using (var fill = new Pen(MapButton.Accent, 4f) {StartCap = LineCap.Round, EndCap = LineCap.Round})
                g.DrawLine(fill, cx, knobY, cx, _track.Bottom);

            bool active = _hover == Part.Track || _pressed == Part.Track;
            float knob = active ? 16 : 13;
            using (var brush = new SolidBrush(Color.White))
                g.FillEllipse(brush, cx - knob / 2, knobY - knob / 2, knob, knob);
            using (var ring = new Pen(MapButton.Accent, 2f))
                g.DrawEllipse(ring, cx - knob / 2, knobY - knob / 2, knob, knob);
        }

        // a button in a rounded end: its disc is the end's own round, inside the pill's ring
        private static void DrawButton(Graphics g, Rectangle r, bool plus, bool hover)
        {
            float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
            if (hover)
            {
                using (var disc = new SolidBrush(Color.FromArgb(70, MapButton.Accent)))
                    g.FillEllipse(disc, r.X + 1.5f, r.Y + 1.5f, r.Width - 3, r.Height - 3);
            }

            using (var pen = new Pen(hover ? MapButton.Accent : MapButton.Text, 2f)
                   {StartCap = LineCap.Round, EndCap = LineCap.Round})
            {
                g.DrawLine(pen, cx - 6, cy, cx + 6, cy);
                if (plus)
                    g.DrawLine(pen, cx, cy - 6, cx, cy + 6);
            }
        }

        private Part PartAt(Point p)
        {
            if (_zoomIn.Contains(p))
                return Part.ZoomIn;
            if (_zoomOut.Contains(p))
                return Part.ZoomOut;
            return Rectangle.Inflate(_track, 0, 8).Contains(p) && _bounds.Contains(p) ? Part.Track : Part.None;
        }

        public bool HitTest(Point location)
        {
            return _bounds.Contains(location);
        }

        public bool IsClickable(Point location)
        {
            return _pressed == Part.Track || PartAt(location) != Part.None;
        }

        public void OnMouseMove(MouseEventArgs e)
        {
            if (_pressed == Part.Track)
                ZoomAt(e.Y);
            else
                SetHover(PartAt(e.Location));
        }

        public void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left)
                return;

            _pressed = PartAt(e.Location);
            if (_pressed == Part.Track)
                ZoomAt(e.Y);
            Repaint();
        }

        public void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left)
                return;

            var pressed = _pressed;
            _pressed = Part.None;
            var at = PartAt(e.Location);
            if (pressed == Part.ZoomIn && at == pressed)
                Zoom(Math.Floor(_map.ZoomTarget + 1e-6) + 1);
            else if (pressed == Part.ZoomOut && at == pressed)
                Zoom(Math.Ceiling(_map.ZoomTarget - 1e-6) - 1);

            SetHover(at);
            Repaint();
        }

        public void OnMouseWheel(MouseEventArgs e)
        {
            Zoom(_map.ZoomTarget + e.Delta / 120.0);
        }

        public void OnMouseLeave()
        {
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
            if (part == _hover)
                return;
            _hover = part;
            Repaint();
        }

        // straight away, not through the map's throttled Invalidate
        private void Repaint()
        {
            ((Control) _map).Invalidate();
        }
    }
}
