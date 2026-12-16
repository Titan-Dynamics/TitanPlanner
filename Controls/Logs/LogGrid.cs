using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls.Logs
{
    /// <summary>
    /// A list of logs on a Logs page, a log a row in columns, drawn in the theme's colors as it paints: the theme pass
    /// styles only grids of the plain type, and the main window themes a form again each time it activates. With tick
    /// boxes, one starts each row: a click on a row ticks it, the header's box ticks all or none (Ctrl+A all), and Space
    /// the current row. Without, a click makes a row the current one, and a double-click or Enter raises
    /// <see cref="ItemActivated"/>. A row can head a group, the logs after it in that group, which a click on it, Space
    /// or Enter folds away or opens again.
    /// </summary>
    public sealed class LogGrid : DataGridView
    {
        /// <summary>A column: its heading, and its width or a share of what the others leave; right-aligned or not.</summary>
        public sealed class Column
        {
            public Column(string header, int width = 0, bool fill = false, bool right = false)
            {
                Header = header;
                Width = width;
                Fill = fill;
                Right = right;
            }

            public string Header { get; }
            public int Width { get; }
            public bool Fill { get; }
            public bool Right { get; }
        }

        /// <summary>A row: a log, or the heading of a group.</summary>
        public sealed class Item
        {
            private Item()
            {
            }

            /// <summary>A log: its owner's object, the group it is in (null for none), and its cells, one a column.</summary>
            public static Item Log(object tag, string group, params string[] cells)
            {
                return new Item {Tag = tag, Group = group, Cells = cells ?? new string[0]};
            }

            /// <summary>The heading of a group: the logs in that group after it.</summary>
            public static Item Heading(string group, string text)
            {
                return new Item {Group = group, HeadingText = text ?? ""};
            }

            public object Tag { get; private set; }
            public string Group { get; private set; }
            public string[] Cells { get; private set; }
            public string HeadingText { get; private set; }
            public bool IsHeading => HeadingText != null;
        }

        private const int Box = 14;
        private const int BoxColumnWidth = 36;
        private const int TextPad = 10;

        private readonly bool _checkBoxes;
        private readonly List<Column> _columns;
        private readonly List<Item> _items = new List<Item>();
        private readonly HashSet<int> _ticked = new HashSet<int>();
        private readonly HashSet<string> _folded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private int _hover = -1;
        private object _marked;
        private bool _locked;
        private Font _headingFont;

        public LogGrid(bool checkBoxes, params Column[] columns)
        {
            _checkBoxes = checkBoxes;
            _columns = (columns ?? new Column[0]).ToList();

            ReadOnly = true;
            AllowUserToAddRows = false;
            AllowUserToDeleteRows = false;
            AllowUserToResizeRows = false;
            AllowUserToResizeColumns = false;
            AllowUserToOrderColumns = false;
            RowHeadersVisible = false;
            MultiSelect = false;
            SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            BorderStyle = BorderStyle.None;
            CellBorderStyle = DataGridViewCellBorderStyle.None;
            ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
            ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            ColumnHeadersHeight = 28;
            EnableHeadersVisualStyles = false;
            RowTemplate.Height = 26;
            ScrollBars = ScrollBars.Vertical;
            ShowCellToolTips = false;
            StandardTab = true;
            DoubleBuffered = true;

            if (checkBoxes)
                Columns.Add(NewColumn("", BoxColumnWidth, false));
            foreach (var column in _columns)
                Columns.Add(NewColumn(column.Header, column.Width, column.Fill));
        }

        /// <summary>Cells with these words, such as one saying there is no date, are drawn dim.</summary>
        public ISet<string> DimTexts { get; } = new HashSet<string>();

        /// <summary>Ticks were changed.</summary>
        public event EventHandler TickedChanged;

        /// <summary>A log was double-clicked, or Enter pressed on it.</summary>
        public event Action<Item> ItemActivated;

        /// <summary>Another row became the current one.</summary>
        public event EventHandler CurrentItemChanged;

        /// <summary>Whether ticks are held as they are, as while the logs ticked are downloading.</summary>
        public bool Locked
        {
            get { return _locked; }
            set
            {
                if (_locked == value)
                    return;
                _locked = value;
                Invalidate();
            }
        }

        public int TickedCount => _ticked.Count;

        /// <summary>The logs ticked, in the list's order.</summary>
        public List<Item> TickedItems => _ticked.OrderBy(a => a).Select(a => _items[a]).ToList();

        /// <summary>The current row's item: a log or a heading, or null.</summary>
        public Item CurrentItem
        {
            get
            {
                var row = CurrentCell?.RowIndex ?? -1;
                return row >= 0 && row < _items.Count ? _items[row] : null;
            }
        }

        /// <summary>The object of the log marked with a bar in the accent (the one open), or null.</summary>
        public object Marked
        {
            get { return _marked; }
            set
            {
                if (Same(_marked, value))
                    return;
                _marked = value;
                Invalidate();
            }
        }

        /// <summary>
        /// The rows shown, none ticked. The log or heading that was the current one stays so if it is still here.
        /// </summary>
        public void SetItems(IEnumerable<Item> items)
        {
            var current = CurrentItem;

            _items.Clear();
            if (items != null)
                _items.AddRange(items.Where(a => a != null));
            _ticked.Clear();
            _hover = -1;

            Rows.Clear();
            if (_items.Count > 0)
            {
                var rows = new DataGridViewRow[_items.Count];
                for (int i = 0; i < _items.Count; i++)
                {
                    var row = (DataGridViewRow) RowTemplate.Clone();
                    row.CreateCells(this, Values(_items[i]));
                    rows[i] = row;
                }

                Rows.AddRange(rows);
            }

            ApplyFolds();

            if (current != null)
            {
                int index = _items.FindIndex(a => a.IsHeading == current.IsHeading &&
                                                  (a.IsHeading ? SameGroup(a.Group, current.Group) : Same(a.Tag, current.Tag)));
                if (index >= 0 && Rows[index].Visible)
                    CurrentCell = Rows[index].Cells[0];
            }

            Invalidate();
        }

        /// <summary>Makes the log with this object the current row, opening its group.</summary>
        public void MakeCurrent(object tag)
        {
            int index = _items.FindIndex(a => !a.IsHeading && Same(a.Tag, tag));
            if (index < 0)
                return;

            SetFolded(_items[index].Group, false);
            CurrentCell = Rows[index].Cells[0];
        }

        /// <summary>No row the current one.</summary>
        public void ClearCurrent()
        {
            CurrentCell = null;
        }

        /// <summary>Ticks no log.</summary>
        public void ClearTicks()
        {
            if (_ticked.Count > 0)
                TickAll(false);
        }

        public bool IsFolded(string group)
        {
            return group != null && _folded.Contains(group);
        }

        /// <summary>A group folded away or open; kept for a group that comes later too.</summary>
        public void SetFolded(string group, bool folded)
        {
            if (group == null || (folded ? !_folded.Add(group) : !_folded.Remove(group)))
                return;

            if (Rows.Count == _items.Count)
                ApplyFolds();
            Invalidate();
        }

        private int ColumnOffset => _checkBoxes ? 1 : 0;

        private int LogCount => _items.Count(a => !a.IsHeading);

        private static DataGridViewTextBoxColumn NewColumn(string header, int width, bool fill)
        {
            var column = new DataGridViewTextBoxColumn
            {
                HeaderText = header,
                SortMode = DataGridViewColumnSortMode.NotSortable,
                Resizable = DataGridViewTriState.False
            };
            if (fill)
            {
                column.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
                column.MinimumWidth = 90;
            }
            else
            {
                column.Width = Math.Max(20, width);
            }

            return column;
        }

        private object[] Values(Item item)
        {
            var values = new object[Columns.Count];
            for (int i = 0; i < _columns.Count; i++)
                values[i + ColumnOffset] = item.IsHeading || i >= item.Cells.Length ? "" : item.Cells[i];
            return values;
        }

        private static bool Same(object a, object b)
        {
            var x = a as string;
            var y = b as string;
            return x != null && y != null ? string.Equals(x, y, StringComparison.OrdinalIgnoreCase) : Equals(a, b);
        }

        private static bool SameGroup(string a, string b)
        {
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        private bool Shows(Item item)
        {
            return item.IsHeading || item.Group == null || !_folded.Contains(item.Group);
        }

        // the logs of folded groups hidden, the current row moved first to its heading if it is one of them
        private void ApplyFolds()
        {
            int current = CurrentCell?.RowIndex ?? -1;
            if (current >= 0 && current < _items.Count && !Shows(_items[current]))
            {
                int heading = HeadingOf(current);
                CurrentCell = heading >= 0 ? Rows[heading].Cells[0] : null;
            }

            for (int i = 0; i < _items.Count; i++)
            {
                bool show = Shows(_items[i]);
                if (Rows[i].Visible != show)
                    Rows[i].Visible = show;
            }
        }

        private int HeadingOf(int row)
        {
            var group = _items[row].Group;
            for (int i = row; i >= 0; i--)
            {
                if (_items[i].IsHeading && SameGroup(_items[i].Group, group))
                    return i;
            }

            return -1;
        }

        private void Toggle(int row)
        {
            if (row < 0 || row >= _items.Count || _items[row].IsHeading)
                return;

            if (!_ticked.Remove(row))
                _ticked.Add(row);
            Invalidate();
            TickedChanged?.Invoke(this, EventArgs.Empty);
        }

        private void TickAll(bool tick)
        {
            _ticked.Clear();
            if (tick)
            {
                for (int i = 0; i < _items.Count; i++)
                {
                    if (!_items[i].IsHeading)
                        _ticked.Add(i);
                }
            }

            Invalidate();
            TickedChanged?.Invoke(this, EventArgs.Empty);
        }

        protected override void OnCellMouseDown(DataGridViewCellMouseEventArgs e)
        {
            base.OnCellMouseDown(e);
            if (e.Button != MouseButtons.Left)
                return;

            if (e.RowIndex < 0)
            {
                if (_checkBoxes && e.ColumnIndex == 0 && !Locked && LogCount > 0)
                    TickAll(_ticked.Count < LogCount);
                return;
            }

            if (e.RowIndex >= _items.Count)
                return;

            var item = _items[e.RowIndex];
            if (item.IsHeading)
            {
                // once for a double-click, which would fold it and open it again
                if (e.Clicks == 1)
                    SetFolded(item.Group, !IsFolded(item.Group));
            }
            else if (_checkBoxes && !Locked)
            {
                Toggle(e.RowIndex);
            }
        }

        protected override void OnCellMouseDoubleClick(DataGridViewCellMouseEventArgs e)
        {
            base.OnCellMouseDoubleClick(e);
            if (e.Button == MouseButtons.Left && !_checkBoxes && e.RowIndex >= 0 && e.RowIndex < _items.Count &&
                !_items[e.RowIndex].IsHeading)
                ItemActivated?.Invoke(_items[e.RowIndex]);
        }

        protected override bool ProcessDataGridViewKey(KeyEventArgs e)
        {
            return KeyOnCurrent(e.KeyData) || base.ProcessDataGridViewKey(e);
        }

        protected override bool ProcessDialogKey(Keys keyData)
        {
            // Enter would go on to the next row
            if ((keyData & Keys.KeyCode) == Keys.Enter && KeyOnCurrent(keyData))
                return true;
            return base.ProcessDialogKey(keyData);
        }

        // Space and Enter on the current row, and Ctrl+A ticking all
        private bool KeyOnCurrent(Keys keys)
        {
            var key = keys & Keys.KeyCode;
            var modifiers = keys & Keys.Modifiers;
            if (_checkBoxes && key == Keys.A && modifiers == Keys.Control)
            {
                if (!Locked && LogCount > 0)
                    TickAll(true);
                return true;
            }

            var item = CurrentItem;
            if (item == null || modifiers != Keys.None || (key != Keys.Space && key != Keys.Enter))
                return false;

            if (item.IsHeading)
            {
                SetFolded(item.Group, !IsFolded(item.Group));
                return true;
            }

            if (_checkBoxes)
            {
                if (key != Keys.Space)
                    return false;
                if (!Locked)
                    Toggle(CurrentCell.RowIndex);
                return true;
            }

            if (key != Keys.Enter)
                return false;
            ItemActivated?.Invoke(item);
            return true;
        }

        protected override void OnCellMouseEnter(DataGridViewCellEventArgs e)
        {
            base.OnCellMouseEnter(e);
            SetHover(e.RowIndex);
        }

        protected override void OnCellMouseLeave(DataGridViewCellEventArgs e)
        {
            base.OnCellMouseLeave(e);
            SetHover(-1);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            SetHover(-1);
        }

        private void SetHover(int row)
        {
            if (row == _hover)
                return;
            _hover = row;
            Invalidate();
        }

        protected override void OnCurrentCellChanged(EventArgs e)
        {
            base.OnCurrentCellChanged(e);
            Invalidate();
            CurrentItemChanged?.Invoke(this, EventArgs.Empty);
        }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            Invalidate();
        }

        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            Invalidate();
        }

        // the text's color, dimmed while the list is off
        private Color Ink(Color list)
        {
            return Enabled ? ThemeManager.TextColor : LogStyle.Blend(list, ThemeManager.TextColor, 0.45);
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            Invalidate();
        }

        protected override void OnFontChanged(EventArgs e)
        {
            base.OnFontChanged(e);
            _headingFont?.Dispose();
            _headingFont = null;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _headingFont?.Dispose();
            base.Dispose(disposing);
        }

        private Font HeadingFont => _headingFont ?? (_headingFont = new Font(Font, FontStyle.Bold));

        protected override void PaintBackground(Graphics graphics, Rectangle clipBounds, Rectangle gridBounds)
        {
            using (var back = new SolidBrush(ThemeManager.ControlBGColor))
                graphics.FillRectangle(back, gridBounds);
        }

        // a heading: across the row, its fold's triangle and its name
        protected override void OnRowPrePaint(DataGridViewRowPrePaintEventArgs e)
        {
            if (e.RowIndex < 0 || e.RowIndex >= _items.Count || !_items[e.RowIndex].IsHeading)
            {
                base.OnRowPrePaint(e);
                return;
            }

            e.Handled = true;
            var item = _items[e.RowIndex];
            var g = e.Graphics;
            var r = e.RowBounds;
            var list = ThemeManager.ControlBGColor;
            var text = Ink(list);

            bool lit = e.RowIndex == _hover ||
                       (_hover < 0 && Focused && CurrentCell != null && CurrentCell.RowIndex == e.RowIndex);
            using (var back = new SolidBrush(LogStyle.Blend(list, text, lit ? 0.1 : 0.05)))
                g.FillRectangle(back, r);
            using (var line = new Pen(LogStyle.Blend(list, text, 0.12)))
                g.DrawLine(line, r.Left, r.Bottom - 1, r.Right, r.Bottom - 1);

            // pointing right while folded, down while open
            var smoothing = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float cx = r.X + 16, cy = r.Y + r.Height / 2f;
            var points = IsFolded(item.Group)
                ? new[] {new PointF(cx - 2, cy - 4), new PointF(cx + 2.5f, cy), new PointF(cx - 2, cy + 4)}
                : new[] {new PointF(cx - 4, cy - 2), new PointF(cx + 4, cy - 2), new PointF(cx, cy + 2.5f)};
            using (var brush = new SolidBrush(LogStyle.Blend(list, text, 0.7)))
                g.FillPolygon(brush, points);
            g.SmoothingMode = smoothing;

            var bounds = new Rectangle(r.X + 28, r.Y, Math.Max(0, r.Width - 28 - TextPad), r.Height);
            TextRenderer.DrawText(g, item.HeadingText, HeadingFont, bounds, text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis |
                TextFormatFlags.NoPrefix | TextFormatFlags.Left);
        }

        protected override void OnCellPainting(DataGridViewCellPaintingEventArgs e)
        {
            e.Handled = true;
            var g = e.Graphics;
            var r = e.CellBounds;
            var list = ThemeManager.ControlBGColor;
            var text = Ink(list);
            var dim = LogStyle.Blend(list, text, 0.6);

            if (e.RowIndex < 0)
            {
                // the column headings: their names dim over a line, and the box that ticks all
                using (var headerBack = new SolidBrush(list))
                    g.FillRectangle(headerBack, r);
                using (var line = new Pen(LogStyle.Blend(list, text, 0.16)))
                    g.DrawLine(line, r.Left, r.Bottom - 1, r.Right, r.Bottom - 1);

                if (_checkBoxes && e.ColumnIndex == 0)
                {
                    int count = LogCount;
                    if (count > 0)
                        DrawBox(g, r, _ticked.Count == 0 ? false : _ticked.Count == count ? true : (bool?) null, list);
                }
                else if (e.ColumnIndex >= ColumnOffset && e.ColumnIndex - ColumnOffset < _columns.Count)
                {
                    var column = _columns[e.ColumnIndex - ColumnOffset];
                    DrawCellText(g, r, column.Header, dim, column.Right);
                }

                return;
            }

            if (e.RowIndex >= _items.Count)
                return;

            var item = _items[e.RowIndex];
            bool ticked = _ticked.Contains(e.RowIndex);
            bool current = CurrentCell != null && CurrentCell.RowIndex == e.RowIndex;
            // a list without boxes shows its current row; one with them, its ticks
            var back = list;
            if (ticked)
                back = LogStyle.Blend(list, MapButton.Accent, 0.16);
            else if (current && !_checkBoxes)
                back = LogStyle.Blend(list, MapButton.Accent, Focused ? 0.2 : 0.12);
            bool lit = e.RowIndex == _hover || (current && _checkBoxes && _hover < 0 && Focused);
            if (lit && !(Locked && _checkBoxes))
                back = LogStyle.Blend(back, text, 0.06);

            using (var brush = new SolidBrush(back))
                g.FillRectangle(brush, r);
            using (var line = new Pen(LogStyle.Blend(list, text, 0.07)))
                g.DrawLine(line, r.Left, r.Bottom - 1, r.Right, r.Bottom - 1);

            // the log open, marked by a bar along its start
            if (e.ColumnIndex == 0 && _marked != null && Same(item.Tag, _marked))
            {
                using (var accent = new SolidBrush(MapButton.Accent))
                    g.FillRectangle(accent, r.X, r.Y, 3, r.Height - 1);
            }

            if (_checkBoxes && e.ColumnIndex == 0)
            {
                DrawBox(g, r, ticked, back);
            }
            else if (e.ColumnIndex >= ColumnOffset && e.ColumnIndex - ColumnOffset < _columns.Count)
            {
                var value = e.FormattedValue as string ?? "";
                DrawCellText(g, r, value, DimTexts.Contains(value) ? dim : text,
                    _columns[e.ColumnIndex - ColumnOffset].Right);
            }
        }

        private void DrawCellText(Graphics g, Rectangle cell, string value, Color color, bool right)
        {
            var bounds = new Rectangle(cell.X + TextPad, cell.Y, Math.Max(0, cell.Width - TextPad * 2), cell.Height);
            TextRenderer.DrawText(g, value, Font, bounds, color,
                TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis |
                TextFormatFlags.NoPrefix | (right ? TextFormatFlags.Right : TextFormatFlags.Left));
        }

        // a tick box: ticked, not, or (null) some ticked, as the header's is
        internal static void DrawBox(Graphics g, Rectangle cell, bool? state, Color back)
        {
            var box = new RectangleF(cell.X + (cell.Width - Box) / 2f, cell.Y + (cell.Height - Box) / 2f, Box, Box);
            var smoothing = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            if (state == false)
            {
                using (var path = LogStyle.Rounded(new RectangleF(box.X + 0.75f, box.Y + 0.75f, Box - 1.5f, Box - 1.5f), 3f))
                using (var pen = new Pen(LogStyle.Blend(back, ThemeManager.TextColor, 0.5), 1.5f))
                    g.DrawPath(pen, path);
            }
            else
            {
                var accent = MapButton.Accent;
                using (var path = LogStyle.Rounded(box, 3f))
                using (var fill = new SolidBrush(accent))
                    g.FillPath(fill, path);

                var mark = 0.299 * accent.R + 0.587 * accent.G + 0.114 * accent.B > 170
                    ? Color.FromArgb(25, 25, 25)
                    : Color.White;
                using (var pen = new Pen(mark, 2f)
                           {StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round})
                {
                    if (state == true)
                    {
                        g.DrawLines(pen, new[]
                        {
                            new PointF(box.X + 3.5f, box.Y + 7.2f), new PointF(box.X + 6f, box.Y + 9.8f),
                            new PointF(box.X + 10.5f, box.Y + 4.6f)
                        });
                    }
                    else
                    {
                        g.DrawLine(pen, box.X + 4f, box.Y + Box / 2f, box.Right - 4f, box.Y + Box / 2f);
                    }
                }
            }

            g.SmoothingMode = smoothing;
        }
    }
}
