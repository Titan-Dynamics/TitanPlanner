using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using MissionPlanner.Controls.Logs;

namespace MissionPlanner.Controls
{
    /// <summary>A line of a <see cref="DropList"/>: something to pick, or a section's name.</summary>
    public sealed class DropItem
    {
        public DropItem(string text, object value = null)
        {
            Text = text ?? "";
            Value = value;
        }

        public string Text { get; }

        public object Value { get; }

        /// <summary>A section's name, which can't be picked.</summary>
        public bool Heading { get; set; }

        /// <summary>A line over it, as it is apart from what comes before it.</summary>
        public bool Apart { get; set; }

        /// <summary>A tick box before its text, or null for none. Picking it turns the tick over and leaves the list open.</summary>
        public bool? Ticked { get; set; }

        public bool Enabled { get; set; } = true;

        /// <summary>Whether its text is a name that is the same in every language: a flight mode.</summary>
        public bool AsIs { get; set; }

        /// <summary>Its text as it shows, in the language in use.</summary>
        internal string Shown => AsIs ? Text : Translations.Of(Text);

        /// <summary>Dim text at its right.</summary>
        public string Detail { get; set; }

        public string ToolTip { get; set; }

        /// <summary>Draws it in place of its text (a color, say), in the rectangle for it, on the first color in the second.</summary>
        public Action<Graphics, Rectangle, Color, Color> Draw { get; set; }

        /// <summary>Small buttons at its right, from the left: a pin, a star.</summary>
        public DropMark[] Marks { get; set; } = new DropMark[0];
    }

    /// <summary>A small button at the right of a <see cref="DropItem"/>, filled while it is on. Pressing it leaves the list open.</summary>
    public sealed class DropMark
    {
        public enum Shape
        {
            Pin,
            Star
        }

        public DropMark(Shape shape, bool on, Action press)
        {
            Is = shape;
            On = on;
            Press = press;
        }

        public Shape Is { get; }

        public bool On { get; }

        public Action Press { get; }
    }

    /// <summary>
    /// The app's one drop-down list: every combo box opens it (<see cref="ComboLook"/>), as do the fields, tables and buttons
    /// that draw themselves, and the menus have its look (<see cref="ThemedMenuRenderer"/>). Its rows can be in sections, have
    /// ticks, and have small buttons of their own. A long one scrolls, and is searched by typing. The keyboard stays with what
    /// it is for while it is open, which sends it its keys.
    /// </summary>
    public sealed class DropList : Control
    {
        private const int Row = Look.MenuRowHeight, Pad = Look.MenuPad;
        private const int HeadingHeight = 24, ApartHeight = 9, FindHeight = 30, MarkWidth = 28, TickWidth = 24, ThumbWidth = 6;

        // no taller than is easy to look through, and with a search over this many
        private const int MostRows = 20, SearchOver = 15;

        private static Popup _open;

        // what had one that a press closed, where it was on the screen: the same press isn't to open it again
        private static (Control Owner, Rectangle At, int Time) _justClosed;

        private readonly List<(DropItem Item, int Top, int Height)> _rows = new List<(DropItem, int, int)>();
        private List<DropItem> _items;
        private object _chosen;
        private readonly Action<DropItem> _pick;
        private readonly bool _searches;
        // a list of a box typed in: what is typed goes to the box, the list closing
        private readonly Action<char> _typedTo;
        private readonly HoverTip _tip;
        private Popup _popup;
        // or, for a box's suggestions, the window that leaves the keyboard with the box
        private SuggestWindow _window;
        private string _typed = "";
        private int _typedAt, _at = -1, _atMark = -1, _offset, _length, _dragFrom = -1;
        private bool _overThumb;
        private Point _mouse;

        /// <summary>As it closes, whether or not something was picked.</summary>
        public event Action Closed;

        private DropList(List<DropItem> items, object chosen, Action<DropItem> pick, bool searchSections, Action<char> typedTo,
            bool suggests = false)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            SetStyle(ControlStyles.Selectable, false);
            _items = items;
            _chosen = chosen;
            _pick = pick;
            _typedTo = typedTo;
            _tip = new HoverTip(this);
            _searches = !suggests && typedTo == null && items.Count(CanPick) > SearchOver &&
                        (searchSections || items.All(a => !a.Heading));
            Arrange();
            _at = _rows.FindIndex(IsChosen);
        }

        #region Opening

