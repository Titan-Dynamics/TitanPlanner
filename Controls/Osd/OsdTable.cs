using System;
using System.Drawing;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace MissionPlanner.Controls.Osd
{
    /// <summary>
    /// A table on the Onboard OSD page, drawn as PLAN's is (<see cref="WaypointTable"/>). Its rows are for what its owner has,
    /// which it asks as it draws them. The keys act on one column, wherever a row is pressed, but for columns that are typed in.
    /// </summary>
    internal abstract class OsdTable : DataGridView
    {
        private readonly int _keyColumn;
        private readonly WaypointTable _look;

        protected OsdTable(int keyColumn)
        {
            _keyColumn = keyColumn;
            DoubleBuffered = true;
            VirtualMode = true;
            AllowUserToAddRows = false;
            AllowUserToDeleteRows = false;
            MultiSelect = false;
            SelectionMode = DataGridViewSelectionMode.CellSelect;
            EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2;
            StandardTab = true;
            ScrollBars = ScrollBars.Vertical;
            _look = new WaypointTable(this);
            // for the bar at the current row's start, and no numbers
            RowHeadersWidth = 4;
            CellPainting += (s, e) =>
            {
                if (e.RowIndex >= 0 && e.ColumnIndex >= 0 && e.RowIndex < RowCount)
                    PaintOver(e.Graphics, e.CellBounds, e.RowIndex, e.ColumnIndex);
            };
        }

        /// <summary>How high it is with all of its rows.</summary>
        public int FullHeight => ColumnHeadersHeight + RowCount * RowTemplate.Height;

        /// <summary>What it says while it has no rows.</summary>
        public string EmptyText
        {
            set { _look.EmptyText = () => value; }
        }

        /// <summary>The row under the pointer, or -1.</summary>
        protected int HoverRow { get; private set; } = -1;

        protected int CurrentRowIndex => CurrentCell?.RowIndex ?? -1;

        protected void Add(string heading, int width, int share, WaypointTable.Kind kind = WaypointTable.Kind.Text)
        {
            var column = new DataGridViewTextBoxColumn {HeaderText = heading, SortMode = DataGridViewColumnSortMode.NotSortable};
            Columns.Add(column);
            _look.Add(column, kind, width, share);
        }

        /// <summary>The color behind a row's cells.</summary>
        protected Color BackOf(int row)
        {
            return Look.Row(Look.Page, row == HoverRow, row == CurrentRowIndex);
        }

        /// <summary>What goes over a cell's text.</summary>
        protected abstract void PaintOver(Graphics g, Rectangle cell, int row, int column);

        /// <summary>Whether a column other than the keys' can have the current cell, for one that is typed in.</summary>
        protected virtual bool CanBeCurrent(int column) => false;

        /// <summary>The left button went down on a cell, at this place in it.</summary>
        protected abstract void Press(int row, int column, Point at);

        /// <summary>A key on the current row; whether it was for it.</summary>
        protected abstract bool Key(int row, Keys key);

        /// <summary>A tooltip in lines that are easy to read.</summary>
        protected static string Wrapped(string text)
        {
            return Regex.Replace(text, @"(.{1,80})(\s+|$)", "$1\n").TrimEnd();
        }

        // a tick at the start of a cell, in line with a text's
        protected static void DrawTick(Graphics g, Rectangle cell, bool ticked, Color back)
        {
            Look.DrawTick(g, new Rectangle(cell.X, cell.Y, 14 + Look.CellPad * 2, cell.Height - 1), ticked, back);
        }

        protected override void PaintBackground(Graphics graphics, Rectangle clipBounds, Rectangle gridBounds)
        {
            using (var back = new SolidBrush(Look.Page))
                graphics.FillRectangle(back, gridBounds);
        }

        #region The current cell, in its one column

        protected override bool SetCurrentCellAddressCore(int columnIndex, int rowIndex, bool setAnchorCellAddress,
            bool validateCurrentCell, bool throughMouseClick)
        {
            return base.SetCurrentCellAddressCore(columnIndex < 0 || CanBeCurrent(columnIndex) ? columnIndex : _keyColumn, rowIndex,
                setAnchorCellAddress, validateCurrentCell, throughMouseClick);
        }

        protected override void SetSelectedCellCore(int columnIndex, int rowIndex, bool selected)
        {
            base.SetSelectedCellCore(CanBeCurrent(columnIndex) ? columnIndex : _keyColumn, rowIndex, selected);
        }

        #endregion

        protected override void OnCellMouseEnter(DataGridViewCellEventArgs e)
        {
            base.OnCellMouseEnter(e);
            SetHover(e.RowIndex);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            SetHover(-1);
        }

        private void SetHover(int row)
        {
            if (row == HoverRow)
                return;
            int was = HoverRow;
            HoverRow = row;
            foreach (int at in new[] {was, row})
            {
                if (at >= 0 && at < RowCount)
                    InvalidateRow(at);
            }
        }

        protected override void OnCellMouseDown(DataGridViewCellMouseEventArgs e)
        {
            base.OnCellMouseDown(e);
            if (e.Button == MouseButtons.Left && e.RowIndex >= 0 && e.ColumnIndex >= 0)
                Press(e.RowIndex, e.ColumnIndex, e.Location);
        }

        private bool KeyOnCurrent(Keys key)
        {
            return !IsCurrentCellInEditMode && CurrentRowIndex >= 0 && Key(CurrentRowIndex, key);
        }

        protected override bool ProcessDataGridViewKey(KeyEventArgs e)
        {
            return KeyOnCurrent(e.KeyData) || base.ProcessDataGridViewKey(e);
        }

        protected override bool ProcessDialogKey(Keys keyData)
        {
            // Enter would go on to the next row
            return (keyData == Keys.Enter && KeyOnCurrent(keyData)) || base.ProcessDialogKey(keyData);
        }
    }
}
