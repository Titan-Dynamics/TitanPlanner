using MissionPlanner.Utilities;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// The Command Center (the button in Live Data's tools, under the DATA map): a window that plots as much data as the user adds,
    /// Status values and MAVLink fields (<see cref="CommandCenterPicker"/>), each in the MAVLink Inspector's graph
    /// (<see cref="MAVLinkFieldGraph"/>) with its name and a Remove button. They are laid out in a grid whose column
    /// count keeps each graph nearest 5:3 at the window's size (<see cref="CommandCenterGrid"/>). The graphs (and
    /// which show the derivative) and the window's size and place are remembered. One is open at a time, unowned, so
    /// it stays up with the planner minimized.
    /// </summary>
    public class CommandCenter : Form
    {
        private const string GraphsSetting = "CommandCenter_Graphs";
        private const int Gap = 6;

        private static CommandCenter _open;

        // a graph as remembered, and the graph showing it
        private sealed class Cell
        {
            public CommandCenterGraph Graph;
            public MAVLinkFieldGraph View;
        }

        private sealed class GridPanel : Panel
        {
            public GridPanel()
            {
                DoubleBuffered = true;
                ResizeRedraw = true;
            }
        }

        private readonly List<Cell> _cells = new List<Cell>();
        private readonly GridPanel _grid;
        private readonly Label _empty;
        private readonly MyButton _removeAll;
        private readonly Label _count;

        /// <summary>Opens the Command Center, or brings it forward if it is open.</summary>
        public static void ShowWindow()
        {
            if (_open == null || _open.IsDisposed)
            {
                _open = new CommandCenter();
                _open.Show();
                return;
            }

            if (_open.WindowState == FormWindowState.Minimized)
                _open.WindowState = FormWindowState.Normal;
            _open.Activate();
        }

        private CommandCenter()
        {
            Text = "Command Center";
            ClientSize = new Size(1250, 780);
            MinimumSize = new Size(480, 320);
            StartPosition = FormStartPosition.CenterScreen;
            ShowInTaskbar = true;
            Icon = MainV2.instance?.Icon;

            var add = new MyButton {Text = "Add Data", Width = 100, Height = 26, Margin = new Padding(0, 0, 8, 0)};
            add.Click += (s, e) => AddGraphs();
            _removeAll = new MyButton {Text = "Remove All", Width = 100, Height = 26, Margin = new Padding(0, 0, 12, 0)};
            _removeAll.Click += (s, e) => RemoveAll();
            _count = new Label {AutoSize = true, Margin = new Padding(0, 6, 0, 0)};

            var bar = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 38,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Padding = new Padding(Gap, 6, Gap, 6)
            };
            bar.Controls.Add(add);
            bar.Controls.Add(_removeAll);
            bar.Controls.Add(_count);

            _grid = new GridPanel {Dock = DockStyle.Fill};
            _grid.Resize += (s, e) => LayoutGrid();

            _empty = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter,
                Font = new Font(Font.FontFamily, 11),
                Text = "No data yet.\n\nAdd Data picks Status values and MAVLink fields to plot,\n" +
                       "each laid out to fit the window as you add it."
            };
            _grid.Controls.Add(_empty);

            Controls.Add(_grid);
            Controls.Add(bar);

            foreach (var graph in CommandCenterGraph.ParseAll(Settings.Instance[GraphsSetting]))
                AddCell(graph);

            this.RestoreStartupLocation();
            ThemeManager.ApplyThemeTo(this);
            LayoutGrid();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            Save();
            this.SaveStartupLocation();
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            // the graphs stop following the link as they go
            foreach (var cell in _cells)
                cell.View.Stop();
            if (_open == this)
                _open = null;
            base.OnFormClosed(e);
        }

        private void AddGraphs()
        {
            using (var picker = new CommandCenterPicker())
            {
                if (picker.ShowDialog(this) != DialogResult.OK)
                    return;

                _grid.SuspendLayout();
                foreach (var graph in picker.Chosen)
                {
                    var view = AddCell(graph);
                    if (view != null)
                        ThemeManager.ApplyThemeTo(view);
                }

                _grid.ResumeLayout(false);
            }

            Save();
            LayoutGrid();
        }

        /// <summary>
        /// A cell for the graph, following what it graphs; null (and nothing added) when that can't be: a Status
        /// value or a message field the planner doesn't have.
        /// </summary>
        private MAVLinkFieldGraph AddCell(CommandCenterGraph graph)
        {
            var view = new MAVLinkFieldGraph(false, true);
            if (graph.IsStatus)
            {
                if (!StatusValues.IsGraphable(graph.Status))
                {
                    view.Dispose();
                    return null;
                }

                view.Title = graph.Status;
                view.TitleTip = "Status: " + StatusDescription(graph.Status);
                view.FollowStatus(graph.Status);
            }
            else
            {
                var key = Key(graph);
                if (key == null)
                {
                    view.Dispose();
                    return null;
                }

                view.Title = key.Name + (key.Sysid != MainV2.comPort?.MAV?.sysid ? "  (System " + key.Sysid + ")" : "");
                view.TitleTip = key.Title;
                view.Follow(MainV2.comPort, key, Enumerable.Empty<MAVLinkFieldGraph.Sample>());
            }

            view.Derivative = graph.Derivative;

            var cell = new Cell {Graph = graph, View = view};
            view.RemoveClicked += (s, e) => Remove(cell);
            _cells.Add(cell);
            _grid.Controls.Add(view);
            return view;
        }

        private static string StatusDescription(string name)
        {
            try
            {
                return MainV2.comPort?.MAV?.cs?.GetNameandUnit(name) ?? name;
            }
            catch
            {
                return name;
            }
        }

        // the field to follow, or null for a message or field the planner doesn't have, or one that can't be graphed
        private static MAVLinkFieldKey Key(CommandCenterGraph graph)
        {
            var info = MAVLink.MAVLINK_MESSAGE_INFOS.GetMessageInfo(graph.Msgid);
            if (info.type == null)
                return null;

            var field = MAVLinkFields.Of(info.type).FirstOrDefault(a => a.Name == graph.Field);
            return field == null || !MAVLinkFields.IsGraphable(field)
                ? null
                : new MAVLinkFieldKey(graph.Sysid, graph.Compid, graph.Msgid, info.name, field);
        }

        private void Remove(Cell cell)
        {
            _cells.Remove(cell);
            _grid.Controls.Remove(cell.View);
            cell.View.Dispose();
            Save();
            LayoutGrid();
        }

        private void RemoveAll()
        {
            if (_cells.Count == 0)
                return;

            if (CustomMessageBox.Show("Remove all " + _cells.Count + " items of data?", Text, MessageBoxButtons.YesNo) !=
                (int) DialogResult.Yes)
                return;

            _grid.SuspendLayout();
            foreach (var cell in _cells)
            {
                _grid.Controls.Remove(cell.View);
                cell.View.Dispose();
            }

            _cells.Clear();
            _grid.ResumeLayout(false);
            Save();
            LayoutGrid();
        }

        // the graphs as they are, with whether each shows the derivative
        private void Save()
        {
            foreach (var cell in _cells)
                cell.Graph.Derivative = cell.View.Derivative;
            Settings.Instance[GraphsSetting] = CommandCenterGraph.FormatAll(_cells.Select(a => a.Graph));
        }

        // the graphs in the grid, as many columns as keep each nearest 5:3
        private void LayoutGrid()
        {
            _empty.Visible = _cells.Count == 0;
            _removeAll.Enabled = _cells.Count > 0;
            _count.Text = _cells.Count == 0 ? "" : _cells.Count == 1 ? "1 item" : _cells.Count + " items";
            if (_cells.Count == 0)
                return;

            var area = new Rectangle(Gap, 0, _grid.ClientSize.Width - 2 * Gap, _grid.ClientSize.Height - Gap);
            if (area.Width <= 0 || area.Height <= 0)
                return;

            var columns = CommandCenterGrid.Columns(_cells.Count, area.Size, Gap);
            var bounds = CommandCenterGrid.Cells(_cells.Count, area, columns, Gap);

            _grid.SuspendLayout();
            for (int i = 0; i < _cells.Count; i++)
                _cells[i].View.Bounds = bounds[i];
            _grid.ResumeLayout(false);
        }
    }
}