        /// <summary>Opens a list of things by their text, with one of them chosen.</summary>
        /// <param name="at">What it is for, in the owner's client space.</param>
        /// <param name="room">Where it can be, in the owner's client space.</param>
        public static void Show(Control owner, Rectangle at, Rectangle room, IEnumerable items, object chosen,
            Func<object, string> text, Action<object> choose)
        {
            Open(owner, at, items.Cast<object>().Select(a => new DropItem(text(a), a)), chosen, a => choose(a.Value), room);
        }

        /// <summary>
        /// Opens a list under a part of a control, or over it where there is more room. Null if it was open there, and the press
        /// that asks for it has closed it, or the control is gone.
        /// </summary>
        /// <param name="at">The part, in the owner's client space.</param>
        /// <param name="chosen">The value of the item chosen now, or null.</param>
        /// <param name="pick">Has the item picked, once the list has closed.</param>
        /// <param name="room">Where it can be, in the owner's client space; the whole screen by default.</param>
        /// <param name="searchSections">
        /// Whether a long one in sections is searched too, a section's name showing while something in it is found.
        /// </param>
        /// <param name="typedTo">
        /// For the list of a box typed in, which takes what isn't in the list: what is typed goes to it, the list closing, in
        /// place of a search of the list.
        /// </param>
        public static DropList Open(Control owner, Rectangle at, IEnumerable<DropItem> items, object chosen, Action<DropItem> pick,
            Rectangle? room = null, bool searchSections = false, Action<char> typedTo = null)
        {
            if (owner.IsDisposed)
                return null;

            var place = owner.RectangleToScreen(at);
            if (_justClosed.Owner == owner && _justClosed.At == place && Environment.TickCount - _justClosed.Time < 250)
                return null;

            Close();
            var list = new DropList(items.ToList(), chosen, pick, searchSections, typedTo);
            var within = room ?? owner.RectangleToClient(Screen.FromControl(owner).WorkingArea);
            bool down = list.SizeFor(at, within);
            list.Reveal(Math.Max(0, list._at), middle: true);

            var popup = _open = list._popup = new Popup(list);
            // it goes with what it is for, as one left open would change what has gone
            EventHandler ownerGone = (s, e) => popup.Close(ToolStripDropDownCloseReason.CloseCalled);
            owner.Disposed += ownerGone;
            popup.Closed += (s, e) =>
            {
                owner.Disposed -= ownerGone;
                if (_open == popup)
                    _open = null;
                if (e.CloseReason == ToolStripDropDownCloseReason.AppClicked)
                    _justClosed = (owner, place, Environment.TickCount);
                list.Closed?.Invoke();
                // not while it is closing
                LogStyle.Post(owner.IsDisposed ? (Control) popup : owner, popup.Dispose);
            };
            int left = Math.Max(within.Left, Math.Min(at.Left, within.Right - list.Width - 2));
            popup.Show(owner, new Point(left, down ? at.Bottom + 1 : at.Top - list.Height - 3));
            return list;
        }

        // as wide as its text, or what it is for, and as high as it can be under it, or over it where there is more room there;
        // whether it goes under
        private bool SizeFor(Rectangle at, Rectangle within)
        {
            int over = at.Top - within.Top - 4, under = within.Bottom - at.Bottom - 4;
            // under it where it fits, as lists open
            bool down = under >= HeightWanted || under >= over;
            Size = new Size(Math.Max(at.Width - 2, WidthWanted()), Math.Min(HeightWanted, Math.Max(Row * 4, down ? under : over)));
            return down;
        }

        /// <summary>
        /// Opens suggestions under a box being typed in, which keeps the keyboard: the box sends the list the keys that move in it
        /// and pick (<see cref="SuggestKey"/>) and gives it others as what is typed changes (<see cref="SetItems"/>). None is
        /// chosen until a key or the pointer goes to one. It closes with <see cref="Dismiss"/>, a pick, or a press elsewhere.
        /// </summary>
        /// <param name="at">The box, in the owner's client space.</param>
        public static DropList Suggest(Control owner, Rectangle at, IEnumerable<DropItem> items, Action<DropItem> pick)
        {
            var list = new DropList(items.ToList(), null, pick, false, null, suggests: true);
            var within = owner.RectangleToClient(Screen.FromControl(owner).WorkingArea);
            bool down = list.SizeFor(at, within);
            int room = Math.Max(Row * 4, (down ? within.Bottom - at.Bottom : at.Top - within.Top) - 4);
            list._window = new SuggestWindow(list, owner, owner.RectangleToScreen(at), owner.RectangleToScreen(within), down, room);
            return list;
        }

