using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using GMap.NET;
using MissionPlanner.Controls;
using MissionPlanner.Utilities;
using MissionPlanner.Utilities.Mission;

namespace MissionPlanner.GCSViews
{
    /// <summary>
    /// What is drawn on the PLAN map (<see cref="PlanMapOverlay"/>): the plan's buttons, the round ones for the polygon,
    /// the zoom and autoland, home and the map's tools, the distances and the pointer's position, and the zoom. The
    /// designer's labels, zoom slider and box, mission type box and right-hand panel
    /// (<see cref="panelAction"/>) are left hidden: they hold the values, and the tools run their handlers.
    /// </summary>
    public partial class FlightPlanner
    {
        private const string SettingToolsOpen = "plan_tools_open";
        private const string SettingWriteFast = "plan_write_fast";

        private PlanMapOverlay mapOverlay;
        private MapPanels mapPanels;
        private HomeEditor homeEditor;

        // how far and how long the mission is to fly, and what that was worked out from
        private MissionEstimate missionEstimate;
        private (PointLatLngAlt Home, List<Locationwp> Items, double LoiterRadius) measuredMission;
        private string measuredVehicle;
        private double measuredSpeed;

        // from the last waypoint and home to the pointer, while it is on the map
        private string lastDistance, lastBearing, homeDistance, homeBearing;
        private bool pointerOnMap;

        private bool loadingTiles;

        private void InitMapOverlay()
        {
            mapOverlay = new PlanMapOverlay(MainMap)
            {
                Open = Settings.Instance.GetBoolean(SettingToolsOpen, true),
                PositionName = () => coords1.System,
                PositionToolTip = "The pointer's position. Click for GEO, UTM or MGRS."
            };
            mapOverlay.Mission.Rows = MissionReadings;
            mapOverlay.Mission.ToolTip = MissionToolTip;
            mapOverlay.Pointer.Rows = PointerReadings;
            MainMap.MouseEnter += (s, e) => SetPointerOnMap(true);
            MainMap.MouseLeave += (s, e) => SetPointerOnMap(false);
            mapOverlay.Zoom.ZoomTo = level =>
            {
                MainMap.AnimateZoom(level);
                TRK_zoom.Value = (float) level;
                SetMapZoomLevel(level);
            };
            mapOverlay.PositionClicked += (s, e) =>
            {
                // which the table's columns go by too
                var systems = Enum.GetNames(typeof(Coords.CoordsSystems));
                coords1.System = systems[(Array.IndexOf(systems, coords1.System) + 1) % systems.Length];
            };

            PoiMenu.Fill(pOIToolStripMenuItem, () => MouseDownStart);
            // dark, as what they open from
            foreach (var menu in new[] {contextMenuStrip1, contextMenuStripPoly, contextMenuStripZoom, contextMenuStripLoad})
                ThemedMenuRenderer.Apply(menu);

            AddPlanButtons();
            AddRoundButtons();
            AddMapTools();

            foreach (var control in new Control[]
                     {
                         lbl_distance, lbl_prevdist, lbl_homedist, label11, TRK_zoom, Zoomlevel, cmb_missiontype, panelAction
                     })
                control.Visible = false;

            mapPanels = new MapPanels(MainMap, mapOverlay.Zoom, mapOverlay
#if !LIB
                , terrainProfile
#endif
            );
#if !LIB
            // the profile stops short of the zoom, and the cards at the bottom stay above it
            terrainProfile.RightSpace = PlanMapOverlay.ZoomSpace;
            mapOverlay.ClearTo = () => terrainProfile.Top;
#endif
            mapPanels.MapCursor = MapCursor;
            // the imagery's attribution is the overlay's too, clear of the profile
            MainMap.ShowCopyright = false;
            MainMap.OverlayPanel = mapPanels;
            MainMap.Paint += (s, e) => mapOverlay.Draw(e.Graphics);
        }

        #region What is on it

