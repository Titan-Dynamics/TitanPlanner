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
    /// Draws the PLAN screen's table of waypoints as the Log Index draws its logs (<see cref="Log.LogIndexList"/>): the
    /// theme's colors read on every paint, a heading bar, thin lines between the rows and none between the columns, the
    /// row under the pointer lighter, and the current row tinted in the accent with a bar along its start. It stays a
    /// DataGridView, edited as ever; this paints its cells, styles what they are edited in, and spreads the columns over
    /// the table's whole width (<see cref="Add"/> each one that is shown).
    /// </summary>
    public sealed class WaypointTable
    {
        /// <summary>What a column holds, which is how its cells are drawn.</summary>
        public enum Kind
        {
            /// <summary>Text on the left, as the log's file name is: the strong one.</summary>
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

        private const int HeaderHeight = 32;
        private const int RowHeight = 28;
        private const int NumberWidth = 48;
        private const int CellPad = 8;
        private const int IconSize = 22;

        private readonly DataGridView _grid;
        private readonly Dictionary<DataGridViewColumn, Kind> _kinds = new Dictionary<DataGridViewColumn, Kind>();
        private readonly Dictionary<DataGridViewColumn, int> _shares = new Dictionary<DataGridViewColumn, int>();
        private bool _fitting;
        private readonly Font _font = new Font("Segoe UI", 9F);
        private readonly Font _strongFont = new Font("Segoe UI Semibold", 9.75F);
        private readonly Font _headerFont = new Font("Segoe UI Semibold", 9F);
        private int _hoverRow = -1, _hoverColumn = -1, _currentRow = -1;

        /// <summary>What to say in place of the rows while there are none.</summary>
        public Func<string> EmptyText { get; set; }

        public WaypointTable(DataGridView grid)
        {
            _grid = grid;
            grid.BorderStyle = BorderStyle.None;
            grid.CellBorderStyle = DataGridViewCellBorderStyle.None;
            grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
            grid.RowHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
            grid.EnableHeadersVisualStyles = false;
            grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            grid.ColumnHeadersHeight = HeaderHeight;
            grid.RowHeadersWidthSizeMode = DataGridViewRowHeadersWidthSizeMode.DisableResizing;
            grid.RowHeadersWidth = NumberWidth;
            grid.AllowUserToResizeRows = false;
            grid.AllowUserToResizeColumns = false;
            grid.RowTemplate.Height = RowHeight;
            // the theme pass sets the styles' colors, not their font
            grid.DefaultCellStyle.Font = _font;

            grid.CellPainting += Paint;
            grid.Paint += PaintRest;
            grid.CellMouseEnter += (s, e) => Hover(e.RowIndex, e.ColumnIndex);
            grid.MouseLeave += (s, e) => Hover(-1, -1);
            grid.CurrentCellChanged += CurrentCellChanged;
            grid.RowsRemoved += (s, e) => grid.Invalidate();
            grid.EditingControlShowing += StyleEditor;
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
            _kinds[column] = kind;
            _shares[column] = share;
            column.AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
            column.MinimumWidth = width;
            column.Width = width;

            if (OnRight(kind))
                column.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            if (column is DataGridViewComboBoxColumn choice)
                choice.FlatStyle = FlatStyle.Flat;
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

        private static bool OnRight(Kind kind)
        {
            return kind == Kind.Number || kind == Kind.Result;
        }

        private static bool IsIcon(Kind kind)
        {
            return kind == Kind.Delete || kind == Kind.Up || kind == Kind.Down;
        }

        private Kind KindOf(int column)
        {
            return _kinds.TryGetValue(_grid.Columns[column], out var kind) ? kind : Kind.Text;
        }

        #region The pointer and the current row

        private void Hover(int row, int column)
        {
            if (row == _hoverRow && column == _hoverColumn)
                return;

            int before = _hoverRow;
            _hoverRow = row;
            _hoverColumn = column;
            InvalidateRow(before);
            InvalidateRow(row);
            _grid.Cursor = row >= 0 && column >= 0 && IsIcon(KindOf(column)) ? Cursors.Hand : Cursors.Default;
        }

        // all of the rows it goes from and to, where the grid draws only the cells
        private void CurrentCellChanged(object sender, EventArgs e)
        {
            int before = _currentRow;
            _currentRow = _grid.CurrentCell?.RowIndex ?? -1;
            if (before == _currentRow)
                return;
            InvalidateRow(before);
            InvalidateRow(_currentRow);
        }

        private void InvalidateRow(int row)
        {
            if (row >= 0 && row < _grid.RowCount)
                _grid.InvalidateRow(row);
        }

        #endregion

        #region Drawing

        // what isn't a cell: the corner between the scroll bars, left in the system's color, and the table with no rows
        private void PaintRest(object sender, PaintEventArgs e)
        {
            var down = _grid.Controls.OfType<VScrollBar>().FirstOrDefault(a => a.Visible);
            var across = _grid.Controls.OfType<HScrollBar>().FirstOrDefault(a => a.Visible);
            if (down != null && across != null)
            {
                using (var back = new SolidBrush(ThemeManager.BGColor))
                    e.Graphics.FillRectangle(back, down.Left, across.Top, down.Width, across.Height);
            }

            if (_grid.RowCount > 0)
                return;

            var area = _grid.ClientRectangle;
            area.Y += HeaderHeight;
            area.Height -= HeaderHeight;
            TextRenderer.DrawText(e.Graphics, EmptyText?.Invoke() ?? "", _font, area,
                LogStyle.Blend(ThemeManager.BGColor, ThemeManager.TextColor, 0.6),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak |
                TextFormatFlags.NoPrefix);
        }

        private void Paint(object sender, DataGridViewCellPaintingEventArgs e)
        {
            e.Handled = true;
            var g = e.Graphics;
            if (e.RowIndex < 0)
                PaintHeader(g, e.CellBounds, e.ColumnIndex);
            else
                PaintCell(g, e.CellBounds, e.RowIndex, e.ColumnIndex, e.FormattedValue, (e.State & DataGridViewElementStates.Selected) != 0);
        }

        private void PaintHeader(Graphics g, Rectangle r, int column)
        {
            Color back = ThemeManager.ControlBGColor, ink = ThemeManager.TextColor;
            using (var brush = new SolidBrush(back))
                g.FillRectangle(brush, r);

            var dim = LogStyle.Blend(back, ink, 0.72);
            if (column < 0)
            {
                DrawText(g, "#", _headerFont, dim, r, TextFormatFlags.HorizontalCenter);
                return;
            }

            var kind = KindOf(column);
            var cell = _grid.Columns[column].HeaderCell;
            if (kind == Kind.Tick)
            {
                bool all = (cell as CheckBoxHeaderCell)?.Checked == true;
                var box = new Rectangle(r.X, r.Y, RowHeight, r.Height);
                LogGrid.DrawBox(g, box, all, back);
                DrawText(g, _grid.Columns[column].HeaderText, _headerFont, dim,
                    Rectangle.FromLTRB(box.Right - CellPad, r.Y, r.Right + CellPad, r.Bottom), TextFormatFlags.Left);
            }
            else if (!IsIcon(kind))
            {
                // a parameter's name can take two lines
                var text = new Rectangle(r.X + CellPad, r.Y, Math.Max(0, r.Width - CellPad * 2), r.Height);
                var flags = (OnRight(kind) ? TextFormatFlags.Right : TextFormatFlags.Left) | TextFormatFlags.WordBreak |
                            TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
                var header = _grid.Columns[column].HeaderText;
                // a word wider than the column would lose its start
                if (header.Split(' ').Any(a => TextRenderer.MeasureText(g, a, _headerFont, Size.Empty, TextFormatFlags.NoPadding).Width > text.Width))
                {
                    DrawText(g, header, _headerFont, dim, r, TextFormatFlags.Left);
                    return;
                }

                int high = Math.Min(r.Height, TextRenderer.MeasureText(g, header, _headerFont, text.Size, flags).Height);
                TextRenderer.DrawText(g, header, _headerFont,
                    new Rectangle(text.X, r.Y + (r.Height - high) / 2, text.Width, high), dim, flags);
            }
        }

        private void PaintCell(Graphics g, Rectangle r, int row, int column, object value, bool selected)
        {
            Color back = ThemeManager.BGColor, ink = ThemeManager.TextColor, accent = MapButton.Accent;
            var current = _grid.CurrentCell;
            bool chosen = current != null ? current.RowIndex == row : _grid.Rows[row].Selected;
            bool hover = row == _hoverRow;

            var fill = chosen ? LogStyle.Blend(back, accent, 0.16) : hover ? LogStyle.Blend(back, ink, 0.04) : back;
            // a cell the planner has marked, such as a height it couldn't work out, and the rest of a selection
            var marked = column >= 0 && _grid[column, row].HasStyle ? _grid[column, row].Style.BackColor : Color.Empty;
            bool here = current != null && current.RowIndex == row && current.ColumnIndex == column;
            if (!marked.IsEmpty)
                fill = LogStyle.Blend(fill, marked, 0.6);
            else if (selected && !here && column >= 0 && !IsIcon(KindOf(column)))
                fill = LogStyle.Blend(back, accent, 0.28);

            using (var brush = new SolidBrush(fill))
                g.FillRectangle(brush, r);
            using (var line = new Pen(LogStyle.Blend(back, ink, 0.1)))
                g.DrawLine(line, r.Left, r.Bottom - 1, r.Right, r.Bottom - 1);

            if (column < 0)
            {
                if (chosen)
                {
                    using (var bar = new SolidBrush(accent))
                        g.FillRectangle(bar, r.X, r.Y, 3, r.Height - 1);
                }

                DrawText(g, (row + 1).ToString(), _font, chosen ? ink : LogStyle.Blend(back, ink, 0.66), r,
                    TextFormatFlags.HorizontalCenter);
                return;
            }

            var kind = KindOf(column);
            var text = value as string ?? "";
            switch (kind)
            {
                case Kind.Delete:
                case Kind.Up:
                case Kind.Down:
                    DrawIcon(g, r, kind, row, fill, ink, hover, hover && column == _hoverColumn);
                    break;
                case Kind.Tick:
                    LogGrid.DrawBox(g, r, value is bool ticked && ticked, fill);
                    break;
                case Kind.Name:
                    DrawChoice(g, r, text, _strongFont, ink, fill, hover || chosen);
                    break;
                case Kind.Choice:
                    DrawChoice(g, r, text, _font, ink, fill, hover || chosen);
                    break;
                default:
                    bool nothing = text == "0" || text == "0.0";
                    DrawText(g, text, _font,
                        nothing ? LogStyle.Blend(fill, ink, 0.35) : kind == Kind.Result ? LogStyle.Blend(fill, ink, 0.66) : ink, r,
                        OnRight(kind) ? TextFormatFlags.Right : TextFormatFlags.Left);
                    break;
            }

            // where typing goes
            if (here && !IsIcon(kind) && _grid.ContainsFocus)
            {
                using (var ring = new Pen(LogStyle.Blend(fill, accent, 0.8)))
                    g.DrawRectangle(ring, r.X, r.Y, r.Width - 1, r.Height - 2);
            }
        }

        private static void DrawText(Graphics g, string text, Font font, Color color, Rectangle cell, TextFormatFlags side)
        {
            TextRenderer.DrawText(g, text, font,
                new Rectangle(cell.X + CellPad, cell.Y, Math.Max(0, cell.Width - CellPad * 2), cell.Height), color,
                side | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis |
                TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        }

        // the arrow is where the grid opens the list from
        private static void DrawChoice(Graphics g, Rectangle r, string text, Font font, Color ink, Color back, bool lit)
        {
            const int arrow = 18;
            DrawText(g, text, font, ink, new Rectangle(r.X, r.Y, r.Width - arrow, r.Height), TextFormatFlags.Left);
            float cx = r.Right - arrow / 2f - 2, cy = r.Y + r.Height / 2f;
            Stroke(g, LogStyle.Blend(back, ink, lit ? 0.85 : 0.4), 1.6f, new PointF(cx - 3.5f, cy - 2), new PointF(cx, cy + 1.8f),
                new PointF(cx + 3.5f, cy - 2));
        }

        // delete, and up and down, which fade where there is nowhere to go
        private void DrawIcon(Graphics g, Rectangle r, Kind kind, int row, Color back, Color ink, bool rowLit, bool lit)
        {
            bool can = kind == Kind.Delete || (kind == Kind.Up ? row > 0 : row < _grid.RowCount - 1);
            float cx = r.X + r.Width / 2f, cy = r.Y + (r.Height - 1) / 2f;
            var color = LogStyle.Blend(back, ink, !can ? 0.15 : rowLit ? 0.85 : 0.45);
            if (lit && can)
            {
                color = kind == Kind.Delete ? LogStyle.Error : MapButton.Accent;
                var smoothing = g.SmoothingMode;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var path = LogStyle.Rounded(new RectangleF(cx - IconSize / 2f, cy - IconSize / 2f, IconSize, IconSize), 5))
                using (var chip = new SolidBrush(LogStyle.Blend(back, color, 0.22)))
                    g.FillPath(chip, path);
                g.SmoothingMode = smoothing;
            }

            if (kind == Kind.Delete)
            {
                Stroke(g, color, 1.6f, new PointF(cx - 4, cy - 4), new PointF(cx + 4, cy + 4));
                Stroke(g, color, 1.6f, new PointF(cx + 4, cy - 4), new PointF(cx - 4, cy + 4));
                return;
            }

            float up = kind == Kind.Up ? 1 : -1;
            Stroke(g, color, 1.6f, new PointF(cx, cy + 5 * up), new PointF(cx, cy - 4.5f * up));
            Stroke(g, color, 1.6f, new PointF(cx - 4, cy - 0.8f * up), new PointF(cx, cy - 5 * up), new PointF(cx + 4, cy - 0.8f * up));
        }

        private static void Stroke(Graphics g, Color color, float width, params PointF[] points)
        {
            var smoothing = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(color, width) {StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round})
                g.DrawLines(pen, points);
            g.SmoothingMode = smoothing;
        }

        #endregion

        #region Editing

        // what a cell is edited in, in the theme: a little lighter than the row, and a list as tall as the row with its
        // chosen line in the accent
        private void StyleEditor(object sender, DataGridViewEditingControlShowingEventArgs e)
        {
            var back = LogStyle.Blend(ThemeManager.BGColor, ThemeManager.TextColor, 0.1);
            e.CellStyle.BackColor = back;
            e.CellStyle.ForeColor = ThemeManager.TextColor;
            e.Control.BackColor = back;
            e.Control.ForeColor = ThemeManager.TextColor;
            e.Control.Font = _font;

            if (e.Control is ComboBox list)
            {
                list.DrawItem -= DrawItem;
                list.DrawMode = DrawMode.OwnerDrawFixed;
                list.ItemHeight = RowHeight - 8;
                list.DrawItem += DrawItem;
            }
        }

        private static void DrawItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0)
                return;

            var list = (ComboBox) sender;
            // the box itself is as it was, whatever is under the pointer in its list
            bool picked = (e.State & DrawItemState.Selected) != 0 && (e.State & DrawItemState.ComboBoxEdit) == 0;
            using (var fill = new SolidBrush(picked ? MapButton.Accent : list.BackColor))
                e.Graphics.FillRectangle(fill, e.Bounds);
            TextRenderer.DrawText(e.Graphics, list.GetItemText(list.Items[e.Index]), list.Font,
                new Rectangle(e.Bounds.X + 4, e.Bounds.Y, e.Bounds.Width - 4, e.Bounds.Height), picked ? Color.White : list.ForeColor,
                TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis |
                TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        }

        #endregion
    }
}