        /// <summary>A key of the box suggestions are for: whether it was for the list (moving in it, picking, closing it).</summary>
        public bool SuggestKey(Keys key)
        {
            switch (key)
            {
                case Keys.Down:
                case Keys.Up:
                case Keys.PageDown:
                case Keys.PageUp:
                    return Key(key);
                case Keys.Enter:
                    // what is typed, where none is chosen
                    if (_at < 0 || _at >= _rows.Count || !CanPick(_rows[_at].Item))
                        return false;
                    Pick(_at);
                    return true;
                case Keys.Escape:
                    Dismiss();
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>Whether one is open.</summary>
        public static bool IsOpen => _open != null;

        /// <summary>Closes the one open, if one is.</summary>
        public static void Close()
        {
            _open?.Close(ToolStripDropDownCloseReason.CloseCalled);
        }

        /// <summary>Closes this one.</summary>
        public void Dismiss(ToolStripDropDownCloseReason reason = ToolStripDropDownCloseReason.CloseCalled)
        {
            if (_popup != null)
                _popup.Close(reason);
            else
                _window?.Dismiss();
        }

        /// <summary>Other items, or another chosen, while it is open: it stays where it was scrolled to, on the one it was on.</summary>
        public void SetItems(IEnumerable<DropItem> items, object chosen)
        {
            var on = _at >= 0 && _at < _rows.Count ? _rows[_at].Item : null;
            _chosen = chosen;
            _items = items.ToList();
            Arrange();
            _at = on == null ? -1 : _rows.FindIndex(a => CanPick(a.Item) && Equals(a.Item.Value, on.Value) && a.Item.Text == on.Text);

            int high = Math.Min(HeightWanted, Math.Max(Height, Row * 4));
            if (_window != null)
            {
                // suggestions, which go from many to few as more is typed
                high = Math.Min(HeightWanted, Math.Max(Row, _window.Room));
                _window.Fit(new Size(Math.Max(_window.LeastWidth, WidthWanted()), high));
            }
            else if (high != Height)
            {
                _popup?.Resize(new Size(Width, high));
            }

            Scroll(_offset);
            Invalidate();
        }

        #endregion

        #region Layout

        private static bool CanPick(DropItem item)
        {
            return !item.Heading && item.Enabled;
        }

        private bool IsChosen((DropItem Item, int Top, int Height) row)
        {
            return _chosen != null && !row.Item.Heading && Equals(row.Item.Value, _chosen);
        }

        // the rows there are, by what is typed
        private void Arrange()
        {
            _rows.Clear();
            int y = 0;
            bool typed = _searches && _typed.Length > 0;
            // a section's name, while searching, once something in it is found
            DropItem section = null;

            void Add(DropItem item)
            {
                if (item.Apart && _rows.Count > 0)
                    y += ApartHeight;
                int high = item.Heading ? HeadingHeight : Row;
                _rows.Add((item, y, high));
                y += high;
            }

            foreach (var item in _items)
            {
                if (typed)
                {
                    if (item.Heading)
                    {
                        section = item;
                        continue;
                    }

                    if (!Translations.Has(item.Text, _typed) && !Translations.Has(item.Detail, _typed) &&
                        (item.Text + " " + item.Detail).IndexOf(_typed, StringComparison.CurrentCultureIgnoreCase) < 0)
                        continue;
                    if (section != null)
                        Add(section);
                    section = null;
                }

                Add(item);
            }

            _length = y;
        }

        private int HeadRoom => _searches ? FindHeight : 0;

        private int HeightWanted => HeadRoom + Math.Min(Math.Max(Row, _length), MostRows * Row);

        private int WidthWanted()
        {
            int text = 0;
            foreach (var item in _items)
            {
                int wide = item.Marks.Length * MarkWidth + (item.Ticked != null ? TickWidth : 0);
                using (TextRenderer.AsIs(item.AsIs))
                    wide += Look.WidthOf(item.Text, item.Heading ? Look.Small : Look.Text);
                if (!string.IsNullOrEmpty(item.Detail))
                    wide += Look.WidthOf(item.Detail, Look.Small) + Pad * 2;
                text = Math.Max(text, wide);
            }

            return text + Pad * 2 + (Scrolls ? ThumbWidth + 4 : 0);
        }

        private int View => Height - HeadRoom;

        private bool Scrolls => _length > (Height > 0 ? View : MostRows * Row);

        // the rows' room, beside the scroll bar
        private int RowWidth => Width - (Scrolls ? ThumbWidth + 4 : 0);

        private Rectangle BoundsOf(int row)
        {
            return new Rectangle(0, HeadRoom + _rows[row].Top - _offset, RowWidth, _rows[row].Height);
        }

        private Rectangle MarkBounds(int row, int mark)
        {
            var r = BoundsOf(row);
            return new Rectangle(r.Right - (_rows[row].Item.Marks.Length - mark) * MarkWidth - 2, r.Y, MarkWidth, r.Height);
        }

        private void Scroll(int offset)
        {
            offset = Math.Max(0, Math.Min(_length - View, offset));
            if (offset == _offset)
                return;
            _offset = offset;
            Invalidate();
        }

        private void Reveal(int row, bool middle = false)
        {
            if (row < 0 || row >= _rows.Count)
                return;

            int top = _rows[row].Top, bottom = top + _rows[row].Height;
            if (middle)
                Scroll(top - (View - Row) / 2);
            else if (top < _offset)
                Scroll(top);
            else if (bottom > _offset + View)
                Scroll(bottom - View);
        }

        #endregion

        #region Picking

        private void Pick(int row)
        {
            if (row < 0 || row >= _rows.Count || !CanPick(_rows[row].Item))
                return;

            var item = _rows[row].Item;
            if (item.Ticked != null)
            {
                item.Ticked = !item.Ticked;
                Invalidate();
                _pick(item);
                return;
            }

            Dismiss(ToolStripDropDownCloseReason.ItemClicked);
            _pick(item);
        }

        private void Move(int by)
        {
            int row = _at;
            for (int i = 0; i < _rows.Count; i++)
            {
                row = row < 0 ? by > 0 ? 0 : _rows.Count - 1 : (row + Math.Sign(by) + _rows.Count) % _rows.Count;
                if (CanPick(_rows[row].Item))
                    break;
            }

            GoTo(row);
        }

        private void GoTo(int row)
        {
            if (row < 0 || row >= _rows.Count)
                return;
            _at = row;
            _atMark = -1;
            Reveal(row);
            Invalidate();
        }

        /// <summary>A key while it is open; whether it was for the list.</summary>
        private bool Key(Keys key)
        {
            int page = Math.Max(1, View / Row - 1);
            switch (key)
            {
                case Keys.Down:
                    Move(1);
                    return true;
                case Keys.Up:
                    Move(-1);
                    return true;
                case Keys.PageDown:
                case Keys.PageUp:
                    for (int i = 0; i < page; i++)
                    {
                        if (key == Keys.PageDown ? _at < _rows.Count - 1 : _at > 0)
                            Move(key == Keys.PageDown ? 1 : -1);
                    }

                    return true;
                case Keys.Home:
                    GoTo(_rows.FindIndex(a => CanPick(a.Item)));
                    return true;
                case Keys.End:
                    GoTo(_rows.FindLastIndex(a => CanPick(a.Item)));
                    return true;
                case Keys.Enter:
                case Keys.Tab:
                    Pick(_at);
                    return true;
                case Keys.Back:
                    if (_typedTo != null)
                        TypeTo('\b');
                    else if (_typed.Length > 0)
                        Search(_typed.Substring(0, _typed.Length - 1));
                    return true;
                case Keys.Escape:
                    if (_searches && _typed.Length > 0)
                        Search("");
                    else
                        Dismiss(ToolStripDropDownCloseReason.Keyboard);
                    return true;
                case Keys.F4:
                case Keys.Alt | Keys.Up:
                case Keys.Alt | Keys.Down:
                    Dismiss(ToolStripDropDownCloseReason.Keyboard);
                    return true;
                default:
                    return false;
            }
        }

        // to the box it is the list of, which it closes for
        private void TypeTo(char typed)
        {
            var to = _typedTo;
            Dismiss(ToolStripDropDownCloseReason.Keyboard);
            to(typed);
        }

        private void Type(char typed)
        {
            if (char.IsControl(typed))
                return;

            if (_typedTo != null)
            {
                TypeTo(typed);
                return;
            }

            if (_searches)
            {
                // no search starts with a space, which can be the one that pressed the button the list is of
                if (typed != ' ' || _typed.Length > 0)
                    Search(_typed + typed);
                return;
            }

            // to the next that starts with what is typed
            if (typed == ' ' && _typed.Length == 0)
            {
                Pick(_at);
                return;
            }

            bool goesOn = Environment.TickCount - _typedAt < 1000;
            _typedAt = Environment.TickCount;
            _typed = goesOn ? _typed + typed : typed.ToString();
            int from = Math.Max(0, _typed.Length == 1 ? _at + 1 : _at);
            for (int i = 0; i < _rows.Count; i++)
            {
                int row = (from + i) % _rows.Count;
                if (!CanPick(_rows[row].Item) ||
                    !_rows[row].Item.Shown.StartsWith(_typed, StringComparison.CurrentCultureIgnoreCase))
                    continue;
                GoTo(row);
                break;
            }
        }

        private void Search(string typed)
        {
            _typed = typed;
            Arrange();
            _offset = 0;
            // the one that starts with it before one that only has it, not a section's name
            _at = typed.Length == 0 ? _rows.FindIndex(IsChosen)
                : _rows.FindIndex(a => CanPick(a.Item) && a.Item.Shown.StartsWith(typed, StringComparison.CurrentCultureIgnoreCase));
            if (_at < 0 && typed.Length > 0)
                _at = _rows.FindIndex(a => CanPick(a.Item));
            Reveal(_at, middle: typed.Length == 0);
            Invalidate();
        }

        #endregion

        #region Mouse

        private int RowAt(Point point)
        {
            if (point.Y < HeadRoom || point.X < 0 || point.X >= RowWidth)
                return -1;
            int y = point.Y - HeadRoom + _offset;
            return _rows.FindIndex(a => y >= a.Top && y < a.Top + a.Height);
        }

        private Rectangle Thumb()
        {
            if (!Scrolls)
                return Rectangle.Empty;
            int high = Math.Max(24, View * View / _length);
            int y = HeadRoom + (int) ((long) _offset * (View - high) / Math.Max(1, _length - View));
            return new Rectangle(Width - ThumbWidth - 3, y + 2, ThumbWidth, high - 4);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (e.Location == _mouse)
                return;
            _mouse = e.Location;

            if (_dragFrom >= 0)
            {
                int high = Thumb().Height + 4;
                Scroll((int) ((long) (e.Y - _dragFrom) * (_length - View) / Math.Max(1, View - high)));
                return;
            }

            bool overThumb = Scrolls && e.X >= RowWidth;
            int row = RowAt(e.Location), mark = -1;
            if (row >= 0 && CanPick(_rows[row].Item))
                mark = Array.FindIndex(Enumerable.Range(0, _rows[row].Item.Marks.Length).ToArray(), a => MarkBounds(row, a).Contains(e.Location));
            else
                row = _at;
            if (row == _at && mark == _atMark && overThumb == _overThumb)
                return;

            _at = row;
            _atMark = mark;
            _overThumb = overThumb;
            _tip.Set(row < 0 ? null : _rows[row].Item.ToolTip, row < 0 ? Rectangle.Empty : BoundsOf(row));
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || !Scrolls || e.X < RowWidth)
                return;

            var thumb = Thumb();
            if (!thumb.Contains(thumb.X, e.Y))
                Scroll(_offset + (e.Y < thumb.Y ? -View : View));
            _dragFrom = e.Y - (Thumb().Y - HeadRoom - 2);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_dragFrom >= 0)
            {
                _dragFrom = -1;
                return;
            }

            int row = RowAt(e.Location);
            if (e.Button != MouseButtons.Left || row < 0 || !CanPick(_rows[row].Item))
                return;

            for (int i = 0; i < _rows[row].Item.Marks.Length; i++)
            {
                if (!MarkBounds(row, i).Contains(e.Location))
                    continue;
                _rows[row].Item.Marks[i].Press();
                return;
            }

            Pick(row);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            Scroll(_offset - e.Delta * Row * 3 / 120);
            if (e is HandledMouseEventArgs handled)
                handled.Handled = true;
        }