        // the hidden panel's own buttons, drawn here
        private void AddPlanButtons()
        {
            // what to load; the shortcut goes straight to the first
            loadWPFileToolStripMenuItem.ShortcutKeyDisplayString = KeyboardShortcuts.Text(Keys.Control | Keys.O);
            var load = AppButton(BUT_loadwpfile, null, null, null);
            load.Click = at => contextMenuStripLoad.Show(MainMap, new Point(at.Left, at.Bottom + 6));
            load.ToolTip = () => "Load a mission, KML or SHP file";
            mapOverlay.Files.AddRow(false, load,
                AppButton(BUT_saveWPFile, BUT_saveWPFile_Click, "Save the mission to a file", nameof(ShortcutSaveFile)),
                AppButton(findLoc, findLoc_Click, "Find a place by its name", null),
                AppButton(BUT_offlinemaps, BUT_offlinemaps_Click, "Download maps and terrain to use without a connection", null));
            mapOverlay.Edits.AddRow(false,
                new PlanMapOverlay.Tool
                {
                    Look = PlanMapOverlay.Look.Icon, Icon = DrawUndoIcon, Enabled = () => CanUndo, Click = at => Undo(),
                    ToolTip = () => KeyboardShortcuts.Label("Undo", GetType(), nameof(ShortcutUndo))
                },
                new PlanMapOverlay.Tool
                {
                    Look = PlanMapOverlay.Look.Icon, Icon = DrawRedoIcon, Enabled = () => CanRedo, Click = at => Redo(),
                    ToolTip = () => KeyboardShortcuts.Label("Redo", GetType(), nameof(ShortcutRedo))
                });
            // the one that changes the vehicle in red, with how it does beside it
            ConfigurationView.TuningLayout.StyleWrite(BUT_write);
            mapOverlay.Plan.AddRow(false,
                AppButton(BUT_read, BUT_read_Click, "Read the plan from the vehicle", nameof(ShortcutRead)),
                AppButton(BUT_write, (s, e) => WritePlan(), "Write the plan to the vehicle", nameof(ShortcutWrite)),
                new PlanMapOverlay.Tool
                {
                    Look = PlanMapOverlay.Look.Choice,
                    Text = () => TransferBy.ToString(),
                    // as wide for each of them
                    LeastWidth = 86,
                    Click = ChooseTransfer,
                    ToolTip = () => "How Read and Write go:\nStandard, item by item\n" +
                                    "Fast, the same, but a mission is written all at once\nMAVFTP, both as one file"
                });
            chk_usemavftp.CheckedChanged += (s, e) => ((Control) MainMap).Invalidate();
        }

        private enum TransferMethod
        {
            Standard,
            Fast,
            MAVFTP
        }

        // the hidden box has whether it is MAVFTP; only a mission goes fast, and only to the vehicle
        private TransferMethod TransferBy => chk_usemavftp.Checked ? TransferMethod.MAVFTP
            : PlansMission && Settings.Instance.GetBoolean(SettingWriteFast) ? TransferMethod.Fast : TransferMethod.Standard;

        private void WritePlan()
        {
            if (TransferBy == TransferMethod.Fast)
                but_writewpfast_Click(this, EventArgs.Empty);
            else
                BUT_write_Click(this, EventArgs.Empty);
        }

        private void ChooseTransfer(Rectangle at)
        {
            if (DropList.IsOpen)
                return;

            var methods = PlansMission
                ? new[] {TransferMethod.Standard, TransferMethod.Fast, TransferMethod.MAVFTP}
                : new[] {TransferMethod.Standard, TransferMethod.MAVFTP};
            DropList.Show(MainMap, at, MainMap.ClientRectangle, methods, TransferBy, a => a.ToString(), a =>
            {
                var method = (TransferMethod) a;
                chk_usemavftp.Checked = method == TransferMethod.MAVFTP;
                // a fence's doesn't change the mission's
                if (PlansMission && method != TransferMethod.MAVFTP)
                    Settings.Instance[SettingWriteFast] = (method == TransferMethod.Fast).ToString();
                ((Control) MainMap).Invalidate();
            });
        }

