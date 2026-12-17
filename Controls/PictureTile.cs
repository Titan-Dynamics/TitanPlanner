using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using MissionPlanner.Controls.Logs;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// One of a few things to pick, by its picture: a vehicle to install the firmware of, a frame. Under the picture are its
    /// name, what it is and, where it has one, a line of its own (<see cref="Note"/>). A click, or Enter or Space on it, picks
    /// it. The one in use is in the accent.
    /// </summary>
    public sealed class PictureTile : Control, ICardRow
    {
        private const int Pad = 14;

        private static readonly Font NameFont = new Font("Segoe UI", 10F, FontStyle.Bold);
        private static readonly Font TextFont = new Font("Segoe UI", 8.25F);

        private readonly Action<Graphics, Rectangle, Color, Color> _draw;
        private readonly int _picture;
        private readonly string _about;
        private string _note;
        private bool _hover, _picked;

        /// <param name="height">The picture's height.</param>
        public PictureTile(string name, string about, Image picture, int height = 88)
            : this(name, about, (g, box, back, ink) => DrawWhole(g, picture, box), height)
        {
        }

        /// <param name="draw">Draws the picture in a rectangle, on the first color, what is written in it in the second.</param>
        public PictureTile(string name, string about, Action<Graphics, Rectangle, Color, Color> draw, int height = 88)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            TabStop = true;
            Text = name;
            _about = about;
            _draw = draw;
            _picture = height;
            Cursor = Cursors.Hand;
        }

        /// <summary>A line under the others, such as the version it would install; null for no room for one.</summary>
        public string Note
        {
            get { return _note; }
            set
            {
                bool had = _note != null;
                _note = value;
                if (had != (value != null))
                    Parent?.PerformLayout();
                Invalidate();
            }
        }

        /// <summary>Whether it is the one in use.</summary>
        public bool Picked
        {
            get { return _picked; }
            set
            {
                if (_picked == value)
                    return;
                _picked = value;
                Invalidate();
            }
        }

        public int HeightFor(int width)
        {
            return Pad + _picture + 10 + NameFont.Height + 2 + TextFont.Height + (_note == null ? 0 : 6 + TextFont.Height) + Pad;
        }

        // whole, and as large as its box
        private static void DrawWhole(Graphics g, Image picture, Rectangle box)
        {
            var scale = Math.Min((float) box.Width / picture.Width, (float) box.Height / picture.Height);
            var size = new Size((int) (picture.Width * scale), (int) (picture.Height * scale));
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(picture, box.X + (box.Width - size.Width) / 2, box.Y + (box.Height - size.Height) / 2, size.Width, size.Height);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            bool lit = Enabled && (_hover || (Focused && ShowFocusCues));
            var surface = ThemeManager.ControlBGColor;
            var back = ActionCard.PaintCard(g, this, lit || _picked ? MapButton.Accent : (Color?) null,
                _picked ? LogStyle.Blend(surface, MapButton.Accent, lit ? 0.22 : 0.16)
                : lit ? LogStyle.Blend(surface, ThemeManager.TextColor, 0.06) : surface);
            var ink = LogStyle.Blend(back, ThemeManager.TextColor, Enabled ? 1 : 0.45);

            int wide = (int) Math.Min(_picture * 1.3f, Width - Pad * 2);
            var box = new Rectangle((Width - wide) / 2, Pad, wide, _picture);
            _draw(g, box, back, ink);
            if (!Enabled)
            {
                // faded into the card
                box.Inflate(1, 1);
                using (var veil = new SolidBrush(Color.FromArgb(165, back)))
                    g.FillRectangle(veil, box);
            }

            int y = Pad + _picture + 10;
            Line(g, Text, NameFont, ink, ref y, 2);
            Line(g, _about, TextFont, LogStyle.Blend(back, ink, 0.6), ref y, 6);
            if (_note != null)
                Line(g, _note, TextFont, Enabled ? LogStyle.AccentOn(back) : LogStyle.Blend(back, ink, 0.8), ref y, 0);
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
