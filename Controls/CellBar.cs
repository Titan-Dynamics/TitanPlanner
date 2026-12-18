using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// A bar along the foot of a <see cref="CardPage"/>, for what has to be in reach wherever the page is scrolled to: a line
    /// or two on what is going on, and at the right its <see cref="Cell"/>s, such as a Stop, level with the page's cards. It
    /// goes under the page, or over it (<see cref="AtTop"/>): add it after.
    /// </summary>
    public sealed class CellBar : CellSurface
    {
        private const int Pad = 8, Gap = 8;

        private readonly CardPage _page;
        private readonly Cell[] _cells;
        private bool _wrong;

        public CellBar(CardPage page, params Cell[] cells)
        {
            _page = page;
            _cells = cells;
            foreach (var cell in cells)
                cell.Surface = this;
            Dock = DockStyle.Bottom;
            Height = 56;
            // a scroll bar comes or goes
            page.Layout += (s, e) => LayOut();
        }

        protected override IEnumerable<Cell> AllCells => _cells;

        /// <summary>
        /// Along the page's top in place of its foot, for a pane whose actions come first: in the page's color, its cells from
        /// the left in their order and its text after them.
        /// </summary>
        public bool AtTop
        {
            get { return Dock == DockStyle.Top; }
            set
            {
                Dock = value ? DockStyle.Top : DockStyle.Bottom;
                Invalidate();
            }
        }

        // where what is on it starts down, clear of its line, which one at the top hasn't
        private int Inside => AtTop ? 0 : 1;

        protected override bool Boxed => true;

        /// <summary>Whether its text is of something that went wrong, which tints it in red.</summary>
        public bool Wrong
        {
            get { return _wrong; }
            set
            {
                if (_wrong == value)
                    return;
                _wrong = value;
                Invalidate();
            }
        }

        // what is in it is drawn on the bar
        public override Color BackColor
        {
            get
            {
                var back = AtTop ? Look.Page : Look.Surface;
                return _wrong ? Look.Blend(back, Look.Error, 0.16) : back;
            }
            set { }
        }

        protected override Color BackOf(Place place) => BackColor;

        // from the right; a button that stops something is as high as the bar lets it
        protected override IEnumerable<Place> PlacesFor(int width)
        {
            var places = new List<Place>();
            if (AtTop)
            {
                int left = _page.Across.Left;
                foreach (var cell in _cells.Where(a => a.Visible))
                {
                    int own = cell.Width > 0 ? cell.Width : cell.Wanted;
                    places.Add(new Place {Cell = cell, At = new Rectangle(left, (Height - Look.FieldHeight) / 2, own, Look.FieldHeight), Row = -1});
                    left += own + Gap;
                }

                return places;
            }

            int right = _page.Across.Right;
            foreach (var cell in _cells.Where(a => a.Visible).Reverse())
            {
                int wide = cell.Width > 0 ? cell.Width : cell.Wanted;
                int high = cell is ButtonCell button && button.Tone == ButtonTone.Stop ? Height - 1 - Pad * 2 : Look.FieldHeight;
                places.Add(new Place {Cell = cell, At = new Rectangle(right - wide, Inside + (Height - 1 - high) / 2, wide, high), Row = -1});
                right -= wide + Gap;
            }

            places.Reverse();
            return places;
        }

        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var back = BackColor;
            g.Clear(back);
            if (!AtTop)
            {
                using (var line = new Pen(_wrong ? Look.Error : Look.Line(back)))
                    g.DrawLine(line, 0, 0, Width, 0);
            }

            // the text beside the cells: at their left at the foot, after them at the top
            int left = AtTop && Places.Count > 0 ? Places[Places.Count - 1].At.Right + Gap * 2 : _page.Across.Left;
            int right = !AtTop && Places.Count > 0 ? Places[0].At.X - Gap * 2 : _page.Across.Right;
            var room = new Rectangle(left, Inside, Math.Max(0, right - left), Height - Inside);
            int high = Math.Min(room.Height, CardText.Measure(Text, Look.Text, room.Width));
            TextRenderer.DrawText(g, Text, Look.Text, new Rectangle(room.X, room.Y + (room.Height - high) / 2, room.Width, high),
                _wrong ? Look.Ink : Look.Dim(back), CardText.Wrapped | TextFormatFlags.EndEllipsis);
            PaintCells(g, e.ClipRectangle);
        }
    }
}