        // with its shortcut in the tooltip
        private PlanMapOverlay.Tool AppButton(MyButton button, EventHandler click, string tip, string shortcut)
        {
            return new PlanMapOverlay.Tool
            {
                Look = PlanMapOverlay.Look.AppButton, Button = button,
                Click = at =>
                {
                    if (button.Enabled)
                        click(this, EventArgs.Empty);
                },
                ToolTip = () => KeyboardShortcuts.Label(tip, typeof(FlightPlanner), shortcut)
            };
        }

        private void AddRoundButtons()
        {
            mapOverlay.Rounds.Add(new PlanMapOverlay.Tool
            {
                Icon = DrawPolygonIcon, On = () => polygongridmode,
                Click = at =>
                {
                    // lit, it is done
                    if (polygongridmode)
                        FinishPolygon();
                    else
                        contextMenuStripPoly.Show(MainMap, new Point(at.Right + 4, at.Top));
                },
                ToolTip = () => polygongridmode
                    ? "Finish the polygon"
                    : "Draw or load an area, for a survey or a fence.\nClick one's outline to select it."
            });
            mapOverlay.Rounds.Add(new PlanMapOverlay.Tool
            {
                Icon = DrawZoomToIcon,
                Click = at => contextMenuStripZoom.Show(MainMap, new Point(at.Right + 4, at.Top)),
                ToolTip = () => "Zoom to the vehicle, the mission or home"
            });
#if !LIB
            autolandButton = new PlanMapOverlay.Tool
            {
                Icon = DrawAutolandIcon, On = () => autolandSelected >= 0, Click = ShowAutolandMenu,
                ToolTip = () => "Add a fixed wing autoland.\nClick one of its waypoints to edit it."
            };
            mapOverlay.Rounds.Add(autolandButton);
#endif
            mapOverlay.Taken = () => polygonPanel.Visible ? polygonPanel.Bounds
#if !LIB
                : autolandPanel.Visible ? autolandPanel.Bounds
#endif
                : Rectangle.Empty;
        }

        /// <summary>
        /// Puts the box of what is being edited under the round buttons; on a map not tall enough for that, beside them, or
        /// else beside the bar over them.
        /// </summary>
        private void PlaceBox(Control box)
        {
            if (mapOverlay == null)
                return;
            var bar = mapOverlay.FilesBounds;
            var button = mapOverlay.Rounds.Select(a => a.Bounds).LastOrDefault(a => !a.IsEmpty);
            if (button.IsEmpty)
                button = bar;
            int lowest = MainMap.Height - box.Height - 8;
            box.Location = button.Bottom + 8 <= lowest ? new Point(8, button.Bottom + 8)
                : bar.Bottom + 8 <= lowest ? new Point(button.Right + 8, lowest)
                : new Point(bar.Right + 8, 8);
        }

