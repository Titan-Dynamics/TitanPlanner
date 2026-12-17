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
    /// something is taller, and a text with no width of its own takes the rest of the row.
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

        protected override bool Boxed => true;

        // what is in it is drawn on the page
        public override Color BackColor
        {
            get { return Look.Page; }
            set { }
        }

        protected override Color BackOf(Place place) => Look.Page;

        private static int HeightOf(Cell cell) => cell is ButtonCell button && button.Tone == ButtonTone.Stop ? StopHeight : Look.FieldHeight;

        private int Tallest => _cells.Where(a => a.Visible).Select(HeightOf).DefaultIfEmpty(Look.FieldHeight).Max();

        public int HeightFor(int width) => Tallest;

        protected override IEnumerable<Place> PlacesFor(int width)
        {
            int x = 0, high = Tallest;
            foreach (var cell in _cells.Where(a => a.Visible))
            {
                int wide = cell.Width > 0 ? cell.Width : cell is ValueCell ? Math.Max(0, width - x) : cell.Wanted, tall = HeightOf(cell);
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
