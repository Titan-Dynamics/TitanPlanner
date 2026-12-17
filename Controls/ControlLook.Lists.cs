#if !LIB
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    // Sliders, and the plain lists and those with ticks. Windows asks for each to be drawn as it goes, and is told it is done.
    public static partial class ControlLook
    {
        // what a window's parent is asked, as Windows Forms passes it back to the control
        private const int WM_REFLECT = 0x2000, WM_DRAWITEM = 0x002B, WM_NOTIFY = 0x004E;

        /// <summary>A slider, its thumb where Windows has its own for the mouse.</summary>
        private sealed class TrackWindow : LookWindow
        {
            private const int NM_CUSTOMDRAW = -12, CDDS_PREPAINT = 1, CDRF_SKIPDEFAULT = 4, TBM_SETRANGEMAX = 0x0400 + 8,
                TBM_GETTHUMBRECT = 0x0400 + 25, TBM_GETCHANNELRECT = 0x0400 + 26;

            private readonly TrackBar _track;
            private bool _hover;

            public TrackWindow(TrackBar track)
            {
                _track = track;
                track.HandleCreated += (s, e) => AssignHandle(track.Handle);
                track.MouseEnter += (s, e) => SetHover(true);
                track.MouseLeave += (s, e) => SetHover(false);
                if (!track.IsHandleCreated)
                    return;
                AssignHandle(track.Handle);
                Redraw();
            }

            private void SetHover(bool hover)
            {
                _hover = hover;
                Redraw();
            }

            // it keeps a picture of itself, which it makes again as it is told its range
            protected override void Redraw()
            {
                if (Handle != IntPtr.Zero)
                    SendMessage(Handle, TBM_SETRANGEMAX, (IntPtr) 1, (IntPtr) _track.Maximum);
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == WM_REFLECT + WM_NOTIFY)
                {
                    var asked = (NMCUSTOMDRAW) Marshal.PtrToStructure(m.LParam, typeof(NMCUSTOMDRAW));
                    if (asked.hdr.code == NM_CUSTOMDRAW && asked.dwDrawStage == CDDS_PREPAINT)
                    {
                        WindowPaint.Buffered(asked.hdc, _track.ClientRectangle, Paint);
                        m.Result = (IntPtr) CDRF_SKIPDEFAULT;
                        return;
                    }
                }

                base.WndProc(ref m);
            }

            private void Paint(Graphics g)
            {
                bool upright = _track.Orientation == Orientation.Vertical;
                var back = _track.BackColor.A == 255 ? _track.BackColor : Look.Behind(_track);
                g.Clear(back);

                RECT thumb = new RECT(), channel = new RECT();
                SendMessage(Handle, TBM_GETTHUMBRECT, IntPtr.Zero, ref thumb);
                // as if it were lying down, whichever way it is
                SendMessage(Handle, TBM_GETCHANNELRECT, IntPtr.Zero, ref channel);

                // the thumb's middle goes from half of it inside one end of the channel to half of it inside the other
                double half = (upright ? thumb.Bottom - thumb.Top : thumb.Right - thumb.Left) / 2.0;
                double start = channel.Left + half, length = Math.Max(1, channel.Right - channel.Left - half * 2);
                double at = ((upright ? thumb.Top : thumb.Left) + half - start) / length;
                int from = (int) Math.Round(start), run = (int) Math.Round(length);

                int steps = Math.Max(1, _track.Maximum - _track.Minimum) / Math.Max(1, _track.TickFrequency);
                int ticks = _track.TickStyle == TickStyle.None || steps == 0 || run / steps < 6 ? 0 : steps + 1;
                // where the thumb goes across, which isn't the middle of one with room for ticks on one side
                int middle = upright ? (thumb.Left + thumb.Right) / 2 : (thumb.Top + thumb.Bottom) / 2;
                const int pad = Look.CellPad + 6;
                var r = upright ? new Rectangle(middle - 12, from - pad, 24, run + pad * 2)
                    : new Rectangle(from - pad, middle - 12, run + pad * 2, 24);
                Look.DrawSlider(g, r, upright ? 1 - at : at, back, _hover || _track.Focused, _track.Enabled, ticks: ticks, upright: upright);
            }
        }

        /// <summary>A list's rows, as a drop-down list's (<see cref="DropList"/>), with a check list's ticks.</summary>
        private sealed class ListWindow : LookWindow
        {
            private const int ODS_SELECTED = 1;
            private const int Pad = 6, TickRoom = 20, Bar = 3;

            private readonly ListBox _list;
            private readonly CheckedListBox _checks;
            private int _hover = -1;

            public ListWindow(ListBox list)
            {
                _list = list;
                _checks = list as CheckedListBox;
                if (_checks == null && list.DrawMode == DrawMode.Normal)
                {
                    // rows of the height Windows has them, which it asks for to be drawn from now on
                    list.ItemHeight = LineOf(list.Font);
                    list.DrawMode = DrawMode.OwnerDrawFixed;
                    list.FontChanged += (s, e) => list.ItemHeight = LineOf(list.Font);
                }

                list.HandleCreated += (s, e) => AssignHandle(list.Handle);
                list.MouseMove += (s, e) => SetHover(list.IndexFromPoint(e.Location));
                list.MouseLeave += (s, e) => SetHover(-1);
                if (!list.IsHandleCreated)
                    return;
                AssignHandle(list.Handle);
                list.Invalidate();
            }

            protected override void Redraw()
            {
                _list.Invalidate();
            }

            private void SetHover(int row)
            {
                if (row == _hover)
                    return;
                foreach (int changed in new[] {_hover, row})
                {
                    if (changed >= 0 && changed < _list.Items.Count)
                        _list.Invalidate(_list.GetItemRectangle(changed));
                }

                _hover = row;
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg != WM_REFLECT + WM_DRAWITEM || IsHandled(_list, DrawItemKey))
                {
                    base.WndProc(ref m);
                    return;
                }

                var asked = (DRAWITEMSTRUCT) Marshal.PtrToStructure(m.LParam, typeof(DRAWITEMSTRUCT));
                int row = asked.itemID;
                if (row >= 0 && row < _list.Items.Count)
                {
                    var r = Rectangle.FromLTRB(asked.rcItem.Left, asked.rcItem.Top, asked.rcItem.Right, asked.rcItem.Bottom);
                    using (var g = Graphics.FromHdc(asked.hDC))
                        PaintRow(g, r, row, (asked.itemState & ODS_SELECTED) != 0);
                }

                m.Result = (IntPtr) 1;
            }

            private void PaintRow(Graphics g, Rectangle r, int row, bool current)
            {
                bool enabled = _list.Enabled;
                var back = Look.Row(_list.BackColor, enabled && row == _hover, enabled && current);
                using (var fill = new SolidBrush(back))
                    g.FillRectangle(fill, r);
                if (current)
                {
                    using (var bar = new SolidBrush(enabled ? Look.Accent : Look.Off(back)))
                        g.FillRectangle(bar, r.X, r.Y, Bar, r.Height);
                }

                int left = r.X + Pad;
                if (_checks != null)
                {
                    PaintTick(g, left + 6, r.Y + r.Height / 2f, Math.Min(1, (r.Height - 2) / 16f), row, back, enabled);
                    left += TickRoom;
                }

                TextRenderer.DrawText(g, _list.GetItemText(_list.Items[row]), _list.Font,
                    Rectangle.FromLTRB(left, r.Y, Math.Max(left, r.Right), r.Bottom), enabled ? _list.ForeColor : Look.Off(back),
                    Look.OneLine | TextFormatFlags.ExpandTabs);
            }

            // smaller where the rows are too low for it
            private void PaintTick(Graphics g, float x, float y, float size, int row, Color back, bool enabled)
            {
                var state = _checks.GetItemCheckState(row);
                var was = g.Save();
                g.TranslateTransform(x, y);
                g.ScaleTransform(size, size);
                Look.DrawTick(g, new Rectangle(-7, -7, 14, 14), state == CheckState.Indeterminate ? (bool?) null : state == CheckState.Checked,
                    back, enabled);
                g.Restore(was);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left, Top, Right, Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NMHDR
        {
            public IntPtr hwndFrom;
            public IntPtr idFrom;
            public int code;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NMCUSTOMDRAW
        {
            public NMHDR hdr;
            public int dwDrawStage;
            public IntPtr hdc;
            public RECT rc;
            public IntPtr dwItemSpec;
            public int uItemState;
            public IntPtr lItemlParam;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DRAWITEMSTRUCT
        {
            public int CtlType, CtlID, itemID, itemAction, itemState;
            public IntPtr hwndItem;
            public IntPtr hDC;
            public RECT rcItem;
            public IntPtr itemData;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, ref RECT lParam);
    }
}
#endif