        private void AddMapTools()
        {
            mapOverlay.Map.AddRow(false,
                new PlanMapOverlay.Tool
                {
                    Look = PlanMapOverlay.Look.Value,
                    Name = () => label4.Text,
                    Text = HomePosition,
                    Note = () => TXT_homealt.Text == "" ? null : TXT_homealt.Text + " " + CurrentState.AltUnit,
                    Click = EditHome,
                    ToolTip = () => "Change the plan's home"
                },
                new PlanMapOverlay.Tool
                {
                    Look = PlanMapOverlay.Look.Fold,
                    Click = at =>
                    {
                        mapOverlay.Open = !mapOverlay.Open;
                        Settings.Instance[SettingToolsOpen] = mapOverlay.Open.ToString();
                        homeEditor?.Hide();
                        ((Control) MainMap).Invalidate();
                    },
                    ToolTip = () => mapOverlay.Open ? "Fold the map's tools" : "Show the map's tools"
                });
            mapOverlay.Map.AddRow(true, new PlanMapOverlay.Tool
            {
                Look = PlanMapOverlay.Look.Choice,
                Text = () => comboBoxMapType.GetItemText(comboBoxMapType.SelectedItem),
                Note = () => loadingTiles ? "loading" : null,
                Click = ShowMapTypes,
                ToolTip = () => toolTip1.GetToolTip(comboBoxMapType)
            });
            mapOverlay.Map.AddRow(false,
                new PlanMapOverlay.Tool
                {
                    Text = () => chk_grid.Text, On = () => chk_grid.Checked,
                    Click = at =>
                    {
                        chk_grid.Checked = !chk_grid.Checked;
                        ((Control) MainMap).Invalidate();
                    },
                    ToolTip = () => "A grid over the map"
                },
                new PlanMapOverlay.Tool
                {
                    Text = () => lnk_kml.Text, Click = at => lnk_kml_LinkClicked(this, null),
                    ToolTip = () => "Open the vehicle and the plan in Google Earth"
                });
            mapOverlay.Map.AddRow(false, new PlanMapOverlay.Tool
            {
                Text = () => BUT_InjectCustomMap.Text,
                Progress = () => progressBarInjectCustomMap.Value / (float) Math.Max(1, progressBarInjectCustomMap.Maximum),
                Click = at => BUT_InjectCustomMap_Click(this, EventArgs.Empty),
                ToolTip = () => "Add a folder of map tiles, shown as the Custom map type"
            });
        }

        #endregion

        #region Icons

        private static Pen IconPen(Color color, float width = 1.8f)
        {
            return new Pen(color, width) {StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round};
        }

        private static void DrawUndoIcon(Graphics g, float cx, float cy, Color color)
        {
            DrawTurnBackIcon(g, cx, cy, color, 1);
        }

        private static void DrawRedoIcon(Graphics g, float cx, float cy, Color color)
        {
            DrawTurnBackIcon(g, cx, cy, color, -1);
        }

        // an arrow that turns back, to the left, or the right for a side of -1
        private static void DrawTurnBackIcon(Graphics g, float cx, float cy, Color color, int side)
        {
            PointF At(float x, float y) => new PointF(cx + x * side, cy + y);
            using (var pen = IconPen(color))
            using (var path = new GraphicsPath())
            {
                path.AddLine(At(-5.5f, -2), At(1.5f, -2));
                path.AddBezier(At(1.5f, -2), At(7.3f, -2), At(7.3f, 5.5f), At(1.5f, 5.5f));
                path.AddLine(At(1.5f, 5.5f), At(-2.5f, 5.5f));
                g.DrawPath(pen, path);
                g.DrawLines(pen, new[] {At(-2.3f, -5.2f), At(-5.5f, -2), At(-2.3f, 1.2f)});
            }
        }

        // an area with a dot on each corner
        private static void DrawPolygonIcon(Graphics g, float cx, float cy, Color color)
        {
            var corners = new[]
            {
                new PointF(cx - 6, cy - 3.5f), new PointF(cx + 1.5f, cy - 7), new PointF(cx + 7, cy + 0.5f),
                new PointF(cx + 2.5f, cy + 6.5f), new PointF(cx - 5.5f, cy + 4.5f)
            };
            using (var pen = IconPen(color, 1.5f))
                g.DrawPolygon(pen, corners);
            using (var brush = new SolidBrush(color))
            {
                foreach (var corner in corners)
                    g.FillEllipse(brush, corner.X - 2, corner.Y - 2, 4, 4);
            }
        }

        // a magnifier with a plus in it
        private static void DrawZoomToIcon(Graphics g, float cx, float cy, Color color)
        {
            using (var pen = IconPen(color))
            {
                g.DrawEllipse(pen, cx - 7, cy - 7, 10.5f, 10.5f);
                g.DrawLine(pen, cx + 2.2f, cy + 2.2f, cx + 6.8f, cy + 6.8f);
            }

            using (var pen = IconPen(color, 1.5f))
            {
                float x = cx - 1.75f, y = cy - 1.75f;
                g.DrawLine(pen, x - 2.4f, y, x + 2.4f, y);
                g.DrawLine(pen, x, y - 2.4f, x, y + 2.4f);
            }
        }

