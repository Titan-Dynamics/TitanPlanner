using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// A control that isn't a card, such as a map, as a row of a <see cref="CardPage"/> or beside the cards of a
    /// <see cref="CardGrid"/>: it fills that, and is never lower than it is told.
    /// </summary>
    public sealed class CardHost : Panel, ICardRow
    {
        private readonly int _least;

        public CardHost(Control control, int least)
        {
            _least = least;
            control.Dock = DockStyle.Fill;
            Controls.Add(control);
        }

        public int HeightFor(int width) => _least;
    }
}
