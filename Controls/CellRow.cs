using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// Cells in a row on a page itself, not on a card, from its left: a setting that needs no card of its own, such as a tick and
    /// what goes with it while it is on. Its cells are drawn as on a card, fields as fields.
    /// </summary>
    public sealed class CellRow : CellSurface, ICardRow
    {
        private const int Gap = 8;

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

        public int HeightFor(int width) => Look.FieldHeight;

        protected override IEnumerable<Place> PlacesFor(int width)
        {
            int x = 0;
            foreach (var cell in _cells.Where(a => a.Visible))
            {
                int wide = cell.Width > 0 ? cell.Width : cell.Wanted;
                yield return new Place {Cell = cell, At = new Rectangle(x, 0, wide, Look.FieldHeight), Row = -1};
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