        // a plane coming down onto a runway
        private static void DrawAutolandIcon(Graphics g, float cx, float cy, Color color)
        {
            using (var pen = IconPen(color))
                g.DrawLine(pen, cx - 7, cy + 6.5f, cx + 7, cy + 6.5f);
            using (var pen = IconPen(color, 2.6f))
                g.DrawLine(pen, cx - 6.2f, cy - 1.6f, cx + 5.8f, cy + 2.2f);
            using (var brush = new SolidBrush(color))
            {
                // the wing and the fin, swept back
                g.FillPolygon(brush, new[]
                {
                    new PointF(cx - 2.2f, cy - 0.6f), new PointF(cx - 3.4f, cy - 7.6f), new PointF(cx - 1.4f, cy - 7f),
                    new PointF(cx + 2.8f, cy + 1f)
                });
                g.FillPolygon(brush, new[]
                {
                    new PointF(cx - 7.2f, cy - 1.4f), new PointF(cx - 7.8f, cy - 5f), new PointF(cx - 6.4f, cy - 4.6f),
                    new PointF(cx - 4.2f, cy - 1.2f)
                });
            }
        }

        #endregion

        // a cross while a click on the map places something
        private Cursor MapCursor()
        {
            return sethome || polygongridmode ? Cursors.Cross : hoveredPolygon != null ? Cursors.Hand : Cursors.Default;
        }

        private bool hoveringWaypoint;

        /// <summary>
        /// Goes to the row of a waypoint the pointer is over on the map, which isn't the user picking it there.
        /// </summary>
        private void ShowRowOf(int waypoint)
        {
            hoveringWaypoint = true;
            try
            {
                Commands.CurrentCell = Commands[0, waypoint - 1];
            }
            finally
            {
                hoveringWaypoint = false;
            }
        }

        [KeyboardShortcut(Keys.Escape, "Finish the polygon being drawn, cancel placing home, or close a polygon's box")]
        private bool ShortcutStopPlacing()
        {
            if (polygongridmode)
                FinishPolygon();
            else if (sethome)
                PickHome(false);
            else if (IsPolygonSelected)
                SelectPolygon(null);
            else
                return false;
            return true;
        }

        /// <summary>Has the next click on the map set home, or no longer.</summary>
        private void PickHome(bool pick)
        {
            sethome = pick;
            MainMap.Cursor = MapCursor();
            mapOverlay.Repaint();
        }

        #region Zooming to what is on it

        // a marker's pin stands over its point
        private static readonly Padding PinRoom = new Padding(24, 42, 24, 14);

        /// <summary>
        /// Zooms to everything on an overlay (the mission, the polygon), in the part of the map that is clear: over the
        /// terrain profile, under the buttons and left of the zoom, and between the cards in the corners too where it would
        /// have a point under one.
        /// </summary>
        private void ZoomToOverlay(string id)
        {
            var points = MainMap.Overlays.Where(a => a.Id == id)
                .SelectMany(a => a.Markers.Where(m => m.IsVisible).Select(m => m.Position)
                    .Concat(a.Routes.SelectMany(r => r.Points))
                    .Concat(a == drawnpolygonsoverlay ? a.Polygons.SelectMany(p => p.Points) : new PointLatLng[0])).ToList();
            // before the map is first shown it does its own, then
            if (points.Count == 0 || !MainMap.IsHandleCreated || mapOverlay.FilesBounds.IsEmpty)
            {
                MainMap.ZoomAndCenterMarkers(id);
                return;
            }

            var area = ClearMapArea(points.Count > 1, out var covered);
            if (!FitTo(points, area, out var zoom, out var center))
                return;

            // beside the cards, where that leaves a map to speak of
            if (points.Any(a => IsCovered(a, center, zoom, covered)))
            {
                int middle = area.Left + area.Width / 2;
                int left = covered.Where(a => a.Left < middle).Select(a => a.Right + 8).DefaultIfEmpty(area.Left).Max();
                int right = covered.Where(a => a.Left >= middle).Select(a => a.Left - 8).DefaultIfEmpty(area.Right).Min();
                var between = Rectangle.FromLTRB(left, area.Top, Math.Max(left, right), area.Bottom);
                if (between.Width >= 160 && FitTo(points, between, out var closer, out var beside))
                {
                    zoom = closer;
                    center = beside;
                }
            }

            MainMap.SetZoom(zoom, false);
            MainMap.Position = center;
        }

