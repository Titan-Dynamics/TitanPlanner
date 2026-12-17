using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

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

        // MyButton draws its Text across all of it: given none while it draws the box, the text is drawn here clear of
        // the arrow
        private bool _drawingBox;

        /// <summary>What its list offers, each item's value an <see cref="Action"/> to do.</summary>
        public List<DropItem> Choices { get; } = new List<DropItem>();

        public override string Text
        {
            get { return _drawingBox ? "" : base.Text; }
            set { base.Text = value; }
        }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            if (Choices.Count > 0)
                DropList.Open(this, ClientRectangle, Choices, null, a => ((Action) a.Value)());
        }

        protected override void OnPaint(PaintEventArgs pevent)
        {
            _drawingBox = true;
            try
            {
                base.OnPaint(pevent);
            }
            finally
            {
                _drawingBox = false;
            }

            // the text as MyButton draws it (its first & a mnemonic's), in the middle of what the arrow leaves
            var display = base.Text ?? "";
            int mnemonic = display.IndexOf('&');
            if (mnemonic != -1)
                display = display.Remove(mnemonic, 1);

            var g = pevent.Graphics;
            var smoothing = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var brush = new SolidBrush(Enabled ? TextColor : TextColorNotEnabled))
            using (var format = new StringFormat
                       {Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center})
            {
                g.DrawString(display, Font, brush, new RectangleF(0, 0, Width - ArrowRoom, Height), format);
                Look.DrawArrow(g, brush.Color, Width - 13, Height / 2f, Pointing.Down);
            }

            g.SmoothingMode = smoothing;
        }
    }
}
