using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using GMap.NET;
using MissionPlanner.Utilities;

namespace MissionPlanner.GCSViews
{
    /// <summary>
    /// Drawing a polygon on the PLAN map: each click adds a corner, the side being drawn follows the pointer and a dashed
    /// one closes it, with the area it would have filled in. A right click, a double click, Escape or a click on the first
    /// corner finishes it, which selects it (FlightPlanner.Polygons.cs), and Undo takes back the last corner.
    /// </summary>
    public partial class FlightPlanner
    {
        // how near a click has to be to a corner to be on it
        private const int CornerReach = 9;

        private static readonly Brush MouseLabelBack = new SolidBrush(Color.FromArgb(200, 20, 20, 20));
        private static readonly Font MouseLabelFont = new Font(FontFamily.GenericSansSerif, 9f, FontStyle.Bold);

        private bool drawingPolygon;
        private Point polygonMouse;

        /// <summary>Whether a polygon is being drawn: clicks on the map add its corners.</summary>
        private bool polygongridmode
        {
            get => drawingPolygon;
            set
            {
                if (value == drawingPolygon)
                    return;

                drawingPolygon = value;
                polygonMouse = MainMap.PointToClient(MousePosition);
                // the plus on a mission's leg isn't to be picked up meanwhile (MainMap_OnMarkerEnter)
                CurrentMidLine = null;
                if (value)
                {
                    // another one, beside those there are
                    DoneWithAutoland();
                    SelectPolygon(null);
                    drawnpolygon = NewPolygon();
                    undoneCorners.Clear();
                }

                // drawn by PaintPolygonDrawing meanwhile, its last side open, and without the pluses on its sides
                drawnpolygon.IsVisible = !value;
                ShowPolygons();
                MainMap.Cursor = MapCursor();
                ((Control) MainMap).Invalidate();
            }
        }

        private void InitPolygonDrawing()
        {
            InitPolygons();
            MainMap.Paint += (s, e) =>
            {
                PaintPolygonHighlights(e.Graphics);
                PaintPolygonDrawing(e.Graphics);
            };

            // a right click while drawing finishes it, without the map's menu
            contextMenuStrip1.Opening += (s, e) =>
            {
                if (!polygongridmode)
                    return;
                e.Cancel = true;
                FinishPolygon();
            };
        }

        /// <summary>Stops drawing: the polygon stays, selected, or goes where it hasn't the corners to be one.</summary>
        private void FinishPolygon()
        {
            polygongridmode = false;
            if (drawnpolygon.Points.Count < 3)
            {
                RemovePolygon(drawnpolygon);
                return;
            }

            RememberPolygon(drawnpolygon, null);
            SelectPolygon(drawnpolygon);
        }

        /// <summary>The mouse moved over the map: the side being drawn follows it.</summary>
        private void PolygonMouseMove(MouseEventArgs e)
        {
            PolygonHover(e);
            if (!polygongridmode)
                return;

            polygonMouse = e.Location;
            ((Control) MainMap).Invalidate();
        }

        /// <summary>
        /// A button came up on the map: true for a click on the first corner, or a second one on the last (a double click),
        /// which finish the polygon rather than add to it.
        /// </summary>
        private bool PolygonMouseUp(MouseEventArgs e)
        {
            int count = drawnpolygon.Points.Count;
            if (!polygongridmode || e.Button != MouseButtons.Left || isMouseDraging || count == 0)
                return false;
            if (!IsOnCorner(drawnpolygon.Points[count - 1], e.Location) &&
                !(count >= 3 && IsOnCorner(drawnpolygon.Points[0], e.Location)))
                return false;

            isMouseDown = false;
            CurentRectMarker = null;
            // a double click before there is an area only adds its corner once
            if (count >= 3)
                FinishPolygon();
            return true;
        }

        private bool IsOnCorner(PointLatLng corner, Point at)
        {
            var p = OnMap(corner);
            float dx = p.X - at.X, dy = p.Y - at.Y;
            return dx * dx + dy * dy <= CornerReach * CornerReach;
        }

        // turned with the map too
        private PointF OnMap(PointLatLng point)
        {
            var p = MainMap.FromLatLngToLocal(point);
            return new PointF(p.X, p.Y);
        }

        private void PaintPolygonDrawing(Graphics g)
        {
            if (!polygongridmode)
                return;

            var corners = drawnpolygon.Points.Select(OnMap).ToList();
            if (corners.Count == 0)
            {
                DrawMouseLabel(g, polygonMouse, "Click to place the first corner");
                return;
            }

            bool closes = corners.Count >= 3 && IsOnCorner(drawnpolygon.Points[0], polygonMouse);
            var sides = corners.ToList();
            if (!closes)
                sides.Add(polygonMouse);

            var smoothing = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var color = drawnpolygon.Stroke.Color;
            if (sides.Count >= 3)
            {
                using (var fill = new SolidBrush(Color.FromArgb(50, color)))
                    g.FillPolygon(fill, sides.ToArray());
            }

            using (var pen = new Pen(color, 2) {LineJoin = LineJoin.Round})
            {
                if (closes)
                {
                    g.DrawPolygon(pen, sides.ToArray());
                }
                else
                {
                    g.DrawLines(pen, sides.ToArray());
                    if (sides.Count >= 3)
                    {
                        pen.DashStyle = DashStyle.Dash;
                        g.DrawLine(pen, polygonMouse, corners[0]);
                    }
                }
            }

            g.SmoothingMode = smoothing;

            if (closes)
            {
                DrawMouseLabel(g, polygonMouse, "Click to finish");
                return;
            }

            var pointer = MainMap.FromLocalToLatLng(polygonMouse.X, polygonMouse.Y);
            var length = DistanceText(new PointLatLngAlt(drawnpolygon.Points[corners.Count - 1]).GetDistance(new PointLatLngAlt(pointer)));
            DrawMouseLabel(g, polygonMouse, corners.Count >= 3 ? length + "   Right-click to finish" : length);
        }

        /// <summary>A label beside the pointer for what is being placed on the map, kept inside it.</summary>
        private void DrawMouseLabel(Graphics g, Point mouse, string label)
        {
            label = Translations.Of(label);
            var size = g.MeasureString(label, MouseLabelFont);
            var box = new RectangleF(mouse.X + 14, mouse.Y + 14, size.Width + 8, size.Height + 4);
            if (box.Right > MainMap.Width)
                box.X = mouse.X - 14 - box.Width;
            if (box.Bottom > MainMap.Height)
                box.Y = mouse.Y - 14 - box.Height;

            g.FillRectangle(MouseLabelBack, box);
            g.DrawString(label, MouseLabelFont, Brushes.White, box.X + 4, box.Y + 2);
        }

        /// <summary>A distance in the planner's units: meters or feet up close, kilometers or miles further out.</summary>
        private static string DistanceText(double meters)
        {
            if (Settings.Instance["distunits"] == distances.Feet.ToString())
            {
                double feet = meters * 3.28084;
                return feet < 5280
                    ? feet.ToString("0", CultureInfo.CurrentCulture) + " ft"
                    : (feet / 5280).ToString("0.00", CultureInfo.CurrentCulture) + " mi";
            }

            return meters < 1000
                ? meters.ToString("0", CultureInfo.CurrentCulture) + " m"
                : (meters / 1000).ToString("0.00", CultureInfo.CurrentCulture) + " km";
        }
    }
}
