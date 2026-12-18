using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using MissionPlanner.ArduPilot;
using MissionPlanner.Controls;
using MissionPlanner.Utilities;

namespace MissionPlanner.GCSViews
{
    /// <summary>
    /// The PLAN screen's table of waypoints (<see cref="WaypointTable"/>) and the split between it and the map: a
    /// SplitContainer with the FLY screen's bar (<see cref="SplitterBar"/>), under the map or, switched, at its right. The
    /// designer's docked panels go in it and its two splitters are left hidden, as the right-hand panel is.
    /// </summary>
    public partial class FlightPlanner
    {
        private const string SettingTableHeight = "plan_table_height";
        private const string SettingTableWidth = "plan_table_width";

        // the bar over the table, its headings and five rows
        private const int TableHeight = FieldBox.FieldHeight + 12 + 32 + 28 * 5;
        // the least either side can be dragged to, as a share of both
        private const double LeastShare = 0.1;

        private SplitContainer planSplit;
        private WaypointTable waypointTable;
        private ToolBarRow tableBar;
        // the bar's settings, shown by ShowSettings; CMB_altmode stays hidden
        private FieldBox radiusField, loiterField, altField, altModeField, altWarnField;

        private void InitTable()
        {
            waypointTable = new WaypointTable(Commands)
            {
                EmptyText = () => PlansMission
                    ? "No waypoints yet. Click on the map to add one."
                    : "Nothing here yet. Click on the map to add to it."
            };

            // the least widths fit a window 1040 wide, so the row's buttons are in view there too
            waypointTable.Add(Command, WaypointTable.Kind.Name, 134, 200);
            foreach (var column in new[] {Param1, Param2, Param3, Param4})
                waypointTable.Add(column, WaypointTable.Kind.Number, 52, 70);
            foreach (var column in new[] {Lat, Lon, coordEasting, coordNorthing})
                waypointTable.Add(column, WaypointTable.Kind.Number, 84, 110);
            waypointTable.Add(coordZone, WaypointTable.Kind.Number, 48, 50);
            waypointTable.Add(MGRS, WaypointTable.Kind.Text, 150, 200);
            waypointTable.Add(Alt, WaypointTable.Kind.Number, 52, 70);
            waypointTable.Add(Frame, WaypointTable.Kind.Choice, 76, 90);
            waypointTable.Add(Delete, WaypointTable.Kind.Delete, 32, 0);
            waypointTable.Add(Up, WaypointTable.Kind.Up, 30, 0);
            waypointTable.Add(Down, WaypointTable.Kind.Down, 30, 0);
            waypointTable.Add(Grad, WaypointTable.Kind.Result, 44, 60);
            waypointTable.Add(Angle, WaypointTable.Kind.Result, 52, 60);
            waypointTable.Add(Dist, WaypointTable.Kind.Result, 56, 70);
            waypointTable.Add(AZ, WaypointTable.Kind.Result, 40, 50);
            waypointTable.Add(Check, WaypointTable.Kind.Tick, 50, 0);

            // the row's buttons last on the right, the one that removes it at the end; only shown there, as the code has
            // the columns by their place in the designer
            foreach (var column in new DataGridViewColumn[] {Up, Down, Delete})
                column.DisplayIndex = Commands.Columns.Count - 1;

            InitTableBar();
            InitRowMenu();
        }

        // a mission row's right-click menu, and the row it was opened on
        private ContextMenuStrip rowMenu;
        private int rowMenuRow = -1;

        /// <summary>A mission's rows (not a fence's or rally points') have a right-click menu to add a waypoint above or below one.</summary>
        private void InitRowMenu()
        {
            rowMenu = new ContextMenuStrip();
            rowMenu.Items.Add("Add Above", null, (s, e) => AddWaypointAt(rowMenuRow));
            rowMenu.Items.Add("Add Below", null, (s, e) => AddWaypointAt(rowMenuRow + 1));
            ThemedMenuRenderer.Apply(rowMenu);

            // the row is made the current one, so it shows which it is for
            Commands.CellMouseDown += (s, e) =>
            {
                if (e.Button != MouseButtons.Right || e.RowIndex < 0 || !PlansMission)
                    return;
                int column = e.ColumnIndex >= 0 && Commands.Columns[e.ColumnIndex].Visible ? e.ColumnIndex : Command.Index;
                try
                {
                    Commands.CurrentCell = Commands[column, e.RowIndex];
                }
                catch (InvalidOperationException ex)
                {
                    // a cell being typed in that can't be left yet
                    log.Debug(ex);
                }
            };
            Commands.CellMouseClick += (s, e) =>
            {
                if (e.Button != MouseButtons.Right || e.RowIndex < 0 || !PlansMission)
                    return;
                rowMenuRow = e.RowIndex;
                rowMenu.Show(Cursor.Position);
            };
        }

