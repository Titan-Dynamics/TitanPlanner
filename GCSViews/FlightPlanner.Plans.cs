using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using GMap.NET;
using GMap.NET.WindowsForms;
using MissionPlanner.Utilities;

namespace MissionPlanner.GCSViews
{
    /// <summary>
    /// The PLAN screen's three plans, the mission, the fence and the rally points, of which the table has one at a time. The
    /// ones it doesn't have are kept as they were left, with their own undo and redo, until it goes back to them: only reading or
    /// loading one replaces it.
    /// </summary>
    public partial class FlightPlanner
    {
        private sealed class KeptPlan
        {
            /// <summary>The table's own rows, with their ticks and what was typed in them.</summary>
            public DataGridViewRow[] Rows;

            /// <summary>What is in them, without home; null where a cell isn't a number.</summary>
            public List<Locationwp> Items;

            /// <summary>The vehicle's copy when it was left, and whether the plan was the same, so not changed here.</summary>
            public List<Locationwp> Vehicles;

            public bool IsVehicles;

            public List<PlanStep> History, Undone;
        }

        /// <summary>Something to undo or redo: what was there before it, of what it changed.</summary>
        private sealed class PlanStep
        {
            /// <summary>The table's items, without home, or null where they didn't change.</summary>
            public List<Locationwp> Items;

            /// <summary>The home boxes' texts, or null where home wasn't moved here.</summary>
            public (string Lat, string Lng, string Alt)? Home;

            /// <summary>The polygons that changed, each with the corners it had, or null where it wasn't there.</summary>
            public List<(GMapPolygon Polygon, List<PointLatLng> Before)> Polygons;
        }

        private readonly Dictionary<MAVLink.MAV_MISSION_TYPE, KeptPlan> keptPlans =
            new Dictionary<MAVLink.MAV_MISSION_TYPE, KeptPlan>();

        // the one the table has
        private MAVLink.MAV_MISSION_TYPE shownPlan = MAVLink.MAV_MISSION_TYPE.MISSION;

        /// <summary>
        /// Takes the plan out of the table to make room for another. Before anything is set up for that one, as the items
        /// are read by their own commands' units.
        /// </summary>
        private void PutAwayPlan(MAVLink.MAV_MISSION_TYPE next)
        {
            if (next == shownPlan)
                return;

            Commands.EndEdit();
            NoteChange();
            // by their numbers, which are other items' in the next
            groupmarkers.Clear();
            var plan = new KeptPlan {Vehicles = VehiclesPlan(shownPlan), History = history, Undone = undone};
            try
            {
                plan.Items = GetCommandList();
                plan.IsVehicles = PlanItems.Same(plan.Items, plan.Vehicles, shownPlan == MAVLink.MAV_MISSION_TYPE.MISSION);
            }
            catch (FormatException ex)
            {
                log.Debug(ex);
            }

            plan.Rows = Commands.Rows.Cast<DataGridViewRow>().ToArray();
            quickadd = true;
            try
            {
                // mono fix
                Commands.CurrentCell = null;
                Commands.Rows.Clear();
            }
            finally
            {
                quickadd = false;
            }

            keptPlans[shownPlan] = plan;
        }

        /// <summary>
        /// Puts a plan in the table as it was left, or the vehicle's copy: the first time, and where it wasn't changed here
        /// and has been read from the vehicle again since.
        /// </summary>
        private void ShowPlan(MAVLink.MAV_MISSION_TYPE type)
        {
            keptPlans.TryGetValue(type, out var kept);
            keptPlans.Remove(type);
            shownPlan = type;
            history = kept?.History ?? new List<PlanStep>();
            undone = kept?.Undone ?? new List<PlanStep>();

            var vehicles = VehiclesPlan(type);
            if (kept == null || (kept.IsVehicles && vehicles.Count > 0 && !PlanItems.Same(vehicles, kept.Vehicles, true)))
            {
                processToScreen(VehiclesItems(type));
                KnowItems(ItemsNow());
                return;
            }

            quickadd = true;
            try
            {
                // the table takes none as a row that isn't there
                if (kept.Rows.Length > 0)
                    Commands.Rows.AddRange(kept.Rows);
                selectedrow = 0;
            }
            finally
            {
                quickadd = false;
            }

            // the commands may be another vehicle's by now
            updateCMDParams();
            KnowItems(ItemsNow());
        }

        #region Undo and redo

        // the table's items as they were last seen, to notice what changes them without saying so first
        private List<Locationwp> knownItems;
        private bool itemsRemembered, noteAsked, puttingBack;

        // home before it was changed here, until that is in a step
        private (string Lat, string Lng, string Alt)? homeBefore;

