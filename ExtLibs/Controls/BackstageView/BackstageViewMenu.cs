using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls.BackstageView
{
    /// <summary>
    /// The list of pages at the left of a <see cref="BackstageView"/>: pages, and sections, which only open and fold away
    /// the pages under them. It draws itself, and what moves in it (the mark on the page shown, a section's pages, the
    /// scrolling) glides there. The arrow keys go through it, Enter picks, and Left and Right fold a section and open it.
    /// Which sections are open is remembered.
    /// </summary>
    internal sealed class BackstageViewMenu : Control
    {
        // the icons of the top-level rows, and the names beside them, a section's pages' under its own
        private const int IconCenter = 23;
        private const int TextLeft = 44;
        private const int ArrowRoom = 28;
        private const int RowHeight = 40;
        private const int PageHeight = 34;
        // the mark's bar, and the scroll bar
        private const int BarWidth = 3;
        private const int ScrollRoom = 10;

        private const TextFormatFlags Wrapped =
            TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.Left;

        // as the top bar has the vehicle's state and mode
        private static readonly Font TopFont = new Font("Segoe UI", 11F, FontStyle.Bold);
        private static readonly Font PageFont = new Font("Segoe UI", 11F);

        // Windows' own icons, 11's or 10's, or null where there are neither
        private static readonly Font IconFont = FontIfThere("Segoe Fluent Icons") ?? FontIfThere("Segoe MDL2 Assets");

        // the top-level pages' icons, by their types; any other's, as a plugin's, is a puzzle piece
        private const string OtherIcon = "\uEA86";
        private static readonly Dictionary<string, string> Icons = new Dictionary<string, string>
        {
            {"ConfigFirmwareManifest", "\uE896"}, {"ConfigFirmwareDisabled", "\uE896"}, {"ConfigMandatory", "\uE9D5"},
            {"ConfigOptional", "\uE950"}, {"ConfigWebTools", "\uE774"}, {"ConfigAdvanced", "\uEC7A"},
            {"ConfigParamLoading", "\uE895"}, {"ConfigAC_Fence", "\uE81E"}, {"ConfigSimplePids", "\uE9E9"},
            {"ConfigArduplane", "\uE9E9"}, {"ConfigArdurover", "\uE9E9"}, {"ConfigArducopter", "\uE9D9"},
            {"ConfigAntennaTracker", "\uEC05"}, {"ConfigFriendlyParams", "\uEA37"}, {"ConfigFriendlyParamsAdv", "\uEA37"},
            {"ConfigOSD", "\uE7F4"}, {"MavFTPUI", "\uE8B7"}, {"ConfigRawParams", "\uE8FD"}, {"ConfigPlanner", "\uE713"},
            {"ConfigFlightModes", "\uE7FC"}
        };

        // another takes the place of one that isn't installed
        private static Font FontIfThere(string name)
        {
            var font = new Font(name, 13F);
            return font.Name == name ? font : null;
        }

        private sealed class Row
        {
            public BackstageViewPage Page;
            public string Text, Icon;
            // the section it is in, or null
            public Row Section;
            public bool IsSection;
            public int Height, TextHeight;
            // what its height was measured for
            public (string Text, int Width, Font Font) Measured;
            public float Top;

            // of a section: whether it is open, and how far its pages are out
            public bool Open;
            public float Out;

            // how far it is lit, under the pointer
            public float Lit;
        }

        private readonly Timer _timer = new Timer {Interval = 10};
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private List<Row> _rows = new List<Row>();
        private BackstageViewPage _selected;
        // a page picked, until the mark is on it: opening it holds up everything that moves
        private BackstageViewPage _picked;
        private Row _hover;

        // the mark on the page shown: where it is now, and how much of it is there
        private float _markTop, _markHeight, _mark;
        private float _scroll, _scrollTo;
        private bool _placed, _inside;
        // the pointer's height in the scroll bar's thumb while it is dragged
        private float? _drag;
        private Color _textColor = Color.White, _accent = Color.Orange;

        /// <summary>A page was picked, and the mark is on it.</summary>
        public event Action<BackstageViewPage> Picked;

        /// <summary>A page was double-clicked.</summary>
        public event Action<BackstageViewPage> DoubleClicked;

        public BackstageViewMenu()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            TabStop = true;
            _timer.Tick += (s, e) => Glide();
        }

        public Color TextColor
        {
            get { return _textColor; }
            set
            {
                _textColor = value;
                Invalidate();
            }
        }

        public Color Accent
        {
            get { return _accent; }
            set
            {
                _accent = value;
                Invalidate();
            }
        }

        /// <summary>The pages listed, in their order: those under another are its section's.</summary>
        public void Fill(IEnumerable<BackstageViewPage> pages)
        {
            var all = pages.Where(a => a.Show && (!a.Advanced || BackstageView.Advanced)).ToList();
            var old = _rows;
            var rows = new List<Row>();
            bool first = true;

            foreach (var page in all.Where(a => a.Parent == null))
            {
                var under = all.Where(a => a.Parent == page).ToList();
                var row = old.Find(a => a.Page == page) ?? new Row {Page = page};
                if (under.Count > 0 && !row.IsSection)
                {
                    row.IsSection = true;
                    // the first one starts open
                    row.Open = Settings.Instance.GetBoolean(SettingOf(page), first);
                    row.Out = row.Open ? 1 : 0;
                }

                first &= under.Count == 0;
                rows.Add(row);
                rows.AddRange(under.Select(a => old.Find(b => b.Page == a) ?? new Row {Page = a, Section = row}));
            }

            foreach (var row in rows)
            {
                row.Text = (row.Page.LinkText ?? "").Replace("\r", "").Replace("\n", " ").Trim();
                row.Icon = row.Section != null ? null
                    : Icons.TryGetValue(row.Page.PageType?.Name ?? "", out var icon) ? icon : OtherIcon;
            }

            _rows = rows;
            Measure();
            Settle();
        }

        private static string SettingOf(BackstageViewPage section)
        {
            return "MenuOpen_" + section.PageType?.Name;
        }

        /// <summary>Marks the page shown, its section opened.</summary>
        public void Select(BackstageViewPage page)
        {
            _selected = page;
            var row = _rows.Find(a => a.Page == page);
            if (row == null)
                return;

            if (row.Section != null)
                row.Section.Open = true;
            Reveal(FinalTop(row), row.Height);
            Start();
            // seen to go before the page, which can take a while to open
            if (_timer.Enabled)
                Advance(0.03);
            Update();
        }

        /// <summary>Opens a section.</summary>
        public void Open(BackstageViewPage section)
        {
            var row = _rows.Find(a => a.Page == section && a.IsSection);
            if (row == null)
                return;

            row.Open = true;
            Reveal(FinalTop(row), row.Height + Under(row).Sum(a => a.Height));
            Start();
        }

        private IEnumerable<Row> Under(Row section)
        {
            return _rows.Where(a => a.Section == section);
        }

        private void Toggle(Row section)
        {
            if (section.Open)
            {
                section.Open = false;
                _scrollTo = Math.Min(_scrollTo, FinalMost);
                Start();
            }
            else
            {
                Open(section.Page);
            }

            Settings.Instance[SettingOf(section.Page)] = section.Open.ToString();
        }

        private static Font FontOf(Row row)
        {
            return row.Section == null ? TopFont : PageFont;
        }

        private Rectangle TextOf(Row row)
        {
            int left = IconFont != null ? TextLeft : row.Section != null ? 26 : 12;
            return new Rectangle(left, 0, Width - left - (row.IsSection ? ArrowRoom : ScrollRoom), row.Height);
        }

        // a long name wraps
        private void Measure()
        {
            foreach (var row in _rows)
            {
                var now = (row.Text, Math.Max(20, TextOf(row).Width), FontOf(row));
                if (now.Equals(row.Measured))
                    continue;

                row.Measured = now;
                row.TextHeight = TextRenderer.MeasureText(row.Text, now.Item3, new Size(now.Item2, int.MaxValue), Wrapped).Height;
                row.Height = Math.Max(row.Section == null ? RowHeight : PageHeight, row.TextHeight + 6);
            }
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            Measure();
            Settle();
        }

        // where each is now, a section's pages under it as far as they are out
        private float Place()
        {
            float y = 0, under = 0;
            Row section = null;
            foreach (var row in _rows)
            {
                if (row.Section == null)
                {
                    if (section != null)
                        y += under * section.Out;
                    section = row.IsSection ? row : null;
                    under = 0;
                    row.Top = y;
                    y += row.Height;
                }
                else
                {
                    row.Top = y + under;
                    under += row.Height;
                }
            }

            return section != null ? y + under * section.Out : y;
        }

        // where a row comes to rest
        private float FinalTop(Row row)
        {
            float y = 0;
            foreach (var other in _rows)
            {
                if (other == row)
                    break;
                if (other.Section == null || other.Section.Open)
                    y += other.Height;
            }

            return y;
        }

        private float FinalMost => Math.Max(0, _rows.Where(a => a.Section == null || a.Section.Open).Sum(a => a.Height) - Height);

        // scrolls to have it on the screen, its top if it is higher than that
        private void Reveal(float top, float height)
        {
            if (top + height > _scrollTo + Height)
                _scrollTo = top + height - Height;
            if (top < _scrollTo)
                _scrollTo = top;
            _scrollTo = Math.Max(0, Math.Min(FinalMost, _scrollTo));
        }

        // the row the mark goes on: the page shown, or the section it is folded into
        private Row MarkedRow
        {
            get
            {
                var row = _rows.Find(a => a.Page == _selected);
                return row?.Section != null && !row.Section.Open ? row.Section : row;
            }
        }

        private static bool Moves => SystemInformation.UIEffectsEnabled && !SystemInformation.TerminalServerSession;

        private void Start()
        {
            if (!_placed || !Moves || !Visible)
            {
                Settle();
                return;
            }

            if (!_timer.Enabled)
            {
                _clock.Restart();
                _timer.Start();
            }

            Invalidate();
        }

        // everything where it is going, at once
        private void Settle()
        {
            _timer.Stop();
            Advance(double.PositiveInfinity);
            _placed = IsHandleCreated && _rows.Count > 0;
            Invalidate();
        }

        private void Glide()
        {
            // not the time a page took to open: it is seen to move
            double seconds = Math.Min(0.03, _clock.Elapsed.TotalSeconds);
            _clock.Restart();
            if (!Advance(seconds))
                _timer.Stop();
            Invalidate();

            var marked = MarkedRow;
            if (_picked != null && (marked == null || Math.Abs(marked.Top - _markTop) < 1.5f))
                OpenPicked();
        }

        private void OpenPicked()
        {
            var page = _picked;
            _picked = null;
            if (page == null)
                return;

            Settle();
            Update();
            BeginInvoke((Action) (() => Picked?.Invoke(page)));
        }

        // part of the way, faster the farther it has to go; whether there is more
        private static bool Toward(ref float value, float to, double seconds, double pace, float close)
        {
            value += (float) ((to - value) * (1 - Math.Exp(-seconds / pace)));
            if (Math.Abs(to - value) > close)
                return true;
            value = to;
            return false;
        }

        private bool Advance(double seconds)
        {
            bool more = false;
            foreach (var row in _rows)
            {
                more |= Toward(ref row.Lit, row == _hover ? 1 : 0, seconds, 0.045, 0.02f);
                if (row.IsSection)
                    more |= Toward(ref row.Out, row.Open ? 1 : 0, seconds, 0.055, 0.004f);
            }

            Place();
            _scrollTo = Math.Max(0, Math.Min(FinalMost, _scrollTo));
            more |= Toward(ref _scroll, _scrollTo, seconds, 0.06, 0.4f);

            var marked = MarkedRow;
            if (marked == null)
            {
                _mark = 0;
                return more;
            }

            // the first one fades in where it is
            if (_mark == 0)
            {
                _markTop = marked.Top;
                _markHeight = marked.Height;
            }

            more |= Toward(ref _mark, 1, seconds, 0.05, 0.02f);
            more |= Toward(ref _markTop, marked.Top, seconds, 0.03, 0.4f);
            more |= Toward(ref _markHeight, marked.Height, seconds, 0.03, 0.4f);
            return more;
        }

        private static Color Blend(Color from, Color to, double amount)
        {
            return Color.FromArgb((int) (from.R + (to.R - from.R) * amount), (int) (from.G + (to.G - from.G) * amount),
                (int) (from.B + (to.B - from.B) * amount));
        }

        private static void Fill(Graphics g, Color color, float x, float y, float width, float height)
        {
            using (var fill = new SolidBrush(color))
                g.FillRectangle(fill, x, y, width, height);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            var marked = MarkedRow;
            foreach (var row in _rows.Where(a => a.Section == null))
            {
                DrawBack(g, row);
                if (!row.IsSection || row.Out <= 0)
                    continue;

                // its pages, as far as they are out, set in
                var under = Under(row).ToList();
                float top = row.Top + row.Height - _scroll, high = under.Sum(a => a.Height) * row.Out;
                var was = g.Save();
                g.SetClip(new RectangleF(0, top, Width, high));
                Fill(g, Inset, 0, top, Width, high);
                foreach (var page in under)
                    DrawBack(g, page);
                g.Restore(was);
            }

            DrawMark(g);

            // the text last, over the mark
            foreach (var row in _rows.Where(a => a.Section == null))
            {
                DrawText(g, row, marked, 1);
                if (row.IsSection)
                    DrawArrow(g, row);
                if (!row.IsSection || row.Out <= 0)
                    continue;

                var under = Under(row).ToList();
                float top = row.Top + row.Height - _scroll;
                var was = g.Save();
                g.SetClip(new RectangleF(0, top, Width, under.Sum(a => a.Height) * row.Out));
                foreach (var page in under)
                    DrawText(g, page, marked, row.Out);
                g.Restore(was);
            }

            DrawScrollBar(g);
            using (var edge = new Pen(Blend(BackColor, _textColor, 0.1)))
                g.DrawLine(edge, Width - 1, 0, Width - 1, Height);
        }

        private void DrawBack(Graphics g, Row row)
        {
            if (row.Lit > 0)
                Fill(g, Color.FromArgb((int) (24 * row.Lit), _textColor), 0, row.Top - _scroll, Width, row.Height);
        }

        // what a section's pages are on: away from the text's color
        private Color Inset => Blend(BackColor, _textColor.GetBrightness() > 0.5 ? Color.Black : Color.FromArgb(0xD0, 0xD0, 0xD0), 0.4);

        private void DrawMark(Graphics g)
        {
            if (_mark <= 0)
                return;

            // as the FLY screen's tabs have the open one
            Fill(g, Color.FromArgb((int) (255 * _mark), Blend(BackColor, _textColor, 0.17)), 0, _markTop - _scroll, Width, _markHeight);
            Fill(g, Color.FromArgb((int) (255 * _mark), _accent), 0, _markTop - _scroll, BarWidth, _markHeight);
        }

        private void DrawText(Graphics g, Row row, Row marked, double there)
        {
            float top = row.Top - _scroll;
            if (top > Height || top + row.Height < 0)
                return;

            // the page shown the brightest, then sections and what is under the pointer
            double strength = row == marked ? 1 : (row.Section == null ? 0.95 : 0.78) + 0.05 * row.Lit;
            if (row.Icon != null && IconFont != null)
                TextRenderer.DrawText(g, row.Icon, IconFont, new Rectangle(0, (int) Math.Round(top), IconCenter * 2, row.Height), _accent,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding |
                    TextFormatFlags.NoPrefix | TextFormatFlags.PreserveGraphicsClipping);

            var room = TextOf(row);
            TextRenderer.DrawText(g, row.Text, FontOf(row),
                new Rectangle(room.X, (int) Math.Round(top + (row.Height - row.TextHeight) / 2f), room.Width, row.TextHeight),
                Blend(BackColor, _textColor, strength * there), Wrapped | TextFormatFlags.PreserveGraphicsClipping);
        }

        // pointing right while folded, turning down as it opens
        private void DrawArrow(Graphics g, Row row)
        {
            float x = Width - 16, y = row.Top - _scroll + row.Height / 2f;
            double turn = row.Out * Math.PI / 2;
            PointF At(double dx, double dy) => new PointF((float) (x + dx * Math.Cos(turn) - dy * Math.Sin(turn)),
                (float) (y + dx * Math.Sin(turn) + dy * Math.Cos(turn)));
            using (var pen = new Pen(Blend(BackColor, _textColor, 0.55 + 0.35 * row.Lit), 1.6f))
            {
                pen.StartCap = pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                g.DrawLines(pen, new[] {At(-2, -4), At(2, 0), At(-2, 4)});
            }
        }

        // the scroll bar's thumb, or null where everything fits
        private RectangleF? Thumb
        {
            get
            {
                float most = FinalMost;
                if (most <= 0)
                    return null;

                float high = Math.Max(30, Height * Height / (Height + most));
                return new RectangleF(Width - 5, (Height - high) * Math.Min(1, _scroll / most), 3, high);
            }
        }

        private void DrawScrollBar(Graphics g)
        {
            var thumb = Thumb;
            if (thumb != null)
                Fill(g, Blend(BackColor, _textColor, _drag != null ? 0.6 : _inside ? 0.4 : 0.25), thumb.Value.X, thumb.Value.Y,
                    thumb.Value.Width, thumb.Value.Height);
        }

        private Row RowAt(Point point)
        {
            float y = point.Y + _scroll;
            foreach (var row in _rows)
            {
                if (y < row.Top || y >= row.Top + row.Height)
                    continue;
                if (row.Section == null)
                    return row;
                // one that is out, not under what follows its section
                if (row.Section.Open && y < row.Section.Top + row.Section.Height + Under(row.Section).Sum(a => a.Height) * row.Section.Out)
                    return row;
            }

            return null;
        }

        private void SetHover(Row row)
        {
            Cursor = row != null && _inside ? Cursors.Hand : Cursors.Default;
            if (row == _hover)
                return;
            _hover = row;
            Start();
        }

        private void Pick(Row row)
        {
            if (row.IsSection)
            {
                Toggle(row);
                return;
            }

            // picking another before it opens leaves this one out
            _picked = row.Page;
            Select(row.Page);
            if (!_timer.Enabled)
                OpenPicked();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            _inside = true;
            var thumb = Thumb;
            if (_drag != null && thumb != null)
            {
                _scroll = _scrollTo = Math.Max(0, Math.Min(FinalMost,
                    (e.Y - _drag.Value) / Math.Max(1, Height - thumb.Value.Height) * FinalMost));
                Invalidate();
                return;
            }

            SetHover(thumb != null && e.X >= Width - ScrollRoom ? null : RowAt(e.Location));
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _inside = false;
            SetHover(null);
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left)
                return;

            // what is being typed on the page is entered before it goes
            Focus();

            var thumb = Thumb;
            if (thumb != null && e.X >= Width - ScrollRoom)
            {
                // beside the thumb, it comes to the pointer
                _drag = e.Y >= thumb.Value.Top && e.Y <= thumb.Value.Bottom ? e.Y - thumb.Value.Top : thumb.Value.Height / 2;
                OnMouseMove(e);
                return;
            }

            var row = RowAt(e.Location);
            if (row == null)
                return;

            // a section folds and opens as often as it is clicked
            if (e.Clicks > 1 && !row.IsSection)
            {
                OpenPicked();
                BeginInvoke((Action) (() => DoubleClicked?.Invoke(row.Page)));
            }
            else
                Pick(row);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            _drag = null;
            Invalidate();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            _scrollTo = Math.Max(0, Math.Min(FinalMost, _scrollTo - e.Delta * RowHeight * 3 / 120f));
            Start();
        }

        protected override bool IsInputKey(Keys keyData)
        {
            return keyData == Keys.Up || keyData == Keys.Down || keyData == Keys.Left || keyData == Keys.Right ||
                   base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            var rows = _rows.Where(a => a.Section == null || a.Section.Open).ToList();
            if (rows.Count == 0)
                return;

            var at = _hover != null && rows.Contains(_hover) ? _hover : MarkedRow ?? rows[0];
            switch (e.KeyCode)
            {
                case Keys.Up:
                case Keys.Down:
                    at = rows[Math.Max(0, Math.Min(rows.Count - 1, rows.IndexOf(at) + (e.KeyCode == Keys.Up ? -1 : 1)))];
                    SetHover(at);
                    Reveal(FinalTop(at), at.Height);
                    Start();
                    break;
                case Keys.Left:
                case Keys.Right:
                    var section = at.IsSection ? at : at.Section;
                    if (section != null && section.Open != (e.KeyCode == Keys.Right))
                    {
                        Toggle(section);
                        SetHover(section);
                    }

                    break;
                case Keys.Enter:
                case Keys.Space:
                    Pick(at);
                    break;
                default:
                    return;
            }

            e.Handled = true;
        }

        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            // where the keys had got to
            if (!_inside)
                SetHover(null);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _timer.Dispose();
            base.Dispose(disposing);
        }
    }
}
