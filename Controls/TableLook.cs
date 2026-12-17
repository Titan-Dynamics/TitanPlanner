using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    /// <summary>A picture a column's cells have in place of what is in them, each pressed as a button is.</summary>
    public enum CellIcon
    {
        None,
        Delete,
        Up,
        Down,

        /// <summary>A column of check boxes as stars, filled where they are ticked.</summary>
        Star
    }

    /// <summary>How a column of a table is drawn (<see cref="TableLook.Column"/>), besides what its type and style say.</summary>
    public sealed class ColumnLook
    {
        /// <summary>Of less weight than the rest, as units are.</summary>
        public bool Dim { get; set; }

        /// <summary>Its zeros faded, for what is set to stand out.</summary>
        public bool FadesZero { get; set; }

        public CellIcon Icon { get; set; }

        /// <summary>Draws what is in a cell, in place of its text.</summary>
        public Action<TableCell> Draw { get; set; }
    }

    /// <summary>A cell as its column draws it (<see cref="ColumnLook.Draw"/>).</summary>
    public sealed class TableCell
    {
        public Graphics Graphics;
        public Rectangle Bounds;
        public int Row;

        /// <summary>What it shows, and the color it is on and the one for its text.</summary>
        public string Text;

        public Color Back, Ink;
    }

    /// <summary>
    /// The app's one look for tables: a heading bar, thin lines between the rows and none between the columns, the row under
    /// the pointer lighter, and the current row tinted in the accent with a bar along its start. The grid stays what it was,
    /// its columns' types, widths and order, its selection, sorting and editing, and the colors and fonts a page gives its
    /// rows and cells; this paints its cells, and styles what they are edited in. The theme pass gives it to every plain grid
    /// (<see cref="Utilities.ThemeManager.ApplyThemeTo(Control)"/>); a page has more to say of its own with
    /// <see cref="Of"/>.
    /// </summary>
    public sealed class TableLook
    {
        // Look.CellPad at the sides of text, with what Windows Forms leaves there itself as it measures and edits it
        private static readonly Padding TextPad = new Padding(4, 5, 5, 6);

        // how high a button in a cell is at most, and its space to the cell's edges
        private const int ButtonHeight = 24, ButtonGap = 3;
        private const int RowHeadingWidth = 24;

        private static readonly ConditionalWeakTable<DataGridView, TableLook> All = new ConditionalWeakTable<DataGridView, TableLook>();
        private static readonly ColumnLook Usual = new ColumnLook();

        private readonly DataGridView _grid;
        private readonly Dictionary<DataGridViewColumn, ColumnLook> _columns = new Dictionary<DataGridViewColumn, ColumnLook>();
        private int _hoverRow = -1, _hoverColumn = -1, _currentRow = -1;
        private bool _hand;

        /// <summary>Gives it to a grid, once however often it is asked, in the theme's colors as they are now.</summary>
        public static void Apply(DataGridView grid)
        {
            Of(grid).TakeColors();
        }

        /// <summary>A grid's look, which it has from now on.</summary>
        public static TableLook Of(DataGridView grid)
        {
            return All.GetValue(grid, a => new TableLook(a));
        }

        /// <summary>What to say in place of the rows while there are none.</summary>
        public Func<string> EmptyText { get; set; }

        /// <summary>Whether the rows' headings number them.</summary>
        public bool Numbered { get; set; }

        /// <summary>Only to be read: no row is the current one or lights up.</summary>
        public bool Plain { get; set; }

        /// <summary>How a column is drawn, to change.</summary>
        public ColumnLook Column(DataGridViewColumn column)
        {
            if (!_columns.TryGetValue(column, out var look))
                _columns[column] = look = new ColumnLook();
            return look;
        }

        private TableLook(DataGridView grid)
        {
            _grid = grid;
            // only a class of grid can ask for this itself, and without it the rows flicker as they light up
            typeof(Control).GetProperty("DoubleBuffered", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(grid, true, null);

            grid.BorderStyle = BorderStyle.None;
            grid.CellBorderStyle = DataGridViewCellBorderStyle.None;
            grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
            grid.RowHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
            grid.EnableHeadersVisualStyles = false;
            grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            grid.ColumnHeadersHeight = Look.HeaderHeight;
            // what it measures and edits text with; set on one of its own, as the grid gives out a copy of one with parts missing
            grid.DefaultCellStyle = new DataGridViewCellStyle(grid.DefaultCellStyle) {Font = Look.Text, Padding = TextPad};
            TakeColors();

            foreach (DataGridViewColumn column in grid.Columns)
                Take(column);
            // only somewhere to press to select a row, where the page hasn't given it a width
            if (grid.RowHeadersVisible && !TypeDescriptor.GetProperties(grid)[nameof(grid.RowHeadersWidth)].ShouldSerializeValue(grid))
                grid.RowHeadersWidth = RowHeadingWidth;
            Raise(grid.RowTemplate);
            RaiseRows(0, grid.RowCount);

            grid.RowsAdded += (s, e) => RaiseRows(e.RowIndex, e.RowCount);
            grid.ColumnAdded += (s, e) => Take(e.Column);
            grid.ColumnRemoved += (s, e) => _columns.Remove(e.Column);
            grid.CellPainting += Paint;
            grid.RowPostPaint += PaintRow;
            grid.Paint += PaintRest;
            grid.CellMouseEnter += (s, e) => Hover(e.RowIndex, e.ColumnIndex);
            grid.MouseLeave += (s, e) => Hover(-1, -1);
            grid.MouseMove += (s, e) =>
            {
                // past the last row
                if (_hoverColumn >= 0 && grid.HitTest(e.X, e.Y).Type == DataGridViewHitTestType.None)
                    Hover(-1, -1);
            };
            grid.Scroll += (s, e) => HoverUnderPointer();
            grid.CurrentCellChanged += CurrentCellChanged;
            // past the last column too, which the grid doesn't draw again
            grid.SelectionChanged += (s, e) =>
            {
                if (WholeRows)
                    grid.Invalidate();
            };
            grid.RowsRemoved += (s, e) =>
            {
                if (Numbered)
                    grid.Invalidate();
            };
            grid.EnabledChanged += (s, e) => grid.Invalidate();
            grid.EditingControlShowing += StyleEditor;
        }

        // what a column has from its type: the room round what is edited or pressed, and the least its heading needs
        private void Take(DataGridViewColumn column)
        {
            if (column is DataGridViewComboBoxColumn choice)
            {
                choice.FlatStyle = FlatStyle.Flat;
                // its list's box is as big as the cell, but for the line under it
                column.DefaultCellStyle.Padding = new Padding(0, 0, 0, 1);
            }
            else if (column is DataGridViewButtonColumn)
            {
                column.DefaultCellStyle.Padding = new Padding(ButtonGap, ButtonGap, ButtonGap, ButtonGap + 1);
            }

            if (column.InheritedAutoSizeMode != DataGridViewAutoSizeColumnMode.None)
                return;
            int wide = (column.HeaderText ?? "").Split(' ').Max(a => Look.WidthOf(a, Look.Strong)) + Look.CellPad * 2;
            if (column.Width < wide)
                column.Width = wide;
        }

        // as high as rows are, where the page has it lower or leaves it to the text
        private void Raise(DataGridViewRow row)
        {
            if (_grid.AutoSizeRowsMode != DataGridViewAutoSizeRowsMode.None)
                row.MinimumHeight = Math.Max(row.MinimumHeight, Look.RowHeight);
            else if (row.Height < Look.RowHeight)
                row.Height = Look.RowHeight;
        }

        // those a page makes itself, rather than from the template. A grid of rows it only asks for has no others, and can
        // have a great many
        private void RaiseRows(int from, int count)
        {
            for (int i = from; i < from + count && !_grid.VirtualMode; i++)
            {
                if (_grid.Rows.SharedRow(i).Height < Look.RowHeight)
                    Raise(_grid.Rows[i]);
            }
        }

        // for what Windows Forms draws of it. Only what changed is set, as the grid measures itself again for each
        private void TakeColors()
        {
            Color page = Look.Page, ink = Look.Ink, line = Look.Line(page);
            if (_grid.ForeColor != ink)
                _grid.ForeColor = ink;
            if (_grid.BackgroundColor != page)
                _grid.BackgroundColor = page;
            if (_grid.GridColor != line)
                _grid.GridColor = line;

            // over the columns' own, which are the designer's, and under those a page gives a row or a cell
            var rows = _grid.RowsDefaultCellStyle;
            if (rows.BackColor != page || rows.ForeColor != ink || rows.Font != null)
                _grid.RowsDefaultCellStyle = new DataGridViewCellStyle(rows) {BackColor = page, ForeColor = ink, Font = null};
            var others = _grid.AlternatingRowsDefaultCellStyle;
            if (!others.BackColor.IsEmpty || !others.ForeColor.IsEmpty || others.Font != null)
                _grid.AlternatingRowsDefaultCellStyle =
                    new DataGridViewCellStyle(others) {BackColor = Color.Empty, ForeColor = Color.Empty, Font = null};

            var headings = _grid.ColumnHeadersDefaultCellStyle;
            if (headings.BackColor != Look.Surface || headings.ForeColor != ink || !Equals(headings.Font, Look.Strong))
                _grid.ColumnHeadersDefaultCellStyle = _grid.RowHeadersDefaultCellStyle = new DataGridViewCellStyle(headings)
                {
                    BackColor = Look.Surface, ForeColor = ink, Font = Look.Strong, Padding = new Padding(TextPad.Left, 0, TextPad.Right, 0)
                };
        }

        #region The pointer and the current row

        private bool WholeRows => _grid.SelectionMode == DataGridViewSelectionMode.FullRowSelect;

        // tinted: the row with the current cell, or those selected where rows are selected as a whole
        private bool IsChosen(int row)
        {
            if (Plain)
                return false;
            int current = _grid.CurrentCellAddress.Y;
            return WholeRows || current < 0
                ? (_grid.Rows.GetRowState(row) & DataGridViewElementStates.Selected) != 0
                : row == current;
        }

        private bool IsPressed(int column)
        {
            return LookOf(column).Icon != CellIcon.None || _grid.Columns[column] is DataGridViewButtonColumn ||
                   _grid.Columns[column] is DataGridViewLinkColumn;
        }

        private void Hover(int row, int column)
        {
            if (row == _hoverRow && column == _hoverColumn)
                return;

            int before = _hoverRow;
            bool headings = before < 0 && _hoverColumn >= 0 || row < 0 && column >= 0;
            _hoverRow = row;
            _hoverColumn = column;
            InvalidateRow(before);
            InvalidateRow(row);
            if (headings)
                _grid.Invalidate(new Rectangle(0, 0, _grid.Width, _grid.ColumnHeadersHeight));

            // left alone otherwise: the grid has its own over a heading's edge
            bool hand = row >= 0 && column >= 0 && IsPressed(column);
            if (hand == _hand)
                return;
            _hand = hand;
            _grid.Cursor = hand ? Cursors.Hand : Cursors.Default;
        }

        // the rows have moved under it
        private void HoverUnderPointer()
        {
            if (_hoverRow < 0)
                return;
            var at = _grid.PointToClient(Control.MousePosition);
            var hit = _grid.HitTest(at.X, at.Y);
            Hover(hit.RowIndex, hit.ColumnIndex);
        }

        // all of the rows it goes from and to, where the grid draws only the cells
        private void CurrentCellChanged(object sender, EventArgs e)
        {
            int before = _currentRow;
            _currentRow = _grid.CurrentCellAddress.Y;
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

        private ColumnLook LookOf(int column)
        {
            return _columns.TryGetValue(_grid.Columns[column], out var look) ? look : Usual;
        }

        private void Paint(object sender, DataGridViewCellPaintingEventArgs e)
        {
            // the page has drawn it itself
            if (e.Handled)
                return;

            e.Handled = true;
            if (e.RowIndex < 0)
                PaintHeading(e);
            else if (e.ColumnIndex < 0)
                PaintRowHeading(e);
            else
                PaintCell(e);
        }

        private void PaintHeading(DataGridViewCellPaintingEventArgs e)
        {
            var g = e.Graphics;
            var r = e.CellBounds;
            Color back = Look.Surface, dim = Look.Blend(back, Look.Ink, 0.72);
            Fill(g, r, back);
            if (e.ColumnIndex < 0)
            {
                if (Numbered)
                    Look.DrawText(g, "#", Look.Strong, dim, r, TextFormatFlags.HorizontalCenter);
                return;
            }

            var column = _grid.Columns[e.ColumnIndex];
            var sorted = column.HeaderCell.SortGlyphDirection;
            bool over = _hoverRow < 0 && _hoverColumn >= 0;
            bool lit = over && _hoverColumn == e.ColumnIndex && column.SortMode != DataGridViewColumnSortMode.NotSortable;
            var ink = !_grid.Enabled ? Look.Off(back) : lit || sorted != SortOrder.None ? Look.Ink : dim;

            // where a column can be dragged wider, while the pointer is on the headings
            if (over && _grid.AllowUserToResizeColumns && column.Resizable == DataGridViewTriState.True)
                Fill(g, new Rectangle(r.Right - 1, r.Y + 8, 1, r.Height - 16), Look.Blend(back, Look.Ink, 0.25));

            if (column.HeaderCell is CheckBoxHeaderCell box)
            {
                var tick = new Rectangle(r.X, r.Y, Look.RowHeight, r.Height);
                Look.DrawTick(g, tick, box.Checked, back);
                Look.DrawText(g, column.HeaderText, Look.Strong, ink,
                    Rectangle.FromLTRB(tick.Right - Look.CellPad, r.Y, r.Right + Look.CellPad, r.Bottom));
            }
            else if (LookOf(e.ColumnIndex).Icon == CellIcon.None)
            {
                DrawHeadingText(g, r, column.HeaderText ?? "", SideOf(column.DefaultCellStyle.Alignment), ink, sorted);
            }
        }

        // over its cells' side, on two lines where it needs them
        private static void DrawHeadingText(Graphics g, Rectangle r, string text, TextFormatFlags side, Color ink, SortOrder sorted)
        {
            const int arrow = 12;
            if (sorted != SortOrder.None)
            {
                int wide = Math.Min(Look.WidthOf(text, Look.Strong), r.Width - Look.CellPad * 2 - arrow);
                // after it, or before one on the right, which stays over its numbers
                float x = side == TextFormatFlags.Right ? r.Right - Look.CellPad - wide - 8
                    : side == TextFormatFlags.HorizontalCenter ? r.X + (r.Width + wide) / 2f + 8
                    : r.X + Look.CellPad + wide + 8;
                Look.DrawArrow(g, Look.AccentOn(Look.Surface), x, r.Y + r.Height / 2f, sorted == SortOrder.Ascending ? Pointing.Up : Pointing.Down);
                r = side == TextFormatFlags.Right ? new Rectangle(r.X + arrow, r.Y, r.Width - arrow, r.Height)
                    : side == TextFormatFlags.HorizontalCenter ? r
                    : new Rectangle(r.X, r.Y, r.Width - arrow, r.Height);
            }

            // a word wider than the column would lose its start
            if (text.Split(' ').Any(a => TextRenderer.MeasureText(g, a, Look.Strong, Size.Empty, TextFormatFlags.NoPadding).Width >
                                         r.Width - Look.CellPad * 2))
                Look.DrawText(g, text, Look.Strong, ink, r);
            else
                Look.DrawLines(g, text, Look.Strong, ink, r, side);
        }

        private void PaintRowHeading(DataGridViewCellPaintingEventArgs e)
        {
            var g = e.Graphics;
            var r = e.CellBounds;
            int row = e.RowIndex;
            var fill = FillOf(row);
            Fill(g, r, fill);
            DrawLine(g, r);

            if (_grid.ShowRowErrors && !string.IsNullOrEmpty(e.ErrorText))
                Look.DrawText(g, "!", Look.RowName, Look.Error, r, TextFormatFlags.HorizontalCenter, 0);
            else if (Numbered || e.Value != null)
                Look.DrawText(g, Numbered ? (row + 1).ToString() : e.Value.ToString(), Look.Text, IsChosen(row) ? Look.Ink : Look.Dim(fill), r,
                    TextFormatFlags.HorizontalCenter, 2);
            else if (row == _grid.NewRowIndex)
                DrawPlus(g, r, Look.Dim(fill));
        }

        // where a new row is typed in
        private static void DrawPlus(Graphics g, Rectangle r, Color color)
        {
            float x = r.X + r.Width / 2f, y = r.Y + (r.Height - 1) / 2f;
            Look.DrawStroke(g, color, 1.6f, new PointF(x - 4, y), new PointF(x + 4, y));
            Look.DrawStroke(g, color, 1.6f, new PointF(x, y - 4), new PointF(x, y + 4));
        }

        private bool IsLit(int row)
        {
            return row == _hoverRow && !Plain;
        }

        // a row's color where it has no cells, marked as the page has marked all of it
        private Color FillOf(int row)
        {
            var fill = Look.Row(Look.Page, IsLit(row), IsChosen(row));
            var shared = _grid.Rows.SharedRow(row);
            return shared.HasDefaultCellStyle && IsMark(shared.DefaultCellStyle.BackColor)
                ? Look.Blend(fill, shared.DefaultCellStyle.BackColor, 0.6)
                : fill;
        }

        private void PaintCell(DataGridViewCellPaintingEventArgs e)
        {
            var g = e.Graphics;
            var r = e.CellBounds;
            int row = e.RowIndex;
            var look = LookOf(e.ColumnIndex);
            bool chosen = IsChosen(row), rowLit = IsLit(row) || chosen, lit = IsLit(row) && e.ColumnIndex == _hoverColumn;
            bool here = _grid.CurrentCellAddress == new Point(e.ColumnIndex, row);
            bool edited = here && _grid.EditingControl != null;

            var fill = edited ? Look.Editor : Look.Row(Look.Page, IsLit(row), chosen);
            // one the page has marked, such as a value that was changed, and the rest of a selection
            var marked = e.CellStyle.BackColor;
            if (!edited && IsMark(marked))
                fill = Look.Blend(fill, marked, 0.6);
            else if (!here && !WholeRows && !Plain && look.Icon == CellIcon.None && (e.State & DataGridViewElementStates.Selected) != 0)
                fill = Look.Blend(Look.Page, Look.Accent, 0.28);
            Fill(g, r, fill);

            var ink = !_grid.Enabled ? Look.Off(fill)
                : e.CellStyle.ForeColor != _grid.RowsDefaultCellStyle.ForeColor ? e.CellStyle.ForeColor
                : look.Dim ? Look.Dim(fill)
                : Look.Ink;
            // what it is edited in is over it
            if (!edited)
                DrawContent(e, look, fill, ink, rowLit, lit);

            DrawLine(g, r);
            if (_grid.ShowCellErrors && !string.IsNullOrEmpty(e.ErrorText))
                DrawRing(g, r, Look.Error);
            // where typing goes
            else if (here && (edited || !WholeRows && !Plain && look.Icon == CellIcon.None && _grid.ContainsFocus))
                DrawRing(g, r, Look.Blend(fill, Look.Accent, 0.8));
        }

        // the theme's own are what pages put back on a cell they had marked
        private bool IsMark(Color color)
        {
            return color.A == 255 && color != _grid.RowsDefaultCellStyle.BackColor && color != Look.Page && color != Look.Surface;
        }

        private static void DrawRing(Graphics g, Rectangle r, Color color)
        {
            using (var ring = new Pen(color))
                g.DrawRectangle(ring, r.X, r.Y, r.Width - 1, r.Height - 2);
        }

        private void DrawContent(DataGridViewCellPaintingEventArgs e, ColumnLook look, Color fill, Color ink, bool rowLit, bool lit)
        {
            var g = e.Graphics;
            var r = e.CellBounds;
            var type = _grid.Rows.SharedRow(e.RowIndex).Cells[e.ColumnIndex].GetType();
            var text = e.FormattedValue as string ?? "";
            if (look.FadesZero && (text == "0" || text == "0.0"))
                ink = Look.Blend(fill, ink, 0.35);

            if (look.Draw != null)
            {
                look.Draw(new TableCell {Graphics = g, Bounds = r, Row = e.RowIndex, Text = text, Back = fill, Ink = ink});
            }
            else if (look.Icon != CellIcon.None)
            {
                DrawIcon(g, r, look.Icon, e, fill, ink, IsLit(e.RowIndex), lit);
            }
            else if (type == typeof(DataGridViewTextBoxCell))
            {
                DrawText(g, text, e.CellStyle, ink, r);
            }
            else if (type == typeof(DataGridViewCheckBoxCell))
            {
                Look.DrawTick(g, r, Ticked(e.FormattedValue), fill, _grid.Enabled && !IsHeld(e));
            }
            else if (type == typeof(DataGridViewComboBoxCell))
            {
                // one that can't be changed is only its text
                bool opens = !_grid.ReadOnly && (e.State & DataGridViewElementStates.ReadOnly) == 0;
                DrawText(g, text, e.CellStyle, ink, opens ? new Rectangle(r.X, r.Y, r.Width - Look.ArrowRoom + 2, r.Height) : r);
                if (opens)
                    Look.DrawListArrow(g, r, fill, rowLit, _grid.Enabled);
            }
            else if (type == typeof(DataGridViewButtonCell))
            {
                if (e.RowIndex == _grid.NewRowIndex)
                    return;
                int high = Math.Min(r.Height - ButtonGap * 2 - 1, ButtonHeight);
                var button = new Rectangle(r.X + ButtonGap, r.Y + (r.Height - 1 - high) / 2, r.Width - ButtonGap * 2, high);
                Look.DrawButton(g, button, text, fill, ButtonTone.Quiet, lit, lit && Control.MouseButtons == MouseButtons.Left, _grid.Enabled);
            }
            else if (type == typeof(DataGridViewLinkCell))
            {
                using (var font = new Font(e.CellStyle.Font, lit ? FontStyle.Underline : FontStyle.Regular))
                    Look.DrawText(g, text, font, Look.AccentOn(fill), r, SideOf(e.CellStyle.Alignment));
            }
            else
            {
                // a picture, or a cell of a kind of its own, which draws itself on the row
                e.CellStyle.BackColor = e.CellStyle.SelectionBackColor = fill;
                e.CellStyle.ForeColor = e.CellStyle.SelectionForeColor = ink;
                e.Paint(e.ClipBounds, DataGridViewPaintParts.ContentBackground | DataGridViewPaintParts.ContentForeground);
            }
        }

        // ticked, not, or (null) neither
        private static bool? Ticked(object value)
        {
            return value is CheckState state ? state == CheckState.Indeterminate ? (bool?) null : state == CheckState.Checked
                : value is bool ticked && ticked;
        }

        // whether it can't be ticked in a column where others can
        private bool IsHeld(DataGridViewCellPaintingEventArgs e)
        {
            return (e.State & DataGridViewElementStates.ReadOnly) != 0 && !_grid.ReadOnly && !_grid.Columns[e.ColumnIndex].ReadOnly;
        }

        private static TextFormatFlags SideOf(DataGridViewContentAlignment alignment)
        {
            const DataGridViewContentAlignment
                right = DataGridViewContentAlignment.TopRight | DataGridViewContentAlignment.MiddleRight | DataGridViewContentAlignment.BottomRight,
                center = DataGridViewContentAlignment.TopCenter | DataGridViewContentAlignment.MiddleCenter | DataGridViewContentAlignment.BottomCenter;
            return (alignment & right) != 0 ? TextFormatFlags.Right
                : (alignment & center) != 0 ? TextFormatFlags.HorizontalCenter
                : TextFormatFlags.Left;
        }

        private static void DrawText(Graphics g, string text, DataGridViewCellStyle style, Color ink, Rectangle r)
        {
            if (style.WrapMode == DataGridViewTriState.True)
                Look.DrawLines(g, text, style.Font, ink, r, SideOf(style.Alignment));
            else
                Look.DrawText(g, text, style.Font, ink, r, SideOf(style.Alignment));
        }

        // up and down fade where there is nowhere to go
        private void DrawIcon(Graphics g, Rectangle r, CellIcon icon, DataGridViewCellPaintingEventArgs e, Color back, Color ink,
            bool rowLit, bool lit)
        {
            float cx = r.X + r.Width / 2f, cy = r.Y + (r.Height - 1) / 2f;
            if (icon == CellIcon.Star)
            {
                bool on = Ticked(e.FormattedValue) == true;
                Look.DrawMark(g, DropMark.Shape.Star, on || lit ? Look.AccentOn(back) : Look.Blend(back, ink, rowLit ? 0.45 : 0.2), cx, cy,
                    on, lit);
                return;
            }

            bool can = icon == CellIcon.Delete || (icon == CellIcon.Up ? e.RowIndex > 0 : e.RowIndex < _grid.RowCount - 1);
            Look.DrawRowIcon(g, r, icon == CellIcon.Delete ? RowIcon.Delete : icon == CellIcon.Up ? RowIcon.Up : RowIcon.Down, back, rowLit,
                lit, can);
        }

        // a row's bar at its start, and the row past the last column
        private void PaintRow(object sender, DataGridViewRowPostPaintEventArgs e)
        {
            var r = e.RowBounds;
            int end = ColumnsEnd;
            if (end < r.Right)
            {
                var rest = Rectangle.FromLTRB(end, r.Top, r.Right, r.Bottom);
                Fill(e.Graphics, rest, FillOf(e.RowIndex));
                DrawLine(e.Graphics, rest);
            }

            if (IsChosen(e.RowIndex))
                Fill(e.Graphics, new Rectangle(r.X, r.Y, 3, r.Height - 1), Look.Accent);
        }

        // where the last column ends
        private int ColumnsEnd => (_grid.RowHeadersVisible ? _grid.RowHeadersWidth : 0) +
                                  _grid.Columns.GetColumnsWidth(DataGridViewElementStates.Visible) - _grid.HorizontalScrollingOffset;

        // what isn't a cell or a row: the headings past the last column, the corner between the scroll bars, left in the
        // system's color, and the table with no rows
        private void PaintRest(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            var down = _grid.Controls.OfType<VScrollBar>().FirstOrDefault(a => a.Visible);
            var across = _grid.Controls.OfType<HScrollBar>().FirstOrDefault(a => a.Visible);
            int high = _grid.ColumnHeadersVisible ? _grid.ColumnHeadersHeight : 0, right = down?.Left ?? _grid.ClientSize.Width;
            if (high > 0 && ColumnsEnd < right)
                Fill(g, Rectangle.FromLTRB(ColumnsEnd, 0, right, high), Look.Surface);
            if (down != null && across != null)
                Fill(g, new Rectangle(down.Left, across.Top, down.Width, across.Height), Look.Page);
            DrawSides(g, high, right);

            if (EmptyText == null || _grid.Rows.GetFirstRow(DataGridViewElementStates.Visible) >= 0)
                return;

            var area = _grid.ClientRectangle;
            TextRenderer.DrawText(g, EmptyText() ?? "", Look.Text, new Rectangle(area.X, area.Y + high, area.Width, area.Height - high),
                Look.Blend(Look.Page, Look.Ink, 0.6),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
        }

        // its sides, in its rows' lines' color, so the headings and the rows are one box; the rows by their states only, which
        // leaves a virtual grid's shared
        private void DrawSides(Graphics g, int high, int right)
        {
            const DataGridViewElementStates shown = DataGridViewElementStates.Displayed;
            int first = _grid.Rows.GetFirstRow(shown), last = _grid.Rows.GetLastRow(shown);
            int bottom = last >= 0 ? _grid.GetRowDisplayRectangle(last, true).Bottom : high;
            if (bottom <= 0)
                return;

            var line = Look.Line(Look.Page);
            Fill(g, new Rectangle(0, 0, 1, bottom), line);
            Fill(g, new Rectangle(right - 1, 0, 1, bottom), line);

            // the chosen rows' bars over the left one
            for (int i = first; i >= 0 && i <= last; i = _grid.Rows.GetNextRow(i, shown))
            {
                if (!IsChosen(i))
                    continue;
                var r = _grid.GetRowDisplayRectangle(i, true);
                Fill(g, new Rectangle(r.X, r.Y, 3, r.Height - 1), Look.Accent);
            }
        }

        // under a row
        private static void DrawLine(Graphics g, Rectangle r)
        {
            Fill(g, new Rectangle(r.X, r.Bottom - 1, r.Width, 1), Look.Line(Look.Page));
        }

        private static void Fill(Graphics g, Rectangle r, Color color)
        {
            using (var brush = new SolidBrush(color))
                g.FillRectangle(brush, r);
        }

        #endregion

        // a little lighter than the row, with a list as tall as the row
        private void StyleEditor(object sender, DataGridViewEditingControlShowingEventArgs e)
        {
            e.CellStyle.BackColor = e.Control.BackColor = Look.Editor;
            e.CellStyle.ForeColor = e.Control.ForeColor = Look.Ink;
            e.Control.Font = e.CellStyle.Font;

            if (e.Control is ComboBox list)
            {
                ComboLook.SetHeight(list, _grid.Rows[_grid.CurrentCellAddress.Y].Height - 1);
                ComboLook.Apply(list);
            }
        }
    }
}
