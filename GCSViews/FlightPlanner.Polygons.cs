using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using DotSpatial.Data;
using DotSpatial.Projections;
using GMap.NET;
using GMap.NET.WindowsForms;
using MissionPlanner.Controls;
using MissionPlanner.Maps;
using MissionPlanner.Utilities;

namespace MissionPlanner.GCSViews
{
    /// <summary>
    /// The polygons on the PLAN map, as many as are drawn or loaded: <see cref="drawnpolygonsoverlay"/>'s, and in Fence mode
    /// the fence's, which are rows of the table. One at a time is selected, by a click on its outline or a corner (one inside
    /// it is for the map), and has its box (<see cref="PolygonPanel"/>) and, where it isn't a fence, its corners to drag.
    /// <see cref="drawnpolygon"/> is the last one selected or drawn, which surveys and plugins take.
    /// </summary>
    public partial class FlightPlanner
    {
        // how near the pointer has to be to a side to be on it
        private const int SideReach = 7;

        /// <summary>A polygon of the fence in the table.</summary>
        private sealed class FencePolygon
        {
            public int Start, Count;
            public DataGridViewRow[] Rows;
            public MAVLink.MAV_CMD Vertex;
            public List<PointLatLng> Corners;
        }

        private PolygonPanel polygonPanel;

        private GMapPolygon selectedPolygon;

        // a row of the one selected, as its place in the table changes
        private DataGridViewRow selectedFence;

        // the table's, as it was last drawn
        private List<FencePolygon> fencePolygons = new List<FencePolygon>();

        // the corners those made fences here have had, as Clear All leaves them on the map and not a fence that was read
        private readonly List<List<PointLatLng>> fencedPolygons = new List<List<PointLatLng>>();

        // the one under the pointer: a GMapPolygon or a FencePolygon
        private object hoveredPolygon;

        // the corners before one is dragged
        private List<PointLatLng> polygonBefore;

        private Pen polygonPen, polygonSelectedPen;

        private void InitPolygons()
        {
            polygonPanel = new PolygonPanel {Visible = false};
            polygonPanel.InclusionClicked += () => SetFence(MAVLink.MAV_CMD.FENCE_POLYGON_VERTEX_INCLUSION);
            polygonPanel.ExclusionClicked += () => SetFence(MAVLink.MAV_CMD.FENCE_POLYGON_VERTEX_EXCLUSION);
            polygonPanel.OffsetClicked += OffsetSelected;
            polygonPanel.SurveyClicked += SurveySelected;
            polygonPanel.DeleteClicked += DeleteSelected;
            polygonPanel.CloseClicked += () => SelectPolygon(null);
            polygonPanel.SizeChanged += (s, e) => PlaceBox(polygonPanel);
            MainMap.Resize += (s, e) => PlaceBox(polygonPanel);
            MainMap.Controls.Add(polygonPanel);
            MainMap.MouseLeave += (s, e) => HoverPolygon(null);

            // the round button's menu is the right-click menu's too
            polygonToolStripMenuItem.DropDown = contextMenuStripPoly;
        }

        #region The polygons

        private GMapPolygon NewPolygon(IEnumerable<PointLatLng> corners = null)
        {
            return new GMapPolygon((corners ?? new PointLatLng[0]).ToList(), "drawnpoly")
            {
                Stroke = PolygonPen(false), Fill = Brushes.Transparent
            };
        }

        // in the theme's accent, as it is now
        private Pen PolygonPen(bool selected)
        {
            var color = Color.FromArgb(215, MapButton.Accent);
            if (polygonPen == null || polygonPen.Color != color)
            {
                polygonPen = new Pen(color, 2);
                polygonSelectedPen = new Pen(Color.FromArgb(255, color), 3);
            }

            return selected ? polygonSelectedPen : polygonPen;
        }

        /// <summary>Adds polygons that were loaded, in one step for Undo, and selects one that comes alone.</summary>
        private void AddPolygons(List<List<PointLatLng>> shapes)
        {
            var added = shapes.Select(a => NewPolygon(a)).ToList();
            for (int i = 0; i < added.Count; i++)
            {
                drawnpolygonsoverlay.Polygons.Add(added[i]);
                RememberPolygon(added[i], null, i > 0);
                drawnpolygon = added[i];
            }

            SelectPolygon(added.Count == 1 ? added[0] : null);
        }

