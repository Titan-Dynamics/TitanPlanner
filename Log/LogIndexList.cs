using MissionPlanner.Controls.Logs;
using MissionPlanner.Utilities;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MissionPlanner.Log
{
    /// <summary>
    /// The Log Index's logs, one a row: the picture of its flight on the map (<see cref="LogIndexPictures"/>), then its
    /// columns. It draws itself in the theme's colors and scrolls by the pixel, easing to where the wheel sends it. The
    /// columns are as wide as what is in them and share the width left over; a folder too long for what it gets goes over
    /// more lines. A click on a heading sorts by it, on a row selects it, with Ctrl and Shift for several, as the keys do.
    /// Viewing is for one log, not those selected: each row has its own View Log under the name.
    /// </summary>
    internal sealed class LogIndexList : Control
    {
        private const int HeaderHeight = 32;
        private const int RowHeight = 104;
        private const int LineHeight = 17;
        private const int PictureColumn = LogIndexPictures.Side + 28;
        private const int CellPad = 12;
        private const int ArrowWide = 14;
        private const int FolderLeast = 170;
        // how far one line of the wheel's setting goes: three, the usual, are about a row
        private const int WheelLine = 34;
        private const double EaseMs = 45;
        private const string Nothing = "\u2014";
        private const string ViewText = "View Log";

        private sealed class Column
        {
            public string Header;
            public Func<LogIndex.loginfo, string> Text;
            public Comparison<LogIndex.loginfo> Order;
            public bool Right;
            // the first click on its heading sorts from the most, or the newest
            public bool Descends;
            public bool Strong, Faint;
            // as wide as what is in it, and with its share of what is left over
            public int Needs, Width;
        }

        private sealed class Row
        {
            public LogIndex.loginfo Info;
            public string[] Cells;
        }

        private readonly Column[] _columns;
        private readonly Column _name, _frame, _folder;
        private List<Row> _rows = new List<Row>();
        private Column _sortBy;
        private bool _descending = true;

        private readonly HashSet<Row> _selected = new HashSet<Row>();
        // the row the keys go on from, and the one a Shift selection starts at
        private Row _current, _anchor;
        private int _hover = -1;
        // the mouse is over that row's View Log, and the row whose View Log it went down on
        private bool _hoverView;
        private int _pressedView = -1;
        private Column _hoverHeader;

        private readonly VScrollBar _down = new VScrollBar {Visible = false, TabStop = false, Cursor = Cursors.Default};
        private readonly HScrollBar _across = new HScrollBar {Visible = false, TabStop = false, Cursor = Cursors.Default};
        private readonly Timer _ease = new Timer {Interval = 10};
        private readonly Stopwatch _easeClock = new Stopwatch();
        private double _offset, _target;
        // how far down the rows on screen are drawn, which is behind _offset only while that changes
        private int _drawnAt;
        private bool _arranging;

        private readonly Font _font = new Font("Segoe UI", 9F);
        private readonly Font _strongFont = new Font("Segoe UI Semibold", 9.75F);
        private readonly Font _headerFont = new Font("Segoe UI Semibold", 9F);
        private readonly Font _viewFont = new Font("Segoe UI", 9F, FontStyle.Underline);
        private readonly Dictionary<string, List<string>> _wrapped = new Dictionary<string, List<string>>();
        private readonly LogIndexPictures _pictures;
        private string _emptyText = "";

        public LogIndexList()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                     ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            TabStop = true;

            _name = new Column {Header = "File Name", Text = a => a.Name, Order = By(a => a.Name), Strong = true};
            _frame = new Column
            {
                Header = "Frame", Text = a => a.Damaged ? "Can't be read" : TelemetryLogIndex.TypeName(a.Frame),
                Order = By(a => a.Frame)
            };
            _folder = new Column {Header = "Directory", Text = a => a.Directory, Order = By(a => a.Directory), Faint = true};
            _columns = new[]
            {
                _name,
                new Column {Header = "Date", Text = a => LogIndexText.Date(a.Date), Order = By(a => a.Date), Descends = true},
                _frame,
                new Column
                {
                    Header = "Time in Air", Text = a => a.TimeInAir == null ? "" : LogIndexText.Duration(a.TimeInAir.Value),
                    Order = By(a => a.TimeInAir ?? -1), Right = true, Descends = true
                },
                new Column
                {
                    Header = "Distance Traveled (m)", Text = a => a.DistTraveled?.ToString("N0"),
                    Order = By(a => a.DistTraveled ?? -1), Right = true, Descends = true
                },
                new Column
                {
                    Header = "Max from Home (m)", Text = a => a.MostAway?.ToString("N0"), Order = By(a => a.MostAway ?? -1),
                    Right = true, Descends = true
                },
                new Column
                {
                    Header = "Duration", Text = a => a.Damaged ? "" : LogIndexText.Duration(a.Duration),
                    Order = By(a => a.Duration), Right = true, Descends = true
                },
                new Column
                {
                    Header = "Size", Text = a => FileSetDownload.FormatSize(a.Size), Order = By(a => a.Size), Right = true,
                    Descends = true
                },
                _folder,
                new Column {Header = "Home", Text = HomeText, Order = By(a => a.Home?.Lat ?? 0), Faint = true},
                new Column
                {
                    Header = "Aircraft", Text = a => a.Aircraft == 0 ? "" : a.Aircraft.ToString(), Order = By(a => a.Aircraft),
                    Right = true, Faint = true
                },
                new Column
                {
                    Header = "Photos", Text = a => a.Damaged ? "" : a.CamMSG.ToString("N0"), Order = By(a => a.CamMSG),
                    Right = true, Descends = true, Faint = true
                }
            };
            _sortBy = _columns[1];
            MeasureColumns();

            _pictures = new LogIndexPictures(file => LogStyle.Post(this, () => PictureReady(file)));

            _down.Scroll += (s, e) => JumpTo(e.NewValue);
            _across.Scroll += (s, e) => Invalidate();
            _ease.Tick += (s, e) => Ease();
            Controls.Add(_down);
            Controls.Add(_across);
        }

        /// <summary>Other logs are selected, or there are other logs.</summary>
        public event EventHandler SelectionChanged;

        /// <summary>A row's View Log was clicked, the row double-clicked, or Enter pressed on it.</summary>
        public event Action<LogIndex.loginfo> ViewPressed;

        /// <summary>Delete was pressed with logs selected.</summary>
        public event EventHandler DeletePressed;

        /// <summary>What it says in place of the logs while there are none.</summary>
        public string EmptyText
        {
            get { return _emptyText; }
            set
            {
                _emptyText = value;
                Invalidate();
            }
        }

        public List<LogIndex.loginfo> Logs => _rows.Select(a => a.Info).ToList();

        public List<LogIndex.loginfo> SelectedLogs => _rows.Where(_selected.Contains).Select(a => a.Info).ToList();

        public void Add(IEnumerable<LogIndex.loginfo> logs)
        {
            _rows.AddRange(logs.Select(a => new Row {Info = a, Cells = _columns.Select(c => c.Text(a) ?? "").ToArray()}));
            Sort();
            Changed();
        }

        public void Remove(IEnumerable<LogIndex.loginfo> logs)
        {
            var gone = new HashSet<LogIndex.loginfo>(logs);
            _rows.RemoveAll(a => gone.Contains(a.Info));
            _selected.RemoveWhere(a => gone.Contains(a.Info));
            if (_current != null && gone.Contains(_current.Info))
                _current = null;
            if (_anchor != null && gone.Contains(_anchor.Info))
                _anchor = null;
            Changed();
        }

        private void Changed()
        {
            MeasureColumns();
            Arrange();
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }

        private static Comparison<LogIndex.loginfo> By(Func<LogIndex.loginfo, string> key)
        {
            return (a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(key(a), key(b));
        }

        private static Comparison<LogIndex.loginfo> By<T>(Func<LogIndex.loginfo, T> key) where T : struct, IComparable<T>
        {
            return (a, b) => key(a).CompareTo(key(b));
        }

        // the latitude over the longitude
        private static string HomeText(LogIndex.loginfo info)
        {
            var home = info.Home;
            if (home == null || (home.Lat == 0 && home.Lng == 0))
                return "";
            return home.Lat.ToString("0.000000", CultureInfo.InvariantCulture) + "\n" +
                   home.Lng.ToString("0.000000", CultureInfo.InvariantCulture);
        }

        private void Sort()
        {
            var order = Comparer<Row>.Create((a, b) => _sortBy.Order(a.Info, b.Info));
            // the newest first among the same
            _rows = (_descending ? _rows.OrderByDescending(a => a, order) : _rows.OrderBy(a => a, order))
                .ThenByDescending(a => a.Info.Date).ToList();
        }

        // the columns' widths

        private void MeasureColumns()
        {
            for (int i = 0; i < _columns.Length; i++)
            {
                var column = _columns[i];
                int index = i;
                // there can be thousands of logs: the longest texts are the ones measured
                int longest = _rows.Count == 0 ? 0 : _rows.Max(a => a.Cells[index].Length);
                int wide = _rows.Select(a => a.Cells[index]).Where(a => a.Length >= longest - 3).Distinct().Take(200)
                    .Select(a => Measure(a, column.Strong ? _strongFont : _font)).DefaultIfEmpty(0).Max();
                column.Needs = Math.Max(wide, Measure(column.Header, _headerFont) + ArrowWide) + CellPad * 2 + 2;
            }
        }

        private static int Measure(string text, Font font)
        {
            return text.Length == 0
                ? 0
                : TextRenderer.MeasureText(text, font, new Size(int.MaxValue, int.MaxValue),
                    TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width;
        }

        private int ViewWide => Math.Max(1, ClientSize.Width - (_hasDown ? _down.Width : 0));

        private int ViewHigh => Math.Max(1, ClientSize.Height - HeaderHeight - (_hasAcross ? _across.Height : 0));

        private int MostOffset => Math.Max(0, _rows.Count * RowHeight - ViewHigh);

        // how far the columns are scrolled to the side
        private int Aside => _hasAcross ? _across.Value : 0;

        // a bar's own Visible is false while the window isn't shown
        private bool _hasDown, _hasAcross;

        private void Arrange()
        {
            if (_arranging || _pictures == null)
                return;
            _arranging = true;
            try
            {
                int others = PictureColumn + _columns.Where(a => a != _folder).Sum(a => a.Needs);
                int folderLeast = Math.Min(_folder.Needs, FolderLeast);

                // each bar takes room that can call for the other
                _hasDown = _hasAcross = false;
                for (int i = 0; i < 2; i++)
                {
                    _hasDown = _rows.Count * RowHeight > ViewHigh;
                    _hasAcross = _rows.Count > 0 && others + folderLeast > ViewWide;
                }

                int folder = Math.Max(folderLeast, Math.Min(_folder.Needs, ViewWide - others));
                int left = ViewWide - others - folder;
                for (int i = 0; i < _columns.Length; i++)
                {
                    var column = _columns[i];
                    int width = column == _folder ? folder : column.Needs;
                    // what is left over, shared out
                    int share = Math.Max(0, left) / (_columns.Length - i);
                    left -= share;
                    if (column == _folder && (width + share != column.Width || _wrapped.Count > 2000))
                        _wrapped.Clear();
                    column.Width = width + share;
                }

                _down.SetBounds(ClientSize.Width - _down.Width, HeaderHeight, _down.Width, ViewHigh);
                _across.SetBounds(0, ClientSize.Height - _across.Height, ViewWide, _across.Height);
                Range(_down, _rows.Count * RowHeight, ViewHigh, WheelLine);
                Range(_across, PictureColumn + _columns.Sum(a => a.Width), ViewWide, 40);
                _down.Visible = _hasDown;
                _across.Visible = _hasAcross;
                JumpTo(_target);
            }
            finally
            {
                _arranging = false;
            }
        }

        private static void Range(ScrollBar bar, int content, int view, int step)
        {
            bar.Value = Math.Min(bar.Value, Math.Max(0, content - view));
            bar.Maximum = Math.Max(0, content - 1);
            bar.LargeChange = view;
            bar.SmallChange = step;
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            Arrange();
        }

        // scrolling

        private void JumpTo(double offset)
        {
            _ease.Stop();
            _offset = _target = Math.Max(0, Math.Min(MostOffset, offset));
            Moved();
        }

        private void EaseTo(double offset)
        {
            _target = Math.Max(0, Math.Min(MostOffset, offset));
            // a long way off, only the last of it is seen
            double most = ViewHigh * 3;
            _offset = Math.Max(_target - most, Math.Min(_target + most, _offset));
            if (_ease.Enabled || _target == _offset)
                return;
            _easeClock.Restart();
            _ease.Start();
        }

        private void Ease()
        {
            double ms = _easeClock.Elapsed.TotalMilliseconds;
            _easeClock.Restart();
            _offset += (_target - _offset) * (1 - Math.Exp(-ms / EaseMs));
            if (Math.Abs(_target - _offset) < 0.5)
            {
                _offset = _target;
                _ease.Stop();
            }

            Moved();
            Update();
        }

        private void Moved()
        {
            int offset = (int) _offset;
            if (_hasDown)
                _down.Value = Math.Min(offset, MostOffset);

            int by = _drawnAt - offset;
            if (by == 0 || _arranging || Math.Abs(by) >= ViewHigh || !IsHandleCreated || !ScrollDrawn(by))
                Invalidate();
            _drawnAt = offset;
            if (!IsHandleCreated)
                return;

            // the row lit under the mouse goes along with its row until it has stopped
            if (!_ease.Enabled)
                Hover(PointToClient(MousePosition));
        }

        // moves what is drawn already, which leaves only the strip come into view to draw
        private bool ScrollDrawn(int by)
        {
#if LIB
            return false;
#else
            if (Program.MONO)
                return false;

            // first what is still to be drawn, where the rows are now
            Update();
            var area = new RECT {Left = 0, Top = HeaderHeight, Right = ViewWide, Bottom = HeaderHeight + ViewHigh};
            return ScrollWindowEx(Handle, 0, by, ref area, ref area, IntPtr.Zero, IntPtr.Zero, SW_INVALIDATE) != 0;
#endif
        }

#if !LIB
        private const int SW_INVALIDATE = 2;

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left, Top, Right, Bottom;
        }

        [DllImport("user32.dll")]
        private static extern int ScrollWindowEx(IntPtr window, int dx, int dy, ref RECT scroll, ref RECT clip,
            IntPtr updated, IntPtr update, int flags);
#endif

        private void InvalidateRow(int row)
        {
            if (row >= 0)
                Invalidate(new Rectangle(0, HeaderHeight + row * RowHeight - _drawnAt, ClientSize.Width, RowHeight));
        }

        private void PictureReady(string file)
        {
            int first = _drawnAt / RowHeight;
            int last = Math.Min(_rows.Count - 1, (_drawnAt + ViewHigh - 1) / RowHeight);
            for (int i = first; i <= last; i++)
            {
                if (_rows[i].Info.imgfile == file)
                    InvalidateRow(i);
            }
        }

        private void MoveAside(int by)
        {
            if (!_hasAcross)
                return;
            _across.Value = Math.Max(0, Math.Min(_across.Maximum - _across.LargeChange + 1, _across.Value + by));
            Invalidate();
        }

        // scrolls just far enough to have a row whole
        private void BringIn(int row)
        {
            if (row * RowHeight < _target)
                EaseTo(row * RowHeight);
            else if ((row + 1) * RowHeight > _target + ViewHigh)
                EaseTo((row + 1) * RowHeight - ViewHigh);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (e is HandledMouseEventArgs handled)
                handled.Handled = true;

            int lines = SystemInformation.MouseWheelScrollLines;
            double by = -e.Delta / 120.0 * (lines < 0 ? ViewHigh : lines * WheelLine);
            if (_hasAcross && (ModifierKeys == Keys.Shift || !_hasDown))
                MoveAside((int) by);
            else
                EaseTo(_target + by);
            base.OnMouseWheel(e);
        }

        // the mouse and the keys

        private int RowAt(Point at)
        {
            if (at.Y < HeaderHeight || at.Y >= HeaderHeight + ViewHigh || at.X < 0 || at.X >= ViewWide)
                return -1;
            int row = (at.Y - HeaderHeight + (int) _offset) / RowHeight;
            return row < _rows.Count ? row : -1;
        }

        private Column HeaderAt(Point at)
        {
            if (_rows.Count == 0 || at.Y < 0 || at.Y >= HeaderHeight)
                return null;
            int x = PictureColumn - Aside;
            foreach (var column in _columns)
            {
                if (at.X >= x && at.X < x + column.Width)
                    return column;
                x += column.Width;
            }

            return null;
        }

        // a row's View Log, under its name
        private Rectangle ViewBounds(int row)
        {
            return new Rectangle(PictureColumn - Aside + CellPad,
                HeaderHeight + row * RowHeight - _drawnAt + RowHeight / 2 + 3, Measure(ViewText, _font), LineHeight);
        }

        private bool OverView(Point at)
        {
            int row = RowAt(at);
            return row >= 0 && Rectangle.Inflate(ViewBounds(row), 4, 2).Contains(at);
        }

        private void Hover(Point at)
        {
            bool over = ClientRectangle.Contains(at);
            int row = over ? RowAt(at) : -1;
            var header = over ? HeaderAt(at) : null;
            bool view = over && OverView(at);
            if (row == _hover && header == _hoverHeader && view == _hoverView)
                return;
            InvalidateRow(_hover);
            InvalidateRow(row);
            if (header != _hoverHeader)
                Invalidate(new Rectangle(0, 0, ClientSize.Width, HeaderHeight));
            _hover = row;
            _hoverHeader = header;
            _hoverView = view;
            Cursor = header != null || view ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            Hover(e.Location);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            Hover(new Point(-1, -1));
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            if (e.Button != MouseButtons.Left)
                return;

            var header = HeaderAt(e.Location);
            if (header != null)
            {
                _descending = header == _sortBy ? !_descending : header.Descends;
                _sortBy = header;
                Sort();
                JumpTo(0);
                // the rows are others, wherever they were
                Invalidate();
                return;
            }

            int row = RowAt(e.Location);
            if (OverView(e.Location))
            {
                // once for a double-click
                _pressedView = e.Clicks == 1 ? row : -1;
            }
            else if (row >= 0)
            {
                Choose(row, (ModifierKeys & Keys.Control) != 0, (ModifierKeys & Keys.Shift) != 0);
            }
            else if (e.Y >= HeaderHeight && ModifierKeys == Keys.None && _selected.Count > 0)
            {
                _selected.Clear();
                Chosen();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left)
                return;

            int pressed = _pressedView;
            _pressedView = -1;
            if (pressed >= 0 && pressed == RowAt(e.Location) && OverView(e.Location))
                ViewPressed?.Invoke(_rows[pressed].Info);
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            int row = RowAt(e.Location);
            if (e.Button == MouseButtons.Left && ModifierKeys == Keys.None && row >= 0 && !OverView(e.Location))
                ViewPressed?.Invoke(_rows[row].Info);
        }

        private void Choose(int index, bool toggle, bool extend)
        {
            var row = _rows[index];
            int from = extend && _anchor != null ? _rows.IndexOf(_anchor) : -1;
            if (!toggle)
                _selected.Clear();

            if (from >= 0)
            {
                for (int i = Math.Min(from, index); i <= Math.Max(from, index); i++)
                    _selected.Add(_rows[i]);
            }
            else
            {
                if (!_selected.Remove(row))
                    _selected.Add(row);
                _anchor = row;
            }

            _current = row;
            Chosen();
        }

        private void Chosen()
        {
            Invalidate();
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }

        protected override bool IsInputKey(Keys keyData)
        {
            switch (keyData & Keys.KeyCode)
            {
                case Keys.Up:
                case Keys.Down:
                case Keys.Left:
                case Keys.Right:
                case Keys.Enter:
                    return true;
            }

            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Handled || _rows.Count == 0)
                return;

            int at = _current == null ? -1 : _rows.IndexOf(_current);
            int page = Math.Max(1, ViewHigh / RowHeight);
            int to = -1;
            switch (e.KeyCode)
            {
                case Keys.Up:
                    to = at - 1;
                    break;
                case Keys.Down:
                    to = at + 1;
                    break;
                case Keys.PageUp:
                    to = at - page;
                    break;
                case Keys.PageDown:
                    to = at + page;
                    break;
                case Keys.Home:
                    to = 0;
                    break;
                case Keys.End:
                    to = _rows.Count - 1;
                    break;
                case Keys.Left:
                case Keys.Right:
                    MoveAside(e.KeyCode == Keys.Left ? -60 : 60);
                    e.Handled = true;
                    return;
                case Keys.A when e.Control:
                    _selected.UnionWith(_rows);
                    Chosen();
                    e.Handled = true;
                    return;
                case Keys.C when e.Control:
                    Copy();
                    e.Handled = true;
                    return;
                case Keys.Enter:
                    if (_current != null)
                        ViewPressed?.Invoke(_current.Info);
                    e.Handled = true;
                    return;
                case Keys.Delete:
                    if (_selected.Count > 0)
                        DeletePressed?.Invoke(this, EventArgs.Empty);
                    e.Handled = true;
                    return;
                default:
                    return;
            }

            e.Handled = true;
            to = Math.Max(0, Math.Min(_rows.Count - 1, to));
            Choose(to, false, e.Shift);
            BringIn(to);
        }

        // the selected rows, as a spreadsheet takes them
        private void Copy()
        {
            var text = string.Join(Environment.NewLine, _rows.Where(_selected.Contains)
                .Select(a => string.Join("\t", a.Cells.Select(c => c.Replace("\n", ", ")))));
            if (text.Length == 0)
                return;

            try
            {
                Clipboard.SetText(text);
            }
            catch (ExternalException)
            {
                // another program has the clipboard
            }
        }

        // drawing

        private static Color Accent => ThemeManager.ButBG.A == 0 ? Color.FromArgb(0xFF, 0x91, 0x1B) : ThemeManager.ButBG;

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Color back = ThemeManager.BGColor, ink = ThemeManager.TextColor;
            using (var brush = new SolidBrush(back))
                g.FillRectangle(brush, ClientRectangle);

            if (_rows.Count == 0)
            {
                TextRenderer.DrawText(g, _emptyText, _font, ClientRectangle, LogStyle.Blend(back, ink, 0.6),
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak |
                    TextFormatFlags.NoPrefix);
                return;
            }

            int offset = _drawnAt;
            int first = offset / RowHeight;
            int last = Math.Min(_rows.Count - 1, (offset + ViewHigh - 1) / RowHeight);
            WantPictures(first, last);

            using (var line = new Pen(LogStyle.Blend(back, ink, 0.1)))
            using (var hover = new SolidBrush(LogStyle.Blend(back, ink, 0.04)))
            using (var selected = new SolidBrush(LogStyle.Blend(back, Accent, 0.16)))
            using (var accent = new SolidBrush(Accent))
            {
                for (int i = first; i <= last; i++)
                {
                    var row = _rows[i];
                    int y = HeaderHeight + i * RowHeight - offset;
                    if (y >= e.ClipRectangle.Bottom || y + RowHeight <= e.ClipRectangle.Top)
                        continue;

                    bool chosen = _selected.Contains(row);
                    if (chosen || i == _hover)
                        g.FillRectangle(chosen ? selected : hover, 0, y, ClientSize.Width, RowHeight);
                    g.DrawLine(line, 0, y + RowHeight - 1, ClientSize.Width, y + RowHeight - 1);
                    DrawPicture(g, row, y + (RowHeight - LogIndexPictures.Side) / 2, back, ink);
                    DrawCells(g, row, y, back, ink);
                    TextRenderer.DrawText(g, ViewText, i == _hover && _hoverView ? _viewFont : _font, ViewBounds(i).Location,
                        Accent, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
                    if (chosen)
                        g.FillRectangle(accent, 0, y, 3, RowHeight - 1);
                }
            }

            // over the top of the first row
            if (e.ClipRectangle.Top < HeaderHeight)
                DrawHeader(g, ink);
        }

        private void DrawHeader(Graphics g, Color ink)
        {
            var back = ThemeManager.ControlBGColor;
            var dim = LogStyle.Blend(back, ink, 0.72);
            using (var brush = new SolidBrush(back))
                g.FillRectangle(brush, 0, 0, ClientSize.Width, HeaderHeight);

            int x = PictureColumn - Aside;
            foreach (var column in _columns)
            {
                // the arrow before a heading on the right, which stays over its numbers
                int wide = Measure(column.Header, _headerFont);
                int text = column.Right ? x + column.Width - CellPad - wide : x + CellPad;
                TextRenderer.DrawText(g, column.Header, _headerFont, new Rectangle(text, 0, wide + 4, HeaderHeight),
                    column == _sortBy || column == _hoverHeader ? ink : dim,
                    TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine |
                    TextFormatFlags.VerticalCenter);
                if (column == _sortBy)
                    DrawArrow(g, column.Right ? text - 12 : text + wide + 5, HeaderHeight / 2 + 1);
                x += column.Width;
            }
        }

        private void DrawArrow(Graphics g, int x, int middle)
        {
            float tip = _descending ? 2.5f : -2.5f;
            var state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var brush = new SolidBrush(Accent))
                g.FillPolygon(brush,
                    new[] {new PointF(x, middle - tip), new PointF(x + 8, middle - tip), new PointF(x + 4, middle + tip)});
            g.Restore(state);
        }

        private void DrawCells(Graphics g, Row row, int y, Color back, Color ink)
        {
            var faint = LogStyle.Blend(back, ink, 0.66);
            var none = LogStyle.Blend(back, ink, 0.35);
            int x = PictureColumn - Aside;
            for (int i = 0; i < _columns.Length; i++)
            {
                var column = _columns[i];
                int left = x;
                x += column.Width;
                if (x <= 0 || left >= ClientSize.Width)
                    continue;

                var text = row.Cells[i];
                var color = text.Length == 0 ? none
                    : column == _frame && row.Info.Damaged ? LogStyle.Error
                    : column.Faint ? faint : ink;
                var lines = text.Length == 0 ? new List<string> {Nothing}
                    : column == _folder ? Wrapped(text)
                    : text.Split('\n').ToList();

                int count = Math.Min(lines.Count, RowHeight / LineHeight);
                int top = y + (RowHeight - count * LineHeight) / 2;
                // its View Log under it
                if (column == _name)
                    top -= LineHeight / 2 + 2;
                for (int n = 0; n < count; n++)
                {
                    var part = n == count - 1 && count < lines.Count ? lines[n] + "\u2026" : lines[n];
                    TextRenderer.DrawText(g, part, column.Strong ? _strongFont : _font,
                        new Rectangle(left + CellPad, top + n * LineHeight, column.Width - CellPad * 2, LineHeight), color,
                        TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine |
                        TextFormatFlags.VerticalCenter | (column.Right ? TextFormatFlags.Right : TextFormatFlags.Left));
                }
            }
        }

        private List<string> Wrapped(string path)
        {
            if (!_wrapped.TryGetValue(path, out var lines))
                _wrapped[path] = lines = LogIndexText.WrapPath(path, _folder.Width - CellPad * 2, a => Measure(a, _font));
            return lines;
        }

        private void DrawPicture(Graphics g, Row row, int y, Color back, Color ink)
        {
            const int side = LogIndexPictures.Side;
            int x = (PictureColumn - side) / 2 + 2 - Aside;
            bool known = _pictures.TryGet(row.Info.imgfile, out var picture);
            if (picture != null)
            {
                g.DrawImage(picture, x, y, side, side);
                return;
            }

            var state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var tile = new SolidBrush(LogStyle.Blend(back, ink, 0.07)))
            using (var path = LogStyle.Rounded(new RectangleF(x, y, side, side), 4))
                g.FillPath(tile, path);
            g.Restore(state);
            if (known)
                TextRenderer.DrawText(g, "No map", _font, new Rectangle(x, y, side, side), LogStyle.Blend(back, ink, 0.45),
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }

        // those on screen, then a screen each way, the way it is going first
        private void WantPictures(int first, int last)
        {
            var want = new List<string>();
            for (int i = first; i <= last; i++)
                want.Add(_rows[i].Info.imgfile);

            int screen = last - first + 1;
            bool up = _target < _offset;
            for (int i = 0; i < screen * 2; i++)
            {
                int ahead = i % screen + 1;
                int row = up == i < screen ? first - ahead : last + ahead;
                if (row >= 0 && row < _rows.Count)
                    want.Add(_rows[row].Info.imgfile);
            }

            _pictures.Want(want, screen);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _ease.Dispose();
                _pictures.Dispose();
            }

            base.Dispose(disposing);

            if (disposing)
            {
                _font.Dispose();
                _strongFont.Dispose();
                _headerFont.Dispose();
                _viewFont.Dispose();
            }
        }
    }
}