        /// <summary>Has a point in the middle of the part of the map that is clear, and zooms in to it if it is far out.</summary>
        private void ZoomToPoint(PointLatLng point)
        {
            MainMap.SetZoom(Math.Max(17, MainMap.ZoomTarget), false);
            MainMap.Position = MapFit.CenterOn(MainMap.MapProvider.Projection, point, MainMap.Zoom, MainMap.Size,
                ClearMapArea(false, out _), MainMap.Bearing);
        }

        private Rectangle ClearMapArea(bool route, out List<Rectangle> covered)
        {
            int bottom = MainMap.Height;
#if !LIB
            // the profile isn't up yet for a mission just loaded
            bottom = route ? terrainProfile.TopWithRoute : terrainProfile.Top;
#endif
            var area = mapOverlay.ClearArea(bottom, out covered);
            // with little left over a tall profile, better a point under the buttons than all of them in a dot
            return area.Height >= 140 ? area : Rectangle.FromLTRB(area.Left, 8, area.Right, Math.Max(8, area.Bottom));
        }

        private bool FitTo(List<PointLatLng> points, Rectangle area, out double zoom, out PointLatLng center)
        {
            var inside = Rectangle.FromLTRB(area.Left + PinRoom.Left, area.Top + PinRoom.Top,
                Math.Max(area.Left + PinRoom.Left + 1, area.Right - PinRoom.Right),
                Math.Max(area.Top + PinRoom.Top + 1, area.Bottom - PinRoom.Bottom));
            return MapFit.Fit(MainMap.MapProvider.Projection, points, MainMap.Size, inside, MainMap.Bearing, MainMap.MinZoom,
                Math.Min(20, MainMap.MaxZoom), out zoom, out center);
        }

        private bool IsCovered(PointLatLng point, PointLatLng center, double zoom, List<Rectangle> covered)
        {
            var at = Point.Round(MapFit.OnMap(MainMap.MapProvider.Projection, point, center, zoom, MainMap.Size, MainMap.Bearing));
            var pin = Rectangle.FromLTRB(at.X - 10, at.Y - 34, at.X + 10, at.Y + 6);
            return covered.Any(a => a.IntersectsWith(pin));
        }

        #endregion

        // rather than a fence or rally points
        private bool PlansMission => !(cmb_missiontype.SelectedValue is MAVLink.MAV_MISSION_TYPE type) ||
                                     type == MAVLink.MAV_MISSION_TYPE.MISSION;

        #region Distances

        /// <summary>Works out how far and how long a mission is to fly, for the card in the map's bottom-left corner.</summary>
        private void MeasureMission(PointLatLngAlt home, List<Locationwp> items, double loiterRadius)
        {
            measuredMission = (home, items, loiterRadius);
            missionEstimate = null;
            MeasureMission();
            // the last waypoint may be another one now
            MeasureToPointer();
        }

