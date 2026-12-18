using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// Cells in a row on a page itself, not on a card, from its left: a setting that needs no card of its own, such as a tick and
    /// what goes with it while it is on, or a page's Stop. Its cells are drawn as on a card, fields as fields; a button that stops
    /// something is taller (any, where the row is <see cref="Tall"/>), and a text with no width of its own takes the rest of the
    /// row (the last cell does, where it <see cref="Fills"/>).
    /// </summary>
    public sealed class CellRow : CellSurface, ICardRow
    {
        private const int Gap = 8, StopHeight = 40;

        private readonly Cell[] _cells;

        public CellRow(params Cell[] cells)
        {
            _cells = cells;
            foreach (var cell in cells)
                cell.Surface = this;
            Height = Look.FieldHeight;
        }

        protected override IEnumerable<Cell> AllCells => _cells;

        /// <summary>Whether its last cell takes the rest of the row, as a page's one button across it does.</summary>
        public bool Fills { get; set; }

        /// <summary>Whether its buttons are as tall as a Stop, as the page's main thing to do is.</summary>
        public bool Tall { get; set; }

        protected override bool Boxed => true;

        // what is in it is drawn on the page
        public override Color BackColor
        {
            get { return Look.Page; }
            set { }
        }

        protected override Color BackOf(Place place) => Look.Page;

        private int HeightOf(Cell cell) => cell is ButtonCell button && (Tall || button.Tone == ButtonTone.Stop) ? StopHeight : Look.FieldHeight;

        private int Tallest => _cells.Where(a => a.Visible).Select(HeightOf).DefaultIfEmpty(Look.FieldHeight).Max();

        public int HeightFor(int width) => Tallest;

        protected override IEnumerable<Place> PlacesFor(int width)
        {
            int x = 0, high = Tallest;
            var shown = _cells.Where(a => a.Visible).ToList();
            int Own(Cell cell) => cell.Width > 0 ? cell.Width : cell.Wanted;
            for (int i = 0; i < shown.Count; i++)
            {
                var cell = shown[i];
                bool rest = Fills && i == shown.Count - 1 || cell.Width <= 0 && cell is ValueCell;
                // the rest of the row but for the cells after it, which go at its right end
                int after = shown.Skip(i + 1).Sum(a => Own(a) + Gap);
                int wide = rest ? Math.Max(0, width - x - after) : Own(cell), tall = HeightOf(cell);
                yield return new Place {Cell = cell, At = new Rectangle(x, (high - tall) / 2, wide, tall), Row = -1};
                x += wide + Gap;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(BackColor);
            PaintCells(e.Graphics, e.ClipRectangle);
        }
    }
}
