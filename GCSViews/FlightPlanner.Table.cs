using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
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
        // CMB_altmode's, which stays hidden
        private FieldBox altModeField;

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

            altModeField = FieldBox.Of(Frame.HeaderText, CMB_altmode);
            tableBar.AddSettings(
                // what the table has, by the box's names for them, which are in the types' order
                new SegmentBox(cmb_missiontype, new[] {"cmb_missiontype.Items", "cmb_missiontype.Items1", "cmb_missiontype.Items2"}
                    .Select(a => rm.GetString(a)).ToArray()),
                FieldBox.Of(LBL_WPRad.Text, TXT_WPRad), FieldBox.Of(label5.Text, TXT_loiterrad),
                FieldBox.Of(LBL_defalutalt.Text, TXT_DefaultAlt), altModeField,
                FieldBox.Of(label17.Text, TXT_altwarn),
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