        // the corners taken back of the polygon being drawn
        private readonly List<PointLatLng> undoneCorners = new List<PointLatLng>();

        private bool CanUndo => polygongridmode ? drawnpolygon.Points.Count > 0 : history.Count > 0;

        private bool CanRedo => polygongridmode ? undoneCorners.Count > 0 : undone.Count > 0;

        private void AddStep(PlanStep step)
        {
            history.Add(step);
            if (history.Count > 40)
                history.RemoveRange(0, history.Count - 40);
            // what was undone was of a plan that is another now
            undone.Clear();
            itemsRemembered |= step.Items != null;
            ((Control) MainMap).Invalidate();
        }

        /// <summary>A polygon is about to change, or was added where it had no corners before.</summary>
        /// <param name="withLast">As part of the step before, not one of its own.</param>
        private void RememberPolygon(GMapPolygon polygon, List<PointLatLng> before, bool withLast = false)
        {
            if (!withLast || history.Count == 0)
                AddStep(new PlanStep());
            var step = history[history.Count - 1];
            (step.Polygons ?? (step.Polygons = new List<(GMapPolygon, List<PointLatLng>)>())).Add((polygon, before));
        }

        private (string Lat, string Lng, string Alt) HomeNow => (TXT_homelat.Text, TXT_homelng.Text, TXT_homealt.Text);

        /// <summary>Home is about to be changed here, not by the vehicle.</summary>
        private void RememberHome()
        {
            homeBefore = homeBefore ?? HomeNow;
            AskToNoteChange();
        }

        // null while a cell isn't a number
        private List<Locationwp> ItemsNow()
        {
            try
            {
                return GetCommandList();
            }
            catch (Exception ex)
            {
                log.Debug(ex);
                return null;
            }
        }

        // once what is changing the table is done with it, which can be in several goes
        private void AskToNoteChange()
        {
            if (noteAsked || !IsHandleCreated)
                return;
            noteAsked = true;
            BeginInvoke((Action) NoteChange);
        }

        /// <summary>
        /// Adds a step for a change to the table that didn't (<see cref="updateUndoBuffer"/>): typed in it, read, loaded or
        /// a plugin's.
        /// </summary>
        private void NoteChange()
        {
            noteAsked = false;
            // part way through a change, whose Invoke runs what was asked for before it
            if (quickadd || puttingBack)
                return;
            var items = ItemsNow();
            if (items == null)
                return;

            var home = homeBefore != null && homeBefore.Value != HomeNow ? homeBefore : null;
            homeBefore = null;
            bool changed = knownItems != null && !PlanItems.Identical(items, knownItems);
            if (!itemsRemembered && (changed || home != null))
                AddStep(new PlanStep {Items = changed ? knownItems : null, Home = home});
            else if (home != null && history.Count > 0)
                history[history.Count - 1].Home = home;
            KnowItems(items);
        }

        private void KnowItems(List<Locationwp> items)
        {
            knownItems = items;
            itemsRemembered = false;
        }

        private void Undo()
        {
            // the last corner of one being drawn
            if (polygongridmode)
                MoveCorner(drawnpolygon.Points, undoneCorners);
            else
                StepThrough(history, undone);
        }

        private void Redo()
        {
            if (polygongridmode)
                MoveCorner(undoneCorners, drawnpolygon.Points);
            else
                StepThrough(undone, history);
        }

        private void MoveCorner(List<PointLatLng> from, List<PointLatLng> to)
        {
            if (from.Count == 0)
                return;
            to.Add(from[from.Count - 1]);
            from.RemoveAt(from.Count - 1);
            ShowPolygons();
        }

        /// <summary>Puts back the last step of one list that still changes something, leaving the way back in the other.</summary>
        private void StepThrough(List<PlanStep> from, List<PlanStep> to)
        {
            // what is being typed in the table is a change too
            Commands.EndEdit();
            NoteChange();

            while (from.Count > 0)
            {
                var step = from[from.Count - 1];
                from.RemoveAt(from.Count - 1);
                var now = NowOf(step);
                if (IsSame(step, now))
                    continue;

                to.Add(now);
                puttingBack = true;
                try
                {
                    PutBack(step);
                }
                finally
                {
                    puttingBack = false;
                }

                break;
            }

            ((Control) MainMap).Invalidate();
        }

        // as it is now, of what the step has
        private PlanStep NowOf(PlanStep step)
        {
            return new PlanStep
            {
                Items = step.Items == null ? null : ItemsNow(),
                Home = step.Home == null ? ((string, string, string)?) null : HomeNow,
                Polygons = step.Polygons?.Select(a => a.Polygon).Distinct()
                    .Select(a => (a, drawnpolygonsoverlay.Polygons.Contains(a) ? a.Points.ToList() : null)).ToList()
            };
        }

