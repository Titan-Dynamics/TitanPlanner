using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// A <see cref="SecondaryButton"/> that opens a menu (<see cref="DropDown"/>) under it, with a small triangle at its
    /// right saying so: drawn, as font arrows are a few jagged pixels on a small button. Its text has a button's padding
    /// around it, and the triangle <see cref="ArrowRoom"/> more after it.
    /// </summary>
    public class MenuButton : SecondaryButton
    {
        /// <summary>The width the triangle takes after the text and its padding.</summary>
        public const int ArrowRoom = 16;

        // MyButton draws its Text across all of it: given none while it draws the box, the text is drawn here clear of
        // the triangle
        private bool _drawingBox;

        /// <summary>The menu it opens, themed as it opens.</summary>
        public ContextMenuStrip DropDown { get; } = new ContextMenuStrip {ShowImageMargin = false};

        public override string Text
        {
            get { return _drawingBox ? "" : base.Text; }
            set { base.Text = value; }
        }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            if (DropDown.Items.Count == 0)
                return;

            ThemeManager.ApplyThemeTo(DropDown);
            DropDown.Show(this, new Point(0, Height));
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

            // the text as MyButton draws it (its first & a mnemonic's), in the middle of what the triangle leaves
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
                float x = Width - 12, y = Height / 2f;
                g.FillPolygon(brush, new[] {new PointF(x - 4, y - 2), new PointF(x + 4, y - 2), new PointF(x, y + 2.5f)});
            }

            g.SmoothingMode = smoothing;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                DropDown.Dispose();
            base.Dispose(disposing);
        }
    }
}
