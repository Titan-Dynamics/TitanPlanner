using System.Drawing;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// Draws a menu as the app's drop-down lists are (<see cref="DropList"/>): the same rows, with the one under the pointer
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
            menu.Opening += (s, e) => Fit(menu);
        }

        // the submenus fitted again as they open
        private static readonly ConditionalWeakTable<ToolStripDropDownMenu, object> Refitted =
            new ConditionalWeakTable<ToolStripDropDownMenu, object>();

        // rows as high as a list's, and no more room for ticks and pictures than there are
        private static void Fit(ToolStripDropDownMenu menu)
        {
            menu.Font = Look.Text;
            NativeTexts.Apply(menu);
            var items = menu.Items.OfType<ToolStripMenuItem>().ToList();
            foreach (var item in items)
                item.Padding = new Padding(0, (Look.MenuRowHeight - Look.Text.Height) / 2 - 2, 0, (Look.MenuRowHeight - Look.Text.Height) / 2 - 2);

            bool needed = items.Any(a => a.Image != null || a.Checked);
            if (menu.ShowImageMargin != needed)
                menu.ShowImageMargin = needed;
            foreach (var item in items.Where(a => a.HasDropDownItems))
            {
                if (!(item.DropDown is ToolStripDropDownMenu submenu))
                    continue;
                Fit(submenu);
                // and again as it opens, once what holds it has ticked what is chosen (its DropDownOpening, after the menu's
                // Opening): fitted before, it had no room for the ticks, which aren't drawn without it
                if (Refitted.TryGetValue(submenu, out _))
                    continue;
                Refitted.Add(submenu, null);
                submenu.Opening += (s, e) => Fit(submenu);
            }
        }

        /// <summary>A line of the menu that says how something is done: in dim text, not highlighted or chosen.</summary>
        public static ToolStripMenuItem Hint(string text)
        {
            return new HintItem {Text = text};
        }

        private sealed class HintItem : ToolStripMenuItem
        {
            public override bool CanSelect => false;
        }

        private static Color Back => Look.Page;

        private static bool IsLit(ToolStripItem item)
        {
            // pressed is one whose submenu is open
            return item.Enabled && (item.Selected || item.Pressed);
        }

        private static Color InkOf(ToolStripItem item)
        {
            return !item.Enabled ? Look.Off(Back) : item is HintItem ? Look.Dim(Back) : IsLit(item) ? Look.OnAccent : Look.Ink;
        }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using (var back = new SolidBrush(Back))
                e.Graphics.FillRectangle(back, e.AffectedBounds);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using (var edge = new Pen(Look.Blend(Back, Look.Ink, 0.25)))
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
            using (var accent = new SolidBrush(Look.Accent))
                e.Graphics.FillRectangle(accent, 1, 0, e.Item.Width - 2, e.Item.Height);
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            // the item's own text is in the language already
            using (TextRenderer.AsIs())
                TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, e.TextRectangle, InkOf(e.Item), e.TextFormat);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            using (var line = new Pen(Look.Blend(Back, Look.Ink, 0.2)))
                e.Graphics.DrawLine(line, 8, e.Item.Height / 2, e.Item.Width - 8, e.Item.Height / 2);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            var r = e.ArrowRectangle;
            Look.DrawArrow(e.Graphics, InkOf(e.Item), r.X + r.Width / 2f, r.Y + r.Height / 2f, Pointing.Right);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            var r = e.ImageRectangle;
            Look.DrawCheck(e.Graphics, IsLit(e.Item) ? Look.OnAccent : Look.Accent, r.X + r.Width / 2f, r.Y + r.Height / 2f);
        }
    }
}
