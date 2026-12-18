using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// A SplitContainer's splitter as a slim themed bar with a grip in the middle, lighter under the mouse and in the
    /// accent color while dragged, that moves live: the panels follow the mouse, in place of WinForms' gray XOR line
    /// that moves them on release. <see cref="Apply"/> once per split. It stays a SplitContainer, so the theme still
    /// reaches its panels, and SplitterDistance, the panels' minimum sizes and collapsing work as before; SplitterMoved
    /// is raised at each step of a drag.
    /// </summary>
    public sealed class SplitterBar
    {
        /// <summary>The bar's width, all of which can be grabbed.</summary>
        public const int BarWidth = 6;

        // the grip's length along the bar and its thickness across it
        private const int GripLength = 32;
        private const int GripThickness = 2;

        // the splits already styled, so applying one twice doesn't hook it twice
        private static readonly ConditionalWeakTable<SplitContainer, SplitterBar> Bars =
            new ConditionalWeakTable<SplitContainer, SplitterBar>();

        private readonly SplitContainer _split;
        private bool _hover;
        private bool _dragging;
        private bool _locked;
        // where along the bar it was grabbed, so that point stays under the mouse
        private int _grab;
        // whether the drag has moved the bar, and what to tell when one that has ends
        private bool _moved;
        private Action _dragEnded;
        // the farthest it can be dragged, as its owner has it now; null for as far as the panels' minimum sizes allow
        private Func<int> _most;

        /// <summary>Styles the splits' bars and moves them live as they are dragged. Nulls are skipped.</summary>
        public static void Apply(params SplitContainer[] splits)
        {
            if (splits == null)
                return;

            foreach (var split in splits)
            {
                if (split == null || split.IsDisposed || Bars.TryGetValue(split, out _))
                    continue;

                Bars.Add(split, new SplitterBar(split));
            }
        }

        /// <summary>
        /// Holds a styled split's bar where it is, or lets it move again: for a split something else sets, such as the
        /// HUD's at a fixed aspect ratio. Locked, the bar is hidden, as thin as a split allows (a pixel) with nothing
        /// drawn on it, so its panels have the room, and can't be grabbed.
        /// </summary>
        public static void SetLocked(SplitContainer split, bool locked)
        {
            SplitterBar bar;
            if (split == null || !Bars.TryGetValue(split, out bar) || bar._locked == locked)
                return;

            bar._locked = locked;
            if (locked)
            {
                if (bar._dragging)
                    bar.EndDrag();
                bar.SetHover(false);
            }

            try
            {
                split.SplitterWidth = locked ? 1 : BarWidth;
            }
            catch (ArgumentException)
            {
                // no room for it: left as it was
            }

            split.Invalidate();
        }

        /// <summary>
        /// Calls <paramref name="handler"/> when a drag of the split's bar that moved it ends: the place to keep where
        /// the user left it.
        /// </summary>
        public static void OnDragEnded(SplitContainer split, Action handler)
        {
            SplitterBar bar;
            if (split != null && Bars.TryGetValue(split, out bar))
                bar._dragEnded += handler;
        }

        /// <summary>
        /// The farthest a styled split's bar can be dragged (its first panel's largest size), asked as it is dragged, for a
        /// split whose owner keeps room for something that the panels' minimum sizes can't say; null for none.
        /// </summary>
        public static void SetMost(SplitContainer split, Func<int> most)
        {
            SplitterBar bar;
            if (split != null && Bars.TryGetValue(split, out bar))
                bar._most = most;
        }

        private SplitterBar(SplitContainer split)
        {
            _split = split;

            // its own drag is the XOR line; ours is below. Fixed, the keyboard can't move it either, so no tab stop
            split.IsSplitterFixed = true;
            split.TabStop = false;
            // the panels' borders drew a black line either side of the bar
            split.BorderStyle = BorderStyle.None;
            try
            {
                split.SplitterWidth = BarWidth;
            }
            catch (ArgumentException)
            {
                // no room for it: left as it was
            }

            DoubleBuffer(split);

            split.Paint += OnPaint;
            split.MouseDown += OnMouseDown;
            split.MouseMove += OnMouseMove;
            split.MouseUp += OnMouseUp;
            split.MouseLeave += OnMouseLeave;
            split.MouseCaptureChanged += OnMouseCaptureChanged;
            // drawn again where it moves to, and with its grip centered again when the split's size changes
            split.SplitterMoved += (sender, e) => InvalidateBar();
            split.Resize += (sender, e) => InvalidateBar();
            split.Layout += (sender, e) => InvalidateBar();
        }

        private bool Vertical => _split.Orientation == Orientation.Vertical;

        // the bar between the panels, in the split's coordinates; none while a panel is collapsed
        private Rectangle BarRectangle
        {
            get
            {
                if (_split.Panel1Collapsed || _split.Panel2Collapsed)
                    return Rectangle.Empty;

                var size = _split.ClientSize;
                return Vertical
                    ? new Rectangle(_split.SplitterDistance, 0, _split.SplitterWidth, size.Height)
                    : new Rectangle(0, _split.SplitterDistance, size.Width, _split.SplitterWidth);
            }
        }

        private int Along(Point point)
        {
            return Vertical ? point.X : point.Y;
        }

        private void OnMouseDown(object sender, MouseEventArgs e)
        {
            if (_locked || e.Button != MouseButtons.Left || !BarRectangle.Contains(e.Location))
                return;

            // hovered first, for its cursor, which the drag keeps
            SetHover(true);
            _dragging = true;
            _moved = false;
            _grab = Along(e.Location) - _split.SplitterDistance;
            _split.Capture = true;
            InvalidateBar();
        }

        private void OnMouseMove(object sender, MouseEventArgs e)
        {
            if (_dragging)
                MoveTo(Along(e.Location) - _grab);
            else
                SetHover(!_locked && BarRectangle.Contains(e.Location));
        }

        private void OnMouseUp(object sender, MouseEventArgs e)
        {
            if (!_dragging || e.Button != MouseButtons.Left)
                return;

            EndDrag();
            SetHover(!_locked && BarRectangle.Contains(e.Location));
        }

        private void OnMouseLeave(object sender, EventArgs e)
        {
            // a drag keeps the mouse wherever it goes
            if (!_dragging)
                SetHover(false);
        }

        // the mouse taken mid-drag (another window, a dialog): the bar stays where it got to
        private void OnMouseCaptureChanged(object sender, EventArgs e)
        {
            if (!_dragging || _split.Capture)
                return;

            EndDrag();
            SetHover(!_locked && BarRectangle.Contains(_split.PointToClient(Control.MousePosition)));
        }

        private void EndDrag()
        {
            // cleared first: letting the mouse go raises MouseCaptureChanged
            _dragging = false;
            if (_split.Capture)
                _split.Capture = false;
            InvalidateBar();

            if (_moved)
            {
                _moved = false;
                _dragEnded?.Invoke();
            }
        }

        private void MoveTo(int distance)
        {
            int size = Vertical ? _split.Width : _split.Height;
            int min = _split.Panel1MinSize;
            int max = size - _split.Panel2MinSize - _split.SplitterWidth;
            // the panels' minimum sizes leave it no room
            if (max < min)
                return;
            if (_most != null)
                max = Math.Min(max, Math.Max(min, _most()));

            distance = Math.Max(min, Math.Min(max, distance));
            if (distance == _split.SplitterDistance)
                return;

            try
            {
                _split.SplitterDistance = distance;
            }
            catch (ArgumentException)
            {
                return;
            }
            catch (InvalidOperationException)
            {
                return;
            }

            _moved = true;
            PaintNow(_split);
        }

        private void SetHover(bool hover)
        {
            if (hover == _hover)
                return;

            _hover = hover;
            // only while over the bar: the panels take the split's cursor when they have none of their own
            if (hover)
                _split.Cursor = Vertical ? Cursors.SizeWE : Cursors.SizeNS;
            else
                _split.ResetCursor();
            InvalidateBar();
        }

        private void InvalidateBar()
        {
            if (!_split.IsHandleCreated)
                return;

            var bar = BarRectangle;
            if (bar.Width > 0 && bar.Height > 0)
                _split.Invalidate(bar);
        }

        private void OnPaint(object sender, PaintEventArgs e)
        {
            // hidden while held: the split's background in its pixel, as around the panels
            if (_locked)
                return;

            var bar = BarRectangle;
            if (bar.Width <= 0 || bar.Height <= 0 || !e.ClipRectangle.IntersectsWith(bar))
                return;

            // the theme's colors, read on every paint, so a new theme shows
            var back = ThemeManager.BGColor;
            var text = ThemeManager.TextColor;
            var accent = MapButton.Accent;

            Color fill, grip;
            if (_dragging)
            {
                fill = accent;
                grip = Luminance(accent) > 160 ? Blend(accent, Color.Black, 0.5) : Blend(accent, Color.White, 0.7);
            }
            else if (_hover)
            {
                fill = Blend(back, text, 0.18);
                grip = accent;
            }
            else
            {
                fill = Blend(back, text, 0.08);
                grip = Blend(back, text, 0.4);
            }

            var g = e.Graphics;
            using (var brush = new SolidBrush(fill))
                g.FillRectangle(brush, bar);

            // held where it is: no grip to suggest it moves
            if (_locked)
                return;

            var gripRect = GripRectangle(bar);
            if (gripRect.Width <= 0)
                return;

            var state = g.Save();
            try
            {
                // pixels offset by half, so the grip's straight sides fall on whole pixels and stay sharp
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                using (var path = MapButton.RoundedRect(
                           new RectangleF(gripRect.X, gripRect.Y, gripRect.Width, gripRect.Height), GripThickness / 2f))
                using (var brush = new SolidBrush(grip))
                    g.FillPath(brush, path);
            }
            finally
            {
                g.Restore(state);
            }
        }

        // the grip, a short rounded line along the middle of the bar; none on a bar too short for it
        private Rectangle GripRectangle(Rectangle bar)
        {
            int along = Vertical ? bar.Height : bar.Width;
            int across = Vertical ? bar.Width : bar.Height;
            if (along < GripLength + 16 || across < GripThickness)
                return Rectangle.Empty;

            int start = (along - GripLength) / 2;
            int side = (across - GripThickness) / 2;
            return Vertical
                ? new Rectangle(bar.X + side, bar.Y + start, GripThickness, GripLength)
                : new Rectangle(bar.X + start, bar.Y + side, GripLength, GripThickness);
        }

        /// <summary>
        /// Paints a control and everything on it now, rather than when the message queue next empties: mouse moves come
        /// before painting, so through a steady drag the panels would show nothing new until it stopped.
        /// </summary>
        private static void PaintNow(Control control)
        {
            if (!control.IsHandleCreated || !control.Visible)
                return;

            control.Update();
            var children = control.Controls;
            for (int i = 0; i < children.Count; i++)
                PaintNow(children[i]);
        }

        // the bar drawn into a buffer, background and all, so hovering and dragging don't flash the background first
        private static void DoubleBuffer(Control control)
        {
            try
            {
                var setStyle = typeof(Control).GetMethod("SetStyle", BindingFlags.Instance | BindingFlags.NonPublic);
                if (setStyle != null)
                    setStyle.Invoke(control,
                        new object[] {ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true});
            }
            catch (Exception)
            {
                // drawn unbuffered
            }
        }

        private static Color Blend(Color from, Color to, double amount)
        {
            return Color.FromArgb(
                (int) (from.R + (to.R - from.R) * amount),
                (int) (from.G + (to.G - from.G) * amount),
                (int) (from.B + (to.B - from.B) * amount));
        }

        private static double Luminance(Color color)
        {
            return 0.299 * color.R + 0.587 * color.G + 0.114 * color.B;
        }
    }
}