        /// <summary>
        /// Adds a waypoint to the mission before the item at <paramref name="at"/>, or at the end, and makes it the current
        /// row: on the way between the items either side of it (<see cref="NewWaypoint"/>), else at the map's middle, at
        /// Default Alt as one clicked on the map is.
        /// </summary>
        private void AddWaypointAt(int at)
        {
            if (!PlansMission || at < 0 || at > Commands.Rows.Count)
                return;

            PointLatLngAlt place = null;
            try
            {
                place = NewWaypoint.Place(GetCommandList(), at, GetPlannedHome());
            }
            catch (Exception ex)
            {
                // a row that doesn't read as an item
                log.Debug(ex);
            }

            if (place == null)
                place = new PointLatLngAlt(MainMap.Position.Lat, MainMap.Position.Lng);

            if (at == Commands.Rows.Count)
                at = Commands.Rows.Add();
            else
                Commands.Rows.Insert(at, 1);
            selectedrow = at;

            var command = (splinemode ? MAVLink.MAV_CMD.SPLINE_WAYPOINT : MAVLink.MAV_CMD.WAYPOINT).ToString();
            Commands.Rows[at].Cells[Command.Index].Value = command;
            ChangeColumnHeader(command);

            updateUndoBuffer(false);
            // 0 where it isn't a number, which setfromMap says
            float.TryParse(TXT_DefaultAlt.Text, out var alt);
            setfromMap(place.Lat, place.Lng, (int) alt);

            try
            {
                Commands.CurrentCell = Commands[Command.Index, at];
            }
            catch (InvalidOperationException ex)
            {
                log.Debug(ex);
            }
        }

        // The settings and the buttons over the table: the designer's, put into fields named by their labels, which are left
        // hidden.
        private void InitTableBar()
        {
            tableBar = new ToolBarRow {Dock = DockStyle.Top, Name = "tableBar"};
            panelWaypoints.SuspendLayout();
            // the last three are on the map: how Read and Write go, and two of its buttons
            foreach (var control in new Control[]
                     {
                         LBL_WPRad, label5, LBL_defalutalt, label17, chk_usemavftp, findLoc, BUT_offlinemaps
                     })
                control.Visible = false;

            radiusField = FieldBox.Of(LBL_WPRad.Text, TXT_WPRad);
            loiterField = FieldBox.Of(label5.Text, TXT_loiterrad);
            altField = FieldBox.Of(LBL_defalutalt.Text, TXT_DefaultAlt);
            altModeField = FieldBox.Of(Frame.HeaderText, CMB_altmode);
            altWarnField = FieldBox.Of(label17.Text, TXT_altwarn);
            tableBar.AddSettings(
                // what the table has, by the box's names for them, which are in the types' order
                new SegmentBox(cmb_missiontype, new[] {"cmb_missiontype.Items", "cmb_missiontype.Items1", "cmb_missiontype.Items2"}
                    .Select(a => rm.GetString(a)).ToArray()),
                radiusField, loiterField, altField, altModeField, altWarnField,
                ToolBarRow.Tick(CHK_verifyheight), ToolBarRow.Tick(CHK_splinedefault));

            // the one used most in the accent, the rest of less weight, and the one that empties the plan in red
            ((SecondaryButton) BUT_clear_all).Danger = true;
            // the first is only there with rows ticked, without moving the others
            tableBar.AddButtons(BUT_verifyheight, BUT_Add, BUT_clear_all);

            panelWaypoints.Controls.Add(tableBar);
            Commands.Dock = DockStyle.Fill;
            Commands.BringToFront();
            panelWaypoints.ResumeLayout();
        }

        /// <summary>
        /// Shows the settings that do something for the plan in the table: all of them for a mission, for a fence only the
        /// radius its circles start with, as its items have no altitude, and for rally points what their altitude is from.
        /// </summary>
        private void ShowSettings()
        {
            var type = cmb_missiontype.SelectedValue as MAVLink.MAV_MISSION_TYPE? ?? MAVLink.MAV_MISSION_TYPE.MISSION;
            bool mission = type == MAVLink.MAV_MISSION_TYPE.MISSION, fence = type == MAVLink.MAV_MISSION_TYPE.FENCE;
            var vehicle = MainV2.comPort.MAV.cs;
            bool copter = vehicle.firmware == Firmwares.ArduCopter2;

            radiusField.Visible = mission || fence;
            // planes have one; which vehicle it is for isn't known before one connects, only what the last one was
            loiterField.Visible = mission && (!VehicleConnected || vehicle.vehicleClass == VehicleClass.Plane);
            altWarnField.Visible = mission;
            altField.Visible = !fence;
            // a copter older than 3.3 has only the one
            altModeField.Visible = !fence && !(copter && VehicleConnected && vehicle.version < new Version(3, 3));
            CHK_verifyheight.Visible = !fence && MainV2.DisplayConfiguration.displayCheckHeightBox;
            CHK_splinedefault.Visible = mission && copter;
            UpdateVerifyHeightButton();
        }