        private void RemovePolygon(GMapPolygon polygon)
        {
            drawnpolygonsoverlay.Polygons.Remove(polygon);
            if (selectedPolygon == polygon)
                selectedPolygon = null;
            if (hoveredPolygon == polygon)
                hoveredPolygon = null;
            if (drawnpolygon == polygon)
                drawnpolygon = drawnpolygonsoverlay.Polygons.LastOrDefault() ?? NewPolygon();
            ShowPolygons();
        }

        /// <summary>Gives the last polygon selected or drawn other corners, or adds it: what a survey was planned of.</summary>
        public void redrawPolygonSurvey(List<PointLatLngAlt> list)
        {
            var corners = MapPolygons.Open(list.Select(a => (PointLatLng) a));
            drawnpolygon.Points.Clear();
            drawnpolygon.Points.AddRange(corners);
            if (corners.Count == 0)
            {
                RemovePolygon(drawnpolygon);
                return;
            }

            if (!drawnpolygonsoverlay.Polygons.Contains(drawnpolygon))
                drawnpolygonsoverlay.Polygons.Add(drawnpolygon);
            ShowPolygons();
        }

        // Draws them as they are now, with the corners of the one selected, or being drawn, and a plus on each of its sides.
        private void ShowPolygons()
        {
            drawnpolygonsoverlay.Markers.Clear();
            foreach (var polygon in drawnpolygonsoverlay.Polygons)
            {
                polygon.Stroke = PolygonPen(polygon == selectedPolygon);
                MainMap.UpdatePolygonLocalPosition(polygon);
            }

            var edited = polygongridmode ? drawnpolygon : selectedPolygon;
            if (edited != null)
            {
                for (int i = 0; i < edited.Points.Count; i++)
                    AddCorner(edited.Points[i], "grid" + (i + 1));
                // its sides can be split once it is drawn
                if (!polygongridmode)
                    AddSides(edited);
            }

            MainMap.Invalidate();
            ShowPolygonPanel();
        }

        private void AddCorner(PointLatLng point, string tag)
        {
            var corner = new GMapMarkerCorner(point) {ToolTipMode = MarkerTooltipMode.Never, Tag = tag};
            // the map drags what is around a marker
            var grip = new GMapMarkerRect(point) {InnerMarker = corner, Size = new Size(24, 24)};
            grip.Offset = new Point(-grip.Size.Width / 2, -grip.Size.Height / 2);
            drawnpolygonsoverlay.Markers.Add(corner);
            drawnpolygonsoverlay.Markers.Add(grip);
        }

        private void AddSides(GMapPolygon polygon)
        {
            for (int i = 0; i < polygon.Points.Count; i++)
            {
                var now = polygon.Points[i];
                var next = polygon.Points[(i + 1) % polygon.Points.Count];
                var a = MainMap.FromLatLngToLocal(now);
                var b = MainMap.FromLatLngToLocal(next);
                drawnpolygonsoverlay.Markers.Add(
                    new GMapMarkerPlus(MainMap.FromLocalToLatLng((int) ((a.X + b.X) / 2), (int) ((a.Y + b.Y) / 2)))
                    {
                        Tag = new midline {now = now, next = next}
                    });
            }
        }

        #endregion

        #region Selecting one

        private bool IsPolygonSelected => selectedPolygon != null || selectedFence != null;

        private FencePolygon SelectedFence => selectedFence == null ? null
            : fencePolygons.FirstOrDefault(a => a.Rows.Contains(selectedFence));

        /// <summary>Selects a polygon that isn't a fence, or none.</summary>
        private void SelectPolygon(GMapPolygon polygon)
        {
            selectedPolygon = polygon;
            selectedFence = null;
            if (polygon != null)
            {
                drawnpolygon = polygon;
                DoneWithAutoland();
            }

            ShowPolygons();
        }

        private void SelectFence(FencePolygon fence)
        {
            selectedPolygon = null;
            selectedFence = fence?.Rows[0];
            if (fence != null)
                DoneWithAutoland();
            ShowPolygons();
        }

        private void Select(object polygon)
        {
            if (polygon is FencePolygon fence)
                SelectFence(fence);
            else
                SelectPolygon(polygon as GMapPolygon);
        }

        // one thing is edited at a time
        private void DoneWithAutoland()
        {
#if !LIB
            if (autolandSelected >= 0)
                SelectAutoland(-1);
#endif
        }

        // the topmost whose outline is there
        private object PolygonAt(Point at)
        {
            bool IsOn(List<PointLatLng> corners)
            {
                return MapPolygons.IsOnOutline(corners.Select(OnMap).ToList(), at, SideReach);
            }