        #endregion

        #region Drawing

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var back = Look.Page;
            g.Clear(back);
            for (int i = 0; i < _rows.Count; i++)
            {
                var r = BoundsOf(i);
                if (r.Bottom > HeadRoom && r.Top < Height)
                    DrawRow(g, r, i, back);
            }

            if (_rows.Count == 0)
                Look.DrawText(g, "Nothing found", Look.Text, Look.Dim(back), new Rectangle(0, HeadRoom, Width, Row), pad: Pad);
            if (_searches)
                DrawSearch(g, back);

            if (Scrolls)
            {
                using (var thumb = new SolidBrush(Look.Blend(back, Look.Ink, _overThumb || _dragFrom >= 0 ? 0.5 : 0.28)))
                    g.FillRectangle(thumb, Thumb());
            }
        }

        private void DrawRow(Graphics g, Rectangle r, int index, Color back)
        {
            var item = _rows[index].Item;
            if (item.Apart && index > 0)
            {
                using (var line = new Pen(Look.Blend(back, Look.Ink, 0.2)))
                    g.DrawLine(line, Pad, r.Y - ApartHeight / 2 - 1, Width - Pad, r.Y - ApartHeight / 2 - 1);
            }

            if (item.Heading)
            {
                Look.DrawText(g, item.Text, Look.Small, Look.Dim(back), new Rectangle(r.X, r.Y + 2, r.Width, r.Height - 2), pad: Pad);
                return;
            }

            bool on = index == _at && item.Enabled, chosen = IsChosen(_rows[index]);
            if (on)
            {
                back = Look.Accent;
                using (var fill = new SolidBrush(back))
                    g.FillRectangle(fill, r);
            }
            else if (chosen)
            {
                using (var bar = new SolidBrush(Look.Accent))
                    g.FillRectangle(bar, r.X, r.Y, 3, r.Height);
            }

            var ink = on ? Look.OnAccent : !item.Enabled ? Look.Off(back) : chosen ? Look.AccentOn(back) : Look.Ink;
            int left = r.X + Pad, right = r.Right - Pad;
            if (item.Ticked != null)
            {
                var box = new Rectangle(left - 4, r.Y, TickWidth, r.Height);
                if (on)
                    DrawTickOn(g, box, item.Ticked.Value, ink);
                else
                    Look.DrawTick(g, box, item.Ticked, back, item.Enabled);
                left += TickWidth;
            }

            for (int i = 0; i < item.Marks.Length; i++)
                DrawMark(g, MarkBounds(index, i), item.Marks[i], back, on, on && i == _atMark);
            if (item.Marks.Length > 0)
                right = MarkBounds(index, 0).X;

            if (!string.IsNullOrEmpty(item.Detail))
            {
                int wide = Look.WidthOf(item.Detail, Look.Small);
                TextRenderer.DrawText(g, item.Detail, Look.Small, new Rectangle(right - wide, r.Y, wide, r.Height),
                    Look.Blend(back, ink, on ? 0.8 : 0.6), Look.OneLine | TextFormatFlags.Right);
                right -= wide + Pad;
            }

            var text = Rectangle.FromLTRB(left, r.Y, Math.Max(left, right), r.Bottom);
            if (item.Draw != null)
            {
                item.Draw(g, text, back, ink);
                return;
            }

            using (TextRenderer.AsIs(item.AsIs))
                TextRenderer.DrawText(g, item.Text, chosen && !on ? Look.Strong : Look.Text, text, ink, Look.OneLine);
        }

        // on the accent the box's own tick wouldn't show
        private static void DrawTickOn(Graphics g, Rectangle cell, bool ticked, Color ink)
        {
            var box = new RectangleF(cell.X + (cell.Width - 14) / 2f, cell.Y + (cell.Height - 14) / 2f, 14, 14);
            var was = g.SmoothingMode;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (var path = LogStyle.Rounded(box, 3))
            using (var pen = new Pen(ink, 1.5f))
                g.DrawPath(pen, path);
            g.SmoothingMode = was;
            if (ticked)
                Look.DrawStroke(g, ink, 1.8f, new PointF(box.X + 3.4f, box.Y + 7.2f), new PointF(box.X + 6, box.Y + 9.8f),
                    new PointF(box.X + 10.8f, box.Y + 4.4f));
        }

        private static void DrawMark(Graphics g, Rectangle cell, DropMark mark, Color back, bool rowOn, bool lit)
        {
            var color = rowOn ? Look.OnAccent : mark.On ? Look.AccentOn(back) : Look.Blend(back, Look.Ink, 0.45);
            if (rowOn && !lit && !mark.On)
                color = Look.Blend(back, color, 0.7);
            Look.DrawMark(g, mark.Is, color, cell.X + cell.Width / 2f, cell.Y + cell.Height / 2f, mark.On, lit);
        }

        private void DrawSearch(Graphics g, Color back)
        {
            using (var fill = new SolidBrush(back))
                g.FillRectangle(fill, 0, 0, Width, FindHeight);
            using (var line = new Pen(Look.Line(back)))
                g.DrawLine(line, 0, FindHeight - 1, Width, FindHeight - 1);

            var color = Look.Blend(back, Look.Ink, 0.6);
            var was = g.SmoothingMode;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (var pen = new Pen(color, 1.5f))
                g.DrawEllipse(pen, Pad, 9, 8, 8);
            g.SmoothingMode = was;
            Look.DrawStroke(g, color, 1.6f, new PointF(Pad + 7.2f, 16.2f), new PointF(Pad + 10.5f, 19.5f));

            var text = new Rectangle(Pad + 18, 0, Width - Pad * 2 - 18, FindHeight - 1);
            if (_typed.Length == 0)
            {
                TextRenderer.DrawText(g, "Type to search", Look.Text, text, Look.Blend(back, Look.Ink, 0.45), Look.OneLine);
                return;
            }

            TextRenderer.DrawText(g, _typed, Look.Text, text, Look.Ink, Look.OneLine);
            int caret = text.X + Math.Min(text.Width, Look.WidthOf(_typed, Look.Text)) + 1;
            using (var pen = new Pen(Look.AccentOn(back)))
                g.DrawLine(pen, caret, 8, caret, FindHeight - 9);
        }

        #endregion

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _tip.Dispose();
            base.Dispose(disposing);
        }

        /// <summary>
        /// The window it is in, which closes by a press elsewhere, as a menu does. Windows Forms sends it the keys while it is
        /// open, though the keyboard stays where it was, so what it is for doesn't hear of being left.
        /// </summary>
        private sealed class Popup : ToolStripDropDown, IMessageFilter
        {
            private const int WM_MOUSEWHEEL = 0x020A;

            private readonly DropList _list;
            private readonly ToolStripControlHost _host;

            public Popup(DropList list)
            {
                _list = list;
                Padding = new Padding(1);
                BackColor = Look.Page;
                Renderer = new ThemedMenuRenderer();
                _host = new ToolStripControlHost(list)
                    {Margin = Padding.Empty, Padding = Padding.Empty, AutoSize = false, Size = list.Size};
                Items.Add(_host);
            }

            public void Resize(Size size)
            {
                _host.Size = size;
                PerformLayout();
            }

            protected override void OnOpened(EventArgs e)
            {
                base.OnOpened(e);
                Application.AddMessageFilter(this);
            }

            protected override void OnClosed(ToolStripDropDownClosedEventArgs e)
            {
                Application.RemoveMessageFilter(this);
                base.OnClosed(e);
            }

            // the wheel goes to what has the keyboard, where Windows isn't set to scroll what is under the pointer
            public bool PreFilterMessage(ref Message m)
            {
                if (m.Msg != WM_MOUSEWHEEL || !_list.IsHandleCreated)
                    return false;

                var at = _list.PointToClient(MousePosition);
                if (_list.ClientRectangle.Contains(at))
                    _list.OnMouseWheel(new MouseEventArgs(MouseButtons.None, 0, at.X, at.Y, (short) ((long) m.WParam >> 16)));
                return true;
            }

            protected override bool ProcessCmdKey(ref Message m, Keys keyData)
            {
                return _list.Key(keyData) || base.ProcessCmdKey(ref m, keyData);
            }

            protected override bool ProcessDialogChar(char charCode)
            {
                _list.Type(charCode);
                return true;
            }
        }

        /// <summary>
        /// The window of a box's suggestions (<see cref="Suggest"/>), in place of Windows' own autocomplete, which is drawn in
        /// its colors whatever the theme. It is shown without taking the keyboard from the box or the window the box is in
        /// from being active, and closes as the box goes, its window moves or is left, or at a press anywhere else.
        /// </summary>
        private sealed class SuggestWindow : Form, IMessageFilter
        {
            private const int WM_MOUSEACTIVATE = 0x0021, MA_NOACTIVATE = 3, WM_MOUSEWHEEL = 0x020A;
            private const int WS_EX_NOACTIVATE = 0x08000000, WS_EX_TOOLWINDOW = 0x80, CS_DROPSHADOW = 0x20000;
            private static readonly int[] Presses = {0x0201, 0x0204, 0x0207, 0x00A1, 0x00A4, 0x00A7};

            private readonly DropList _list;
            private readonly Control _owner;
            private readonly Form _form;
            private readonly Rectangle _box, _screen;
            private readonly bool _down;
            private readonly EventHandler _gone;
            private bool _dismissed;

            /// <param name="box">The box, on the screen.</param>
            /// <param name="screen">Where it can be, on the screen.</param>
            /// <param name="down">Whether it goes under the box.</param>
            /// <param name="room">How high it can be there.</param>
            public SuggestWindow(DropList list, Control owner, Rectangle box, Rectangle screen, bool down, int room)
            {
                _list = list;
                _owner = owner;
                _box = box;
                _screen = screen;
                _down = down;
                Room = room;
                LeastWidth = box.Width - 2;

                FormBorderStyle = FormBorderStyle.None;
                ShowInTaskbar = false;
                StartPosition = FormStartPosition.Manual;
                // its edge, as the lists' menus draw theirs; the theme pass leaves it
                Tag = "custom";
                Padding = new Padding(1);
                BackColor = Look.Blend(Look.Page, Look.Ink, 0.25);
                // the size it was given, before it fills the window
                var wanted = list.Size;
                list.Dock = DockStyle.Fill;
                Controls.Add(list);
                Fit(wanted);

                _gone = (s, e) => Dismiss();
                _owner.Disposed += _gone;
                _owner.VisibleChanged += _gone;
                _form = owner.FindForm();
                if (_form != null)
                {
                    _form.Deactivate += _gone;
                    _form.Move += _gone;
                    _form.Resize += _gone;
                }

                Application.AddMessageFilter(this);
                if (_form != null)
                    Show(_form);
                else
                    Show();
            }

            /// <summary>How high it can be, where it opened.</summary>
            public int Room { get; }

            /// <summary>As wide as the box.</summary>
            public int LeastWidth { get; }

            /// <summary>Its list this size: under the box, or over it with its foot where it was.</summary>
            public void Fit(Size list)
            {
                var size = new Size(list.Width + 2, list.Height + 2);
                int left = Math.Max(_screen.Left, Math.Min(_box.Left, _screen.Right - size.Width - 2));
                Bounds = new Rectangle(left, _down ? _box.Bottom + 1 : _box.Top - size.Height - 1, size.Width, size.Height);
            }

            public void Dismiss()
            {
                if (_dismissed)
                    return;
                _dismissed = true;

                Application.RemoveMessageFilter(this);
                _owner.Disposed -= _gone;
                _owner.VisibleChanged -= _gone;
                if (_form != null)
                {
                    _form.Deactivate -= _gone;
                    _form.Move -= _gone;
                    _form.Resize -= _gone;
                }

                Hide();
                _list.Closed?.Invoke();
                // not while the press that picked is still going on in it
                if (_owner.IsDisposed || !_owner.IsHandleCreated)
                    Dispose();
                else
                    LogStyle.Post(_owner, Dispose);
            }

            protected override bool ShowWithoutActivation => true;

            protected override CreateParams CreateParams
            {
                get
                {
                    var p = base.CreateParams;
                    p.ExStyle |= WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW;
                    p.ClassStyle |= CS_DROPSHADOW;
                    return p;
                }
            }

            protected override void WndProc(ref Message m)
            {
                // a click in it picks, leaving the box with the keyboard
                if (m.Msg == WM_MOUSEACTIVATE)
                {
                    m.Result = (IntPtr) MA_NOACTIVATE;
                    return;
                }

                base.WndProc(ref m);
            }

            public bool PreFilterMessage(ref Message m)
            {
                if (m.Msg == WM_MOUSEWHEEL)
                {
                    // the wheel scrolls it where the pointer is over it
                    var at = _list.PointToClient(MousePosition);
                    if (!_list.ClientRectangle.Contains(at))
                        return false;
                    _list.OnMouseWheel(new MouseEventArgs(MouseButtons.None, 0, at.X, at.Y, (short) ((long) m.WParam >> 16)));
                    return true;
                }

                // a press anywhere but in it or the box closes it, and goes on to what it was for
                if (Array.IndexOf(Presses, m.Msg) >= 0 && !Within(FromChildHandle(m.HWnd)))
                    Dismiss();
                return false;
            }

            private bool Within(Control control)
            {
                for (; control != null; control = control.Parent)
                {
                    if (control == this || control == _owner)
                        return true;
                }

                return false;
            }
        }
    }
}