        // again on the page's timer, for a vehicle whose parameters have arrived or changed since
        private void MeasureMission()
        {
            if (measuredMission.Items == null)
                return;

            // what it goes by, to tell when that changes
            var vehicleClass = MainV2.comPort.MAV.cs.vehicleClass;
            string key = vehicleClass.ToString();
            MissionEstimate.Vehicle vehicle;
            try
            {
                var param = MainV2.comPort.MAV.param;
                vehicle = MissionEstimate.Vehicle.Of(vehicleClass, measuredMission.LoiterRadius, name =>
                {
                    double? value = param[name]?.Value;
                    key += "|" + value;
                    return value;
                });
            }
            catch (Exception ex)
            {
                // a parameter read gives up while a download holds the list: ArduPilot's defaults until the next tick
                log.Warn("Mission estimate: could not read the vehicle's parameters", ex);
                key = null;
                vehicle = MissionEstimate.Vehicle.Of(vehicleClass, measuredMission.LoiterRadius, name => null);
            }

            if (missionEstimate != null && (key == null || key == measuredVehicle))
                return;

            measuredVehicle = key;
            missionEstimate = MissionEstimate.Of(measuredMission.Home, measuredMission.Items, vehicle);
            measuredSpeed = vehicle.Speed;
            lbl_distance.Text = rm.GetString("lbl_distance.Text") + ": " + FormatDistance(missionEstimate.Meters / 1000, false);
            mapOverlay?.Repaint();
        }

        private IEnumerable<(string, string, string)> MissionReadings()
        {
            // a fence and the rally points aren't flown
            if (!PlansMission || missionEstimate == null)
                yield break;

            string note = null;
            switch (missionEstimate.End)
            {
                case MissionEstimate.Ending.Circling:
                    note = "then loiters";
                    break;
                case MissionEstimate.Ending.Repeating:
                    note = "then repeats";
                    break;
                case MissionEstimate.Ending.Unknown:
                    note = "or more";
                    break;
            }

            string about = missionEstimate.Seconds > 0 ? "~" : "";
            yield return ("Mission", about + DistanceText(missionEstimate.Meters) + " / " + about +
                                     LogIndexText.Duration(missionEstimate.Seconds), note);
        }

        private string MissionToolTip()
        {
            if (missionEstimate == null)
                return null;

            var text = "How far the vehicle goes over the ground to fly the whole mission, and how long it takes,\n" +
                       (CommandUtils.KnownHome(measuredMission.Home) == null
                           ? "from the first waypoint as home isn't set, "
                           : "from home, ") + "with its loiters and repeated jumps. Climbs aren't counted as distance.\n" +
                       "The time is at " +
                       (measuredSpeed * CurrentState.multiplierspeed).ToString("0.#", CultureInfo.CurrentCulture) + " " +
                       CurrentState.SpeedUnit + " where the mission doesn't set a speed, without wind or slowing for turns.";
            switch (missionEstimate.End)
            {
                case MissionEstimate.Ending.Circling:
                    return text + "\nIt ends in a loiter with no end, counted as once round.";
                case MissionEstimate.Ending.Repeating:
                    return text + "\nIt ends in a jump that repeats forever, counted as once back.";
                case MissionEstimate.Ending.Unknown:
                    return text + "\nIts jumps repeat for longer than is counted.";
                default:
                    return text;
            }
        }

        private void SetPointerOnMap(bool on)
        {
            pointerOnMap = on;
            mapOverlay.Repaint();
        }

        private IEnumerable<(string, string, string)> PointerReadings()
        {
            if (!pointerOnMap)
                yield break;

            // a fence and the rally points have no last one to go on from
            if (PlansMission)
                yield return ("From last wp", lastDistance, lastBearing);
            yield return ("From home", homeDistance, homeBearing);
            yield return (coords1.System, Coords.Text(coords1.Lat, coords1.Lng, coords1.System) ?? "-", null);

            bool known = !string.IsNullOrEmpty(coords1.AltSource) && coords1.AltSource != srtm.altresponce.Invalid.altsource;
            yield return ("Ground alt",
                known ? coords1.Alt.ToString("0.0", CultureInfo.CurrentCulture) + " " + coords1.AltUnit : "-",
                known ? coords1.AltSource : null);
        }

