using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    /// <summary>A row of a <see cref="SettingsTable"/>.</summary>
    public sealed class TableRow
    {
        internal int Top;
        internal readonly Cell[][] Cells;

        internal TableRow(Cell[][] cells)
        {
            Cells = cells;
        }

        /// <summary>Whether it is there; null for always.</summary>
        public Func<bool> VisibleWhen { get; set; }

        /// <summary>Tinted in a color to point it out, such as the mode in use; null for not.</summary>
        public Func<Color?> Mark { get; set; }

        /// <summary>Fainter while it is neither pointed at nor being set, as what isn't in use is; null for never.</summary>
        public Func<bool> FaintWhen { get; set; }

        public object Tag { get; set; }

        // a section's name, across all the columns
        internal bool IsHeading;

        internal bool Visible => VisibleWhen == null || VisibleWhen();
    }

    /// <summary>
    /// Settings in rows and columns, in the look of the PLAN screen's table: a heading bar, thin lines between the rows, and the
    /// current row tinted in the accent. It is a page of its own, as wide as that, or a row on a <see cref="CardPage"/>. For a
    /// few dozen rows; a longer list is a DataGridView, which has the same look (TableLook).
    /// </summary>
    public sealed class SettingsTable : CellSurface, ICardRow
    {
        private sealed class Column
        {
            public string Name;
            public int Least, Share, Left, Width;
            public TextFormatFlags Side;
            public bool Spare, Kept;
        }

        private readonly List<Column> _columns = new List<Column>();
        private readonly List<TableRow> _rows = new List<TableRow>();

        /// <summary>Each row's height.</summary>
        public int RowHeight { get; set; } = 34;

        /// <summary>What is said in place of rows while there are none.</summary>
        public string EmptyText { get; set; }

        /// <summary>
        /// Adds a column, from the left.
        /// </summary>
        /// <param name="name">Its heading; empty for none.</param>
        /// <param name="least">Its least width.</param>
        /// <param name="share">Its share of the width left over, or 0 for one that stays as wide as that.</param>
        /// <param name="side">Where its heading is; what is under it is there by itself.</param>
        /// <param name="spare">Whether it goes where the table is too narrow for all of them.</param>
        /// <param name="kept">Whether it stays while no row has anything in it, as one that is filled in here does.</param>
        public SettingsTable AddColumn(string name, int least, int share = 0, TextFormatFlags side = TextFormatFlags.Left, bool spare = false,
            bool kept = false)
        {
            _columns.Add(new Column {Name = name, Least = least, Share = share, Side = side, Spare = spare, Kept = kept});
            return this;
        }

        /// <summary>Another heading for a column, where what is under it is for something else now.</summary>
        public void SetHeading(int column, string name)
        {
            _columns[column].Name = name;
            Invalidate();
        }

        /// <summary>
        /// Adds a row: for each column a <see cref="Cell"/>, several in an array, a text, a function for a text that changes
        /// (<see cref="CellSurface.RefreshLive"/>), or null for nothing.
        /// </summary>
        public TableRow AddRow(params object[] cells)
        {
            var row = new TableRow(cells.Select((a, i) => CellsOf(a, i)).ToArray());
            foreach (var cell in row.Cells.SelectMany(a => a))
                cell.Surface = this;
            _rows.Add(row);
            return row;
        }

        /// <summary>A section's name over the rows added after it, up to the next one. It is there while one of them is.</summary>
        public void AddHeading(string text)
        {
            var heading = AddRow(new ValueCell(() => text) {Strong = true});
            heading.IsHeading = true;
            heading.VisibleWhen = () => _rows.SkipWhile(a => a != heading).Skip(1).TakeWhile(a => !a.IsHeading).Any(a => a.Visible);
        }

        private Cell[] CellsOf(object what, int column)
        {
            bool right = column < _columns.Count && _columns[column].Side == TextFormatFlags.Right;
            switch (what)
            {
                case null:
                    return new Cell[0];
                case Cell cell:
                    return new[] {cell};
                case IEnumerable<Cell> cells:
                    return cells.ToArray();
                case Func<string> text:
                    return new Cell[] {new ValueCell(text) {Live = true, Right = right}};
                default:
                    var fixedText = what.ToString();
                    return new Cell[] {new ValueCell(() => fixedText) {Right = right}};
            }
        }

        public IReadOnlyList<TableRow> Rows => _rows;

        public void ClearRows()
        {
            _rows.Clear();
            LayOut();
        }

        // one with nothing in it, such as a setting none of the rows has, isn't there
        private bool Shows(Column column)
        {
            int index = _columns.IndexOf(column);
            var rows = _rows.Where(a => a.Visible).ToList();
            return column.Kept || rows.Count == 0 || rows.Any(a => index < a.Cells.Length && a.Cells[index].Any(b => b.Visible));
        }

        /// <summary>The narrowest it can be, and how high its rows are.</summary>
        public int LeastWidth => _columns.Where(a => !a.Spare && Shows(a)).Sum(a => a.Least);

        public int FullHeight => Look.HeaderHeight + Math.Max(1, _rows.Count(a => a.Visible)) * RowHeight + 1;

        public int HeightFor(int width) => FullHeight;

        protected override IEnumerable<Cell> AllCells => _rows.SelectMany(a => a.Cells).SelectMany(a => a);

        protected override bool Boxed => false;

        protected override IEnumerable<Place> PlacesFor(int width)
        {
            var used = _columns.Where(Shows).ToList();
            // where there isn't room for all of them, those that can go do
            bool all = used.Sum(a => a.Least) <= width;
            var shown = used.Where(a => all || !a.Spare).ToList();
            int least = Math.Max(1, shown.Sum(a => a.Least)), room = Math.Max(0, width - least), shares = Math.Max(1, shown.Sum(a => a.Share));
            int x = 0, given = 0, before = 0;
            foreach (var column in _columns)
                column.Width = 0;
            foreach (var column in shown)
            {
                column.Left = x;
                // rounded by where each ends, so they come to the whole
                int to = given + column.Share, after = before + column.Least;
                // in a page narrower than they are, each gives up some of its least
                column.Width = width < least
                    ? after * width / least - before * width / least
                    : column.Least + room * to / shares - room * given / shares;
                given = to;
                before = after;
                x += column.Width;
            }

            int y = Look.HeaderHeight;
            for (int i = 0; i < _rows.Count; i++)
            {
                var row = _rows[i];
                row.Top = row.Visible ? y : -1;
                if (!row.Visible)
                    continue;
                if (row.IsHeading)
                {
                    yield return new Place {Cell = row.Cells[0][0], At = new Rectangle(0, y, width, RowHeight - 1), Row = i};
                    y += RowHeight;
                    continue;
                }

                for (int j = 0; j < Math.Min(_columns.Count, row.Cells.Length); j++)
                {
                    if (_columns[j].Width == 0)
                        continue;
                    foreach (var place in InColumn(row.Cells[j], _columns[j], y, i))
                        yield return place;
                }

                y += RowHeight;
            }
        }

        // one cell has all of it; of several, those with a width have that and the rest share what is left
        private IEnumerable<Place> InColumn(Cell[] all, Column column, int y, int row)
        {
            int WidthOf(Cell cell) => cell.Width > 0 ? cell.Width : cell is TickCell ? cell.Wanted + 8 : cell is ButtonCell ? cell.Wanted : 0;

            // one whose others are hidden stays in its place
            bool alone = all.Length == 1;
            var cells = all.Where(a => a.Visible).ToList();
            int left = column.Left, rest = column.Width - cells.Sum(WidthOf), sharing = Math.Max(1, cells.Count(a => WidthOf(a) == 0));
            foreach (var cell in cells)
            {
                int wide = alone && cell.Width == 0 && !(cell is ButtonCell) ? column.Width : WidthOf(cell) > 0 ? WidthOf(cell) : rest / sharing;
                yield return new Place {Cell = cell, At = new Rectangle(left, y, wide, RowHeight - 1), Row = row};
                left += wide;
            }
        }

        protected override int Shape()
        {
            return _rows.Aggregate(base.Shape(), (a, b) => a * 31 + (b.Visible ? 1 : 0));
        }

        protected override int RowAt(int y)
        {
            return _rows.FindIndex(a => a.Visible && !a.IsHeading && y >= a.Top && y < a.Top + RowHeight);
        }

        private bool HasNumbers(Column column)
        {
            int index = _columns.IndexOf(column);
            return _rows.Any(a => index < a.Cells.Length && a.Cells[index].Any(b => b is NumberCell));
        }

        // the headings stay at the top as the rows scroll under them
        private int HeadTop => Parent is ScrollableControl ? Math.Max(0, Math.Min(-Top, Height - Look.HeaderHeight - RowHeight)) : 0;

        protected override bool Reaches(Point point) => point.Y >= HeadTop + Look.HeaderHeight;

        protected override void OnLocationChanged(EventArgs e)
        {
            base.OnLocationChanged(e);
            Invalidate();
        }

        // what it is on: the page, or the card it is in
        private Color Ground => Parent is CardFrame frame && frame.Carded ? Look.Surface : Look.Page;

        // its headings' bar: the cards' color on a page, a little off a card's
        private Color HeadBack => Parent is CardFrame frame && frame.Carded ? Look.Blend(Look.Surface, Look.Ink, 0.05) : Look.Surface;

        private Color BackOf(int index)
        {
            if (_rows[index].IsHeading)
                return Look.Blend(Ground, HeadBack, 0.5);
            var mark = _rows[index].Mark?.Invoke();
            var back = Look.Row(Ground, index == HoverRow, index == CurrentRow);
            return mark == null ? back : Look.Blend(back, mark.Value, 0.3);
        }

        protected override Color BackOf(Place place) => BackOf(place.Row);

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Ground);
            for (int i = 0; i < _rows.Count; i++)
            {
                var row = _rows[i];
                if (!row.Visible || row.Top > e.ClipRectangle.Bottom || row.Top + RowHeight < e.ClipRectangle.Top)
                    continue;
                using (var fill = new SolidBrush(BackOf(i)))
                    g.FillRectangle(fill, 0, row.Top, Width, RowHeight);
                using (var line = new Pen(Look.Line(Ground)))
                    g.DrawLine(line, 0, row.Top + RowHeight - 1, Width, row.Top + RowHeight - 1);
                if (i != CurrentRow)
                    continue;
                using (var bar = new SolidBrush(Look.Accent))
                    g.FillRectangle(bar, 0, row.Top, 3, RowHeight - 1);
            }

            PaintCells(g, e.ClipRectangle);
            for (int i = 0; i < _rows.Count; i++)
            {
                if (!_rows[i].Visible || _rows[i].FaintWhen?.Invoke() != true || i == HoverRow || i == CurrentRow)
                    continue;
                using (var veil = new SolidBrush(Color.FromArgb(140, BackOf(i))))
                    g.FillRectangle(veil, 0, _rows[i].Top, Width, RowHeight - 1);
            }

            if (!string.IsNullOrEmpty(EmptyText) && !_rows.Any(a => a.Visible))
                Look.DrawText(g, EmptyText, Look.Text, Look.Dim(Ground), new Rectangle(0, Look.HeaderHeight, Width, RowHeight), pad: 12);
            if (e.ClipRectangle.Top < HeadTop + Look.HeaderHeight)
                DrawHead(g);
            DrawSides(g);
        }

        // its sides, in its rows' lines' color, so the headings' bar and the rows are one box
        private void DrawSides(Graphics g)
        {
            bool none = !_rows.Any(a => a.Visible);
            int bottom = none ? Look.HeaderHeight + RowHeight : _rows.Where(a => a.Visible).Max(a => a.Top + RowHeight);
            using (var line = new Pen(Look.Line(Ground)))
            {
                g.DrawLine(line, 0, 0, 0, bottom - 1);
                g.DrawLine(line, Width - 1, 0, Width - 1, bottom - 1);
                // and under the line that says there are none
                if (none)
                    g.DrawLine(line, 0, bottom - 1, Width - 1, bottom - 1);
            }

            // the current row's bar over its side
            if (CurrentRow >= 0 && CurrentRow < _rows.Count && _rows[CurrentRow].Visible)
                using (var bar = new SolidBrush(Look.Accent))
                    g.FillRectangle(bar, 0, _rows[CurrentRow].Top, 3, RowHeight - 1);
        }

        private void DrawHead(Graphics g)
        {
            var back = HeadBack;
            using (var fill = new SolidBrush(back))
                g.FillRectangle(fill, 0, HeadTop, Width, Look.HeaderHeight);
            foreach (var column in _columns.Where(a => a.Width > 0))
            {
                // over numbers it ends where they do, before their arrows
                bool arrows = column.Side == TextFormatFlags.Right && HasNumbers(column);
                Look.DrawText(g, column.Name, Look.Strong, Look.Blend(back, Look.Ink, 0.72),
                    new Rectangle(column.Left, HeadTop, column.Width - (arrows ? NumberCell.StepperWidth : 0), Look.HeaderHeight),
                    column.Side, arrows ? 0 : Look.CellPad);
            }
        }
    }
}