            return (object) drawnpolygonsoverlay.Polygons.LastOrDefault(a => IsOn(a.Points)) ??
                   fencePolygons.LastOrDefault(a => IsOn(a.Corners));
        }

        /// <summary>
        /// A click on the map off any marker: selects the polygon whose outline it is on, or is done with the one selected.
        /// True then, so the click adds nothing.
        /// </summary>
        private bool PolygonClick(Point at)
        {
            if (polygongridmode || sethome)
                return false;

            var polygon = PolygonAt(at);
            if (polygon == null && !IsPolygonSelected)
                return false;

            Select(polygon);
            return true;
        }

        /// <summary>A click on a marker: a corner of the fence selects its polygon, and any other is done with the one selected.</summary>
        private void PolygonMarkerClick(GMapMarkerRect marker)
        {
            var tag = marker.InnerMarker?.Tag?.ToString();
            if (tag != null && !tag.StartsWith("grid"))
                PickPolygonRow(int.TryParse(tag, out int number) ? number - 1 : -1);
        }

        /// <summary>A row was picked in the table, or its marker on the map.</summary>
        private void PickPolygonRow(int row)
        {
            var fence = fencePolygons.FirstOrDefault(a => row >= a.Start && row < a.Start + a.Count);
            if (fence != null || IsPolygonSelected)
                SelectFence(fence);
        }

        private void HoverPolygon(object polygon)
        {
            if (polygon == hoveredPolygon)
                return;
            hoveredPolygon = polygon;
            ((Control) MainMap).Invalidate();
        }

        // what a click there would select, with the hand over it
        private void PolygonHover(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.None)
                return;

            bool free = !polygongridmode && !sethome && CurentRectMarker == null && CurrentMidLine == null;
            HoverPolygon(free ? PolygonAt(e.Location) : null);
            var cursor = MapCursor();
            if (!MainMap.IsMouseOverMarker && MainMap.Cursor != cursor)
                MainMap.Cursor = cursor;
        }

        // a glow around the one under the pointer, and the fence selected, in their own colors
        private void PaintPolygonHighlights(Graphics g)
        {
            void Glow(object polygon, int alpha)
            {
                var fence = polygon as FencePolygon;
                var corners = fence?.Corners ?? (polygon as GMapPolygon)?.Points;
                if (corners == null || corners.Count < 2)
                    return;
                var color = fence == null ? MapButton.Accent
                    : fence.Vertex == MAVLink.MAV_CMD.FENCE_POLYGON_VERTEX_INCLUSION ? Color.Pink : Color.Red;
                using (var pen = new Pen(Color.FromArgb(alpha, color), 10) {LineJoin = System.Drawing.Drawing2D.LineJoin.Round})
                    g.DrawPolygon(pen, corners.Select(OnMap).ToArray());
            }

            var smoothing = g.SmoothingMode;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            Glow(SelectedFence, 110);
            Glow(hoveredPolygon, 80);
            g.SmoothingMode = smoothing;
        }

        private void ShowPolygonPanel()
        {
            if (polygonPanel == null)
                return;

            var fence = SelectedFence;
            var corners = selectedPolygon?.Points ?? fence?.Corners;
            if (corners == null || polygongridmode)
            {
                polygonPanel.Hide();
                return;
            }

            polygonPanel.Show(fence == null ? PolygonPanel.Kind.Plain
                : fence.Vertex == MAVLink.MAV_CMD.FENCE_POLYGON_VERTEX_INCLUSION ? PolygonPanel.Kind.Inclusion
                : PolygonPanel.Kind.Exclusion, MapPolygons.Area(corners), DistanceText(MapPolygons.Perimeter(corners)),
                shownPlan == MAVLink.MAV_MISSION_TYPE.FENCE, PlansMission);
            PlaceBox(polygonPanel);
        }

        #endregion

        #region What its box does

        private void OffsetSelected(double meters)
        {
            var fence = SelectedFence;
            var corners = selectedPolygon?.Points ?? fence?.Corners;
            if (corners == null)
                return;

            var shapes = MapPolygons.Offset(corners, meters);
            if (shapes.Count == 0)
            {
                CustomMessageBox.Show("Nothing would be left of it.", "Offset");
                return;
            }

            if (fence != null)
            {
                updateUndoBuffer(true);
                WriteFence(fence.Start, fence.Count, shapes, fence.Vertex);
                return;
            }

            var polygon = selectedPolygon;
            RememberPolygon(polygon, polygon.Points.ToList());
            polygon.Points.Clear();
            polygon.Points.AddRange(shapes[0]);
            // where it came apart
            foreach (var shape in shapes.Skip(1))
            {
                var part = NewPolygon(shape);
                drawnpolygonsoverlay.Polygons.Add(part);
                RememberPolygon(part, null, true);
            }

            ShowPolygons();
        }

