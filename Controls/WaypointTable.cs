using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using MissionPlanner.Controls.Logs;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// The PLAN screen's table of waypoints: the app's look for tables (<see cref="TableLook"/>) with its rows numbered, for
    /// their places in the mission, and its columns spread over the table's whole width (<see cref="Add"/> each one that is
    /// shown).
    /// </summary>
    public sealed class WaypointTable
    {
        /// <summary>What a column holds, which is how its cells are drawn.</summary>
        public enum Kind
        {
            /// <summary>What the row is of: the strong one.</summary>
            Name,

            /// <summary>Numbers on the right, a zero faded.</summary>
            Number,

            /// <summary>What the table works out, on the right and faint.</summary>
            Result,

            /// <summary>One of a list, with an arrow.</summary>
            Choice,

            /// <summary>Free text on the left.</summary>
            Text,

            Delete,
            Up,
            Down,
            Tick
        }

        private const int NumberWidth = 48;

        private readonly DataGridView _grid;
        private readonly TableLook _look;
        private readonly Dictionary<DataGridViewColumn, int> _shares = new Dictionary<DataGridViewColumn, int>();
        private bool _fitting;

        /// <summary>What to say in place of the rows while there are none.</summary>
        public Func<string> EmptyText
        {
            get { return _look.EmptyText; }
            set { _look.EmptyText = value; }
        }

        public WaypointTable(DataGridView grid)
        {
            _grid = grid;
            _look = TableLook.Of(grid);
            _look.Numbered = true;
            grid.RowHeadersWidthSizeMode = DataGridViewRowHeadersWidthSizeMode.DisableResizing;
            grid.RowHeadersWidth = NumberWidth;
            grid.AllowUserToResizeRows = false;
            grid.AllowUserToResizeColumns = false;

            grid.SizeChanged += (s, e) => Fit();
            grid.ColumnStateChanged += (s, e) =>
            {
                if (e.StateChanged == DataGridViewElementStates.Visible)
                    Fit();
            };
            // the scroll bar takes its width from the columns; after the layout that shows or hides it
            foreach (var down in grid.Controls.OfType<VScrollBar>())
                down.VisibleChanged += (s, e) => LogStyle.Post(grid, Fit);
            // its numbers are the rows' places, so no order of its own
            foreach (DataGridViewColumn column in grid.Columns)
                column.SortMode = DataGridViewColumnSortMode.NotSortable;
        }

        /// <summary>
        /// A column: its least width, and its share of the width left over, none (0) for one that stays that wide.
        /// </summary>
        public void Add(DataGridViewColumn column, Kind kind, int width, int share)
        {
            _shares[column] = share;
            column.AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
            column.MinimumWidth = width;
            column.Width = width;

            var look = _look.Column(column);
            look.Dim = kind == Kind.Result;
            look.FadesZero = kind == Kind.Number || kind == Kind.Result || kind == Kind.Text;
            look.Icon = kind == Kind.Delete ? CellIcon.Delete
                : kind == Kind.Up ? CellIcon.Up
                : kind == Kind.Down ? CellIcon.Down
                : CellIcon.None;
            if (kind == Kind.Name)
                column.DefaultCellStyle.Font = Look.RowName;
            if (kind == Kind.Number || kind == Kind.Result)
                column.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
        }

        /// <summary>
        /// The columns over the table's whole width, each by its share but no less than its least. The grid's own fill
        /// doesn't count a scroll bar that comes up with it, and leaves the table a little too wide.
        /// </summary>
        private void Fit()
        {
            if (_fitting || _grid.IsDisposed)
                return;

            var shown = _shares.Keys.Where(a => a.Visible).ToList();
            var down = _grid.Controls.OfType<VScrollBar>().FirstOrDefault(a => a.Visible);
            double room = _grid.ClientSize.Width - _grid.RowHeadersWidth - (down?.Width ?? 0) -
                          shown.Where(a => _shares[a] == 0).Sum(a => a.MinimumWidth);
            var sharing = shown.Where(a => _shares[a] > 0).ToList();

            // those whose share is under their least have that, and the rest share what it leaves
            var least = new HashSet<DataGridViewColumn>();
            double each;
            while (true)
            {
                each = (room - least.Sum(a => a.MinimumWidth)) / Math.Max(1, sharing.Where(a => !least.Contains(a)).Sum(a => _shares[a]));
                var under = sharing.Where(a => !least.Contains(a) && _shares[a] * each < a.MinimumWidth).ToList();
                if (under.Count == 0)
                    break;
                least.UnionWith(under);
            }

            _fitting = true;
            try
            {
                // rounded by where each ends, so they come to the whole
                double at = 0;
                foreach (var column in sharing)
                {
                    double end = at + (least.Contains(column) ? column.MinimumWidth : _shares[column] * each);
                    column.Width = Math.Max(column.MinimumWidth, (int) Math.Round(end) - (int) Math.Round(at));
                    at = end;
                }
            }
            finally
            {
                _fitting = false;
            }
        }
    }
}
