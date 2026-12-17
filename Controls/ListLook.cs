using System;
using System.Drawing;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// Has a list of details drawn as the app's tables are in place of Windows' look of it: a heading bar, thin lines between
    /// the rows and none between the columns, the row under the pointer a little lighter, and the ones picked tinted in the
    /// accent with a bar at their start. It stays the list it was: its items' pictures, tick boxes, colors and fonts, its
    /// columns' widths and order, typing in its names, what is dropped on it, its keys and its events. The theme pass gives it
    /// to every plain list of details (<see cref="Utilities.ThemeManager.ApplyThemeTo(Control)"/>); a page with more to show in
    /// one asks for it (<see cref="Apply"/>) and says what.
    /// </summary>
    public sealed class ListLook
    {
        private static readonly ConditionalWeakTable<ListView, ListLook> All = new ConditionalWeakTable<ListView, ListLook>();

        private readonly ListView _list;
        private ColumnHeader _wide;
        private (ColumnHeader Column, bool Down)? _order;
        private int _hover = -1;
        private bool _fitting;

        /// <summary>Gives it to a list, once however often it is asked, and has it.</summary>
        public static ListLook Apply(ListView list)
        {
            return All.GetValue(list, a => new ListLook(a));
        }

        /// <summary>What to say in place of the rows while there are none.</summary>
        public Func<string> EmptyText { get; set; }

        /// <summary>Draws an item's picture, in the place of the one in the list's image list, on a color.</summary>
        public Action<Graphics, ListViewItem, Rectangle, Color> DrawPicture { get; set; }

        /// <summary>The column that has the width the others leave, or null for none.</summary>
        public ColumnHeader Wide
        {
            get { return _wide; }
            set
            {
                _wide = value;
                Fit();
            }
        }

        /// <summary>The column the rows are in the order of, and whether from its most to its least: its heading has an arrow.</summary>
        public (ColumnHeader Column, bool Down)? Order
        {
            get { return _order; }
            set
            {
                _order = value;
#if !LIB
                _header?.Invalidate();
#endif
            }
        }

        private ListLook(ListView list)
        {
            _list = list;
            list.ClientSizeChanged += (s, e) => Fit();
            list.ColumnWidthChanged += (s, e) => Fit();
#if !LIB
            if (NativeLook.IsWindows)
                TakeOver();
#endif
        }

        private void Fit()
        {
            if (_fitting || _wide == null || _wide.ListView != _list || _list.View != View.Details || !_list.IsHandleCreated)
                return;

            _fitting = true;
            try
            {
                int others = _list.Columns.Cast<ColumnHeader>().Where(a => a != _wide).Sum(a => a.Width);
                int wide = Math.Max(100, _list.ClientSize.Width - others);
                if (_wide.Width != wide)
                    _wide.Width = wide;
            }
            finally
            {
                _fitting = false;
            }
        }

#if !LIB
        private Header _header;

        private void TakeOver()
        {
            _header = new Header(this);
            new Window(this);

            // after that, as it has the heights worked out again
            _list.Font = Look.Text;
            _list.BorderStyle = BorderStyle.None;
            _list.GridLines = false;
            _list.FullRowSelect = true;
            _list.HideSelection = false;

            _list.MouseMove += (s, e) => SetHover(_list.GetItemAt(e.X, e.Y)?.Index ?? -1);
            _list.MouseLeave += (s, e) => SetHover(-1);
            // as far as it is tinted, which is farther than its columns go
            _list.ItemSelectionChanged += (s, e) => InvalidateRow(e.ItemIndex);
        }

        #region Drawing

        private static TextFormatFlags SideOf(ColumnHeader column)
        {
            // Windows has the first one's always on the left
            return column.Index == 0 || column.TextAlign == HorizontalAlignment.Left ? TextFormatFlags.Left
                : column.TextAlign == HorizontalAlignment.Right ? TextFormatFlags.Right : TextFormatFlags.HorizontalCenter;
        }

        private void DrawRow(Graphics g, ListViewItem item)
        {
            var r = item.Bounds;
            r = new Rectangle(0, r.Y, _list.ClientSize.Width, r.Height);
            var back = Look.FillRow(g, r, item.BackColor, item.Index == _hover, item.Selected);
            using (var line = new Pen(Look.Line(_list.BackColor)))
                g.DrawLine(line, r.X, r.Bottom - 1, r.Right, r.Bottom - 1);

            // where the keys are, apart from what is picked
            if (item.Focused && !item.Selected && _list.Focused)
            {
                using (var ring = new Pen(Look.Blend(back, Look.Accent, 0.6)))
                    g.DrawRectangle(ring, r.X, r.Y, r.Width - 1, r.Height - 2);
            }

            var picture = item.GetBounds(ItemBoundsPortion.Icon);
            if (_list.CheckBoxes)
            {
                int ticks = SystemInformation.SmallIconSize.Width;
                Look.DrawTick(g, new Rectangle(picture.X - ticks, r.Y, ticks, r.Height), item.Checked, back, _list.Enabled);
            }

            if (_list.SmallImageList != null)
            {
                if (DrawPicture != null)
                    DrawPicture(g, item, picture, back);
                else
                    Look.DrawImage(g, picture, _list.SmallImageList, string.IsNullOrEmpty(item.ImageKey) ? item.ImageIndex
                        : _list.SmallImageList.Images.IndexOfKey(item.ImageKey));
            }

            var name = item.GetBounds(ItemBoundsPortion.Label);
            int x = Math.Max(name.X + NamePad, item.Bounds.X + Look.CellPad);
            Look.DrawText(g, item.Text, item.Font, InkOf(item.ForeColor, back),
                Rectangle.FromLTRB(x, r.Y, Math.Max(x, name.Right - Look.CellPad), r.Bottom), pad: 0);
            for (int i = 1; i < Math.Min(item.SubItems.Count, _list.Columns.Count); i++)
            {
                var cell = item.SubItems[i];
                bool own = !item.UseItemStyleForSubItems;
                Look.DrawText(g, cell.Text, own ? cell.Font : item.Font, InkOf(own ? cell.ForeColor : item.ForeColor, back),
                    new Rectangle(cell.Bounds.X, r.Y, cell.Bounds.Width, r.Height), SideOf(_list.Columns[i]));
            }
        }

        private Color InkOf(Color own, Color back)
        {
            return _list.Enabled ? own : Look.Off(back);
        }

        private void DrawHeadings(Graphics g)
        {
            Color back = Look.Surface, ink = Look.Blend(back, Look.Ink, 0.72);
            g.Clear(back);
            foreach (ColumnHeader column in _list.Columns)
            {
                var r = _header.BoundsOf(column.Index);
                bool ordered = _order?.Column == column;
                // one that can be pressed for the rows to be in its order
                if (_order != null && column.Index == _header.Hover)
                {
                    using (var lit = new SolidBrush(Look.Blend(back, Look.Ink, 0.07)))
                        g.FillRectangle(lit, r);
                }

                var side = SideOf(column);
                const int arrow = 14;
                if (ordered)
                {
                    int wide = Math.Min(Look.WidthOf(column.Text, Look.Strong), r.Width - Look.CellPad * 2 - arrow);
                    float x = side == TextFormatFlags.Right ? r.Right - Look.CellPad - wide - arrow / 2f
                        : side == TextFormatFlags.Left ? r.X + Look.CellPad + wide + arrow / 2f + 2
                        : r.X + (r.Width + wide + arrow) / 2f;
                    Look.DrawArrow(g, ink, x, r.Y + r.Height / 2f, _order.Value.Down ? Pointing.Down : Pointing.Up);
                    r = side == TextFormatFlags.Right ? Rectangle.FromLTRB(r.X + arrow, r.Y, r.Right, r.Bottom)
                        : new Rectangle(r.X, r.Y, r.Width - arrow, r.Height);
                }

                Look.DrawText(g, column.Text, Look.Strong, ordered ? Look.Ink : ink, r, side);
            }

            // where a heading being dragged would go
            if (_header.Mark < 0)
                return;
            var after = _list.Columns.Cast<ColumnHeader>().OrderBy(a => a.DisplayIndex).Skip(_header.Mark).FirstOrDefault();
            int at = after != null ? _header.BoundsOf(after.Index).X : _list.Columns.Cast<ColumnHeader>().Max(a => _header.BoundsOf(a.Index).Right);
            using (var mark = new SolidBrush(Look.Accent))
                g.FillRectangle(mark, Math.Max(0, at - 1), 0, 2, Look.HeaderHeight);
        }

        // under the last row, where Windows goes on with lines between the columns
        private void DrawRest(Graphics g)
        {
            int rows = _list.Items.Count, top = rows > 0 ? _list.GetItemRect(rows - 1).Bottom : 0;
            var r = Rectangle.FromLTRB(0, top, _list.ClientSize.Width, Math.Max(top, _list.ClientSize.Height));
            using (var fill = new SolidBrush(_list.BackColor))
                g.FillRectangle(fill, r);

            var text = rows > 0 ? null : EmptyText?.Invoke();
            if (string.IsNullOrEmpty(text))
                return;

            r = Rectangle.FromLTRB(r.X + 24, r.Y + Look.HeaderHeight, r.Right - 24, r.Bottom);
            const TextFormatFlags flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix;
            int high = TextRenderer.MeasureText(g, text, Look.Text, r.Size, flags).Height;
            TextRenderer.DrawText(g, text, Look.Text, new Rectangle(r.X, r.Y + Math.Max(0, (r.Height - high) / 2), r.Width, high),
                Look.Dim(_list.BackColor), flags);
        }

        #endregion

        #region The row under the pointer

        private void SetHover(int row)
        {
            if (row == _hover)
                return;

            int before = _hover;
            _hover = row;
            InvalidateRow(before);
            InvalidateRow(row);
        }

        private void InvalidateRow(int row)
        {
            if (row < 0 || row >= _list.Items.Count || _list.View != View.Details)
                return;

            var r = _list.GetItemRect(row);
            _list.Invalidate(new Rectangle(0, r.Y, _list.ClientSize.Width, r.Height));
        }

        #endregion

        // from where Windows has a name's box to its text, and round a picture for it to be a cell's space from the side
        private const int NamePad = 2, PicturePad = 8;

        /// <summary>
        /// The list's window. Its rows are drawn as Windows asks for them, where DrawItem would leave the light it has on the
        /// ones picked to go over them.
        /// </summary>
        private sealed class Window : NativeWindow
        {
            private const int WM_NOTIFY = 0x004E, WM_REFLECTED_NOTIFY = 0x2000 + WM_NOTIFY, HDN_BEGINDRAG = -310, HDN_ENDDRAG = -311,
                NM_CUSTOMDRAW = -12, CDDS_PREPAINT = 0x1, CDDS_ITEMPREPAINT = 0x10001, CDRF_SKIPDEFAULT = 0x4, CDRF_NOTIFYITEMDRAW = 0x20;

            private const int LVM_SETIMAGELIST = 0x1003, LVM_GETHEADER = 0x101F, LVM_SETEXTENDEDLISTVIEWSTYLE = 0x1036,
                LVSIL_SMALL = 1, LVS_EX_DOUBLEBUFFER = 0x00010000;

            private readonly ListLook _look;
            private readonly ListView _list;
            private ImageList _room;

            public Window(ListLook look)
            {
                _look = look;
                _list = look._list;
                _list.HandleCreated += (s, e) => Attach();
                _list.Disposed += (s, e) => _room?.Dispose();
                if (_list.IsHandleCreated)
                    Attach();
            }

            private void Attach()
            {
                AssignHandle(_list.Handle);
                // by way of WndProc, which has them as they are to be
                NativeLook.SendMessage(Handle, LVM_SETEXTENDEDLISTVIEWSTYLE, IntPtr.Zero, IntPtr.Zero);
                NativeLook.SendMessage(Handle, LVM_SETIMAGELIST, (IntPtr) LVSIL_SMALL, IntPtr.Zero);
                _look._header.Attach(NativeLook.SendMessage(Handle, LVM_GETHEADER, IntPtr.Zero, IntPtr.Zero));
                _look.Fit();
            }

            // a blank picture as high as a row, which is how Windows has its rows' height, and as wide as the list's pictures
            // and the space round them. The list's own stay its own, to draw from
            private IntPtr Room()
            {
                var pictures = _list.SmallImageList;
                int wide = pictures == null || pictures.Images.Count == 0 ? 1 : pictures.ImageSize.Width + PicturePad;
                if (_room == null || _room.ImageSize.Width != wide)
                {
                    _room?.Dispose();
                    _room = new ImageList {ImageSize = new Size(wide, Look.RowHeight - 1)};
                }

                return _room.Handle;
            }

            private static int CodeOf(Message m)
            {
                return ((NMHDR) Marshal.PtrToStructure(m.LParam, typeof(NMHDR))).code;
            }

            // Windows on its way through drawing the list: whether it is for the look, with the answer in the message
            private bool Draw(ref Message m)
            {
                if (CodeOf(m) != NM_CUSTOMDRAW || _list.View != View.Details)
                    return false;

                var asked = (NMCUSTOMDRAW) Marshal.PtrToStructure(m.LParam, typeof(NMCUSTOMDRAW));
                switch (asked.dwDrawStage)
                {
                    case CDDS_PREPAINT:
                        using (var g = Graphics.FromHdc(asked.hdc))
                            _look.DrawRest(g);
                        m.Result = (IntPtr) CDRF_NOTIFYITEMDRAW;
                        return true;
                    case CDDS_ITEMPREPAINT:
                        int row = (int) asked.dwItemSpec;
                        if (row >= 0 && row < _list.Items.Count)
                        {
                            using (var g = Graphics.FromHdc(asked.hdc))
                                _look.DrawRow(g, _list.Items[row]);
                        }

                        m.Result = (IntPtr) CDRF_SKIPDEFAULT;
                        return true;
                    default:
                        return false;
                }
            }

            protected override void WndProc(ref Message m)
            {
                switch (m.Msg)
                {
                    case WM_REFLECTED_NOTIFY when Draw(ref m):
                        return;
                    // from its headings, as one is dragged to another place
                    case WM_NOTIFY:
                        int code = CodeOf(m);
                        base.WndProc(ref m);
                        if (code == HDN_BEGINDRAG || code == HDN_ENDDRAG)
                            _look._header.SetMoving(code == HDN_BEGINDRAG && m.Result == IntPtr.Zero);
                        return;
                    case LVM_SETIMAGELIST when (int) m.WParam == LVSIL_SMALL && _list.View == View.Details:
                        m.LParam = Room();
                        break;
                    case LVM_SETEXTENDEDLISTVIEWSTYLE:
                        // the list buffers itself, as its rows are drawn one by one
                        m.WParam = (IntPtr) ((long) m.WParam | LVS_EX_DOUBLEBUFFER);
                        m.LParam = (IntPtr) ((long) m.LParam | LVS_EX_DOUBLEBUFFER);
                        break;
                    case NativeLook.WM_NCPAINT:
                        base.WndProc(ref m);
                        NativeLook.PaintCorner(Handle, _list.BackColor);
                        return;
                    case NativeLook.WM_CTLCOLOREDIT:
                        NativeLook.ColorEditor(ref m);
                        return;
                    // another row comes under the pointer as they move
                    case NativeLook.WM_VSCROLL:
                    case NativeLook.WM_MOUSEWHEEL:
                        base.WndProc(ref m);
                        var at = _list.PointToClient(Control.MousePosition);
                        _look.SetHover(_list.ClientRectangle.Contains(at) ? _list.GetItemAt(at.X, at.Y)?.Index ?? -1 : -1);
                        return;
                }

                base.WndProc(ref m);
            }

            [StructLayout(LayoutKind.Sequential)]
            private struct NMHDR
            {
                public IntPtr hwndFrom, idFrom;
                public int code;
            }

            [StructLayout(LayoutKind.Sequential)]
            private struct NMCUSTOMDRAW
            {
                public NMHDR hdr;
                public int dwDrawStage;
                public IntPtr hdc;
                public NativeLook.RECT rc;
                public IntPtr dwItemSpec;
            }
        }

        /// <summary>The window of the list's headings, which is drawn whole: Windows would leave the rest of the bar light.</summary>
        private sealed class Header : NativeWindow
        {
            private const int HDM_LAYOUT = 0x1205, HDM_GETITEMRECT = 0x1207, HDM_SETHOTDIVIDER = 0x1213;

            private readonly ListLook _look;
            private bool _moving;

            public Header(ListLook look)
            {
                _look = look;
            }

            /// <summary>The column whose heading is under the pointer, or -1.</summary>
            public int Hover { get; private set; } = -1;

            /// <summary>The place in the columns' order that one being dragged would go to, or -1.</summary>
            public int Mark { get; private set; } = -1;

            public void Attach(IntPtr window)
            {
                if (window != IntPtr.Zero)
                    AssignHandle(window);
            }

            public Rectangle BoundsOf(int column)
            {
                var r = new NativeLook.RECT();
                NativeLook.SendMessage(Handle, HDM_GETITEMRECT, (IntPtr) column, ref r);
                return Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
            }

            public void Invalidate()
            {
                if (Handle != IntPtr.Zero)
                    InvalidateRect(Handle, IntPtr.Zero, false);
            }

            private void SetHover(int column)
            {
                if (column == Hover)
                    return;
                Hover = column;
                Invalidate();
            }

            public void SetMoving(bool moving)
            {
                _moving = moving;
                Mark = -1;
                Invalidate();
            }

            protected override void WndProc(ref Message m)
            {
                switch (m.Msg)
                {
                    case NativeLook.WM_ERASEBKGND:
                        m.Result = (IntPtr) 1;
                        return;
                    case NativeLook.WM_PAINT:
                        NativeLook.GetClientRect(Handle, out var r);
                        NativeLook.Paint(Handle, new Size(r.Right, r.Bottom), _look.DrawHeadings);
                        return;
                    case HDM_LAYOUT:
                        base.WndProc(ref m);
                        // as high as the tables' heading bars, with the rows from under it
                        var layout = (HDLAYOUT) Marshal.PtrToStructure(m.LParam, typeof(HDLAYOUT));
                        var rows = (NativeLook.RECT) Marshal.PtrToStructure(layout.prc, typeof(NativeLook.RECT));
                        var at = (WINDOWPOS) Marshal.PtrToStructure(layout.pwpos, typeof(WINDOWPOS));
                        rows.Top += Look.HeaderHeight - at.cy;
                        at.cy = Look.HeaderHeight;
                        Marshal.StructureToPtr(rows, layout.prc, false);
                        Marshal.StructureToPtr(at, layout.pwpos, false);
                        return;
                    case NativeLook.WM_MOUSEMOVE:
                        base.WndProc(ref m);
                        if (_moving)
                        {
                            Mark = (int) NativeLook.SendMessage(Handle, HDM_SETHOTDIVIDER, (IntPtr) 1, m.LParam);
                            Invalidate();
                        }

                        var pointer = NativeLook.PointOf(m);
                        SetHover(_look._list.Columns.Cast<ColumnHeader>().FirstOrDefault(a => BoundsOf(a.Index).Contains(pointer))?.Index ?? -1);
                        return;
                    case NativeLook.WM_MOUSELEAVE:
                        base.WndProc(ref m);
                        SetHover(-1);
                        return;
                }

                base.WndProc(ref m);
            }

            [StructLayout(LayoutKind.Sequential)]
            private struct HDLAYOUT
            {
                public IntPtr prc, pwpos;
            }

            [StructLayout(LayoutKind.Sequential)]
            private struct WINDOWPOS
            {
                public IntPtr hwnd, hwndInsertAfter;
                public int x, y, cx, cy, flags;
            }

            [DllImport("user32.dll")]
            private static extern bool InvalidateRect(IntPtr hWnd, IntPtr lpRect, bool bErase);
        }
#endif
    }
}
