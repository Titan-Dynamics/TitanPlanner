using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using MissionPlanner.Controls.Logs;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// Draws a menu in the theme, as the lists of the PLAN screen are (<see cref="DropList"/>): the item under the pointer
    /// filled in the accent. The theme pass (<see cref="ThemeManager.ApplyThemeTo(Control)"/>) has the menus of the controls
    /// it themes in it, and one given to it; <see cref="Apply"/> is for one it doesn't come to. Submenus take it from their
    /// menu. The colors are read as it draws, so a new theme shows.
    /// </summary>
    public sealed class ThemedMenuRenderer : ToolStripProfessionalRenderer
    {
        /// <summary>
        /// Draws the menu and its submenus in the theme, without the column for ticks and pictures at the left of those
        /// that have none. Once for a menu, however often it is applied.
        /// </summary>
        public static void Apply(ContextMenuStrip menu)
        {
            if (menu.Renderer is ThemedMenuRenderer)
                return;

            menu.Renderer = new ThemedMenuRenderer();
            // as it opens: what is in it, and ticked, can change (plugins add to the map's)
            menu.Opening += (s, e) => FitMargin(menu);
        }

        private static void FitMargin(ToolStripDropDownMenu menu)
        {
            var items = menu.Items.OfType<ToolStripMenuItem>().ToList();
            bool needed = items.Any(a => a.Image != null || a.Checked);
            if (menu.ShowImageMargin != needed)
                menu.ShowImageMargin = needed;
            foreach (var item in items.Where(a => a.HasDropDownItems))
            {
                if (item.DropDown is ToolStripDropDownMenu submenu)
                    FitMargin(submenu);
            }
        }

        private static Color Back => ThemeManager.BGColor;

        private static bool IsLit(ToolStripItem item)
        {
            // pressed is one whose submenu is open
            return item.Enabled && (item.Selected || item.Pressed);
        }

        private static Color InkOf(ToolStripItem item)
        {
            return !item.Enabled ? LogStyle.Blend(Back, ThemeManager.TextColor, 0.4)
                : IsLit(item) ? Color.White : ThemeManager.TextColor;
        }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using (var back = new SolidBrush(Back))
                e.Graphics.FillRectangle(back, e.AffectedBounds);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using (var edge = new Pen(LogStyle.Blend(Back, ThemeManager.TextColor, 0.25)))
                e.Graphics.DrawRectangle(edge, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
        }

        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
        {
            // the menu's background goes on under the ticks
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!IsLit(e.Item))
                return;
            using (var accent = new SolidBrush(MapButton.Accent))
                e.Graphics.FillRectangle(accent, 1, 0, e.Item.Width - 2, e.Item.Height);
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, e.TextRectangle, InkOf(e.Item), e.TextFormat);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            using (var line = new Pen(LogStyle.Blend(Back, ThemeManager.TextColor, 0.2)))
                e.Graphics.DrawLine(line, 8, e.Item.Height / 2, e.Item.Width - 8, e.Item.Height / 2);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            var r = e.ArrowRectangle;
            float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
            Stroke(e.Graphics, InkOf(e.Item), new PointF(cx - 2, cy - 3.5f), new PointF(cx + 1.8f, cy), new PointF(cx - 2, cy + 3.5f));
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            var r = e.ImageRectangle;
            float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
            Stroke(e.Graphics, IsLit(e.Item) ? Color.White : MapButton.Accent, new PointF(cx - 4.5f, cy + 0.3f),
                new PointF(cx - 1.3f, cy + 3.4f), new PointF(cx + 4.8f, cy - 3.2f));
        }

        private static void Stroke(Graphics g, Color color, params PointF[] points)
        {
            var smoothing = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(color, 1.8f) {StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round})
                g.DrawLines(pen, points);
            g.SmoothingMode = smoothing;
        }
    }
}
