using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    /// <summary>A setting of a <see cref="SettingsList"/>: what it is, and how its cells are made.</summary>
    public sealed class ListedSetting
    {
        internal Cell[] Cells;
        internal int Top, Height, TextHeight, AboutHeight;

        // not all of what it does shows
        internal bool Cut;

        public string Name { get; set; }

        /// <summary>Small after its name, such as the parameter it is.</summary>
        public string Detail { get; set; }

        /// <summary>What it does, under its name: as much as a few lines have room for, and all of it in a tooltip.</summary>
        public string About { get; set; }

        /// <summary>Makes its cells, from the left, each time it comes near the view.</summary>
        public Func<Cell[]> Make { get; set; }
    }

    /// <summary>Settings of a <see cref="SettingsList"/> that belong together, which are one card.</summary>
    public sealed class ListedGroup
    {
        internal int Top, Bottom;

        public ListedGroup(string title, string detail, IEnumerable<ListedSetting> settings)
        {
            Title = title;
            Detail = detail;
            Settings = settings.ToArray();
        }

        public string Title { get; }

        /// <summary>Small after its title.</summary>
        public string Detail { get; }

        public ListedSetting[] Settings { get; }
    }

    /// <summary>
    /// Settings by the hundred, in the look of a <see cref="CardPage"/> of <see cref="SettingsCard"/>s, a card for each group. It
    /// is one control that scrolls by itself, and only the settings near the view have their cells, so it opens at once and
    /// scrolls smoothly however many there are. For fewer, use the cards.
    /// </summary>
    public sealed class SettingsList : CellSurface
    {
        private const int Edge = 24, TopEdge = 12, Pad = 16, RowPad = 7, CardGap = 12, CellGap = 8;

        // how much of what a setting does shows, and how far a line of the wheel goes
        private const int AboutLines = 3, WheelLine = 40;

        // how far out of view the settings have their cells
        private const int Near = 300;

        private const double EaseMs = 45;

        private static readonly Font TitleFont = new Font("Segoe UI", 15F, FontStyle.Bold);
        private static readonly Font AboutFont = new Font("Segoe UI", 9.5F);

        private readonly VScrollBar _bar = new VScrollBar {TabStop = false, Cursor = Cursors.Default, Visible = false};
        private readonly Timer _ease = new Timer {Interval = 10};
        private readonly Stopwatch _clock = new Stopwatch();
        private ListedGroup[] _groups = new ListedGroup[0];
        private ListedSetting[] _rows = new ListedSetting[0];
        private string _title = "", _about = "";
        private double _offset, _target;
        // how high all of it is, and the width it was measured for
        private int _length, _measured = -1;

        public SettingsList()
        {
            Dock = DockStyle.Fill;
            _bar.Scroll += (s, e) => JumpTo(e.NewValue);
            _ease.Tick += (s, e) => Ease();
            Controls.Add(_bar);
        }

        /// <summary>What is said in place of the settings while there are none.</summary>
        public string EmptyText { get; set; } = "";

        /// <summary>Its title and what it is for, over the settings.</summary>
        public void SetTitle(string title, string about)
        {
            _title = title;
            _about = about;
            _measured = -1;
            Arrange();
            LayOut();
        }

        /// <param name="stay">Whether it stays where it is scrolled to, as for the same settings read again.</param>
        public void Fill(IEnumerable<ListedGroup> groups, bool stay = false)
        {
            // what is typed is taken first
            GoTo(null);
            foreach (var row in _rows)
                Drop(row);
            _groups = groups.ToArray();
            _rows = _groups.SelectMany(a => a.Settings).ToArray();
            _measured = -1;
            _ease.Stop();
            _offset = _target = stay ? _offset : 0;
            Arrange();
            LayOut();
        }

        // without its cells, whose fields have nothing the vehicle doesn't: what was changed is on its way there
        private static void Drop(ListedSetting row)
        {
            foreach (var cell in row.Cells ?? new Cell[0])
                cell.Control?.Dispose();
            row.Cells = null;
        }

        #region Where they are

        private int CardWidth => Math.Max(300, Math.Min(CardPage.MaxWidth, Width - SystemInformation.VerticalScrollBarWidth - Edge * 2));

        private int CellsWidth => Math.Min(340, CardWidth * 2 / 5);

        private int TextWidth => CardWidth - Pad * 2 - CellsWidth - CellGap * 2;

        private void Measure()
        {
            int width = CardWidth;
            if (_measured == width)
                return;

            _measured = width;
            int line = CardText.Measure("X", Look.Small, 100), y = TopEdge;
            if (_title.Length > 0)
                y += CardText.Measure(_title, TitleFont, width);
            if (_about.Length > 0)
                y += 4 + CardText.Measure(_about, AboutFont, width);
            foreach (var group in _groups)
            {
                y += group == _groups[0] ? 20 : CardGap;
                group.Top = y;
                y += Pad + Look.Title.Height + 7;
                foreach (var row in group.Settings)
                {
                    int lines = LinesOf(row.About, TextWidth);
                    row.Cut = lines > AboutLines;
                    row.AboutHeight = Math.Min(lines, AboutLines) * line;
                    row.TextHeight = Look.Text.Height + (lines > 0 ? row.AboutHeight + 2 : 0);
                    row.Top = y;
                    row.Height = Math.Max(Look.FieldHeight, row.TextHeight) + RowPad * 2;
                    y += row.Height;
                }

                y += Pad / 2;
                group.Bottom = y;
            }

            _length = y + Edge;
        }

        // the small letters' widths, as they are drawn
        private static readonly Dictionary<char, int> Widths = new Dictionary<char, int>();

        // How many lines what a setting does takes, broken at its spaces as it is drawn. Adding up the letters takes next to no
        // time, where having Windows measure a thousand such texts takes a quarter of a second.
        private static int LinesOf(string text, int room)
        {
            if (string.IsNullOrEmpty(text))
                return 0;

            int lines = 1, at = 0, word = 0, space = WidthOf(' ');
            for (int i = 0; i <= text.Length; i++)
            {
                if (i < text.Length && text[i] != ' ')
                {
                    word += WidthOf(text[i]);
                    continue;
                }

                if (at > 0 && at + word > room)
                {
                    lines++;
                    at = 0;
                }

                at += word + space;
                word = 0;
            }

            return lines;
        }

        private static int WidthOf(char letter)
        {
            if (!Widths.TryGetValue(letter, out int width))
                Widths[letter] = width = TextRenderer.MeasureText(CardText.Ruler, new string(letter, 8), Look.Small, Size.Empty,
                    TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width / 8;
            return width;
        }

        private void Arrange()
        {
            if (Width <= 0 || Height <= 0)
                return;

            // the setting at the top stays there where another width has them wrap otherwise
            var top = _offset > 0 ? _rows.FirstOrDefault(a => a.Top + a.Height > _offset) : null;
            double into = top == null ? 0 : _offset - top.Top;
            Measure();
            if (top != null)
                _target = _offset = top.Top + into;
            _target = Within(_target);
            _offset = Within(_offset);

            _bar.SetBounds(Width - _bar.Width, 0, _bar.Width, Height);
            _bar.Value = Math.Min(_bar.Value, MostOffset);
            _bar.Maximum = Math.Max(0, _length - 1);
            _bar.LargeChange = Height;
            _bar.SmallChange = WheelLine;
            _bar.Value = (int) _offset;
            _bar.Visible = MostOffset > 0;
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            Arrange();
            base.OnSizeChanged(e);
        }

        protected override IEnumerable<Cell> AllCells => _rows.Where(a => a.Cells != null).SelectMany(a => a.Cells);

        protected override bool Boxed => true;

        public override Color BackColor
        {
            get { return Look.Page; }
            set { }
        }

        protected override Color BackOf(Place place) => Look.Surface;

        protected override IEnumerable<Place> PlacesFor(int width)
        {
            Measure();
            var places = new List<Place>();
            // the one the keyboard is in goes on with it wherever it has been scrolled to
            int from = (int) _offset, current = CurrentRow;
            for (int i = 0; i < _rows.Length; i++)
            {
                var row = _rows[i];
                int away = Math.Max(from - row.Top - row.Height, row.Top - from - Height);
                if (away > Near && i != current)
                {
                    // not at once, for one that is soon back
                    if (away > Near + Height)
                        Drop(row);
                    continue;
                }

                if (row.Cells == null)
                {
                    row.Cells = row.Make();
                    foreach (var cell in row.Cells)
                        cell.Surface = this;
                }

                int WidthOf(Cell cell) => cell.Width > 0 ? cell.Width : cell.Wanted;
                var shown = row.Cells.Where(a => a.Visible).Reverse().ToList();
                // what is only to be read goes where there isn't room for all of them
                if (shown.Sum(a => WidthOf(a) + CellGap) - CellGap > CellsWidth)
                    shown.RemoveAll(a => a is ValueCell);
                int right = Edge + CardWidth - Pad, left = right - CellsWidth, at = places.Count;
                foreach (var cell in shown)
                {
                    int wide = Math.Max(22, Math.Min(WidthOf(cell), right - left));
                    places.Insert(at, new Place
                    {
                        Cell = cell, At = new Rectangle(right - wide, row.Top - from + (row.Height - Look.FieldHeight) / 2, wide, Look.FieldHeight), Row = i
                    });
                    right -= wide + CellGap;
                }
            }

            return places;
        }

        protected override int RowAt(int y)
        {
            int at = y + (int) _offset;
            return Array.FindIndex(_rows, a => at >= a.Top && at < a.Top + a.Height);
        }

        protected override (string Text, Rectangle At) TipAt(Point at)
        {
            int index = RowAt(at.Y);
            var name = new Rectangle(Edge + Pad, 0, TextWidth, 0);
            if (index < 0 || !_rows[index].Cut || at.X < name.Left || at.X >= name.Right)
                return (null, Rectangle.Empty);
            return (Cell.Wrap(_rows[index].About, 100), new Rectangle(name.X, _rows[index].Top - (int) _offset, name.Width, _rows[index].Height));
        }

        #endregion

        #region Scrolling

        private int MostOffset => Math.Max(0, _length - Height);

        private double Within(double offset) => Math.Max(0, Math.Min(MostOffset, offset));

        private void JumpTo(double offset)
        {
            _ease.Stop();
            _offset = _target = Within(offset);
            Moved();
        }

        private void EaseTo(double offset)
        {
            _target = Within(offset);
            // a long way off, only the last of it is seen
            double most = Height * 2;
            _offset = Math.Max(_target - most, Math.Min(_target + most, _offset));
            if (_ease.Enabled || _target == _offset)
                return;
            _clock.Restart();
            _ease.Start();
        }

        private void Ease()
        {
            double ms = _clock.Elapsed.TotalMilliseconds;
            _clock.Restart();
            _offset += (_target - _offset) * (1 - Math.Exp(-ms / EaseMs));
            if (Math.Abs(_target - _offset) < 0.5)
            {
                _offset = _target;
                _ease.Stop();
            }

            Moved();
        }

        private void Moved()
        {
            _bar.Value = (int) _offset;
            LayOut();
            Update();
            if (_ease.Enabled || !IsHandleCreated)
                return;
            // another is under the pointer once it has stopped
            var at = PointToClient(MousePosition);
            if (ClientRectangle.Contains(at) && MouseButtons == MouseButtons.None)
                OnMouseMove(new MouseEventArgs(MouseButtons.None, 0, at.X, at.Y, 0));
        }

        protected override void ScrollTo(Rectangle at)
        {
            if (at.Top < Edge)
                EaseTo(_offset + at.Top - Edge);
            else if (at.Bottom > Height - Edge)
                EaseTo(_offset + at.Bottom + Edge - Height);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (e is HandledMouseEventArgs handled)
                handled.Handled = true;
            int lines = SystemInformation.MouseWheelScrollLines;
            EaseTo(_target - e.Delta / 120.0 * (lines < 0 ? Height : lines * WheelLine));
            base.OnMouseWheel(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Handled)
                return;

            int page = Math.Max(WheelLine, Height - WheelLine * 2);
            switch (e.KeyCode)
            {
                case Keys.Up:
                case Keys.Down:
                    EaseTo(_target + (e.KeyCode == Keys.Up ? -WheelLine : WheelLine));
                    break;
                case Keys.PageUp:
                case Keys.PageDown:
                    EaseTo(_target + (e.KeyCode == Keys.PageUp ? -page : page));
                    break;
                case Keys.Home:
                case Keys.End:
                    EaseTo(e.KeyCode == Keys.Home ? 0 : _length);
                    break;
                default:
                    return;
            }

            e.Handled = true;
        }

        #endregion

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Color back = Look.Surface, page = Look.Page;
            g.Clear(page);
            int from = (int) _offset, wide = CardWidth, y = TopEdge - from;
            if (y + _groups.Select(a => a.Top).FirstOrDefault() > -Edge)
            {
                int title = _title.Length == 0 ? 0 : CardText.Measure(_title, TitleFont, wide);
                TextRenderer.DrawText(g, _title, TitleFont, new Rectangle(Edge, y, wide, title), Look.Ink, CardText.Wrapped);
                y += title + 4;
                int about = _about.Length == 0 ? 0 : CardText.Measure(_about, AboutFont, wide);
                TextRenderer.DrawText(g, _about, AboutFont, new Rectangle(Edge, y, wide, about), Look.Blend(page, Look.Ink, 0.7), CardText.Wrapped);
                if (_rows.Length == 0)
                    TextRenderer.DrawText(g, EmptyText, AboutFont, new Rectangle(Edge, y + about + 20, wide, 60), Look.Ink, CardText.Wrapped);
            }

            foreach (var group in _groups)
            {
                if (group.Bottom < from || group.Top > from + Height)
                    continue;

                // no more of a long one than there is to see of it
                Look.DrawCard(g, Rectangle.FromLTRB(Edge, Math.Max(-Edge, group.Top - from), Edge + wide, Math.Min(Height + Edge, group.Bottom - from)));
                DrawName(g, group.Title, Look.Title, group.Detail, Look.Ink, new Rectangle(Edge + Pad, group.Top - from + Pad, wide - Pad * 2, Look.Title.Height));
                foreach (var row in group.Settings)
                {
                    if (row.Top + row.Height >= from && row.Top <= from + Height)
                        DrawRow(g, row, row.Top - from, row != group.Settings[0]);
                }
            }

            PaintCells(g, e.ClipRectangle);
            if (from == 0)
                return;
            // what is over it stays there
            using (var line = new SolidBrush(Look.Line(page)))
                g.FillRectangle(line, 0, 0, Width, 1);
        }

        private void DrawRow(Graphics g, ListedSetting row, int top, bool apart)
        {
            var back = Look.Surface;
            if (apart)
            {
                using (var line = new Pen(Look.Line(back)))
                    g.DrawLine(line, Edge + Pad, top, Edge + CardWidth - Pad, top);
            }

            int y = top + (row.Height - row.TextHeight) / 2;
            DrawName(g, row.Name, Look.Text, row.Detail, Look.Ink, new Rectangle(Edge + Pad, y, TextWidth, Look.Text.Height));
            if (row.AboutHeight > 0)
                Look.DrawLines(g, row.About, Look.Small, Look.Blend(back, Look.Ink, 0.6),
                    new Rectangle(Edge + Pad, y + Look.Text.Height + 2, TextWidth, row.AboutHeight + 1), pad: 0);
        }

        // a name, and what is small after it on the same line, which a long name leaves its room
        private static void DrawName(Graphics g, string name, Font font, string detail, Color ink, Rectangle r)
        {
            int small = string.IsNullOrEmpty(detail) ? 0 : Look.WidthOf(detail, Look.Small) + 10, wide = Math.Min(Look.WidthOf(name, font), r.Width - small);
            Look.DrawText(g, name, font, ink, new Rectangle(r.X, r.Y, wide + 1, r.Height), pad: 0);
            if (small > 0)
                Look.DrawText(g, detail, Look.Small, Look.Blend(Look.Surface, Look.Ink, 0.45), new Rectangle(r.X + wide + 10, r.Y, small, r.Height + 1), pad: 0);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _ease.Dispose();
            base.Dispose(disposing);
        }
    }
}
