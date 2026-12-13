using System;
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
    /// Insert Wp > Dynamic placement on the PLAN map: a line follows the mouse from the last waypoint (or home), showing
    /// its heading and distance, and a click puts a plain waypoint there. Right click or Escape cancels.
    /// </summary>
    public partial class FlightPlanner
    {
#if !LIB
        private ToolStripMenuItem dynamicPlacementToolStripMenuItem;

        // while placing: where the line starts, and the mouse
        private bool dynamicPlacing;
        private PointLatLngAlt dynamicFrom;
        private Point dynamicMouse;

        private static readonly Pen DynamicLinePen = new Pen(Color.FromArgb(230, 255, 210, 0), 2)
            { DashStyle = DashStyle.Dash };
        private static readonly Brush DynamicLabelBack = new SolidBrush(Color.FromArgb(200, 20, 20, 20));
        private static readonly Font DynamicLabelFont = new Font(FontFamily.GenericSansSerif, 9f, FontStyle.Bold);

        private void InitDynamicPlacement()
        {
            dynamicPlacementToolStripMenuItem = new ToolStripMenuItem("Dynamic placement");
            dynamicPlacementToolStripMenuItem.Click += (s, e) => StartDynamicPlacement();
            insertWpToolStripMenuItem.DropDownItems.Insert(
                insertWpToolStripMenuItem.DropDownItems.IndexOf(currentPositionToolStripMenuItem) + 1,
                dynamicPlacementToolStripMenuItem);

            MainMap.Paint += (s, e) => PaintDynamicPlacement(e.Graphics);

            // a right click while placing cancels it, without the map's menu
            contextMenuStrip1.Opening += (s, e) =>
            {
                if (!dynamicPlacing)
                    return;
                e.Cancel = true;
                EndDynamicPlacement();
            };
        }

        private void StartDynamicPlacement()
        {
            dynamicFrom = LastWaypointOrHome();
            dynamicMouse = MainMap.PointToClient(Cursor.Position);
            dynamicPlacing = true;
            MainMap.Cursor = Cursors.Cross;
            ((Control)MainMap).Invalidate();
        }

        private void EndDynamicPlacement()
        {
            dynamicPlacing = false;
            MainMap.Cursor = Cursors.Default;
            ((Control)MainMap).Invalidate();
        }

        /// <summary>The last waypoint with a position, else home, else null.</summary>
        private PointLatLngAlt LastWaypointOrHome()
        {
            try
            {
                // navigation commands (below 100) are the ones the vehicle flies to; DO commands with a position
                // (a region of interest, say) are not on its path
                var placed = GetCommandList().Where(wp => wp.id < 100 && (wp.lat != 0 || wp.lng != 0)).ToList();
                if (placed.Count > 0)
                    return new PointLatLngAlt(placed[placed.Count - 1].lat, placed[placed.Count - 1].lng);
            }
            catch (Exception ex)
            {
                log.Debug(ex);
            }

            if (TryParseNumber(TXT_homelat.Text, out var lat) && TryParseNumber(TXT_homelng.Text, out var lng) &&
                (lat != 0 || lng != 0))
                return new PointLatLngAlt(lat, lng);

            return null;
        }

        private static bool TryParseNumber(string text, out double value)
        {
            return double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value) ||
                   double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        /// <summary>The mouse moved over the map: true while placing, so the map does nothing else with it.</summary>
        private bool DynamicPlacementMouseMove(MouseEventArgs e)
        {
            if (!dynamicPlacing)
                return false;

            dynamicMouse = e.Location;
            var point = MainMap.FromLocalToLatLng(e.X, e.Y);
            currentMarker.Position = point;
            SetMouseDisplay(point.Lat, point.Lng, 0);
            ((Control)MainMap).Invalidate();
            return true;
        }

        /// <summary>A button went down on the map: true while placing, so nothing is picked up or dragged.</summary>
        private bool DynamicPlacementMouseDown(MouseEventArgs e)
        {
            return dynamicPlacing;
        }

        /// <summary>A button came up on the map: a left click places the waypoint.</summary>
        private bool DynamicPlacementMouseUp(MouseEventArgs e)
        {
            if (!dynamicPlacing)
                return false;

            if (e.Button == MouseButtons.Left)
            {
                var point = MainMap.FromLocalToLatLng(e.X, e.Y);
                EndDynamicPlacement();
                AddWPToMap(point.Lat, point.Lng, 0);
            }
            // a right click is ended by the map's menu opening, which comes after this and is kept shut
            return true;
        }

        [KeyboardShortcut(Keys.Escape, "Cancel dynamic waypoint placement")]
        private bool ShortcutCancelDynamicPlacement()
        {
            if (!dynamicPlacing)
                return false;

            EndDynamicPlacement();
            return true;
        }

        /// <summary>A distance in the planner's units: meters or feet up close, kilometers or miles further out.</summary>
        private static string DynamicDistance(double meters)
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

        private void PaintDynamicPlacement(Graphics g)
        {
            if (!dynamicPlacing)
                return;

            var mouse = MainMap.FromLocalToLatLng(dynamicMouse.X, dynamicMouse.Y);
            var to = new PointLatLngAlt(mouse.Lat, mouse.Lng);

            string label;
            if (dynamicFrom != null)
            {
                var from = MainMap.FromLatLngToMapLocal(dynamicFrom);
                var smoothing = g.SmoothingMode;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.DrawLine(DynamicLinePen, from, dynamicMouse);
                g.SmoothingMode = smoothing;

                double heading = (dynamicFrom.GetBearing(to) + 360) % 360;
                double meters = dynamicFrom.GetDistance(to);
                label = heading.ToString("000", CultureInfo.InvariantCulture) + "°  " + DynamicDistance(meters);
            }
            else
            {
                label = "Click to place";
            }

            var size = g.MeasureString(label, DynamicLabelFont);
            var box = new RectangleF(dynamicMouse.X + 14, dynamicMouse.Y + 14, size.Width + 8, size.Height + 4);
            // kept inside the map
            if (box.Right > MainMap.Width)
                box.X = dynamicMouse.X - 14 - box.Width;
            if (box.Bottom > MainMap.Height)
                box.Y = dynamicMouse.Y - 14 - box.Height;

            g.FillRectangle(DynamicLabelBack, box);
            g.DrawString(label, DynamicLabelFont, Brushes.White, box.X + 4, box.Y + 2);
        }
#endif
    }
}
