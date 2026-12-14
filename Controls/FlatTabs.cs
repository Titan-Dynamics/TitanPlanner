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
    /// A row of flat tabs in the colors of the FLY screen's tabs (<see cref="ThemedToolStripRenderer.TabStripBackColor"/>),
    /// the open one filled and marked by a line in the accent on the side joined to what it shows. The FLY screen's tabs
    /// (<see cref="ThemedTabStrip"/>) always have one open; the tabs under the DATA map are <see cref="Closable"/>: a
    /// click on the open tab, or on the hide button at the right, closes it, and the open tab can offer a button at the
    /// right too (<see cref="Tab.Action"/>) beside a readout (the vehicle's position). Tabs that don't fit go behind a
    /// » button at the end of the row, which lists them; the open tab always stays in the row.
    /// </summary>
    public sealed class FlatTabs : Control
    {
        /// <summary>A tab: its name and tooltip, and the button it shows at the right while open, if any.</summary>
        public sealed class Tab
        {
            public string Text;
            public string ToolTip;
            public string Action;
            public string ActionToolTip;
        }

        /// <summary>No tab open (<see cref="Selected"/>).</summary>
        public const int None = -1;

        // what's under the pointer besides a tab
        private const int Nothing = -1, ActionPart = -2, HidePart = -3, ReadoutPart = -4, OverflowPart = -5;

        private const int TabPadding = 12;
        private const int HideWidth = 28;
        private const int OverflowWidth = 22;
        private const int ReadoutPadding = 10;
        private const int ReadoutGap = 8;

        private const TextFormatFlags ReadoutFlags = TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter |
                                                     TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;

        private readonly List<Tab> _tabs = new List<Tab>();
        // where each tab is in the row, empty for one behind the » button
        private readonly List<Rectangle> _tabBounds = new List<Rectangle>();
        private Rectangle _action, _hide, _overflow, _readoutBounds;
        private int _selected = None;
        private int _hover = Nothing;
        private int _pressed = Nothing;
        private readonly HoverTip _tip;
        private ContextMenuStrip _overflowMenu;

        // the readout as last read, and its parts' widths as laid out (0 for a part left out)
        private (string Tag, string Text, string Note) _readout;
        private readonly int[] _readoutWidths = new int[3];
        private readonly Font _tagFont = new Font("Segoe UI", 8.25f, FontStyle.Bold);
        private readonly Timer _readoutTimer = new Timer {Interval = 200};

        public FlatTabs(params Tab[] tabs)
        {
            _tip = new HoverTip(this);
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            Font = new Font("Segoe UI", 9f);

            foreach (var tab in tabs)
                AddTab(tab);

            _readoutTimer.Tick += (s, e) =>
            {
                if (Visible && ReadoutSource != null)
                    UpdateReadout();
            };
            _readoutTimer.Start();
        }

        /// <summary>
        /// Whether a click on the open tab closes it, a hide button showing at the right while one is open (the tabs
        /// under the DATA map). Otherwise a click on a tab only opens it.
        /// </summary>
        public bool Closable { get; set; }

        /// <summary>Whether the open tab's line is along its top, joined to what is above, rather than its bottom.</summary>
        public bool AccentAtTop { get; set; }

        /// <summary>The tabs, in their order.</summary>
        public int Count => _tabs.Count;

        public Tab this[int index] => _tabs[index];

        /// <summary>Adds a tab at the end; the first opens, unless <see cref="Closable"/>.</summary>
        public void AddTab(Tab tab)
        {
            _tabs.Add(tab);
            _tabBounds.Add(Rectangle.Empty);
            DoLayout();
            Invalidate();
            if (!Closable && _selected == None)
                Selected = 0;
        }

        /// <summary>Removes every tab, leaving none open without raising <see cref="SelectedChanged"/>.</summary>
        public void ClearTabs()
        {
            _tabs.Clear();
            _tabBounds.Clear();
            _selected = None;
            _hover = Nothing;
            _pressed = Nothing;
            _tip.Hide();
            DoLayout();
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
                DoLayout();
                Invalidate();
                SelectedChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        /// <summary>A tab was opened, or the open one closed.</summary>
        public event EventHandler SelectedChanged;

        /// <summary>The open tab's button was clicked.</summary>
        public event EventHandler ActionClicked;

        /// <summary>A tab was right-clicked: its index, and where in this control.</summary>
        public event Action<int, Point> TabRightClicked;

        /// <summary>
        /// The readout at the right of the tabs, read five times a second: a tag in the accent, the text, and a note
        /// faded after it, any of them null to leave out.
        /// </summary>
        public Func<(string Tag, string Text, string Note)> ReadoutSource { get; set; }

        /// <summary>The readout's tooltip.</summary>
        public string ReadoutToolTip { get; set; }

        /// <summary>The readout was clicked.</summary>
        public event EventHandler ReadoutClicked;

        /// <summary>The readout was right-clicked.</summary>
        public event EventHandler ReadoutRightClicked;

        /// <summary>Reads the readout again now, and redraws it if it changed.</summary>
        public void UpdateReadout()
        {
            var readout = ReadoutSource != null ? ReadoutSource() : default((string, string, string));
            if (readout.Equals(_readout))
                return;

            _readout = readout;
            DoLayout();
            Invalidate();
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

        // where the tabs, the » button, the buttons at the right and the readout go, for drawing and for the mouse
        private void DoLayout()
        {
            // not yet constructed
            if (_tabs == null || _tabBounds == null)
                return;

            _hide = Closable && _selected != None
                ? new Rectangle(Width - HideWidth - 2, 0, HideWidth, Height)
                : Rectangle.Empty;
            // the tabs' room reaches the right edge, for the » button to sit against it
            int right = _hide.IsEmpty ? Width : _hide.Left - 4;

            // the open tab's button, if the tabs leave it room (they come first)
            string action = _selected != None ? _tabs[_selected].Action : null;
            int actionWidth = string.IsNullOrEmpty(action) ? 0 : TextRenderer.MeasureText(action, Font).Width + 20;
            int tabsEnd = LayoutTabs(right - (actionWidth > 0 ? actionWidth + 8 : 0));

            _action = Rectangle.Empty;
            if (actionWidth > 0 && right - actionWidth > tabsEnd + 8)
            {
                _action = new Rectangle(right - actionWidth, 3, actionWidth, Math.Max(10, Height - 6));
                right = _action.Left - 4;
            }

            LayoutReadout(tabsEnd + 12, right);
        }

        // The tabs from the left, as many as fit before right, the rest behind the » button at right; the open tab takes
        // the last place in the row when it would be behind it. Returns where the row ends.
        private int LayoutTabs(int right)
        {
            int left = 4;
            var widths = _tabs.Select(a => TextRenderer.MeasureText(a.Text ?? "", Font).Width + TabPadding * 2).ToList();
            for (int i = 0; i < _tabBounds.Count; i++)
                _tabBounds[i] = Rectangle.Empty;
            _overflow = Rectangle.Empty;

            if (left + widths.Sum() <= right)
            {
                int x = left;
                for (int i = 0; i < _tabs.Count; i++)
                {
                    _tabBounds[i] = new Rectangle(x, 0, widths[i], Height);
                    x += widths[i];
                }

                return x;
            }

            // with the » button: the tabs that fit from the left, the open one in place of the last if need be
            int room = right - OverflowWidth - left;
            var shown = new List<int>();
            int used = 0;
            for (int i = 0; i < _tabs.Count && used + widths[i] <= room; i++)
            {
                shown.Add(i);
                used += widths[i];
            }

            if (_selected != None && !shown.Contains(_selected))
            {
                while (shown.Count > 0 && used + widths[_selected] > room)
                {
                    used -= widths[shown[shown.Count - 1]];
                    shown.RemoveAt(shown.Count - 1);
                }

                if (used + widths[_selected] <= room)
                    shown.Add(_selected);
            }

            int at = left;
            foreach (var i in shown)
            {
                _tabBounds[i] = new Rectangle(at, 0, widths[i], Height);
                at += widths[i];
            }

            // at the end of the room the tabs have, wherever the last tab ends
            _overflow = new Rectangle(Math.Max(at, right - OverflowWidth), 0, OverflowWidth, Height);
            return _overflow.Right;
        }

        // the readout right-aligned between the tabs and the buttons: without its note if it doesn't fit, else not at all
        private void LayoutReadout(int left, int right)
        {
            _readoutBounds = Rectangle.Empty;
            _readoutWidths[0] = Measure(_readout.Tag, _tagFont);
            _readoutWidths[1] = Measure(_readout.Text, Font);
            _readoutWidths[2] = Measure(_readout.Note, Font);

            int width = ReadoutWidth();
            if (width > 0 && width > right - left)
            {
                _readoutWidths[2] = 0;
                width = ReadoutWidth();
            }

            if (width > 0 && width <= right - left)
                _readoutBounds = new Rectangle(right - width, 0, width, Height);
        }

        // the readout's width from its parts', with the gaps between them and the padding at its ends; 0 for none
        private int ReadoutWidth()
        {
            int width = 0, parts = 0;
            foreach (var part in _readoutWidths)
            {
                if (part <= 0)
                    continue;
                width += part;
                parts++;
            }

            return parts == 0 ? 0 : width + ReadoutGap * (parts - 1) + ReadoutPadding * 2;
        }

        private static int Measure(string text, Font font)
        {
            return string.IsNullOrEmpty(text) ? 0 : TextRenderer.MeasureText(text, font, Size.Empty, ReadoutFlags).Width;
        }

        #endregion

        #region Drawing

        protected override void OnPaint(PaintEventArgs e)
        {
            DoLayout();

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

                bool selected = i == _selected;
                if (selected || i == _hover)
                {
                    using (var brush = new SolidBrush(selected ? open : Color.FromArgb(100, open)))
                        g.FillRectangle(brush, r);
                }

                // the open tab is joined to what it shows by a line in the accent along that side
                if (selected)
                {
                    using (var brush = new SolidBrush(accent))
                        g.FillRectangle(brush, r.X, AccentAtTop ? 0 : r.Bottom - 2, r.Width, 2);
                }

                TextRenderer.DrawText(g, _tabs[i].Text, Font, r,
                    selected || i == _hover ? text : Fade(text, back, 0.7f),
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix |
                    TextFormatFlags.SingleLine);
            }

            if (!_overflow.IsEmpty)
                DrawOverflow(g, _hover == OverflowPart ? accent : Fade(text, back, 0.7f), open);

            DrawReadout(g, text, back, accent, open);

            if (!_action.IsEmpty)
                DrawAction(g, _tabs[_selected].Action, text, accent, open);

            if (!_hide.IsEmpty)
                DrawHide(g, _hover == HidePart ? accent : Fade(text, back, 0.7f));
        }

        // the » button: two chevrons pointing on, against its right side, lit as a tab is under the pointer
        private void DrawOverflow(Graphics g, Color color, Color open)
        {
            if (_hover == OverflowPart)
            {
                using (var brush = new SolidBrush(Color.FromArgb(100, open)))
                    g.FillRectangle(brush, _overflow);
            }

            var smoothing = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            // the chevrons reach 3.5 px right of cx: their tips 8 px in from the button's right side, clear of a split
            // bar beside the strip
            float cx = _overflow.Right - 11.5f, cy = _overflow.Y + _overflow.Height / 2f;
            using (var pen = new Pen(color, 1.8f)
                   {StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round})
            {
                foreach (var dx in new[] {-3.5f, 1.5f})
                {
                    g.DrawLines(pen, new[]
                    {
                        new PointF(cx + dx - 1.5f, cy - 4), new PointF(cx + dx + 2, cy), new PointF(cx + dx - 1.5f, cy + 4)
                    });
                }
            }

            g.SmoothingMode = smoothing;
        }

        // the readout: its tag in the accent, its text, and its note faded, lit as a tab is under the pointer
        private void DrawReadout(Graphics g, Color text, Color back, Color accent, Color open)
        {
            if (_readoutBounds.IsEmpty)
                return;

            if (_hover == ReadoutPart)
            {
                using (var brush = new SolidBrush(Color.FromArgb(100, open)))
                    g.FillRectangle(brush, _readoutBounds);
            }

            int x = _readoutBounds.X + ReadoutPadding;
            x = DrawPart(g, _readout.Tag, _tagFont, accent, x, _readoutWidths[0]);
            x = DrawPart(g, _readout.Text, Font, text, x, _readoutWidths[1]);
            DrawPart(g, _readout.Note, Font, Fade(text, back, 0.7f), x, _readoutWidths[2]);
        }

        private int DrawPart(Graphics g, string part, Font font, Color color, int x, int width)
        {
            if (width <= 0)
                return x;

            TextRenderer.DrawText(g, part, font, new Rectangle(x, 0, width + 2, Height), color, ReadoutFlags);
            return x + width + ReadoutGap;
        }

        // the open tab's button: a rounded outline, filled while the pointer is on it
        private void DrawAction(Graphics g, string action, Color text, Color accent, Color fill)
        {
            bool hover = _hover == ActionPart;
            var smoothing = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(_action.X + 0.5f, _action.Y + 0.5f, _action.Width - 1, _action.Height - 1);
            using (var path = MapButton.RoundedRect(r, r.Height / 2))
            {
                if (hover)
                {
                    using (var brush = new SolidBrush(fill))
                        g.FillPath(brush, path);
                }

                using (var pen = new Pen(hover ? accent : Color.FromArgb(90, text), 1f))
                    g.DrawPath(pen, path);
            }

            g.SmoothingMode = smoothing;
            TextRenderer.DrawText(g, action, Font, _action, hover ? accent : text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix |
                TextFormatFlags.SingleLine);
        }

        // the hide button: a chevron pointing down, towards where the pane goes
        private void DrawHide(Graphics g, Color color)
        {
            var smoothing = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float cx = _hide.X + _hide.Width / 2f, cy = _hide.Y + _hide.Height / 2f;
            using (var pen = new Pen(color, 1.8f) {StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round})
                g.DrawLines(pen, new[] {new PointF(cx - 5, cy - 2.5f), new PointF(cx, cy + 2.5f), new PointF(cx + 5, cy - 2.5f)});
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
            if (!_action.IsEmpty && _action.Contains(p))
                return ActionPart;
            if (!_hide.IsEmpty && _hide.Contains(p))
                return HidePart;
            if (!_overflow.IsEmpty && _overflow.Contains(p))
                return OverflowPart;
            if (!_readoutBounds.IsEmpty && _readoutBounds.Contains(p))
                return ReadoutPart;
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
            SetHover(PartAt(e.Location));
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            SetHover(Nothing);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            _tip.Hide();
            int part = PartAt(e.Location);
            // the readout and the tabs take a right-click too
            _pressed = e.Button == MouseButtons.Left ||
                       (e.Button == MouseButtons.Right && (part == ReadoutPart || part >= 0))
                ? part
                : Nothing;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            int pressed = _pressed;
            _pressed = Nothing;
            if (pressed == Nothing || PartAt(e.Location) != pressed)
                return;

            if (e.Button == MouseButtons.Right)
            {
                if (pressed == ReadoutPart)
                    ReadoutRightClicked?.Invoke(this, EventArgs.Empty);
                else if (pressed >= 0)
                    TabRightClicked?.Invoke(pressed, e.Location);
                return;
            }

            if (e.Button != MouseButtons.Left)
                return;

            if (pressed == ActionPart)
                ActionClicked?.Invoke(this, EventArgs.Empty);
            else if (pressed == HidePart)
                Selected = None;
            else if (pressed == OverflowPart)
                ShowOverflow();
            else if (pressed == ReadoutPart)
                ReadoutClicked?.Invoke(this, EventArgs.Empty);
            else if (pressed == _selected)
            {
                if (Closable)
                    Selected = None;
            }
            else
                Selected = pressed;

            // the parts move with what's open
            SetHover(PartAt(e.Location));
        }

        // the tabs behind the » button, in their order, under it
        private void ShowOverflow()
        {
            // no image margin: the tabs have no pictures, and the margin is drawn in the system's light color
            if (_overflowMenu == null)
                _overflowMenu = new ContextMenuStrip {ShowImageMargin = false};

            _overflowMenu.Items.Clear();
            for (int i = 0; i < _tabs.Count; i++)
            {
                if (!_tabBounds[i].IsEmpty)
                    continue;
                int index = i;
                _overflowMenu.Items.Add(new ToolStripMenuItem(_tabs[i].Text, null, (s, e) => Selected = index)
                    {ToolTipText = _tabs[i].ToolTip});
            }

            if (_overflowMenu.Items.Count == 0)
                return;

            // lined up with the button's right edge, the end of the row
            ThemeManager.ApplyThemeTo(_overflowMenu);
            _overflowMenu.Show(this, new Point(_overflow.Right, AccentAtTop ? 0 : Height),
                AccentAtTop ? ToolStripDropDownDirection.AboveLeft : ToolStripDropDownDirection.BelowLeft);
        }

        private void SetHover(int part)
        {
            Cursor = part == Nothing ? Cursors.Default : Cursors.Hand;
            if (part == _hover)
                return;
            _hover = part;

            if (part == ActionPart)
                _tip.Set(_tabs[_selected].ActionToolTip, _action);
            else if (part == HidePart)
                _tip.Set("Close the pane", _hide);
            else if (part == OverflowPart)
                _tip.Set("More tabs", _overflow);
            else if (part == ReadoutPart)
                _tip.Set(ReadoutToolTip, _readoutBounds);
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
                _readoutTimer.Dispose();
                _tip.Dispose();
                _tagFont.Dispose();
                _overflowMenu?.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
