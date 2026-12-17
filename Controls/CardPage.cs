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
    /// A Setup page of cards (Install Firmware, Security): its title, what it is for, and rows under them
    /// (<see cref="ActionCard"/>, <see cref="CardGrid"/>), no wider than is easy to read. It scrolls where they don't fit.
    /// Its rows draw themselves in the theme's colors.
    /// </summary>
    public sealed class CardPage : Panel
    {
        private const int MaxWidth = 1000;
        private const int Edge = 24;

        private readonly List<(Control Control, int Gap)> _rows = new List<(Control, int)>();
        private readonly Control _corner;

        /// <param name="corner">A control at the right of the title, or null.</param>
        public CardPage(string title, string about, Control corner = null)
        {
            DoubleBuffered = true;
            AutoScroll = true;
            Dock = DockStyle.Fill;

            Add(new CardText(title, 15F, FontStyle.Bold), 0);
            Add(new CardText(about, 9.5F, dim: true), 4);
            _corner = corner;
            if (corner != null)
                Controls.Add(corner);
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
            int width = Math.Max(300, Math.Min(MaxWidth, ClientSize.Width - Edge * 2));
            int y = Edge;
            for (int i = 0; i < _rows.Count; i++)
            {
                var control = _rows[i].Control;
                // one the page has hidden; while the page itself is, they all say they are
                if (Visible && !control.Visible)
                    continue;
                // the title and what it is for, clear of the corner's
                int wide = i < 2 && _corner != null ? width - _corner.Width - Edge : width;
                int high = ((ICardRow) control).HeightFor(wide);
                // one with nothing to say takes no room
                y += high > 0 ? _rows[i].Gap : 0;
                control.SetBounds(Edge + AutoScrollPosition.X, y + AutoScrollPosition.Y, wide, high);
                y += high;
            }

            if (_corner != null)
                _corner.Location = new Point(Edge + width - _corner.Width + AutoScrollPosition.X, Edge - 4 + AutoScrollPosition.Y);

            var room = new Size(0, y + Edge);
            if (AutoScrollMinSize != room)
                AutoScrollMinSize = room;
            base.OnLayout(e);
        }
    }

    /// <summary>Cards side by side, all of a width and each row's of a height, in as many columns as fit.</summary>
    public sealed class CardGrid : Panel, ICardRow
    {
        private const int Gap = 12;

        private readonly int _least;
        private readonly Control[] _cards;

        /// <param name="least">The least width of a card.</param>
        public CardGrid(int least, params Control[] cards)
        {
            DoubleBuffered = true;
            _least = least;
            _cards = cards;
            Controls.AddRange(cards);
        }

        // where each goes in the width; its columns divide the cards, for no row of one under a full one
        private IEnumerable<(Control Card, Rectangle At)> Places(int width)
        {
            int columns = Math.Max(1, Math.Min(_cards.Length, (width + Gap) / (_least + Gap)));
            while (_cards.Length % columns != 0)
                columns--;

            int Left(int column) => column * (width + Gap) / columns;
            int y = 0;
            for (int i = 0; i < _cards.Length; i += columns)
            {
                int high = _cards.Skip(i).Take(columns).Max(a => ((ICardRow) a).HeightFor(Left(1) - Gap));
                for (int j = 0; j < columns; j++)
                    yield return (_cards[i + j], new Rectangle(Left(j), y, Left(j + 1) - Gap - Left(j), high));
                y += high + Gap;
            }
        }

        public int HeightFor(int width)
        {
            return Places(width).Max(a => a.At.Bottom);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            foreach (var (card, at) in Places(Width))
                card.Bounds = at;
            base.OnLayout(e);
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

        internal static int Measure(string text, Font font, int width)
        {
            return TextRenderer.MeasureText(text, font, new Size(Math.Max(1, width), int.MaxValue), Wrapped).Height;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var back = Parent?.BackColor ?? ThemeManager.BGColor;
            e.Graphics.Clear(back);
            TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle,
                LogStyle.Blend(back, ThemeManager.TextColor, _dim ? 0.7 : 1), Wrapped);
        }
    }

    /// <summary>A warning on a page of cards: its text in a box outlined and tinted in red. None while it is empty.</summary>
    public sealed class CardWarning : Control, ICardRow
    {
        private const int Pad = 12;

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
            Parent?.PerformLayout();
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var page = Parent?.BackColor ?? ThemeManager.BGColor;
            ActionCard.PaintCard(e.Graphics, this, LogStyle.Error, LogStyle.Blend(page, LogStyle.Error, 0.16));
            TextRenderer.DrawText(e.Graphics, Text, Font, new Rectangle(Pad, Pad, Width - Pad * 2, Height - Pad * 2),
                ThemeManager.TextColor, CardText.Wrapped);
        }
    }
}
