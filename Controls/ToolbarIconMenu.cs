using MissionPlanner.Utilities;
using System;
using System.Drawing;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// The menu of an icon on the main toolbar, the same for each (the GPS, the joystick): the icon and the controls given
    /// with it show the hand cursor, and a click or right-click on any of them opens the menu under the icon (not the bar's
    /// own menu); one while it is open only closes it. The menu is filled afresh each time it opens.
    /// </summary>
    /// <remarks>
    /// The icon is a control on the bar, not one of the bar's items: a ToolStrip spends the first click on one of its own
    /// items activating the window while another window is active.
    /// </remarks>
    public class ToolbarIconMenu : IDisposable
    {
        // a click that closes the menu comes this soon after it closes
        private const int CloseClickMs = 500;

        private readonly Control icon;
        private readonly Control[] controls;
        private readonly Action<ContextMenuStrip> fill;

        // given to each control as its own context menu, never shown: the right-click is the icon's, not the bar's
        private readonly ContextMenuStrip noContextMenu = new ContextMenuStrip();

        private ContextMenuStrip menu;
        // the last of these menus shown, of any icon
        private static ContextMenuStrip shown;
        private bool closedByClick;
        private int closedAt;
        private bool closingClick;

        /// <param name="icon">The icon, which the menu opens under.</param>
        /// <param name="fill">Fills the menu as it opens. Items it adds are themed with the menu.</param>
        /// <param name="others">Controls beside the icon that open it too (the GPS's readings).</param>
        public ToolbarIconMenu(Control icon, Action<ContextMenuStrip> fill, params Control[] others)
        {
            this.icon = icon;
            this.fill = fill;

            controls = new Control[others.Length + 1];
            controls[0] = icon;
            others.CopyTo(controls, 1);

            noContextMenu.Opening += (s, e) => e.Cancel = true;

            foreach (var control in controls)
            {
                control.Cursor = Cursors.Hand;
                control.ContextMenuStrip = noContextMenu;
                control.MouseDown += Control_MouseDown;
                control.MouseClick += Control_MouseClick;
            }
        }

        /// <summary>Whether one of these menus is open, which the top bar stays down for while it hides itself.</summary>
        public static bool AnyOpen => shown != null && !shown.IsDisposed && shown.Visible;

        /// <summary>
        /// A line of the menu that shows a value: drawn as its other items are, but not highlighted or chosen.
        /// </summary>
        public static ToolStripMenuItem Line(string text)
        {
            return new InfoItem { Text = text };
        }

        private void Control_MouseDown(object sender, MouseEventArgs e)
        {
            // the menu has already closed as this click came (it closes on any click outside it)
            closingClick = closedByClick && unchecked(Environment.TickCount - closedAt) < CloseClickMs;
            closedByClick = false;
        }

        private void Control_MouseClick(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left && e.Button != MouseButtons.Right)
                return;

            if (closingClick)
            {
                closingClick = false;
                return;
            }

            Show();
        }

        /// <summary>
        /// Opens the menu under the icon, filled afresh.
        /// </summary>
        public void Show()
        {
            if (icon.IsDisposed)
                return;

            menu?.Dispose();
            menu = new ContextMenuStrip();
            fill(menu);
            menu.Closing += Menu_Closing;
            ThemeManager.ApplyThemeTo(menu);
            shown = menu;
            menu.Show(icon, new Point(0, icon.Height));
        }

        private void Menu_Closing(object sender, ToolStripDropDownClosingEventArgs e)
        {
            if (e.CloseReason != ToolStripDropDownCloseReason.AppClicked)
                return;

            foreach (var control in controls)
            {
                if (!control.IsDisposed && control.Visible &&
                    control.RectangleToScreen(control.ClientRectangle).Contains(Cursor.Position))
                {
                    closedByClick = true;
                    closedAt = Environment.TickCount;
                    return;
                }
            }
        }

        public void Dispose()
        {
            menu?.Dispose();
            menu = null;
            noContextMenu.Dispose();
        }

        private class InfoItem : ToolStripMenuItem
        {
            public override bool CanSelect => false;
        }
    }
}
