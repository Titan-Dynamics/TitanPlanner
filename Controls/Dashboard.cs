using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using MissionPlanner.Controls.Logs;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// The FLY screen's Dashboard: a tile for each value, its label at the top and its number large, in its color and the
    /// unit chosen for it (click the unit to change it), with a bar and the last minute's trend where it has them, tinted with an icon when it is past a
    /// level. The tiles
    /// fill the room, each as near twice as wide as high as their count allows. A tile is edited by a double-click or its
    /// right-click menu, and moved by dragging it.
    /// </summary>
    public sealed class Dashboard : Control
    {
        // around the tiles, between them, and inside each
        private const int Pad = 6, Gap = 6, Side = 10, Top = 7, Foot = 8;
        private const int DragStart = 5;
        private const double Aspect = 2.0;

        // a number's figures are about this much of its font's size high
        private const double FigureHeight = 0.72;

        private const string LabelFamily = "Segoe UI", NumberFamily = "Segoe UI Semibold";

        private const TextFormatFlags Plain = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine |
                                              TextFormatFlags.PreserveGraphicsClipping;

        private readonly DashboardData _data;
        private readonly ContextMenuStrip _menu = new ContextMenuStrip();
        private readonly HoverTip _tip;
        private readonly Dictionary<(string, int), Font> _fonts = new Dictionary<(string, int), Font>();

        // by place on screen; while a tile is dragged, the tile at each place
        private Rectangle[] _cells = new Rectangle[0];
        private int[] _order = new int[0];
        private long[] _drawn = new long[0];
        // where each tile's unit was drawn, for clicking it; empty if the tile has no other units
        private Rectangle[] _units = new Rectangle[0];

        private int _labelPx = 11, _numberPx = 24;
        private bool _labeled = true;
        private int _hover = -1, _pressed = -1, _menuAt = -1;
        private Point _pressAt, _mouse, _grab;
        private bool _dragging;

        public Dashboard(DashboardData data)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            _data = data;
            _tip = new HoverTip(this);
            _data.Changed += DataChanged;
            _data.Updated += DataUpdated;

            _menu.Opening += (s, e) => FillMenu(e);
            ThemedMenuRenderer.Apply(_menu);
            Arrange();
        }

        /// <summary>Opens the dashboard in a window of its own; null where it is that window.</summary>
        public Action Undock { get; set; }

        // as the display layout has it, which can lock the dashboard
        private static bool Locked => MainV2.DisplayConfiguration?.lockQuickView == true;

        private int Count => _data.Tiles.Count;

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _data.Changed -= DataChanged;
                _data.Updated -= DataUpdated;
                _tip.Dispose();
                _menu.Dispose();
                foreach (var font in _fonts.Values)
                    font.Dispose();
                _fonts.Clear();
            }

            base.Dispose(disposing);
        }

        #region What changed

        private void DataChanged()
        {
            if (IsDisposed)
                return;
            EndDrag(false);
            Arrange();
        }

        // only the tiles whose readings changed are drawn again
        private void DataUpdated()
        {
            if (IsDisposed || !Visible || _drawn.Length != Count)
                return;
            for (int place = 0; place < _cells.Length; place++)
            {
                int index = _order[place];
                if (_data.ShownAt(index).Version != _drawn[index])
                    Invalidate(_cells[place]);
            }

            if (_dragging)
                Invalidate(Lifted());
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            Arrange();
        }

        // a new theme, as what it is on is themed again
        protected override void OnParentBackColorChanged(EventArgs e)
        {
            base.OnParentBackColorChanged(e);
            Invalidate();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            Invalidate();
        }

        #endregion

        #region Layout

        private void Arrange()
        {
            int count = Count;
            var room = new Rectangle(Pad, Pad, Math.Max(0, ClientSize.Width - Pad * 2), Math.Max(0, ClientSize.Height - Pad * 2));
            // with none, the place of one, to add it
            int places = Math.Max(1, count);
            _cells = MultiPlotGrid.Cells(places, room,
                _data.Columns > 0 ? _data.Columns : MultiPlotGrid.Columns(places, room.Size, Gap, Aspect), Gap);
            if (count == 0)
                _cells = new Rectangle[0];
            _order = Enumerable.Range(0, count).ToArray();
            _drawn = new long[count];
            _units = new Rectangle[count];
            for (int i = 0; i < count; i++)
                _drawn[i] = -1;
            Measure(room, places);
            Invalidate();
        }

        // the labels' and numbers' sizes, alike in every tile: as large as the smallest has room for, with five figures
        // and a short unit and its arrow across it
        private void Measure(Rectangle room, int places)
        {
            var cells = _cells.Length > 0 ? _cells : MultiPlotGrid.Cells(places, room, 1, Gap);
            if (cells.Length == 0)
                return;
            int wide = cells.Min(a => a.Width), high = cells.Min(a => a.Height);

            _labelPx = Math.Max(11, Math.Min(17, (int) Math.Round(high * 0.14)));
            _labeled = high >= 52;
            int label = _labeled ? LineOf(FontOf(LabelFamily, _labelPx)) : 0;
            // with room for a bar, and some over and under the figures
            double byHeight = (high - Top - label - Foot - 4) * 0.78 / FigureHeight;

            var probe = FontOf(NumberFamily, 100);
            double across = WidthOf("00000", probe) + WidthOf(" ft", FontOf(LabelFamily, 42)) + ArrowWidth(42);
            double byWidth = (wide - Side * 2) / (across / 100);
            _numberPx = Math.Max(10, Math.Min(160, (int) Math.Floor(Math.Min(byHeight, byWidth))));
        }

        // the place on screen a point is in, or -1
        private int PlaceAt(Point point)
        {
            for (int place = 0; place < _cells.Length; place++)
            {
                if (_cells[place].Contains(point))
                    return place;
            }

            return -1;
        }

        // the place nearest a point, for a tile dragged between them
        private int NearestPlace(Point point)
        {
            int best = -1;
            double nearest = double.MaxValue;
            for (int place = 0; place < _cells.Length; place++)
            {
                var r = _cells[place];
                double dx = Math.Max(0, Math.Max(r.Left - point.X, point.X - r.Right)), dy = Math.Max(0, Math.Max(r.Top - point.Y, point.Y - r.Bottom));
                double distance = dx * dx + dy * dy;
                if (distance < nearest)
                {
                    nearest = distance;
                    best = place;
                }
            }

            return best;
        }

        private int TileAt(Point point)
        {
            int place = PlaceAt(point);
            return place < 0 ? -1 : _order[place];
        }

        private Rectangle CellOf(int index)
        {
            int place = Array.IndexOf(_order, index);
            return place < 0 ? Rectangle.Empty : _cells[place];
        }

        #endregion

        #region Drawing

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var page = Look.Page;
            using (var brush = new SolidBrush(page))
                g.FillRectangle(brush, e.ClipRectangle);

            if (Count == 0)
            {
                DrawAdd(g);
                return;
            }

            for (int place = 0; place < _cells.Length; place++)
            {
                int index = _order[place];
                if (!e.ClipRectangle.IntersectsWith(_cells[place]))
                    continue;
                if (_dragging && index == _pressed)
                    DrawSpace(g, _cells[place]);
                else
                    DrawTile(g, index, _cells[place], false);
            }

            if (_dragging)
                DrawTile(g, _pressed, Lifted(), true);
        }

        // where the tile being dragged is drawn, under the pointer where it was taken
        private Rectangle Lifted()
        {
            var size = _pressed >= 0 && _pressed < Count ? CellOf(_pressed).Size : Size.Empty;
            return new Rectangle(_mouse.X - _grab.X, _mouse.Y - _grab.Y, size.Width, size.Height);
        }

        private void DrawTile(Graphics g, int index, Rectangle r, bool lifted)
        {
            if (r.Width < 8 || r.Height < 8)
                return;

            var tile = _data.Tiles[index];
            var shown = _data.ShownAt(index);
            if (!lifted && index < _drawn.Length)
                _drawn[index] = shown.Version;

            bool live = _data.Live;
            Color? status = shown.Level == TileLevel.Warning ? Look.Error : shown.Level == TileLevel.Caution ? Look.Warning : (Color?) null;
            var back = Look.Surface;
            if (shown.Mark != null)
                back = shown.Mark.Value;
            else if (status != null)
                back = Look.Blend(back, status.Value, shown.Level == TileLevel.Warning ? 0.4 : 0.26);
            var ink = shown.Mark != null ? InkOn(back) : Look.Ink;
            // its color, where it has one, made to read on the card: its number's, its trend's and its bar's
            var own = shown.Mark == null ? DashboardTiles.ColorOf(tile.Color) : null;
            var tint = own != null ? DashboardTiles.ReadableOn(own.Value, back) : (Color?) null;
            var edge = status ?? (lifted ? Look.Accent : index == _hover && !Locked ? Look.Blend(back, ink, 0.3) : Look.Blend(back, ink, 0.12));

            Look.DrawCard(g, r, back, edge);
            var clip = g.Clip;
            g.SetClip(Rectangle.Inflate(r, -1, -1), CombineMode.Intersect);
            try
            {
                // the label and unit a little under the number, but not dim: they are read in flight
                var quiet = Look.Blend(back, ink, 0.8);
                int labelLine = _labeled ? LineOf(FontOf(LabelFamily, _labelPx)) : 0;
                int bar = shown.BarPart >= 0 ? 4 : 0;
                var numberRoom = Rectangle.FromLTRB(r.X + Side, r.Y + Top + labelLine, r.Right - Side, r.Bottom - Foot - bar);

                if (tile.Trend && shown.TrendCount > 1)
                    DrawTrend(g, Rectangle.FromLTRB(r.X + 1, numberRoom.Y + numberRoom.Height / 3, r.Right - 1, r.Bottom - Foot - bar),
                        shown, back, ink, tint, status);

                if (_labeled)
                {
                    int icon = status != null ? labelLine : 0;
                    TextRenderer.DrawText(g, shown.Label, FontOf(LabelFamily, _labelPx),
                        new Rectangle(r.X + Side, r.Y + Top, Math.Max(0, r.Width - Side * 2 - icon), labelLine), quiet,
                        Plain | TextFormatFlags.EndEllipsis);
                    if (status != null)
                        DrawAlertIcon(g, new Rectangle(r.Right - Side - labelLine + 2, r.Y + Top, labelLine - 2, labelLine - 2), status.Value, back);
                }
                else if (status != null)
                {
                    DrawAlertIcon(g, new Rectangle(r.Right - 18, r.Y + 4, 14, 14), status.Value, back);
                }

                var unit = DrawNumber(g, numberRoom, shown.Text, shown.Symbol, live ? tint ?? ink : Look.Off(back),
                    live ? quiet : Look.Off(back), !Locked && shown.Value?.HasUnits == true);
                if (!lifted && index < _units.Length)
                    _units[index] = unit;

                if (bar > 0)
                {
                    // from zero where its ends are either side of it, as for a climb rate
                    double from = Math.Min(tile.BarFrom, tile.BarTo) < 0 && Math.Max(tile.BarFrom, tile.BarTo) > 0 ? tile.BarPart(0) : 0;
                    DrawBar(g, new Rectangle(r.X + Side, r.Bottom - Foot - 2, r.Width - Side * 2, 4), from, shown.BarPart, back,
                        status ?? tint ?? Look.Accent);
                }
            }
            finally
            {
                g.Clip = clip;
            }
        }

        // draws a number followed by its unit in smaller text, at the size all tiles share, or smaller if it doesn't fit.
        // With choose, an arrow after the unit shows that it can be changed. Returns the clickable area of the unit and
        // arrow, or empty if the unit can't be changed
        private Rectangle DrawNumber(Graphics g, Rectangle room, string text, string symbol, Color color, Color unitColor, bool choose)
        {
            if (room.Width <= 0 || room.Height <= 0)
                return Rectangle.Empty;

            int size = _numberPx;
            for (int tries = 0; tries < 3; tries++)
            {
                int width = WidthOfNumber(text, symbol, size, choose, out _);
                if (width <= room.Width || size <= 9)
                    break;
                size = Math.Max(9, (int) Math.Floor(size * room.Width / (double) width));
            }

            var font = FontOf(NumberFamily, size);
            WidthOfNumber(text, symbol, size, choose, out var unitFont);
            // degrees go with the number, as 274°
            if (symbol == "°")
            {
                text += symbol;
                symbol = null;
            }

            // the figures in the middle of the room's height
            int baseline = room.Y + (int) Math.Round(room.Height / 2.0 + size * FigureHeight / 2);
            int x = room.X;
            TextRenderer.DrawText(g, text, font, new Point(x, baseline - AscentOf(font)), color, Plain);
            if (string.IsNullOrEmpty(symbol) && !choose)
                return Rectangle.Empty;

            x += WidthOf(text, font) + Math.Max(2, size / 8);
            if (!string.IsNullOrEmpty(symbol))
                TextRenderer.DrawText(g, symbol, unitFont, new Point(x, baseline - AscentOf(unitFont)), unitColor, Plain);
            if (!choose)
                return Rectangle.Empty;

            int unitSize = (int) unitFont.Size, wide = WidthOf(symbol, unitFont) + ArrowWidth(unitSize);
            DrawArrow(g, x + wide - ArrowWidth(unitSize) * 0.4f, baseline - unitSize * 0.28f, Math.Max(2.5f, unitSize * 0.18f), unitColor);
            // slightly larger than the text, so it is easier to click
            return Rectangle.Intersect(room, Rectangle.FromLTRB(x - 3, baseline - unitSize - 4, x + wide + 3, baseline + unitSize / 3 + 4));
        }

        // the width of the arrow after a unit, for a unit font of this size in pixels
        private static int ArrowWidth(int unitSize)
        {
            return Math.Max(8, (int) Math.Round(unitSize * 0.65));
        }

        private static void DrawArrow(Graphics g, float x, float y, float half, Color color)
        {
            var smoothing = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var brush = new SolidBrush(color))
                g.FillPolygon(brush, new[] {new PointF(x - half, y - half / 2), new PointF(x + half, y - half / 2), new PointF(x, y + half / 2)});
            g.SmoothingMode = smoothing;
        }

        private int WidthOfNumber(string text, string symbol, int size, bool choose, out Font unitFont)
        {
            unitFont = FontOf(LabelFamily, Math.Max(9, (int) Math.Round(size * 0.42)));
            if (symbol == "°")
                return WidthOf(text + symbol, FontOf(NumberFamily, size));
            int width = WidthOf(text, FontOf(NumberFamily, size));
            if (!string.IsNullOrEmpty(symbol) || choose)
                width += Math.Max(2, size / 8) + WidthOf(symbol, unitFont);
            return choose ? width + ArrowWidth((int) unitFont.Size) : width;
        }

        // the last minute's readings, in the time they take across the tile, the newest at its right
        private static void DrawTrend(Graphics g, Rectangle room, TileShown shown, Color back, Color ink, Color? tint, Color? status)
        {
            int count = shown.TrendCount;
            if (room.Width < 8 || room.Height < 6)
                return;

            double low = double.MaxValue, high = double.MinValue;
            for (int i = 0; i < count; i++)
            {
                var value = shown.TrendAt(i);
                low = Math.Min(low, value);
                high = Math.Max(high, value);
            }

            // a change of a few of its last figures isn't drawn as from the top to the bottom
            double least = MinimumSpan(shown);
            if (high - low < least)
            {
                double middle = (high + low) / 2;
                low = middle - least / 2;
                high = middle + least / 2;
            }

            // a point for each pixel or so, the same readings each time, so the line doesn't shimmer as it moves on
            float step = (room.Width - 6) / (float) (TileShown.TrendLength - 1);
            int every = Math.Max(1, (int) (1 / step));
            long first = shown.TrendAdded - count;
            var points = new List<PointF>(count / every + 2);
            for (int i = 0; i < count; i++)
            {
                if ((first + i) % every == 0 || i == count - 1)
                    points.Add(TrendPoint(room, shown, i, count, step, low, high));
            }

            if (points.Count < 2)
                return;

            var smoothing = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var area = new List<PointF>(points) {new PointF(points[points.Count - 1].X, room.Bottom), new PointF(points[0].X, room.Bottom)};
            using (var fill = new SolidBrush(tint != null ? Look.Blend(back, tint.Value, 0.14) : Look.Blend(back, ink, 0.07)))
                g.FillPolygon(fill, area.ToArray());
            using (var line = new Pen(tint != null ? Look.Blend(back, tint.Value, 0.75) : Look.Blend(back, ink, 0.34), 1.5f) {LineJoin = LineJoin.Round})
                g.DrawLines(line, points.ToArray());
            var last = points[points.Count - 1];
            using (var dot = new SolidBrush(status ?? tint ?? Look.Accent))
                g.FillEllipse(dot, last.X - 2.5f, last.Y - 2.5f, 5, 5);
            g.SmoothingMode = smoothing;
        }

        private static PointF TrendPoint(Rectangle room, TileShown shown, int i, int count, float step, double low, double high)
        {
            // kept off the very edges, for the line's width and the dot
            float top = room.Top + 3, height = room.Height - 6;
            return new PointF(room.Right - 3 - (count - 1 - i) * step,
                (float) (top + height - (shown.TrendAt(i) - low) / (high - low) * height));
        }

        // ten of the last figure shown, in the base unit
        private static double MinimumSpan(TileShown shown)
        {
            var value = shown.Value;
            if (value == null)
                return 1e-6;
            int decimals = value.DecimalsIn(shown.Unit);
            double span = 10 * Math.Pow(10, -decimals);
            if (shown.Unit != null && shown.Unit.PerBase != 0)
                span /= shown.Unit.PerBase;
            return Math.Max(span, 1e-9);
        }

        // a bar along the foot: its fill in the tile's color, or the level's it is past, on a track of the same
        // a bar filled between two parts of its length, from 0 to 1: its start, or zero, and the reading
        private static void DrawBar(Graphics g, Rectangle r, double from, double part, Color back, Color fill)
        {
            var smoothing = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var track = LogStyle.Rounded(new RectangleF(r.X, r.Y, r.Width, r.Height), r.Height / 2f))
            using (var brush = new SolidBrush(Look.Blend(back, fill, 0.22)))
                g.FillPath(brush, track);

            float start = (float) (r.Width * Math.Max(0, Math.Min(1, Math.Min(from, part))));
            float end = (float) (r.Width * Math.Max(0, Math.Min(1, Math.Max(from, part))));
            if (from > 0)
            {
                // where zero is
                using (var mark = new SolidBrush(Look.Blend(back, fill, 0.6)))
                    g.FillRectangle(mark, r.X + (float) (r.Width * from) - 1, r.Y - 2, 2, r.Height + 4);
            }

            if (end - start >= 1)
            {
                // at least round at its ends
                float wide = Math.Max(end - start, r.Height);
                float x = Math.Min(r.X + start, r.Right - wide);
                using (var done = LogStyle.Rounded(new RectangleF(x, r.Y, wide, r.Height), r.Height / 2f))
                using (var brush = new SolidBrush(fill))
                    g.FillPath(brush, done);
            }

            g.SmoothingMode = smoothing;
        }

        // a triangle with "!", in the level's color, so a level isn't told by color alone
        private static void DrawAlertIcon(Graphics g, Rectangle r, Color color, Color back)
        {
            if (r.Width < 6)
                return;
            var smoothing = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var points = new[] {new PointF(r.X + r.Width / 2f, r.Y), new PointF(r.Right, r.Bottom), new PointF(r.X, r.Bottom)};
            using (var brush = new SolidBrush(color))
                g.FillPolygon(brush, points);
            using (var mark = new Pen(InkOn(color), Math.Max(1.5f, r.Width / 8f)) {StartCap = LineCap.Round, EndCap = LineCap.Round})
            {
                float x = r.X + r.Width / 2f;
                g.DrawLine(mark, x, r.Y + r.Height * 0.38f, x, r.Y + r.Height * 0.66f);
                g.DrawLine(mark, x, r.Y + r.Height * 0.82f, x, r.Y + r.Height * 0.83f);
            }

            g.SmoothingMode = smoothing;
        }

        // where a tile dragged would go
        private static void DrawSpace(Graphics g, Rectangle r)
        {
            var smoothing = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = LogStyle.Rounded(new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1), 8))
            using (var pen = new Pen(Look.Blend(Look.Page, Look.Accent, 0.7), 1.5f) {DashStyle = DashStyle.Dash})
                g.DrawPath(pen, path);
            g.SmoothingMode = smoothing;
        }

        // with no tiles, one to add a tile with
        private void DrawAdd(Graphics g)
        {
            var r = AddRectangle();
            if (r.IsEmpty)
                return;
            DrawSpace(g, r);
            TextRenderer.DrawText(g, "+  Add Tile", Look.Strong, r, _hover == 0 ? Look.Accent : Look.Dim(Look.Page),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }

        private Rectangle AddRectangle()
        {
            int wide = Math.Min(220, ClientSize.Width - Pad * 2), high = Math.Min(90, ClientSize.Height - Pad * 2);
            return wide <= 20 || high <= 20
                ? Rectangle.Empty
                : new Rectangle((ClientSize.Width - wide) / 2, (ClientSize.Height - high) / 2, wide, high);
        }

        // black or white, whichever reads on a color
        private static Color InkOn(Color back)
        {
            return back.R * 0.299 + back.G * 0.587 + back.B * 0.114 > 150 ? Color.FromArgb(20, 20, 20) : Color.White;
        }

        private Font FontOf(string family, int pixels)
        {
            if (!_fonts.TryGetValue((family, pixels), out var font))
                _fonts[(family, pixels)] = font = new Font(family, pixels, FontStyle.Regular, GraphicsUnit.Pixel);
            return font;
        }

        private static int AscentOf(Font font)
        {
            var family = font.FontFamily;
            return (int) Math.Round(font.Size * family.GetCellAscent(font.Style) / family.GetEmHeight(font.Style));
        }

        // measured on a surface, as without one TextRenderer pads the text whatever its flags say
        private static int LineOf(Font font)
        {
            return TextRenderer.MeasureText(CardText.Ruler, "Xg", font, Size.Empty, Plain).Height;
        }

        private static int WidthOf(string text, Font font)
        {
            return string.IsNullOrEmpty(text) ? 0 : TextRenderer.MeasureText(CardText.Ruler, text, font, Size.Empty, Plain).Width;
        }

        #endregion

        #region Mouse

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            _mouse = e.Location;

            if (_pressed >= 0 && e.Button == MouseButtons.Left && !Locked)
            {
                if (!_dragging && (Math.Abs(e.X - _pressAt.X) > DragStart || Math.Abs(e.Y - _pressAt.Y) > DragStart))
                {
                    _dragging = true;
                    _grab = new Point(_pressAt.X - CellOf(_pressed).X, _pressAt.Y - CellOf(_pressed).Y);
                    Capture = true;
                    Cursor = Cursors.SizeAll;
                    _tip.Hide();
                }

                if (_dragging)
                {
                    DragTo(NearestPlace(e.Location));
                    Invalidate();
                    return;
                }
            }

            int hover = Count == 0 ? (AddRectangle().Contains(e.Location) ? 0 : -1) : TileAt(e.Location);
            if (hover != _hover)
            {
                InvalidateTile(_hover);
                _hover = hover;
                InvalidateTile(_hover);
            }

            Cursor = Count == 0 && hover == 0 || UnitAt(e.Location) >= 0 ? Cursors.Hand : Cursors.Default;

            if (hover >= 0 && Count > 0)
                _tip.Set(TipOf(hover), CellOf(hover));
            else
                _tip.Set(null, Rectangle.Empty);
        }

        // the index of the tile whose unit is at this point, or -1 if there is none or it can't be changed
        private int UnitAt(Point point)
        {
            int index = Locked ? -1 : TileAt(point);
            return index >= 0 && index < _units.Length && _units[index].Contains(point) ? index : -1;
        }

        // its whole label, where the tile cuts it short or has none, and the value's own where it was given another
        private string TipOf(int index)
        {
            var shown = _data.ShownAt(index);
            var own = shown.Value?.Label;
            if (own != null && own != shown.Label)
                return shown.Label + " (" + own + ")";
            var r = CellOf(index);
            bool cut = !_labeled || WidthOf(shown.Label, FontOf(LabelFamily, _labelPx)) > r.Width - Side * 2 - LineOf(FontOf(LabelFamily, _labelPx));
            return cut ? shown.Label : null;
        }

        // the tiles in the order they would be in with the one dragged at a place
        private void DragTo(int place)
        {
            if (place < 0)
                return;
            var order = Enumerable.Range(0, Count).Where(a => a != _pressed).ToList();
            order.Insert(Math.Min(place, order.Count), _pressed);
            _order = order.ToArray();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            _tip.Hide();
            if (e.Button != MouseButtons.Left)
                return;
            _pressed = TileAt(e.Location);
            _pressAt = e.Location;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Left)
            {
                if (_dragging)
                    EndDrag(true);
                else if (Count == 0 && AddRectangle().Contains(e.Location) && !Locked)
                    AddAt(0, AddRectangle());
                else if (_pressed >= 0 && UnitAt(_pressAt) == _pressed && UnitAt(e.Location) == _pressed)
                    ChooseUnit(_pressed);
                _pressed = -1;
                return;
            }

            if (e.Button == MouseButtons.Right)
            {
                _menuAt = TileAt(e.Location);
                _menu.Show(this, e.Location);
            }
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            // a double-click on a unit doesn't open the edit window
            if (e.Button != MouseButtons.Left || Locked || _dragging || UnitAt(e.Location) >= 0)
                return;
            int index = TileAt(e.Location);
            if (index >= 0)
                Edit(index);
            else if (Count > 0)
                AddAt(Count, new Rectangle(e.Location, new Size(1, 1)));
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _tip.Hide();
            if (_dragging)
                return;
            InvalidateTile(_hover);
            _hover = -1;
        }

        // Windows took the mouse away, as for another window: the tile goes back
        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (_dragging && !Capture)
                EndDrag(false);
        }

        private void EndDrag(bool drop)
        {
            if (!_dragging)
                return;
            _dragging = false;
            Cursor = Cursors.Default;
            if (Capture)
                Capture = false;
            int from = _pressed, to = Array.IndexOf(_order, _pressed);
            _order = Enumerable.Range(0, Count).ToArray();
            _pressed = -1;
            if (drop && from >= 0 && to >= 0 && to != from)
            {
                _data.Move(from, to);
                _data.Save();
            }

            Invalidate();
        }

        private void InvalidateTile(int index)
        {
            if (Count == 0)
                Invalidate(AddRectangle());
            else if (index >= 0 && index < Count)
                Invalidate(CellOf(index));
        }

        #endregion

        #region Menu and changes

        private void FillMenu(System.ComponentModel.CancelEventArgs e)
        {
            _menu.Items.Clear();
            int at = _menuAt;
            if (!Locked)
            {
                if (at >= 0)
                {
                    _menu.Items.Add("Edit Tile...", null, (s, a) => Edit(at));
                    _menu.Items.Add("Remove Tile", null, (s, a) =>
                    {
                        _data.Remove(at);
                        _data.Save();
                    });
                    _menu.Items.Add(new ToolStripSeparator());
                }

                var place = at >= 0 ? CellOf(at) : new Rectangle(PointToClient(Cursor.Position), new Size(1, 1));
                _menu.Items.Add("Add Tile...", null, (s, a) => AddAt(at >= 0 ? at + 1 : Count, place));
                _menu.Items.Add(ColumnsMenu());
            }

            if (Undock != null)
            {
                if (_menu.Items.Count > 0)
                    _menu.Items.Add(new ToolStripSeparator());
                _menu.Items.Add("Undock", null, (s, a) => Undock());
            }

            if (!Locked)
            {
                if (Undock == null && _menu.Items.Count > 0)
                    _menu.Items.Add(new ToolStripSeparator());
                _menu.Items.Add("Reset", null, (s, a) => _data.Reset());
            }

            e.Cancel = _menu.Items.Count == 0;
        }

        // the menu for choosing the number of tiles in a row
        private ToolStripMenuItem ColumnsMenu()
        {
            var menu = new ToolStripMenuItem("Columns");
            for (int i = 0; i <= DashboardTiles.MostColumns; i++)
            {
                int columns = i;
                menu.DropDownItems.Add(new ToolStripMenuItem(columns == 0 ? "Best fit" : columns.ToString(), null,
                    (s, a) => _data.SetColumns(columns)) {Checked = _data.Columns == columns});
            }

            return menu;
        }

        // opens the list of units for a tile, below its unit, and applies the one selected
        private void ChooseUnit(int index)
        {
            var tile = _data.Tiles[index];
            DropList.Open(this, _units[index], DashboardTileWindow.UnitItems(_data.ShownAt(index).Value), tile.Unit, item =>
            {
                // the tiles may have changed while the list was open
                if (index < Count && _data.Tiles[index] == tile)
                    _data.SetUnit(index, (string) item.Value);
            });
        }

        private void Edit(int index)
        {
            if (index < 0 || index >= Count)
                return;
            using (var window = new DashboardTileWindow(_data, index))
                window.ShowDialog(FindForm());
        }

        // the values to pick from, opened over a place; the one picked is a tile there
        private void AddAt(int index, Rectangle at)
        {
            // once the menu it may be from has closed
            BeginInvoke((Action) (() =>
            {
                if (IsDisposed)
                    return;
                DropList.Open(this, at, DashboardTileWindow.ValueItems(), null, item =>
                {
                    var value = (string) item.Value;
                    _data.Insert(index, new DashboardTile {Value = value, Color = DashboardTiles.ColorFor(value, _data.Tiles)});
                    _data.Save();
                }, searchSections: true);
            }));
        }

        #endregion
    }
}
