using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// What <see cref="Cell"/>s are on: it draws them, and gives them the mouse and the keyboard. A text box is made for the one
    /// being typed in, and none for the rest. Tab goes from one to the next, the arrow keys change it, and Space or Enter presses
    /// it. <see cref="SettingsCard"/> and <see cref="SettingsTable"/> say where each is and what is behind them.
    /// </summary>
    public abstract class CellSurface : Control
    {
        /// <summary>A cell, where it is, and which row it is in.</summary>
        protected struct Place
        {
            public Cell Cell;
            public Rectangle At;
            public int Row;
        }

        // a held arrow goes on stepping
        private readonly Timer _repeat = new Timer();
        private readonly HoverTip _tip;
        private readonly Dictionary<Cell, string> _shown = new Dictionary<Cell, string>();
        private List<Place> _places = new List<Place>();
        private Cell _hover, _at, _pressed, _editing;
        private Point _mouse = new Point(-1, -1);
        private bool _dragging, _laying;
        private TextBox _edit;

        protected CellSurface()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            TabStop = true;
            _tip = new HoverTip(this);
            _repeat.Tick += (s, e) =>
            {
                _repeat.Interval = 50;
                (_pressed as NumberCell)?.Repeat();
                ShowEdited();
            };
        }

        #region Where they are

        /// <summary>Every cell that shows, in the order Tab goes through them, for a width.</summary>
        protected abstract IEnumerable<Place> PlacesFor(int width);

        protected IReadOnlyList<Place> Places => _places;

        /// <summary>Every cell there is, shown or not.</summary>
        protected abstract IEnumerable<Cell> AllCells { get; }

        /// <summary>Whether the fields have their boxes, as on a card.</summary>
        protected abstract bool Boxed { get; }

        /// <summary>The color behind a cell.</summary>
        protected abstract Color BackOf(Place place);

        /// <summary>Puts everything in its place again: something came, went or changed size.</summary>
        public void LayOut()
        {
            // not while it is being filled, before it is on a page
            if (_laying || Parent == null)
                return;

            _laying = true;
            try
            {
                foreach (var cell in AllCells)
                    cell.Surface = this;
                int was = _high;
                PutInPlace();
                _shape = Shape();
                // what it is on makes room where it needs another height now
                if (_high != was || _high > Height)
                    CardPage.LayOutAround(this);
            }
            finally
            {
                _laying = false;
            }

            if (_editing != null)
                PlaceEdit();
            Invalidate();
        }

        // the height it needs
        private int _high;

        private void PutInPlace()
        {
            _places = PlacesFor(Width).ToList();
            _high = (this as ICardRow)?.HeightFor(Width) ?? 0;
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            PutInPlace();
            if (_editing != null)
                PlaceEdit();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (Visible)
                LayOut();
        }

        private int _shape;

        /// <summary>A number that is another once something comes, goes or changes size.</summary>
        protected virtual int Shape()
        {
            int shape = 17;
            foreach (var cell in AllCells)
            {
                bool visible = cell.Visible;
                shape = shape * 31 + (!visible ? 0 : Boxed && cell.Width == 0 && cell is ValueCell ? cell.Wanted : 1);
            }

            return shape;
        }

        private Place Find(Cell cell)
        {
            return _places.FirstOrDefault(a => a.Cell == cell);
        }

        /// <summary>The row the keyboard or the last press was in, or -1.</summary>
        protected int CurrentRow => _at == null ? _currentRow : _places.Any(a => a.Cell == _at) ? Find(_at).Row : -1;

        /// <summary>The row the pointer is on, or -1.</summary>
        protected int HoverRow { get; private set; } = -1;

        private int _currentRow = -1;

        /// <summary>The row at a height, or -1; for surfaces whose rows light up.</summary>
        protected virtual int RowAt(int y) => -1;

        #endregion

        /// <summary>Puts the keyboard and the current row on a cell, such as where the one it was on has moved to.</summary>
        public void GoTo(Cell cell)
        {
            EndEdit(true);
            _at = cell;
            Invalidate();
        }

        // as it is pressed, or Tab gets to it
        private void MoveTo(Cell cell)
        {
            _at = cell;
            cell.Entered?.Invoke();
        }

        /// <summary>Draws a cell again, as its value changed.</summary>
        internal void Redraw(Cell cell)
        {
            if (!IsHandleCreated)
                return;
            // what it is now can bring others, or change what they are, which they don't say
            if (Shape() != _shape)
                LayOut();
            else
                Invalidate();
        }

        // what is on it dims with it, as it, or what it is in, is turned off
        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            Invalidate();
        }

        /// <summary>Draws the live values that have changed. For the page's timer.</summary>
        public void RefreshLive()
        {
            if (Shape() != _shape)
                LayOut();
            foreach (var place in _places)
            {
                if (!place.Cell.Live)
                    continue;
                // and whether it can be used, as a button that waits for a reading
                var now = place.Cell.Shows + (place.Cell.Enabled ? "" : "\0");
                if (_shown.TryGetValue(place.Cell, out var was) && was == now)
                    continue;
                _shown[place.Cell] = now;
                Invalidate(place.At);
            }
        }

        /// <summary>Reads its parameters again, as the page opens: they can have changed elsewhere.</summary>
        public void ReadParams()
        {
            foreach (var cell in AllCells)
                cell.Read?.Invoke();
            LayOut();
        }

        #region Typing

        private void BeginEdit(Cell cell, string with = null)
        {
            EndEdit(true);
            if (_edit == null)
            {
                _edit = new TextBox {BorderStyle = BorderStyle.None, Font = Look.Text, TabStop = false, Visible = false};
                _edit.KeyDown += EditKeyDown;
                _edit.LostFocus += (s, e) => EndEdit(true);
                Controls.Add(_edit);
            }

            _editing = _at = cell;
            _edit.TextAlign = cell.EditOnRight ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            _edit.UseSystemPasswordChar = cell is TextCell text && text.Secret;
            _edit.BackColor = Boxed ? Look.FieldOn(BackOf(Find(cell))) : Look.Blend(Look.Page, Look.Ink, 0.1);
            _edit.ForeColor = Look.Ink;
            PlaceEdit();
            _edit.Text = with ?? cell.EditText;
            if (with == null)
                _edit.SelectAll();
            else
                _edit.SelectionStart = with.Length;
            _edit.Visible = true;
            _edit.Focus();
            Invalidate();
        }

        private void PlaceEdit()
        {
            var r = Find(_editing).At;
            var room = _editing is NumberCell number ? number.EditRoom(r)
                : _editing is ChoiceCell ? new Rectangle(r.X + Look.CellPad, r.Y, r.Width - Look.CellPad - Look.ArrowRoom, r.Height)
                : Rectangle.Inflate(r, -Look.CellPad, 0);
            _edit.Bounds = new Rectangle(room.X, room.Y + (room.Height - _edit.PreferredHeight) / 2 + (Boxed ? 0 : -1), Math.Max(10, room.Width),
                _edit.PreferredHeight);
        }

        // the number an arrow has stepped, while it is typed in
        private void ShowEdited()
        {
            if (_editing == null)
                return;
            _edit.Text = _editing.EditText;
            _edit.SelectAll();
        }

        private void EndEdit(bool keep)
        {
            var cell = _editing;
            if (cell == null)
                return;

            _editing = null;
            bool focused = _edit.Focused;
            if (keep)
                cell.Commit(_edit.Text);
            _edit.Visible = false;
            if (focused)
                Focus();
            Invalidate();
        }

        private void EditKeyDown(object sender, KeyEventArgs e)
        {
            switch (e.KeyCode)
            {
                case Keys.Enter:
                    EndEdit(true);
                    break;
                case Keys.Escape:
                    EndEdit(false);
                    break;
                case Keys.Up:
                case Keys.Down:
                    if (!(_editing is NumberCell))
                        return;
                    // from what is typed
                    _editing.Commit(_edit.Text);
                    _editing.Step(e.KeyCode == Keys.Up ? 1 : -1, false);
                    ShowEdited();
                    break;
                default:
                    return;
            }

            e.Handled = e.SuppressKeyPress = true;
        }

        #endregion

        #region Mouse

        private Cell CellAt(Point point)
        {
            return Reaches(point) ? _places.LastOrDefault(a => a.At.Contains(point)).Cell : null;
        }

        /// <summary>Whether what is at a point can be seen there: a table's heading stays over its rows.</summary>
        protected virtual bool Reaches(Point point) => true;

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            _mouse = e.Location;
            if (_dragging)
            {
                _pressed.Drag(Find(_pressed).At, e.Location);
                return;
            }

            var hover = CellAt(e.Location);
            int row = Reaches(e.Location) ? RowAt(e.Y) : -1;
            bool usable = hover != null && hover.CanUse;
            Cursor = usable ? hover.CursorAt(Find(hover).At, e.Location) : Cursors.Default;
            var (tip, tipAt) = hover == null ? TipAt(e.Location) : (hover.Tip, Find(hover).At);
            _tip.Set(tip, tipAt);

            // the arrows beside a number light up as the pointer goes over them
            if (hover == _hover && row == HoverRow && !(hover is NumberCell))
                return;
            _hover = hover;
            HoverRow = row;
            Invalidate();
        }

        /// <summary>The tooltip of what isn't a cell, such as a row's name, and where that is.</summary>
        protected virtual (string Text, Rectangle At) TipAt(Point at) => (null, Rectangle.Empty);

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _tip.Hide();
            _hover = null;
            HoverRow = -1;
            _mouse = new Point(-1, -1);
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            _tip.Hide();
            // what is typed is taken as it is left
            Focus();
            EndEdit(true);
            if (e.Button != MouseButtons.Left)
                return;

            var cell = CellAt(e.Location);
            _currentRow = Reaches(e.Location) ? RowAt(e.Y) : -1;
            _at = cell;
            Invalidate();
            if (cell == null || !cell.CanUse)
            {
                _at = null;
                return;
            }

            MoveTo(cell);
            _pressed = cell;
            if (cell.Press(Find(cell).At, e.Location))
            {
                _dragging = true;
                if (cell is NumberCell)
                {
                    _repeat.Interval = 400;
                    _repeat.Start();
                }
            }
            else if (cell.EditText != null && !(cell is ChoiceCell && e.X > Find(cell).At.Right - Look.ArrowRoom))
            {
                BeginEdit(cell);
                _pressed = null;
            }
            else if (cell is ChoiceCell || cell is BitsCell)
            {
                // a list opens as it is pressed
                _pressed = null;
                cell.Activate(Find(cell).At);
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            var cell = _pressed;
            bool dragged = _dragging;
            _pressed = null;
            _dragging = false;
            _repeat.Stop();
            if (cell != null && !dragged && CellAt(e.Location) == cell && cell.CanUse)
                cell.Activate(Find(cell).At);
            if (e.Button == MouseButtons.Right)
                OpenMenu(CellAt(e.Location)?.Control, e.Location);
            Invalidate();
        }

        // the menu of a cell's control, opened as that one's: what it does can go by it (SourceControl)
        private void OpenMenu(Control control, Point at)
        {
            var menu = control?.ContextMenuStrip;
            if (menu == null)
                return;
            ThemedMenuRenderer.Apply(menu);
            menu.Show(control, control.PointToClient(PointToScreen(at)));
        }

        #endregion

        #region Keys

        protected override bool IsInputKey(Keys keyData)
        {
            var key = keyData & Keys.KeyCode;
            return key == Keys.Up || key == Keys.Down || key == Keys.Left || key == Keys.Right || base.IsInputKey(keyData);
        }

        // Tab through the cells that can be used, and on to the next control after the last
        protected override bool ProcessDialogKey(Keys keyData)
        {
            if ((keyData & Keys.KeyCode) != Keys.Tab || (keyData & (Keys.Control | Keys.Alt)) != 0)
                return base.ProcessDialogKey(keyData);

            bool typing = _editing != null;
            EndEdit(true);
            var usable = _places.Where(a => a.Cell.CanUse).Select(a => a.Cell).ToList();
            bool back = (keyData & Keys.Shift) != 0;
            int index = _at == null ? back ? usable.Count - 1 : 0 : usable.IndexOf(_at) + (back ? -1 : 1);
            if (index < 0 || index >= usable.Count)
            {
                _at = null;
                Invalidate();
                return base.ProcessDialogKey(keyData);
            }

            MoveTo(usable[index]);
            if (typing && _at.EditText != null && !(_at is ChoiceCell))
                BeginEdit(_at);
            ScrollTo(Find(_at).At);
            Invalidate();
            return true;
        }

        // Tab comes to its first cell from the control before it, and Shift and Tab to its last from the one after
        protected override void Select(bool directed, bool forward)
        {
            base.Select(directed, forward);
            var usable = _places.Where(a => a.Cell.CanUse).ToList();
            if (!directed || usable.Count == 0)
                return;

            MoveTo((forward ? usable.First() : usable.Last()).Cell);
            ScrollTo(Find(_at).At);
            Invalidate();
        }

        /// <summary>Scrolls what it is on, where a cell the keyboard has got to is out of view.</summary>
        protected virtual void ScrollTo(Rectangle at)
        {
            for (var parent = Parent; parent != null; parent = parent.Parent)
            {
                if (!(parent is ScrollableControl host) || !host.AutoScroll)
                    continue;

                var r = host.RectangleToClient(RectangleToScreen(at));
                int over = r.Top - 40, under = r.Bottom + 12 - host.ClientSize.Height;
                if (over < 0 || under > 0)
                    host.AutoScrollPosition = new Point(-host.AutoScrollPosition.X, -host.AutoScrollPosition.Y + (over < 0 ? over : under));
                return;
            }
        }

        // whether the key was down already: one held presses a cell once, where the arrow keys step on
        private bool _held;

        protected override void WndProc(ref Message m)
        {
            const int WM_KEYDOWN = 0x0100;
            if (m.Msg == WM_KEYDOWN)
                _held = (m.LParam.ToInt64() & (1 << 30)) != 0;
            base.WndProc(ref m);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (_at == null || !_at.CanUse)
                return;

            switch (e.KeyCode)
            {
                case Keys.Up:
                case Keys.Down:
                    e.Handled = _at.Step(e.KeyCode == Keys.Up ? 1 : -1, false);
                    break;
                case Keys.Right:
                case Keys.Left:
                    e.Handled = _at.Step(e.KeyCode == Keys.Right ? 1 : -1, true);
                    break;
                case Keys.F4:
                case Keys.Space:
                case Keys.Enter:
                case Keys.C when e.Control && _at is ValueCell:
                    e.Handled = e.SuppressKeyPress = true;
                    if (_held)
                        break;
                    if (_at.EditText != null && !(_at is ChoiceCell))
                        BeginEdit(_at);
                    else
                        _at.Activate(Find(_at).At);
                    break;
                default:
                    return;
            }

            Invalidate();
        }

        // typing starts with the first character
        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            base.OnKeyPress(e);
            if (_at == null || !_at.CanUse || _at.EditText == null || char.IsControl(e.KeyChar) ||
                _at is NumberCell && !char.IsDigit(e.KeyChar) && e.KeyChar != '-' && e.KeyChar != '.' && e.KeyChar != ',')
                return;

            BeginEdit(_at, e.KeyChar.ToString());
            e.Handled = true;
        }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            Invalidate();
        }

        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            _repeat.Stop();
            Invalidate();
        }

        #endregion

        protected void PaintCells(Graphics g, Rectangle clip)
        {
            foreach (var place in _places)
            {
                if (!place.At.IntersectsWith(clip))
                    continue;

                var cell = place.Cell;
                bool hover = cell == _hover && cell.CanUse;
                cell.Paint(g, place.At, new CellLook
                {
                    Back = BackOf(place), Boxed = Boxed, Hover = hover, Editing = cell == _editing,
                    Pressed = cell == _pressed && hover, Focused = cell == _at && Focused && cell.CanUse && ShowsRing(cell),
                    RowLit = place.Row >= 0 && (place.Row == HoverRow || place.Row == CurrentRow), Mouse = _mouse
                });
            }
        }

        // a button that was clicked needs no ring; one the keyboard got to does
        private bool ShowsRing(Cell cell)
        {
            return ShowFocusCues || !(cell is ButtonCell || cell is TickCell || cell is SliderCell || cell is ValueCell);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _repeat.Dispose();
                _tip.Dispose();
                foreach (var cell in AllCells.ToList())
                    cell.Control?.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