        private void SurveySelected()
        {
            if (selectedPolygon != null)
                surveyGridToolStripMenuItem_Click(this, EventArgs.Empty);
        }

        private void DeleteSelected()
        {
            var fence = SelectedFence;
            if (fence != null)
            {
                updateUndoBuffer(true);
                WriteFence(fence.Start, fence.Count, new List<List<PointLatLng>>(), fence.Vertex);
            }
            else if (selectedPolygon != null)
            {
                RememberPolygon(selectedPolygon, selectedPolygon.Points.ToList());
                RemovePolygon(selectedPolygon);
            }
        }

        /// <summary>
        /// Has the selected polygon be an inclusion or exclusion fence, or a plain polygon again where it is that already:
        /// a fence's corners are in the fence's list in place of the polygon. In one step for Undo.
        /// </summary>
        private void SetFence(MAVLink.MAV_CMD vertex)
        {
            var fence = SelectedFence;
            if (fence != null)
            {
                updateUndoBuffer(true);
                if (fence.Vertex != vertex)
                {
                    WriteFence(fence.Start, fence.Count, new List<List<PointLatLng>> {fence.Corners}, vertex);
                    return;
                }

                var plain = NewPolygon(fence.Corners);
                RememberPolygon(plain, null, true);
                WriteFence(fence.Start, fence.Count, new List<List<PointLatLng>>(), vertex);
                drawnpolygonsoverlay.Polygons.Add(plain);
                SelectPolygon(plain);
                return;
            }

            var polygon = selectedPolygon;
            if (polygon == null || polygon.Points.Count < 3 || shownPlan != MAVLink.MAV_MISSION_TYPE.FENCE)
                return;

            var corners = polygon.Points.ToList();
            updateUndoBuffer(true);
            RememberPolygon(polygon, corners, true);
            RemovePolygon(polygon);
            WriteFence(Commands.Rows.Count, 0, new List<List<PointLatLng>> {corners}, vertex);
        }

        // writes polygons over rows of the fence's, and selects the first
        private void WriteFence(int start, int remove, List<List<PointLatLng>> shapes, MAVLink.MAV_CMD vertex)
        {
            fencedPolygons.AddRange(shapes);
            // drawn once, with all of it
            quickadd = true;
            try
            {
                for (int i = 0; i < remove; i++)
                    Commands.Rows.RemoveAt(start);

                int row = start;
                foreach (var corners in shapes)
                {
                    for (int i = 0; i < corners.Count; i++)
                        InsertCommand(row++, vertex, corners.Count, 0, 0, 0, corners[i].Lng, corners[i].Lat, i);
                }
            }
            finally
            {
                quickadd = false;
            }

            selectedFence = shapes.Count > 0 ? Commands.Rows[start] : null;
            selectedPolygon = null;
            writeKML();
        }

        #endregion

        #region The fence's

        /// <summary>The fence was drawn again: its polygons may be others, or somewhere else.</summary>
        private void RefreshFencePolygons()
        {
            if (polygonPanel == null)
                return;

            fencePolygons = ReadFencePolygons();
            // known by a corner it still has: known by the one just moved too, for when the others are
            foreach (var corners in fencePolygons.Select(a => a.Corners).ToList())
            {
                if (fencedPolygons.Any(a => IsSame(a, corners)) && !fencedPolygons.Any(a => a.SequenceEqual(corners)))
                    fencedPolygons.Add(corners);
            }

            if (hoveredPolygon is FencePolygon)
                hoveredPolygon = null;
            if (SelectedFence == null)
                selectedFence = null;
            ShowPolygonPanel();
        }

