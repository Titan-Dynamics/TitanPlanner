using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using MissionPlanner.Controls.Logs;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls
{
    /// <summary>What a <see cref="CardPage"/> stacks: it is given a width, and says how high that makes it.</summary>
    public interface ICardRow
    {
        int HeightFor(int width);
    }

    /// <summary>
    /// A page of cards: its title, what it is for, and rows under them (<see cref="ActionCard"/>, <see cref="SettingsCard"/>,
    /// <see cref="CardGrid"/>), no wider than is easy to read. It scrolls where they don't fit. Its rows draw themselves in the
    /// theme's colors. A pane beside others is one too (<see cref="Tight"/>).
    /// </summary>
    public sealed class CardPage : Panel
    {
        /// <summary>How wide a page's rows are at most, so they read easily on a wide screen.</summary>
        internal const int MaxWidth = 1000;

        private readonly List<(Control Control, int Gap)> _rows = new List<(Control, int)>();
        private readonly Control _corner;
        private readonly int _titles;

        /// <param name="title">Its title, or null for a pane that has it elsewhere, as a tab does.</param>
        /// <param name="corner">A control at the right of the title, or null.</param>
        public CardPage(string title = null, string about = null, Control corner = null)
        {
            DoubleBuffered = true;
            AutoScroll = true;
            Dock = DockStyle.Fill;

            if (title != null)
                Add(new CardText(title, 15F, FontStyle.Bold), 0);
            if (about != null)
                Add(new CardText(about, 9.5F, dim: true), 4);
            _titles = _rows.Count;
            _corner = corner;
            if (corner != null)
                Controls.Add(corner);
        }

        /// <summary>For a pane beside others, not a page: as wide as that is, with less space around its rows.</summary>
        public bool Tight { get; set; }

        /// <summary>How wide its rows are at most: as is easy to read, or as wide as the pane for a tight one.</summary>
        public int MostWidth { get; set; }
        /// <summary>Whether its last row reaches down to its end where there is room, as a log or a long table does.</summary>
        public bool FillsDown { get; set; }

        /// <summary>Whether its title and what it is for show: not in a window of its own, which has the title.</summary>
        public bool ShowsTitle
        {
            get { return _showsTitle; }
            set
            {
                _showsTitle = value;
                for (int i = 0; i < _titles; i++)
                    _rows[i].Control.Visible = value;
                if (_corner != null)
                    _corner.Visible = value;
                PerformLayout();
            }
        }

        private bool _showsTitle = true;

        private int Edge => Tight ? 8 : 24;

        // over its first row, less than at its sides: a page's title near the top, level with the menu beside it
        private int Top => Tight ? 8 : 12;

        /// <summary>From where to where its rows go across it.</summary>
        internal (int Left, int Right) Across => (Edge, Edge + RowWidth(ClientSize.Width));

        /// <summary>How narrow its rows go at least, a table's columns' width: it scrolls sideways where it is narrower.</summary>
        public int LeastWidth { get; set; }

        private int RowWidth(int width)
        {
            return Math.Max(Math.Max(300, LeastWidth), Math.Min(MostWidth > 0 ? MostWidth : Tight ? int.MaxValue : MaxWidth, width - Edge * 2));
        }

        /// <summary>How high it is with all of its rows, at a width, for a window that is as high as its page.</summary>
        public int HeightFor(int width)
        {
            return Places(RowWidth(width)).Select(a => a.Bounds.Bottom).DefaultIfEmpty(Top).Max() + Edge;
        }

        /// <summary>How big it is with its rows this wide and all of it showing, for a window as big as its page.</summary>
        public Size SizeFor(int rowsWidth)
        {
            int width = Math.Max(rowsWidth, LeastWidth) + Edge * 2;
            return new Size(width, HeightFor(width));
        }

        /// <summary>A section's name, over its rows.</summary>
        public void AddHeading(string text)
        {
            Add(new CardText(text, 10.5F, FontStyle.Bold), 26);
        }

        /// <param name="gap">The space over it.</param>
        public void Add<T>(T row, int gap = 12) where T : Control, ICardRow
        {
            _rows.Add((row, gap));
            Controls.Add(row);
            row.VisibleChanged += (s, e) =>
            {
                if (Visible)
                    PerformLayout();
            };
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            PerformLayout();
        }

        // to a button only as Tab gets to it: a window opened or resized isn't to scroll to the one that has the keyboard
        protected override Point ScrollToControl(Control activeControl)
        {
            return ShowFocusCues ? base.ScrollToControl(activeControl) : DisplayRectangle.Location;
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            // not while it is being filled, before it is on anything
            if (Parent == null)
            {
                base.OnLayout(e);
                return;
            }

            // again where that has a scroll bar come or go, which leaves another width
            for (int i = 0, wide = -1; i < 3 && wide != ClientSize.Width; i++)
            {
                wide = ClientSize.Width;
                PlaceRows();
                base.OnLayout(e);
            }
        }

        // where each row that shows goes, before the page is scrolled
        private IEnumerable<(Control Row, Rectangle Bounds)> Places(int width)
        {
            int y = Top;
            for (int i = 0; i < _rows.Count; i++)
            {
                var control = _rows[i].Control;
                // one the page has hidden; while the page itself is, they all say they are, so the title is gone by what it knows
                if (Visible && !control.Visible || i < _titles && !_showsTitle)
                    continue;
                // the title and what it is for, clear of the corner's
                int wide = i < _titles && _corner != null ? width - _corner.Width - Edge : width;
                int high = ((ICardRow) control).HeightFor(wide);
                // one with nothing to say takes no room, and the first under a hidden title goes at the top
                y += high > 0 && (i != _titles || _showsTitle) ? _rows[i].Gap : 0;
                yield return (control, new Rectangle(Edge, y, wide, high));
                y += high;
            }
        }

        private void PlaceRows()
        {
            int width = Across.Right - Across.Left;
            var places = Places(width).ToList();
            int end = places.Select(a => a.Bounds.Bottom).DefaultIfEmpty(Top).Max();
            for (int i = 0; i < places.Count; i++)
            {
                var (control, at) = places[i];
                if (FillsDown && i == places.Count - 1)
                    at.Height = Math.Max(at.Height, ClientSize.Height - Edge - at.Y);
                control.SetBounds(at.X + AutoScrollPosition.X, at.Y + AutoScrollPosition.Y, at.Width, at.Height);
            }

            if (_corner != null)
                _corner.Location = new Point(Edge + width - _corner.Width + AutoScrollPosition.X, Top - 4 + AutoScrollPosition.Y);

            var room = new Size(LeastWidth > 0 ? LeastWidth + Edge * 2 : 0, end + Edge);
            if (AutoScrollMinSize != room)
                AutoScrollMinSize = room;
        }

        /// <summary>Has what a row is in lay itself out again, up to the page: it can be another height now.</summary>
        internal static void LayOutAround(Control row)
        {
            for (var parent = row.Parent; parent is ICardRow || parent is CardPage; parent = parent.Parent)
                parent.PerformLayout();
        }
    }

    /// <summary>Cards one under another, as one column of a <see cref="CardGrid"/>. The last reaches down to the column's end.</summary>
    public sealed class CardStack : Panel, ICardRow
    {
        private readonly Control[] _cards;

        public CardStack(params Control[] cards)
        {
            DoubleBuffered = true;
            _cards = cards;
            Controls.AddRange(cards);
            foreach (var card in cards)
                card.VisibleChanged += (s, e) =>
                {
                    if (Visible)
                        CardPage.LayOutAround(card);
                };
        }

        /// <summary>For a pane beside others, not a page: less space between them.</summary>
        public bool Tight { get; set; }

        // where each goes in the width, and down to a height; while the stack itself is hidden they all say they are
        private IEnumerable<(Control Card, Rectangle At)> Places(int width, int height = 0)
        {
            var shown = _cards.Where(a => !Visible || a.Visible).Select(a => (Card: a, High: ((ICardRow) a).HeightFor(width)))
                .Where(a => a.High > 0).ToList();
            int y = 0;
            for (int i = 0; i < shown.Count; i++)
            {
                int high = i == shown.Count - 1 ? Math.Max(shown[i].High, height - y) : shown[i].High;
                yield return (shown[i].Card, new Rectangle(0, y, width, high));
                y += high + (Tight ? 8 : 12);
            }
        }

        public int HeightFor(int width)
        {
            return Places(width).Select(a => a.At.Bottom).DefaultIfEmpty().Max();
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            if (Parent != null)
            {
                foreach (var (card, at) in Places(Width, Height))
                    card.Bounds = at;
            }

            base.OnLayout(e);
        }
    }

    /// <summary>
    /// Cards side by side, in as many columns as fit: in rows of one height whose columns divide the cards, so none is left
    /// under a full row; or as tiles (<see cref="Tiled"/>), or each as high as it is itself (<see cref="Packed"/>). The others
    /// close up round one that is hidden.
    /// </summary>
    public sealed class CardGrid : Panel, ICardRow
    {
        // the most a packed card is drawn out by to end with those beside it
        private const int Near = 80;

        private readonly int _least;
        private Control[] _cards;

        /// <param name="least">The least width of a card.</param>
        public CardGrid(int least, params Control[] cards)
        {
            DoubleBuffered = true;
            _least = least;
            Take(cards);
        }

        private List<Control> _placed = new List<Control>();

        // and lays them out again as one is hidden, which leaves no gap, or shown
        private void Take(Control[] cards)
        {
            _cards = cards;
            Controls.AddRange(cards);
            foreach (var card in cards)
                card.VisibleChanged += (s, e) =>
                {
                    if (Visible && card.Parent == this && !Shown.SequenceEqual(_placed))
                        CardPage.LayOutAround(card);
                };
        }

        // while the grid itself is hidden they all say they are
        private List<Control> Shown => _cards.Where(a => !Visible || a.Visible).ToList();

        /// <summary>
        /// For cards hidden by a search: the rest stay as wide as they were, where otherwise they share the room of the hidden.
        /// </summary>
        public bool KeepsColumns { get; set; }

        /// <summary>For tiles: as many across as fit, however many there are, and what is over in a short last row.</summary>
        public bool Tiled { get; set; }

        /// <summary>
        /// For cards of settings, which come and go, and tables: each as high as it is and under the shortest column so far.
        /// Ones side by side that end near each other still end together, so the next line up. A hidden one takes no room.
        /// </summary>
        public bool Packed { get; set; }

        /// <summary>For packed cards: one alone on the last line, under the others, as wide as all the columns.</summary>
        public bool WideLast { get; set; }

        /// <summary>For a pane beside others, not a page: less space between them.</summary>
        public bool Tight { get; set; }

        /// <summary>How the width is shared where all the cards are in one row: a share for each, or null for all the same.</summary>
        public int[] Shares { get; set; }

        private int Gap => Tight ? 8 : 12;

        /// <summary>Puts others in place of its cards.</summary>
        public void SetCards(params Control[] cards)
        {
            var old = _cards;
            SuspendLayout();
            Controls.Clear();
            Take(cards);
            foreach (var card in old)
                card.Dispose();
            ResumeLayout(true);
            CardPage.LayOutAround(this);
        }

        private int ColumnsIn(int width, int shown)
        {
            int columns = Math.Max(1, (width + Gap) / (_least + Gap));
            if (Tiled)
                return columns;
            columns = Math.Max(1, Math.Min(KeepsColumns ? _cards.Length : shown, columns));
            while (!Packed && shown % columns != 0)
                columns--;
            return columns;
        }

        // where each goes in the width
        private IEnumerable<(Control Card, Rectangle At)> Places(int width)
        {
            var cards = Shown;
            int columns = ColumnsIn(width, cards.Count);
            // each card shown with its own share, which a hidden one's room goes to the rest by
            var shares = Shares != null && Shares.Length == _cards.Length && columns == cards.Count
                ? cards.Select(a => Shares[Array.IndexOf(_cards, a)]).ToArray()
                : null;
            int Left(int column) => shares != null ? (width + Gap) * shares.Take(column).Sum() / shares.Sum() : column * (width + Gap) / columns;
            Rectangle Place(Control card, int column, int top)
            {
                int wide = Left(column + 1) - Gap - Left(column);
                return new Rectangle(Left(column), top, wide, ((ICardRow) card).HeightFor(wide));
            }

            if (Packed)
            {
                var ends = new int[columns];
                for (int i = 0; i < cards.Count; i += columns)
                {
                    if (WideLast && columns > 1 && i == cards.Count - 1)
                    {
                        int top = ends.Max();
                        yield return (cards[i], new Rectangle(0, top, width, ((ICardRow) cards[i]).HeightFor(width)));
                        yield break;
                    }

                    var row = new List<(Control Card, int Column, Rectangle At)>();
                    foreach (var card in cards.Skip(i).Take(columns))
                    {
                        int column = Enumerable.Range(0, columns).Where(a => row.All(b => b.Column != a)).OrderBy(a => ends[a]).First();
                        row.Add((card, column, Place(card, column, ends[column])));
                    }

                    int last = row.Max(a => a.At.Bottom);
                    foreach (var (card, column, at) in row)
                    {
                        int bottom = last - at.Bottom <= Near ? last : at.Bottom;
                        ends[column] = bottom + Gap;
                        yield return (card, Rectangle.FromLTRB(at.Left, at.Top, at.Right, bottom));
                    }
                }

                yield break;
            }

            int y = 0;
            for (int i = 0; i < cards.Count; i += columns)
            {
                var row = cards.Skip(i).Take(columns).Select((a, j) => (Card: a, At: Place(a, j, y))).ToList();
                int high = row.Max(a => a.At.Height);
                foreach (var (card, at) in row)
                    yield return (card, new Rectangle(at.X, at.Y, at.Width, high));
                y += high + Gap;
            }
        }

        public int HeightFor(int width)
        {
            return Places(width).Select(a => a.At.Bottom).DefaultIfEmpty().Max();
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            // not while it is being filled, before it is on a page
            if (Parent != null)
            {
                _placed = Shown;
                foreach (var (card, at) in Places(Width))
                    card.Bounds = at;
            }

            base.OnLayout(e);
        }
    }

    /// <summary>
    /// Something of another kind among cards (a map, graph, picture, table or log) as a row of a page or beside the cards of a
    /// grid: as high as it is given, or as a row of a page is (a table, as its rows come and go), or as its place in a grid is.
    /// Given a title, empty for none, it is in a card under that and what it is for.
    /// </summary>
    public sealed class CardFrame : Panel, ICardRow
    {
        private const int Pad = 16;

        private readonly string _title, _about;
        private readonly Control _inside;
        private readonly int _height;

        /// <param name="height">How high what is in it is, where it isn't a row of a page itself; its width is the frame's.</param>
        /// <param name="title">The card's title: null for no card, and empty for a card without one.</param>
        /// <param name="about">What is in it, under the title.</param>
        public CardFrame(Control inside, int height, string title = null, string about = null)
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            _title = title;
            _about = about;
            _inside = inside;
            _height = height;
            inside.Dock = DockStyle.None;
            inside.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            Controls.Add(inside);
        }

        /// <summary>Whether it is a card, which what is in it is on.</summary>
        internal bool Carded => _title != null;

        public override Color BackColor
        {
            get { return Carded ? Look.Surface : Parent?.BackColor ?? Look.Page; }
            set { }
        }

        private int Head(int width)
        {
            if (!Carded)
                return 0;
            int y = Pad;
            if (_title.Length > 0)
                y += Look.Title.Height + 4;
            if (!string.IsNullOrEmpty(_about))
                y += CardText.Measure(_about, Look.Text, Math.Max(1, width - Pad * 2)) + 4;
            return y > Pad ? y + 8 : y;
        }

        private int Around => Carded ? Pad : 0;

        public int HeightFor(int width)
        {
            int inside = _inside is ICardRow row ? row.HeightFor(Math.Max(1, width - Around * 2)) : _height;
            return Head(width) + inside + Around;
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            int head = Head(Width);
            _inside.Bounds = new Rectangle(Around, head, Math.Max(0, Width - Around * 2), Math.Max(0, Height - head - Around));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (!Carded)
            {
                base.OnPaint(e);
                return;
            }

            var g = e.Graphics;
            g.Clear(Parent?.BackColor ?? Look.Page);
            Look.DrawCard(g, ClientRectangle);
            int y = Pad, wide = Math.Max(1, Width - Pad * 2);
            if (_title.Length > 0)
            {
                TextRenderer.DrawText(g, _title, Look.Title, new Rectangle(Pad, y, wide, Look.Title.Height), Look.Ink, CardText.Wrapped);
                y += Look.Title.Height + 4;
            }

            if (!string.IsNullOrEmpty(_about))
                TextRenderer.DrawText(g, _about, Look.Text, new Rectangle(Pad, y, wide, CardText.Measure(_about, Look.Text, wide)),
                    Look.Dim(Look.Surface), CardText.Wrapped);
        }
    }

    /// <summary>Text on a page of cards, wrapped to its width.</summary>
    public sealed class CardText : Control, ICardRow
    {
        internal const TextFormatFlags Wrapped =
            TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.Left;

        private readonly bool _dim;

        public CardText(string text, float size, FontStyle style = FontStyle.Regular, bool dim = false)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            _dim = dim;
            Font = new Font("Segoe UI", size, style);
            Text = text;
        }

        public int HeightFor(int width)
        {
            return Measure(Text, Font, width);
        }

        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            CardPage.LayOutAround(this);
            Invalidate();
        }

        // kept, as a page measures its texts over and over while it is laid out, and each takes a while
        private static readonly Dictionary<(string, Font, int), int> Measured = new Dictionary<(string, Font, int), int>();

        // measured for something to draw on, as they are drawn: without it they are given room at their sides
        internal static readonly Graphics Ruler = Graphics.FromImage(new Bitmap(1, 1));

        internal static int Measure(string text, Font font, int width)
        {
            if (Measured.TryGetValue((text, font, width), out int high))
                return high;
            if (Measured.Count > 5000)
                Measured.Clear();
            return Measured[(text, font, width)] =
                TextRenderer.MeasureText(Ruler, text, font, new Size(Math.Max(1, width), int.MaxValue), Wrapped).Height;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var back = Parent?.BackColor ?? ThemeManager.BGColor;
            e.Graphics.Clear(back);
            TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle,
                LogStyle.Blend(back, ThemeManager.TextColor, _dim ? 0.7 : 1), Wrapped);
        }
    }

    /// <summary>A warning on a page of cards: its text in a box outlined and tinted in a color. None while it is empty.</summary>
    public sealed class CardWarning : Control, ICardRow
    {
        private const int Pad = 12;

        /// <summary>In amber in place of red, for something to know rather than to put right.</summary>
        public bool Mild { get; set; }

        public CardWarning()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            Font = new Font("Segoe UI", 9.5F);
        }

        public int HeightFor(int width)
        {
            return Text.Length == 0 ? 0 : CardText.Measure(Text, Font, width - Pad * 2) + Pad * 2;
        }

        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            CardPage.LayOutAround(this);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var page = Parent?.BackColor ?? ThemeManager.BGColor;
            var color = Mild ? LogStyle.Warning : LogStyle.Error;
            ActionCard.PaintCard(e.Graphics, this, color, LogStyle.Blend(page, color, 0.16));
            TextRenderer.DrawText(e.Graphics, Text, Font, new Rectangle(Pad, Pad, Width - Pad * 2, Height - Pad * 2),
                ThemeManager.TextColor, CardText.Wrapped);
        }
    }
}