        // Where the pointer is from the last waypoint, once there is one, and from home. ROIs and the items without a
        // position (an RTL at the end) aren't places to measure from.
        private void MeasureToPointer()
        {
            lastDistance = lastBearing = homeDistance = homeBearing = null;
            var projection = MainMap.MapProvider.Projection;
            PointLatLng pointer = currentMarker.Position;

            // 0 is home
            var home = pointlist.FirstOrDefault();
            var last = pointlist.LastOrDefault(a => IsPlace(a) && a.Tag?.Contains("ROI") != true);
            if (last != null)
            {
                double away = projection.GetDistance(last, pointer), bearing = projection.GetBearing(last, pointer);
                if (!ReferenceEquals(last, home))
                {
                    lastDistance = DistanceText(away * 1000);
                    lastBearing = bearing.ToString("0") + "°";
                }

                lbl_prevdist.Text = rm.GetString("lbl_prevdist.Text") + ": " + FormatDistance(away, true) + " AZ: " +
                                    bearing.ToString("0");
            }

            if (IsPlace(home))
            {
                double away = projection.GetDistance(home, pointer);
                homeDistance = DistanceText(away * 1000);
                homeBearing = projection.GetBearing(home, pointer).ToString("0") + "°";
                lbl_homedist.Text = rm.GetString("lbl_homedist.Text") + ": " + FormatDistance(away, true);
            }
        }

        #endregion

        private static bool IsPlace(PointLatLngAlt point)
        {
            return point != null && (point.Lat != 0 || point.Lng != 0);
        }

        private string HomePosition()
        {
            if (sethome)
                return "Click on the map";

            return HomeEditor.TryParse(TXT_homelat.Text, 90, out var lat) &&
                   HomeEditor.TryParse(TXT_homelng.Text, 180, out var lng) && (lat != 0 || lng != 0)
                ? Coords.Text(lat, lng, Coords.CoordsSystems.GEO.ToString())
                : "Not set";
        }

        private void EditHome(Rectangle at)
        {
            // it was to be picked: typed in after all
            if (sethome)
                PickHome(false);

            if (homeEditor == null)
            {
                homeEditor = new HomeEditor(label4.Text, Label1.Text, label2.Text, label3.Text)
                    {Visible = false, Anchor = AnchorStyles.Top | AnchorStyles.Right};
                homeEditor.Accepted += (lat, lng, alt) =>
                {
                    homeEditor.Hide();
                    RememberHome();
                    // drawn once, with all three
                    quickadd = true;
                    try
                    {
                        TXT_homelat.Text = lat.ToString();
                        TXT_homelng.Text = lng.ToString();
                        TXT_homealt.Text = alt.ToString("0.00");
                    }
                    finally
                    {
                        quickadd = false;
                    }

                    writeKML();
                };
                homeEditor.VehicleClicked += () =>
                {
                    homeEditor.Hide();
                    label4_LinkClicked(this, null);
                };
                homeEditor.PickClicked += () =>
                {
                    homeEditor.Hide();
                    PickHome(true);
                };
                MainMap.Controls.Add(homeEditor);
            }

            if (homeEditor.Visible)
            {
                homeEditor.Hide();
                return;
            }

            homeEditor.Open(TXT_homelat.Text, TXT_homelng.Text, TXT_homealt.Text);
            // beside the card, level with the home it was opened from
            homeEditor.Location = new Point(
                Math.Max(0, MainMap.Width - PlanMapOverlay.ColumnSpace - homeEditor.Width - 8),
                Math.Max(0, Math.Min(at.Top, MainMap.Height - homeEditor.Height - 8)));
        }

        private void ShowMapTypes(Rectangle at)
        {
            if (!DropList.IsOpen)
                DropList.Show(MainMap, at, MainMap.ClientRectangle, comboBoxMapType.Items, comboBoxMapType.SelectedItem,
                    comboBoxMapType.GetItemText, a =>
                    {
                        comboBoxMapType.SelectedItem = a;
                        ((Control) MainMap).Invalidate();
                    });
        }
    }
}