        private List<FencePolygon> ReadFencePolygons()
        {
            var polygons = new List<FencePolygon>();
            if (shownPlan != MAVLink.MAV_MISSION_TYPE.FENCE)
                return polygons;

            List<Locationwp> items;
            try
            {
                items = GetCommandList();
            }
            catch (FormatException)
            {
                // a cell that isn't a number: writeKML says so
                return polygons;
            }

            for (int i = 0; i < items.Count;)
            {
                var vertex = (MAVLink.MAV_CMD) items[i].id;
                int count = (int) items[i].p1;
                bool isPolygon = (vertex == MAVLink.MAV_CMD.FENCE_POLYGON_VERTEX_INCLUSION ||
                                  vertex == MAVLink.MAV_CMD.FENCE_POLYGON_VERTEX_EXCLUSION) && count >= 3 &&
                                 i + count <= items.Count && items.Skip(i).Take(count).All(a => a.id == items[i].id);
                if (!isPolygon)
                {
                    i++;
                    continue;
                }

                polygons.Add(new FencePolygon
                {
                    Start = i, Count = count, Vertex = vertex,
                    Rows = Enumerable.Range(i, count).Select(a => Commands.Rows[a]).ToArray(),
                    Corners = items.Skip(i).Take(count).Select(a => new PointLatLng(a.lat, a.lng)).ToList()
                });
                i += count;
            }

            return polygons;
        }

        // the same polygon, though some of its corners have been moved
        private static bool IsSame(List<PointLatLng> a, List<PointLatLng> b)
        {
            return a.Any(x => b.Any(y => Math.Abs(x.Lat - y.Lat) < 1e-6 && Math.Abs(x.Lng - y.Lng) < 1e-6));
        }

        /// <summary>Clears the list, leaving the polygons made fences here on the map as plain ones.</summary>
        private void ClearRows()
        {
            var left = ReadFencePolygons().Where(a => fencedPolygons.Any(b => IsSame(a.Corners, b))).ToList();
            Commands.Rows.Clear();
            foreach (var corners in left.Select(a => a.Corners))
            {
                var polygon = NewPolygon(corners);
                drawnpolygonsoverlay.Polygons.Add(polygon);
                RememberPolygon(polygon, null, true);
                drawnpolygon = polygon;
            }

            if (left.Count > 0 || selectedFence != null)
                SelectPolygon(null);
        }

        /// <summary>The radius a fence circle placed on the map starts with: the WP Radius box's, in meters as fences are.</summary>
        private double FenceCircleRadius()
        {
            return double.TryParse(TXT_WPRad.Text, out var radius) && radius > 0
                ? Math.Round(radius / CurrentState.multiplierdist, 2)
                : 5;
        }

        #endregion

        #region The return point, and the fence of older vehicles

        private ToolStripMenuItem fenceReturnItem;

        private DataGridViewRow FenceReturnRow()
        {
            return Commands.Rows.Cast<DataGridViewRow>().FirstOrDefault(a =>
                a.Cells[Command.Index].Value?.ToString() == MAVLink.MAV_CMD.FENCE_RETURN_POINT.ToString());
        }

        /// <summary>
        /// Puts the fence's return point there, where a plane that breaks the fence goes with FENCE_ACTION at Guided. A
        /// vehicle takes one only, so where there is one it moves.
        /// </summary>
        private void SetFenceReturn(PointLatLng at)
        {
            updateUndoBuffer(true);
            var row = FenceReturnRow();
            if (row == null)
            {
                AddCommand(MAVLink.MAV_CMD.FENCE_RETURN_POINT, 0, 0, 0, 0, at.Lng, at.Lat, 0);
                return;
            }

            selectedrow = row.Index;
            setfromMap(at.Lat, at.Lng, 0);
        }

        /// <summary>
        /// Whether the connected vehicle's fence and rally points aren't lists of items, as they are since ArduPilot 4.0 and
        /// in the Fence and Rally tabs, but have the protocol of their own that the Geo-Fence and Rally Points menus use.
        /// </summary>
        private static bool HasOldFence
        {
            get
            {
                var vehicle = MainV2.comPort.MAV;
                return VehicleConnected &&
                       (vehicle.cs.capabilities & (uint) MAVLink.MAV_PROTOCOL_CAPABILITY.MISSION_FENCE) == 0 &&
                       // it has had the time to say what it can do
                       (vehicle.cs.capabilities != 0 || vehicle.param.Count > 0);
            }
        }

        // the menus, and what they put on the map, which nothing else can change
        private void ShowOldFence()
        {
            bool old = HasOldFence;
            geoFenceToolStripMenuItem.Visible = old && MainV2.DisplayConfiguration.displayGeoFenceMenu;
            rallyPointsToolStripMenuItem.Visible = old && MainV2.DisplayConfiguration.displayRallyPointsMenu;
            geofenceoverlay.IsVisibile = old;
            rallypointoverlay.IsVisibile = old;
        }

        #endregion

        #region Loading and saving