        private static bool IsSame(PlanStep step, PlanStep now)
        {
            if (step.Items != null && (now.Items == null || !PlanItems.Identical(step.Items, now.Items)))
                return false;
            if (step.Home != null && step.Home.Value != now.Home.Value)
                return false;
            // where one polygon had several changes, the first has it as it was
            return step.Polygons == null || now.Polygons.All(a =>
            {
                var before = step.Polygons.First(b => b.Polygon == a.Polygon).Before;
                return before == null ? a.Before == null : a.Before != null && before.SequenceEqual(a.Before);
            });
        }

        private void PutBack(PlanStep step)
        {
            var selected = SelectedFence?.Corners ?? selectedPolygon?.Points.ToList();

            if (step.Home != null)
            {
                // drawn once, with all three
                quickadd = true;
                try
                {
                    (TXT_homelat.Text, TXT_homelng.Text, TXT_homealt.Text) = step.Home.Value;
                }
                finally
                {
                    quickadd = false;
                }

                if (step.Items == null)
                    writeKML();
            }

            if (step.Items != null)
                PutBackItems(step.Items);

            UndoPolygons(step);
            KnowItems(ItemsNow());

            // the one selected may be rows of the fence now, or other ones
            if (selected != null && !IsPolygonSelected)
                SelectFence(fencePolygons.FirstOrDefault(a => IsSame(a.Corners, selected)));
        }

        private void PutBackItems(List<Locationwp> items)
        {
            // showing a plan sets these from the vehicle and the items, which is for one that is read
            string radius = TXT_WPRad.Text, loiterRadius = TXT_loiterrad.Text;
            var frame = CMB_altmode.SelectedValue;
            // the rows' ticks stay where they are the same rows
            var ticked = Commands.Rows.Count == items.Count ? CheckedRows() : new List<int>();

            // a mission is shown with its home first: none, so it stays where it is
            WPtoScreen(PlansMission
                ? new[] {new Locationwp {id = (ushort) MAVLink.MAV_CMD.WAYPOINT}}.Concat(items).ToList()
                : items);

            foreach (int row in ticked)
                Commands.Rows[row].Cells[Check.Index].Value = true;
            if (TXT_WPRad.Text != radius)
                TXT_WPRad.Text = radius;
            if (TXT_loiterrad.Text != loiterRadius)
                TXT_loiterrad.Text = loiterRadius;
            if (frame != null && !frame.Equals(CMB_altmode.SelectedValue))
                CMB_altmode.SelectedValue = frame;
        }

        private void UndoPolygons(PlanStep step)
        {
            if (step.Polygons == null)
                return;

            // what was deleted, or made a fence, is selected as it was
            GMapPolygon back = null;
            // the last change first, where one polygon had several
            foreach (var (polygon, before) in Enumerable.Reverse(step.Polygons))
            {
                if (before == null)
                {
                    RemovePolygon(polygon);
                    continue;
                }

                polygon.Points.Clear();
                polygon.Points.AddRange(before);
                if (!drawnpolygonsoverlay.Polygons.Contains(polygon))
                {
                    drawnpolygonsoverlay.Polygons.Add(polygon);
                    back = polygon;
                }
            }

            if (back != null)
                SelectPolygon(back);
            else
                ShowPolygons();
        }

        #endregion

        /// <summary>A plan the table doesn't have, where it was changed here: without home, or null.</summary>
        private List<Locationwp> ChangedPlan(MAVLink.MAV_MISSION_TYPE type)
        {
            return keptPlans.TryGetValue(type, out var kept) && !kept.IsVehicles ? kept.Items : null;
        }

        // the vehicle's copy, with home first for a mission
        private static List<Locationwp> VehiclesItems(MAVLink.MAV_MISSION_TYPE type)
        {
            var mav = MainV2.comPort.MAV;
            var items = type == MAVLink.MAV_MISSION_TYPE.FENCE ? mav.fencepoints
                : type == MAVLink.MAV_MISSION_TYPE.RALLY ? mav.rallypoints : mav.wps;
            return items.OrderBy(a => a.Key).Select(a => (Locationwp) a.Value).ToList();
        }

        private static List<Locationwp> VehiclesPlan(MAVLink.MAV_MISSION_TYPE type)
        {
            return VehiclesItems(type).Skip(type == MAVLink.MAV_MISSION_TYPE.MISSION ? 1 : 0).ToList();
        }
    }
}
