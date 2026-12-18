using MissionPlanner.Controls.Logs;
using MissionPlanner.Utilities;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// MenuStrip for the main menu bar, whose items are buttons rather than drop down menus.
    /// </summary>
    public class MainMenuStrip : MenuStrip
    {
        public MainMenuStrip()
        {
            // the theme's accent under the pointer, in place of Windows' blue
            Renderer = new MainMenuRenderer();
        }

        /// <summary>Items that are links, as the logo is: no card under the pointer, but the hand.</summary>
        public HashSet<ToolStripItem> Links { get; } = new HashSet<ToolStripItem>();

        protected override void OnMouseMove(MouseEventArgs mea)
        {
            base.OnMouseMove(mea);
            var item = GetItemAt(mea.Location);
            var cursor = item != null && Links.Contains(item) ? Cursors.Hand : Cursors.Default;
            if (Cursor != cursor)
                Cursor = cursor;
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            Cursor = Cursors.Default;
        }

        protected override void OnMouseDown(MouseEventArgs mea)
        {
            // Mono's ToolStrip.OnMouseDown releases the mouse capture of a MenuStrip on every press.
            // Under XWayland a touchscreen tap is an emulated pointer, and ungrabbing in the middle of
            // it ends the emulation, so the release never arrives and the button never clicks.
            // A plain button needs no menu tracking, so keep the capture and let OnMouseUp click it.
            if (Program.MONO && RuntimeInformation.IsOSPlatform(OSPlatform.Linux) && mea.Button == MouseButtons.Left)
            {
                var item = GetItemAt(mea.Location);
                if (item != null && !(item is ToolStripDropDownItem) && !(item is ToolStripControlHost))
                    return;
            }

            base.OnMouseDown(mea);
        }
    }

    /// <summary>
    /// The main menu's buttons: the screen showing (in the color MainV2 gives it) and the one under the pointer (the theme's
    /// accent at half strength over that) as cards, rounded and set in from the button's edges, where Windows fills the whole
    /// button in light blue. The screens (FLY, PLAN, SETUP, CONFIG, SITL) and Help and Connect are buttons; a menu has menu
    /// items.
    /// </summary>
    internal class MainMenuRenderer : ToolStripProfessionalRenderer
    {
        // how far in from a button's edges its card is, and how round
        private const int Inset = 3, Radius = 6;

        protected override void OnRenderButtonBackground(ToolStripItemRenderEventArgs e)
        {
            if (!Highlight(e))
                base.OnRenderButtonBackground(e);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!Highlight(e))
                base.OnRenderMenuItemBackground(e);
        }

        protected override void OnRenderItemImage(ToolStripItemImageRenderEventArgs e)
        {
            var at = Stacked(e.Item, e.Graphics);
            base.OnRenderItemImage(at == null ? e : new ToolStripItemImageRenderEventArgs(e.Graphics, e.Item, e.Image, at.Value.Image));
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            var at = Stacked(e.Item, e.Graphics);
            if (at != null)
            {
                e.TextRectangle = at.Value.Text;
                e.TextFormat = TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
                               TextFormatFlags.SingleLine;
            }

            base.OnRenderItemText(e);
        }

        // a button's picture over its name, the two in the middle of its card, whatever the picture's size
        private static (Rectangle Image, Rectangle Text)? Stacked(ToolStripItem item, Graphics g)
        {
            if (item.IsOnDropDown || item.Image == null || item.TextImageRelation != TextImageRelation.ImageAboveText)
                return null;

            const int gap = 3;
            var image = item.ImageScaling == ToolStripItemImageScaling.SizeToFit && item.Owner != null ? item.Owner.ImageScalingSize : item.Image.Size;
            bool named = !string.IsNullOrEmpty(item.Text);
            int text = named ? TextRenderer.MeasureText(g, item.Text, item.Font, Size.Empty, TextFormatFlags.NoPadding).Height : 0;
            var card = Rectangle.Inflate(new Rectangle(Point.Empty, item.Size), -Inset, -Inset);
            int top = card.Y + (card.Height - image.Height - (named ? gap + text : 0)) / 2;
            return (new Rectangle(card.X + (card.Width - image.Width) / 2, top, image.Width, image.Height),
                new Rectangle(card.X, top + image.Height + gap, card.Width, text));
        }

        /// <summary>Paints an item on the bar; false for one on a drop-down.</summary>
        private static bool Highlight(ToolStripItemRenderEventArgs e)
        {
            var item = e.Item;
            if (item.IsOnDropDown)
                return false;

            var g = e.Graphics;
            var bounds = new Rectangle(Point.Empty, item.Size);

            // what the item shows without the pointer: its picture, or its colour (the screen showing has one)
            if (item.BackgroundImage != null)
            {
                // tiled, as an item's picture is unless it says otherwise
                if (item.BackgroundImageLayout == ImageLayout.Tile)
                    using (var texture = new TextureBrush(item.BackgroundImage,
                               System.Drawing.Drawing2D.WrapMode.Tile))
                        g.FillRectangle(texture, bounds);
                else
                    g.DrawImage(item.BackgroundImage, bounds);
            }

            // the screen showing has a color of its own, where the others are the bar's
            bool shown = item.BackColor.A == 255 && item.Owner != null && item.BackColor != item.Owner.BackColor;
            // a link has the hand under the pointer in place of a card
            bool lit = (item.Selected || item.Pressed) && !(item.Owner is MainMenuStrip strip && strip.Links.Contains(item));
            if (!shown && !lit)
                return true;

            var card = Rectangle.Inflate(bounds, -Inset, -Inset);
            var smoothing = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = LogStyle.Rounded(new RectangleF(card.X, card.Y, card.Width, card.Height), Radius))
            {
                if (shown)
                    using (var back = new SolidBrush(item.BackColor))
                        g.FillPath(back, path);
                // a touch stronger while pressed
                if (lit)
                    using (var accent = new SolidBrush(Color.FromArgb(item.Pressed ? 170 : 128, ThemeManager.ButBG)))
                        g.FillPath(accent, path);
            }

            g.SmoothingMode = smoothing;
            return true;
        }
    }
}