        private static bool VehicleConnected => MainV2.comPort.BaseStream != null && MainV2.comPort.BaseStream.IsOpen;

        // what the settings were last shown for: the vehicle, and which of its radii have come
        private (MAVState Vehicle, bool Connected, Firmwares Firmware, Version Version, bool Radius, bool LoiterRadius,
            bool OldFence) shownFor;

        /// <summary>
        /// Has the settings follow the vehicle as one connects, says what it is and sends its parameters, or is gone, with
        /// this screen open all the while. On the screen's timer.
        /// </summary>
        private void FollowVehicle()
        {
            var was = shownFor;
            RememberVehicle();
            if (shownFor.Equals(was))
                return;

            bool another = shownFor.Vehicle != was.Vehicle || shownFor.Connected != was.Connected;
            if (shownFor.Radius && (another || !was.Radius) || shownFor.LoiterRadius && (another || !was.LoiterRadius))
                setWPParams();
            ShowSettings();
            ShowOldFence();
            // a plane's loiters are circles
            writeKML();
        }

        // the settings are as they should be for the vehicle there is
        private void RememberVehicle()
        {
            var vehicle = MainV2.comPort.MAV;
            bool connected = VehicleConnected;
            bool Has(params string[] names) => connected && names.Any(a => vehicle.param.ContainsKey(a));
            shownFor = (vehicle, connected, vehicle.cs.firmware, vehicle.cs.version,
                Has("WP_RADIUS", "WPNAV_RADIUS", "WP_RADIUS_M"), Has("LOITER_RADIUS", "WP_LOITER_RAD"), HasOldFence);
        }

        private void InitPlanSplit()
        {
            planSplit = new SplitContainer
            {
                Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, FixedPanel = FixedPanel.Panel2,
                Name = "planSplit"
            };
            panelBASE.SuspendLayout();
            foreach (var control in new Control[] {panelMap, panelWaypoints})
                panelBASE.Controls.Remove(control);
            foreach (var control in new Control[] {splitter1, splitter2, panelAction})
                control.Visible = false;

            panelMap.Dock = DockStyle.Fill;
            panelWaypoints.Dock = DockStyle.Fill;
            planSplit.Panel1.Controls.Add(panelMap);
            planSplit.Panel2.Controls.Add(panelWaypoints);
            panelBASE.Controls.Add(planSplit);
            panelBASE.ResumeLayout();

            SplitterBar.Apply(planSplit);
            SplitterBar.OnDragEnded(planSplit, () =>
                Settings.Instance[TableOnRight ? SettingTableWidth : SettingTableHeight] =
                    (SplitLength - planSplit.SplitterDistance - planSplit.SplitterWidth).ToString());
            // the same size whatever the screen's is
            planSplit.SizeChanged += (s, e) => SizeTable();
        }

        private bool TableOnRight => planSplit.Orientation == Orientation.Vertical;

        private int SplitLength => TableOnRight ? planSplit.Width : planSplit.Height;

        // the size it was left at, as far as it leaves the map its least
        private void SizeTable()
        {
            int size = TableOnRight
                ? Settings.Instance.GetInt32(SettingTableWidth, Width / 2)
                : Settings.Instance.GetInt32(SettingTableHeight, TableHeight);
            int room = SplitLength - planSplit.SplitterWidth;
            int least = (int) Math.Ceiling(room * LeastShare);
            // minimized, or before it is first laid out
            if (least < 4)
                return;

            try
            {
                planSplit.Panel1MinSize = planSplit.Panel2MinSize = least;
                planSplit.SplitterDistance = room - Math.Max(least, Math.Min(room - least, size));
            }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException)
            {
                // no room for it: left as it was
                log.Debug(ex);
            }
        }

        // under the map, or at its right
        private void DockTable(bool right)
        {
            planSplit.SuspendLayout();
            // out of the way of the other side's
            planSplit.Panel1MinSize = planSplit.Panel2MinSize = 25;
            planSplit.Orientation = right ? Orientation.Vertical : Orientation.Horizontal;
            planSplit.ResumeLayout();
            SizeTable();
        }
    }
}
