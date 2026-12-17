using System.Drawing;
using System.Windows.Forms;
using MissionPlanner.Controls.Logs;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls
{
    /// <summary>A card with a line on what is happening, over a bar of how far it has got (none while nothing is).</summary>
    public sealed class StatusCard : Control, ICardRow
    {
        private const int Pad = 16;

        private static readonly Font TextFont = new Font("Segoe UI", 9.5F);

        private readonly ProgressPill _bar = new ProgressPill();

        public StatusCard()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            Controls.Add(_bar);
        }

        // what is in it is drawn on the card
        public override Color BackColor
        {
            get { return ThemeManager.ControlBGColor; }
            set { }
        }

        /// <summary>How far, in percent; null for nothing under way.</summary>
        public int? Percent
        {
            get { return _bar.Value == null ? (int?) null : (int) (_bar.Value.Value * 100 + 0.5); }
            set
            {
                bool had = _bar.Value != null;
                _bar.Value = value / 100.0;
                // it is higher with the bar
                if (had != (value != null))
                    Parent?.PerformLayout();
            }
        }

        public int HeightFor(int width)
        {
            return Pad * 2 + TextFont.Height + (_bar.Value == null ? 0 : 16);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            _bar.Bounds = new Rectangle(Pad, Pad + TextFont.Height + 10, Width - Pad * 2, 8);
        }

        protected override void OnTextChanged(System.EventArgs e)
        {
            base.OnTextChanged(e);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            ActionCard.PaintCard(e.Graphics, this);
            TextRenderer.DrawText(e.Graphics, Text, TextFont, new Rectangle(Pad, Pad, Width - Pad * 2, TextFont.Height),
                ThemeManager.TextColor, TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix |
                                        TextFormatFlags.NoPadding | TextFormatFlags.Left);
        }
    }
}