        public void ContextMenuStripPoly_Opening(object sender, CancelEventArgs e)
        {
            savePolygonToolStripMenuItem.Enabled = drawnpolygonsoverlay.Polygons.Count > 0;
            convertWPToPolygonToolStripMenuItem.Enabled = PlansMission && Commands.Rows.Count > 0;
        }

        public void loadPolygonToolStripMenuItem_Click(object sender, EventArgs e)
        {
            using (var dialog = new OpenFileDialog {Filter = "Polygon (*.poly)|*.poly"})
            {
                if (dialog.ShowDialog() != DialogResult.OK || !File.Exists(dialog.FileName))
                    return;

                try
                {
                    ShowLoaded(MapPolygons.FromFile(File.ReadAllLines(dialog.FileName)));
                }
                catch (Exception ex)
                {
                    log.Error(ex);
                    CustomMessageBox.Show("The file could not be read.\n" + ex.Message, Strings.ERROR);
                }
            }
        }

        public void fromSHPToolStripMenuItem_Click(object sender, EventArgs e)
        {
            using (var dialog = new OpenFileDialog {Filter = "Shape file|*.shp"})
            {
                if (dialog.ShowDialog() != DialogResult.OK || !File.Exists(dialog.FileName))
                    return;

                try
                {
                    ShowLoaded(ReadShapes(dialog.FileName));
                }
                catch (Exception ex)
                {
                    log.Error(ex);
                    CustomMessageBox.Show(Strings.ERROR + "\n" + ex, Strings.ERROR);
                }
            }
        }

        // each of the file's shapes
        private static List<List<PointLatLng>> ReadShapes(string file)
        {
            ProjectionInfo from = null;
            var projection = Path.ChangeExtension(file, ".prj");
            if (File.Exists(projection))
            {
                from = new ProjectionInfo();
                from.ParseEsriString(File.ReadLines(projection).First());
            }

            var shapes = new List<List<PointLatLng>>();
            foreach (var feature in FeatureSet.Open(file).Features)
            {
                shapes.Add(MapPolygons.Open(feature.Geometry.Coordinates.Select(a =>
                {
                    double[] at = {a.X, a.Y}, height = {a.Z};
                    if (from != null)
                        Reproject.ReprojectPoints(at, height, from, KnownCoordinateSystems.Geographic.World.WGS1984, 0, 1);
                    return new PointLatLng(at[1], at[0]);
                })));
            }

            return shapes.Where(a => a.Count >= 3).ToList();
        }

        private void ShowLoaded(List<List<PointLatLng>> shapes)
        {
            if (shapes.Count == 0)
            {
                CustomMessageBox.Show("There is no polygon in the file.", Strings.ERROR);
                return;
            }

            AddPolygons(shapes);
            ZoomToOverlay(drawnpolygonsoverlay.Id);
        }

        public void fromCurrentWaypointsMenuItem_Click(object sender, EventArgs e)
        {
            var corners = GetCommandList().Where(a => a.id == (ushort) MAVLink.MAV_CMD.WAYPOINT && (a.lat != 0 || a.lng != 0))
                .Select(a => new PointLatLng(a.lat, a.lng)).ToList();
            if (corners.Count < 3)
            {
                CustomMessageBox.Show("A polygon takes three waypoints or more.", "From Current Waypoints");
                return;
            }

            AddPolygons(new List<List<PointLatLng>> {MapPolygons.Open(corners)});
            if (CustomMessageBox.Show("Clear current waypoints?", "Confirm", MessageBoxButtons.YesNo) == (int) DialogResult.Yes)
                clearMissionToolStripMenuItem_Click(null, null);
        }

        public void savePolygonToolStripMenuItem_Click(object sender, EventArgs e)
        {
            var polygons = drawnpolygonsoverlay.Polygons.Select(a => a.Points.ToList()).ToList();
            if (polygons.Count == 0)
                return;

            using (var dialog = new SaveFileDialog {Filter = "Polygon (*.poly)|*.poly"})
            {
                if (dialog.ShowDialog() != DialogResult.OK || dialog.FileName == "")
                    return;

                try
                {
                    File.WriteAllLines(dialog.FileName,
                        MapPolygons.ToFile(polygons, "#saved by Mission Planner " + Application.ProductVersion));
                }
                catch (Exception ex)
                {
                    log.Error(ex);
                    CustomMessageBox.Show("The file could not be saved.\n" + ex.Message, Strings.ERROR);
                }
            }
        }

        #endregion
    }
}
