using System;
using System.Collections.Generic;
using System.Drawing;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// A <see cref="SecondaryButton"/> that opens a list of things to do (<see cref="Choices"/>) under it, with the lists'
    /// arrow at its right saying so. Its text has a button's padding around it, and the arrow <see cref="ArrowRoom"/> more
    /// after it.
    /// </summary>
    public class MenuButton : SecondaryButton
    {
        /// <summary>The width the arrow takes after the text and its padding.</summary>
        public const int ArrowRoom = 16;

        /// <summary>What its list offers, each item's value an <see cref="Action"/> to do.</summary>
        public List<DropItem> Choices { get; } = new List<DropItem>();

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            if (Choices.Count > 0)
                DropList.Open(this, ClientRectangle, Choices, null, a => ((Action) a.Value)());
        }

        // the text in the middle of what the arrow leaves
        protected override void PaintButton(Graphics gr, Rectangle bounds, Color back, bool mouseover, bool mousedown)
        {
            var ink = PaintButton(gr, bounds, null, back, mouseover, mousedown);
            Flat.DrawText(gr, Flat.Caption(Text), Font, ink, new Rectangle(bounds.X, bounds.Y, bounds.Width - ArrowRoom, bounds.Height));
            Look.DrawArrow(gr, ink, bounds.Right - 13, bounds.Y + bounds.Height / 2f, Pointing.Down);
        }
    }
}
