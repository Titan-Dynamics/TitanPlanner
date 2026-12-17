using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using MissionPlanner.Controls.Logs;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// A vehicle to install the firmware of: its picture, its name, what it covers and the version there is. A click, or
    /// Enter or Space on it, picks it, once there is one.
    /// </summary>
    public sealed class FirmwareTile : Control, ICardRow
    {
        private const int Pad = 14;
        private const int Picture = 88;

        private static readonly Font NameFont = new Font("Segoe UI", 10F, FontStyle.Bold);
        private static readonly Font TextFont = new Font("Segoe UI", 8.25F);

        private readonly Image _picture;
        private readonly string _covers;
        private string _version = "";
        private bool _hover;

        public FirmwareTile(string name, string covers, Image picture)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            TabStop = true;
            Text = name;
            _covers = covers;
            _picture = picture;
            Cursor = Cursors.Hand;
        }

        /// <summary>The version it would install, or why there is none.</summary>
        public string Version
        {
            get { return _version; }
            set
            {
                _version = value ?? "";
                Invalidate();
            }
        }

        public int HeightFor(int width)
        {
            return Pad + Picture + 10 + NameFont.Height + 2 + TextFont.Height + 6 + TextFont.Height + Pad;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            bool lit = Enabled && (_hover || (Focused && ShowFocusCues));
            var back = lit
                ? ActionCard.PaintCard(g, this, MapButton.Accent, LogStyle.Blend(ThemeManager.ControlBGColor, ThemeManager.TextColor, 0.06))
                : ActionCard.PaintCard(g, this);
            var ink = LogStyle.Blend(back, ThemeManager.TextColor, Enabled ? 1 : 0.45);

            // whole, and as large as its box
            var scale = Math.Min((float) Math.Min(Picture * 1.3f, Width - Pad * 2) / _picture.Width, (float) Picture / _picture.Height);
            var size = new Size((int) (_picture.Width * scale), (int) (_picture.Height * scale));
            var at = new Rectangle((Width - size.Width) / 2, Pad + (Picture - size.Height) / 2, size.Width, size.Height);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(_picture, at);
            if (!Enabled)
            {
                // faded into the card
                at.Inflate(1, 1);
                using (var veil = new SolidBrush(Color.FromArgb(165, back)))
                    g.FillRectangle(veil, at);
            }

            int y = Pad + Picture + 10;
            Line(g, Text, NameFont, ink, ref y, 2);
            Line(g, _covers, TextFont, LogStyle.Blend(back, ink, 0.6), ref y, 6);
            Line(g, _version, TextFont, Enabled ? LogStyle.AccentOn(back) : LogStyle.Blend(back, ink, 0.8), ref y, 0);
        }

        private void Line(Graphics g, string text, Font font, Color color, ref int y, int after)
        {
            TextRenderer.DrawText(g, text, font, new Rectangle(4, y, Width - 8, font.Height), color,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis |
                TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            y += font.Height + after;
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            _hover = true;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hover = false;
            Invalidate();
        }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            Invalidate();
        }

        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            Invalidate();
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            Invalidate();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space)
                OnClick(EventArgs.Empty);
        }
    }
}
