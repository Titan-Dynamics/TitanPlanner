using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// Flat tabs in the colors of the FLY screen's tabs (<see cref="ThemedToolStripRenderer.TabStripBackColor"/>), the
    /// open one filled and marked by a line in the accent on the side joined to what it shows. They wrap onto as many
    /// rows as they need, <see cref="PreferredHeight"/> telling the owner how tall that is. The FLY screen's tabs under
    /// the HUD (<see cref="ThemedTabStrip"/>) always have one open, as has every TabControl, whose tabs these show
    /// (<see cref="TabLook"/>); those under the DATA map are <see cref="Closable"/>:
    /// a click on the open tab closes it. With a <see cref="DragGroup"/>, a tab is
    /// dragged to another place among them or to another row of the group (<see cref="TabDropped"/>), and a + button at
    /// the right edge (<see cref="ShowAdd"/>) offers what its owner has to add. A right-click off the tabs is the owner's
    /// too (<see cref="EmptyRightClicked"/>).
    /// </summary>
    public sealed class FlatTabs : Control
    {
        /// <summary>A tab: its name and tooltip, and its owner's object for it.</summary>
        public sealed class Tab
        {
            public string Text;
            public string ToolTip;

            /// <summary>Whether what it opens can be used: its name is dim where it can't. It opens all the same.</summary>
            public bool Enabled = true;

            /// <summary>Its owner's object for it (a <see cref="ThemedTabStrip"/>'s TabPage).</summary>
            public object Tag;
        }

        /// <summary>No tab open (<see cref="Selected"/>).</summary>
        public const int None = -1;

        // what's under the pointer besides a tab, and the row pressed off its tabs and buttons
        private const int Nothing = -1, AddPart = -2, EmptyPart = -3;

        // the space at the sides of a tab's name, and the least of it where they draw in (DrawsIn)
        private const int TabPadding = 12, LeastPadding = 6;
        private const int AddWidth = 28;
        // the + button's glyph kept clear of a split bar beside the row
        private const int EdgeGap = 4;

        // the rows tabs can be dragged between, those with a group
        private static readonly List<FlatTabs> Rows = new List<FlatTabs>();

        private readonly List<Tab> _tabs = new List<Tab>();
        // where each tab is
        private readonly List<Rectangle> _tabBounds = new List<Rectangle>();
        private Rectangle _add;
        private int _rows = 1;
        private int _rowHeight = 28;
        private int _selected = None;
        private int _hover = Nothing;
        private int _pressed = Nothing;
        private readonly HoverTip _tip;
        private ContextMenuStrip _addMenu;
        private bool _showAdd;
        private object _dragGroup;
        private bool _drawsIn, _showFocus;

        // a tab pressed, which a move past the drag distance picks up, and where it was pressed
        private int _dragTab = Nothing;
        private Point _dragFrom;
        private bool _dragging;
        // while a tab is dragged: the row under the pointer, the tab drawn there, and Escape to put it back
        private FlatTabs _dropRow;
        private DragGhost _ghost;
        private EscapeFilter _escape;
        // where a tab dragged over this row would go (before the tab at this index), or None, and the line showing it
        private int _dropAt = None;
        private Rectangle _dropLine;

        public FlatTabs(params Tab[] tabs)
        {
            _tip = new HoverTip(this);
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            Font = new Font("Segoe UI", 9f);

            foreach (var tab in tabs)
                AddTab(tab);
        }

        /// <summary>
        /// Whether a click on the open tab closes it, leaving none open (the tabs under the DATA map). Otherwise a click
        /// on a tab only opens it.
        /// </summary>
        public bool Closable { get; set; }

        /// <summary>Whether the open tab's line is along its top, joined to what is above, rather than its bottom.</summary>
        public bool AccentAtTop { get; set; }

        /// <summary>Whether the tabs draw in closer, where that saves a second row, before they wrap.</summary>
        public bool DrawsIn
        {
            get { return _drawsIn; }
            set
            {
                _drawsIn = value;
                DoLayout();
                Invalidate();
            }
        }

        /// <summary>Whether the open tab is outlined, as the arrow keys go from it to the next.</summary>
        public bool ShowFocus
        {
            get { return _showFocus; }
            set
            {
                if (_showFocus == value)
                    return;
                _showFocus = value;
                Invalidate();
            }
        }

        /// <summary>The height of a row of tabs.</summary>
        public int RowHeight
        {
            get { return _rowHeight; }
            set
            {
                _rowHeight = Math.Max(1, value);
                DoLayout();
                Invalidate();
            }
        }

        /// <summary>How tall the tabs need it to be: a row's height for each row they wrap onto.</summary>
        public int PreferredHeight => _rows * _rowHeight;

        /// <summary>The tabs wrapped onto more or fewer rows, changing <see cref="PreferredHeight"/>.</summary>
        public event EventHandler PreferredHeightChanged;

        /// <summary>The tabs, in their order.</summary>
        public int Count => _tabs.Count;

        public Tab this[int index] => _tabs[index];

        /// <summary>
        /// Its tabs can be dragged to another place in it, and to and from the rows with an equal group; null (the
        /// default) for neither.
        /// </summary>
        public object DragGroup
        {
            get { return _dragGroup; }
            set
            {
                _dragGroup = value;
                Rows.Remove(this);
                if (value != null)
                    Rows.Add(this);
            }
        }

        /// <summary>Whether a + button shows at the right edge, its menu filled by <see cref="AddMenuOpening"/>.</summary>
        public bool ShowAdd
        {
            get { return _showAdd; }
            set
            {
                if (_showAdd == value)
                    return;
                _showAdd = value;
                if (_hover == AddPart)
                    SetHover(Nothing);
                DoLayout();
                Invalidate();
            }
        }

        /// <summary>Adds a tab at the end; the first opens, unless <see cref="Closable"/>.</summary>
        public void AddTab(Tab tab)
        {
            InsertTab(_tabs.Count, tab);
        }

        /// <summary>
        /// Puts a tab in before the one at <paramref name="index"/> (at the end for <see cref="Count"/>), the open one
        /// staying open; the first opens, unless <see cref="Closable"/>.
        /// </summary>
        public void InsertTab(int index, Tab tab)
        {
            index = Math.Max(0, Math.Min(index, _tabs.Count));
            _tabs.Insert(index, tab);
            _tabBounds.Insert(index, Rectangle.Empty);
            if (_selected >= index)
                _selected++;
            ForgetPointer();
            DoLayout();
            Invalidate();
            if (!Closable && _selected == None)
                Selected = 0;
        }

        /// <summary>
        /// Takes out the tab at <paramref name="index"/>. If it was open, the one that takes its place opens (the one
        /// before it, for the last), none if <see cref="Closable"/>, and <see cref="SelectedChanged"/> is raised.
        /// </summary>
        public void RemoveTab(int index)
        {
            if (index < 0 || index >= _tabs.Count)
                return;

            _tabs.RemoveAt(index);
            _tabBounds.RemoveAt(index);
            ForgetPointer();
            bool wasOpen = index == _selected;
            if (wasOpen)
                _selected = Closable || _tabs.Count == 0 ? None : Math.Min(index, _tabs.Count - 1);
            else if (_selected > index)
                _selected--;

            DoLayout();
            Invalidate();
            if (wasOpen)
                SelectedChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// Moves the tab at <paramref name="from"/> to before the one at <paramref name="to"/> (as the tabs are before
        /// the move; <see cref="Count"/> for the end), the open one staying open.
        /// </summary>
        public void MoveTab(int from, int to)
        {
            if (from < 0 || from >= _tabs.Count)
                return;

            int at = MovedTo(from, to, _tabs.Count);
            if (at == from)
                return;

            var tab = _tabs[from];
            _tabs.RemoveAt(from);
            _tabBounds.RemoveAt(from);
            _tabs.Insert(at, tab);
            _tabBounds.Insert(at, Rectangle.Empty);
            _selected = MovedIndex(_selected, from, at);
            ForgetPointer();
            DoLayout();
            Invalidate();
        }

        /// <summary>
        /// Where a tab moved from <paramref name="from"/> to before the one at <paramref name="to"/> ends up, among
        /// <paramref name="count"/> tabs.
        /// </summary>
        public static int MovedTo(int from, int to, int count)
        {
            to = Math.Max(0, Math.Min(to, count));
            return to > from ? to - 1 : to;
        }

        /// <summary>Where the tab at <paramref name="index"/> is once the one at <paramref name="from"/> is at <paramref name="at"/>.</summary>
        public static int MovedIndex(int index, int from, int at)
        {
            if (index == None)
                return None;
            if (index == from)
                return at;
            if (index > from)
                index--;
            if (index >= at)
                index++;
            return index;
        }

        /// <summary>Removes every tab, leaving none open without raising <see cref="SelectedChanged"/>.</summary>
        public void ClearTabs()
        {
            _tabs.Clear();
            _tabBounds.Clear();
            _selected = None;
            ForgetPointer();
            DoLayout();
            Invalidate();
        }

        /// <summary>
        /// Has these tabs in place of its own, and the one at <paramref name="selected"/> open (<see cref="None"/> for
        /// none), without raising <see cref="SelectedChanged"/>: what they are the tabs of has them already.
        /// </summary>
        public void SetTabs(IList<Tab> tabs, int selected)
        {
            bool same = tabs.Count == _tabs.Count && tabs.Zip(_tabs, (a, b) => a.Text == b.Text && a.ToolTip == b.ToolTip &&
                                                                              a.Enabled == b.Enabled && Equals(a.Tag, b.Tag)).All(a => a);
            if (selected < None || selected >= tabs.Count)
                selected = None;
            if (same && selected == _selected)
                return;

            _selected = selected;
            if (!same)
            {
                _tabs.Clear();
                _tabs.AddRange(tabs);
                _tabBounds.Clear();
                _tabBounds.AddRange(tabs.Select(a => Rectangle.Empty));
                ForgetPointer();
                DoLayout();
            }

            Invalidate();
        }

        /// <summary>The open tab's index, or <see cref="None"/>.</summary>
        public int Selected
        {
            get { return _selected; }
            set
            {
                if (value < None || value >= _tabs.Count)
                    value = None;
                if (value == _selected)
                    return;
                _selected = value;
                Invalidate();
                SelectedChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        /// <summary>A tab was opened, or the open one closed.</summary>
        public event EventHandler SelectedChanged;

        /// <summary>A tab was right-clicked: its index, and where in this control.</summary>
        public event Action<int, Point> TabRightClicked;

        /// <summary>The row was right-clicked off its tabs and buttons: where, in this control.</summary>
        public event Action<Point> EmptyRightClicked;

        /// <summary>
        /// A tab was dragged and let go over a row of its <see cref="DragGroup"/>, this one or another: the tab's index
        /// here, the row, and where it goes there (before the tab at that index as the row is now, its Count for the
        /// end). Not raised for a tab let go where it was. The owners move it.
        /// </summary>
        public event Action<int, FlatTabs, int> TabDropped;

        /// <summary>The + button was clicked: its menu, empty, for the owner to fill (shown if it has anything).</summary>
        public event Action<ToolStripItemCollection> AddMenuOpening;

        // the pointer's hover, press and drag let go of, as the tabs under it changed
        private void ForgetPointer()
        {
            if (_dragging)
                EndDrag(false);
            _hover = Nothing;
            _pressed = Nothing;
            _dragTab = Nothing;
            _tip.Hide();
        }

        #region Layout

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            DoLayout();
        }

        protected override void OnFontChanged(EventArgs e)
        {
            base.OnFontChanged(e);
            DoLayout();
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            Invalidate();
        }

        // Where the + and the tabs go, for drawing and for the mouse: the + at the right edge of the first row, and the
        // tabs from the left, a new row wherever the next doesn't fit before it.
        private void DoLayout()
        {
            // not yet constructed
            if (_tabs == null || _tabBounds == null)
                return;

            int right = Width - EdgeGap;
            _add = Rectangle.Empty;
            if (_showAdd)
            {
                _add = new Rectangle(right - AddWidth, 0, AddWidth, _rowHeight);
                right = _add.Left;
            }

            right -= 4;
            // on one row until it has a width, not a row for each tab
            bool wrap = Width > 0;
            // from the strip's left edge, so the open tab meets what is beside it
            int left = 0, x = left, row = 0, padding = TabPadding;
            var names = _tabs.Select(a => TextRenderer.MeasureText(a.Text ?? "", Font).Width).ToArray();
            if (wrap && _drawsIn && names.Length > 0)
            {
                int each = (right - left - names.Sum()) / names.Length / 2;
                if (each >= LeastPadding)
                    padding = Math.Min(padding, each);
            }

            for (int i = 0; i < _tabs.Count; i++)
            {
                int width = names[i] + padding * 2;
                if (wrap && x > left && x + width > right)
                {
                    row++;
                    x = left;
                }

                _tabBounds[i] = new Rectangle(x, row * _rowHeight, width, _rowHeight);
                x += width;
            }

            if (row + 1 != _rows)
            {
                _rows = row + 1;
                PreferredHeightChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        #endregion

        #region Drawing

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var back = ThemedToolStripRenderer.TabStripBackColor;
            var open = ThemeManager.ControlBGColor;
            var text = ThemeManager.TextColor;
            var accent = MapButton.Accent;

            using (var brush = new SolidBrush(back))
                g.FillRectangle(brush, ClientRectangle);

            for (int i = 0; i < _tabs.Count; i++)
            {
                var r = _tabBounds[i];
                if (r.IsEmpty)
                    continue;

                // the tab being dragged stays in its place, faded, until it's let go
                bool lifted = _dragging && i == _dragTab;
                bool selected = i == _selected;
                if (selected || (i == _hover && !lifted))
                {
                    using (var brush = new SolidBrush(selected ? open : Color.FromArgb(100, open)))
                        g.FillRectangle(brush, r);
                }

                // the open tab is joined to what it shows by a line in the accent along that side
                if (selected)
                {
                    using (var brush = new SolidBrush(lifted || !Enabled ? Color.FromArgb(110, accent) : accent))
                        g.FillRectangle(brush, r.X, AccentAtTop ? r.Y : r.Bottom - 2, r.Width, 2);
                }

                if (selected && _showFocus && Enabled)
                {
                    using (var pen = new Pen(Look.Blend(open, accent, 0.8)))
                        g.DrawRectangle(pen, r.X, r.Y, r.Width - 1, r.Height - 1);
                }

                TextRenderer.DrawText(g, _tabs[i].Text, Font, r,
                    lifted || !Enabled || !_tabs[i].Enabled ? Fade(text, back, 0.4f)
                    : selected || i == _hover ? text : Fade(text, back, 0.7f),
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix |
                    TextFormatFlags.SingleLine);
            }

            if (_dropAt != None)
            {
                // where a dragged tab would go: a line in the accent between the tabs
                using (var brush = new SolidBrush(accent))
                    g.FillRectangle(brush, _dropLine);
            }

            if (!_add.IsEmpty)
                DrawAdd(g, _hover == AddPart ? accent : Fade(text, back, 0.7f));
        }

        // the + button: a plus, in the accent under the pointer
        private void DrawAdd(Graphics g, Color color)
        {
            var smoothing = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float cx = _add.X + _add.Width / 2f, cy = _add.Y + _add.Height / 2f;
            using (var pen = new Pen(color, 1.8f) {StartCap = LineCap.Round, EndCap = LineCap.Round})
            {
                g.DrawLine(pen, cx - 5, cy, cx + 5, cy);
                g.DrawLine(pen, cx, cy - 5, cx, cy + 5);
            }

            g.SmoothingMode = smoothing;
        }

        // a color part of the way from the background to the text, for text that isn't the focus
        private static Color Fade(Color text, Color back, float amount)
        {
            return Color.FromArgb(
                (int) (back.R + (text.R - back.R) * amount),
                (int) (back.G + (text.G - back.G) * amount),
                (int) (back.B + (text.B - back.B) * amount));
        }

        #endregion

        #region Mouse

        private int PartAt(Point p)
        {
            if (!_add.IsEmpty && _add.Contains(p))
                return AddPart;
            for (int i = 0; i < _tabBounds.Count; i++)
            {
                if (!_tabBounds[i].IsEmpty && _tabBounds[i].Contains(p))
                    return i;
            }

            return Nothing;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);

            // a tab held down is picked up once the pointer leaves the drag distance (the row has the mouse till then)
            if (_dragTab != Nothing && (e.Button & MouseButtons.Left) != 0)
            {
                if (!_dragging)
                {
                    var drag = SystemInformation.DragSize;
                    if (new Rectangle(_dragFrom.X - drag.Width / 2, _dragFrom.Y - drag.Height / 2, drag.Width,
                            drag.Height).Contains(e.Location))
                        return;
                    StartDrag();
                }

                DragTo(PointToScreen(e.Location));
                return;
            }

            SetHover(PartAt(e.Location));
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (!_dragging)
                SetHover(Nothing);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            _tip.Hide();
            int part = PartAt(e.Location);
            // the tabs take a right-click too, and so does the row off them
            if (e.Button == MouseButtons.Right)
                _pressed = part >= 0 ? part : part == Nothing ? EmptyPart : Nothing;
            else
                _pressed = e.Button == MouseButtons.Left ? part : Nothing;
            // in a row with a group, a tab pressed can be dragged
            _dragTab = e.Button == MouseButtons.Left && part >= 0 && _dragGroup != null ? part : Nothing;
            _dragFrom = e.Location;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_dragging)
            {
                EndDrag(true);
                return;
            }

            _dragTab = Nothing;
            int pressed = _pressed;
            _pressed = Nothing;
            int part = PartAt(e.Location);
            if (pressed == Nothing || part != (pressed == EmptyPart ? Nothing : pressed))
                return;

            if (e.Button == MouseButtons.Right)
            {
                if (pressed >= 0)
                    TabRightClicked?.Invoke(pressed, e.Location);
                else if (pressed == EmptyPart)
                    EmptyRightClicked?.Invoke(e.Location);
                return;
            }

            if (e.Button != MouseButtons.Left)
                return;

            if (pressed == AddPart)
                ShowAddMenu();
            else if (pressed == _selected)
            {
                if (Closable)
                    Selected = None;
            }
            else if (pressed >= 0)
                Selected = pressed;

            SetHover(PartAt(e.Location));
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            // another window took the mouse (a dialog, Alt+Tab): the tab goes back where it was
            if (_dragging && !Capture)
                EndDrag(false);
        }

        // the tab pressed picked up: drawn under the pointer, faded in its place, until it's let go
        private void StartDrag()
        {
            _dragging = true;
            _tip.Hide();
            var r = _tabBounds[_dragTab];
            _ghost = new DragGhost(_tabs[_dragTab].Text, Font, r.Size, new Point(_dragFrom.X - r.X, _dragFrom.Y - r.Y));
            _escape = new EscapeFilter(() => EndDrag(false));
            Application.AddMessageFilter(_escape);
            Invalidate();
        }

        // the dragged tab moved to a point on the screen: the row under it shows where it would go
        private void DragTo(Point screen)
        {
            var row = RowAt(screen);
            if (row != _dropRow)
            {
                _dropRow?.SetDropAt(None, Rectangle.Empty);
                _dropRow = row;
            }

            if (row != null)
            {
                Rectangle line;
                int at = row.DropIndexAt(row.PointToClient(screen), out line);
                // where it is already: no line, and nothing done if it's let go there
                if (row == this && (at == _dragTab || at == _dragTab + 1))
                    at = None;
                row.SetDropAt(at, line);
            }

            // not over a row it can go to: letting go puts it back
            Cursor.Current = row != null ? Cursors.Default : Cursors.No;
            _ghost?.MoveTo(screen);
        }

        // the drag over, the tab dropped where the line is, or put back
        private void EndDrag(bool drop)
        {
            if (!_dragging)
                return;

            var row = _dropRow;
            int at = row?._dropAt ?? None;
            int tab = _dragTab;
            _dragging = false;
            _dragTab = Nothing;
            _pressed = Nothing;
            _dropRow = null;
            row?.SetDropAt(None, Rectangle.Empty);
            if (_escape != null)
            {
                Application.RemoveMessageFilter(_escape);
                _escape = null;
            }

            _ghost?.Dispose();
            _ghost = null;
            if (Capture)
                Capture = false;
            Invalidate();

            if (drop && row != null && at != None)
                TabDropped?.Invoke(tab, row, at);

            if (!IsDisposed)
                SetHover(PartAt(PointToClient(MousePosition)));
        }

        // the row of this one's group under a point on the screen, a little above and below it counting
        private FlatTabs RowAt(Point screen)
        {
            foreach (var row in Rows)
            {
                if (!Equals(row._dragGroup, _dragGroup) || row.IsDisposed || !row.IsHandleCreated || !row.Visible)
                    continue;

                var bounds = row.RectangleToScreen(row.ClientRectangle);
                bounds.Inflate(0, 10);
                if (bounds.Contains(screen))
                    return row;
            }

            return null;
        }

        // Where a tab let go at p goes, and the line showing it, in the row of tabs p is on: before the first tab there
        // whose middle is right of p, else after the last tab there.
        private int DropIndexAt(Point p, out Rectangle line)
        {
            int row = Math.Max(0, Math.Min(_rows - 1, (int) Math.Floor(p.Y / (double) _rowHeight)));
            int index = 0, x = 0;
            for (int i = 0; i < _tabs.Count; i++)
            {
                var r = _tabBounds[i];
                int tabRow = r.Y / _rowHeight;
                if (tabRow > row)
                    break;
                if (tabRow == row && p.X < r.X + r.Width / 2)
                {
                    x = r.X;
                    index = i;
                    line = new Rectangle(x - 1, row * _rowHeight + 4, 3, _rowHeight - 8);
                    return index;
                }

                index = i + 1;
                if (tabRow == row)
                    x = r.Right;
            }

            line = new Rectangle(x - 1, row * _rowHeight + 4, 3, _rowHeight - 8);
            return index;
        }

        private void SetDropAt(int at, Rectangle line)
        {
            if (at == _dropAt && (at == None || line == _dropLine))
                return;
            _dropAt = at;
            _dropLine = line;
            Invalidate();
        }

        // what the + button adds, as its owner lists it, from the button
        private void ShowAddMenu()
        {
            if (_addMenu == null)
                _addMenu = new ContextMenuStrip();

            var old = _addMenu.Items.Cast<ToolStripItem>().ToList();
            _addMenu.Items.Clear();
            foreach (var item in old)
                item.Dispose();
            AddMenuOpening?.Invoke(_addMenu.Items);
            if (_addMenu.Items.Count == 0)
                return;

            // lined up with the button's right edge, the row's, opening away from what the row is joined to
            ThemeManager.ApplyThemeTo(_addMenu);
            _addMenu.Show(this, new Point(_add.Right, AccentAtTop ? _add.Top : _add.Bottom),
                AccentAtTop ? ToolStripDropDownDirection.AboveLeft : ToolStripDropDownDirection.BelowLeft);
        }

        private void SetHover(int part)
        {
            Cursor = part == Nothing ? Cursors.Default : Cursors.Hand;
            if (part == _hover)
                return;
            _hover = part;

            if (part == AddPart)
                _tip.Set(_dragGroup != null
                    ? "Add a tab\nTabs can be dragged to reorder them, or dropped on the other strip"
                    : "Add a tab", _add);
            else if (part >= 0)
                _tip.Set(_tabs[part].ToolTip, _tabBounds[part]);
            else
                _tip.Set(null, Rectangle.Empty);

            Invalidate();
        }

        #endregion

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                EndDrag(false);
                Rows.Remove(this);
                _tip.Dispose();
                _addMenu?.Dispose();
            }

            base.Dispose(disposing);
        }

        // the tab being dragged, under the pointer where it was picked up: a window that takes neither the focus nor
        // the mouse
        private sealed class DragGhost : Form
        {
            private readonly string _text;
            private readonly Point _grip;

            public DragGhost(string text, Font font, Size size, Point grip)
            {
                _text = text;
                _grip = grip;
                AutoScaleMode = AutoScaleMode.None;
                FormBorderStyle = FormBorderStyle.None;
                ShowInTaskbar = false;
                StartPosition = FormStartPosition.Manual;
                Opacity = 0.9;
                Font = font;
                ClientSize = size;
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                         ControlStyles.OptimizedDoubleBuffer, true);
            }

            protected override bool ShowWithoutActivation => true;

            protected override CreateParams CreateParams
            {
                get
                {
                    var cp = base.CreateParams;
                    // WS_EX_TOOLWINDOW (not in the taskbar or Alt+Tab), WS_EX_NOACTIVATE, WS_EX_TRANSPARENT (the mouse
                    // goes through it) and WS_EX_TOPMOST, set here as TopMost would activate it as it shows
                    cp.ExStyle |= 0x80 | 0x08000000 | 0x20 | 0x08;
                    return cp;
                }
            }

            /// <summary>Put under the pointer, held where the tab was picked up, and shown.</summary>
            public void MoveTo(Point screen)
            {
                Location = new Point(screen.X - _grip.X, screen.Y - _grip.Y);
                if (!Visible)
                    Show();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                var r = ClientRectangle;
                var accent = MapButton.Accent;
                using (var brush = new SolidBrush(ThemeManager.ControlBGColor))
                    g.FillRectangle(brush, r);
                using (var brush = new SolidBrush(accent))
                    g.FillRectangle(brush, 0, 0, r.Width, 2);
                using (var pen = new Pen(Color.FromArgb(140, accent)))
                    g.DrawRectangle(pen, 0, 0, r.Width - 1, r.Height - 1);
                TextRenderer.DrawText(g, _text, Font, r, ThemeManager.TextColor,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix |
                    TextFormatFlags.SingleLine);
            }
        }

        // Escape, while a tab is dragged, puts it back
        private sealed class EscapeFilter : IMessageFilter
        {
            private const int WM_KEYDOWN = 0x0100;
            private readonly Action _cancel;

            public EscapeFilter(Action cancel)
            {
                _cancel = cancel;
            }

            public bool PreFilterMessage(ref Message m)
            {
                if (m.Msg != WM_KEYDOWN || (Keys) m.WParam.ToInt32() != Keys.Escape)
                    return false;
                _cancel();
                return true;
            }
        }
    }
}
