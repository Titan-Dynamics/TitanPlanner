using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// Tabs in place of a TabControl (the FLY screen's, the LRH Dashboard's): a row of <see cref="FlatTabs"/>, one always
    /// open, over the open tab's page, the tabs that don't fit behind the row's » button. A designer TabPage's controls
    /// move into a panel of its own (<see cref="AddTab(TabPage)"/>), which stays that TabPage's, so comparisons such as
    /// SelectedTab == tabStatus still work.
    /// </summary>
    public class ThemedTabStrip : UserControl
    {
        private const int StripHeight = 28;

        private readonly FlatTabs _strip;
        private readonly Panel _contentPanel;
        // each tab's page, in the tabs' order
        private readonly List<Control> _contents = new List<Control>();
        private readonly Dictionary<Control, TabPage> _originalTabPages = new Dictionary<Control, TabPage>();
        private readonly List<TabPage> _tabPagesList = new List<TabPage>();
        // the page showing
        private int _shown = FlatTabs.None;
        private ContextMenuStrip _contextMenu;

        public event EventHandler SelectedIndexChanged;

        public ThemedTabStrip()
        {
            AutoSize = false;
            AutoScaleMode = AutoScaleMode.None;

            SuspendLayout();
            _strip = new FlatTabs {Dock = DockStyle.Top, Height = StripHeight, Name = "themedTabStrip_tabs"};
            _strip.SelectedChanged += (s, e) => ShowTab(_strip.Selected);
            _strip.TabRightClicked += (index, location) => _contextMenu?.Show(_strip, location);

            _contentPanel = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = ThemeManager.BGColor,
                Name = "themedTabStrip_contentPanel",
                // the tabs fill the area; a page keeps its own padding (AddTab)
                Padding = new Padding(0)
            };

            // the strip docks first (the last added), the pages fill what it leaves
            Controls.Add(_contentPanel);
            Controls.Add(_strip);
            ResumeLayout(true);
        }

        /// <summary>The menu a right-click on a tab opens.</summary>
        public ContextMenuStrip TabContextMenuStrip
        {
            get => _contextMenu;
            set => _contextMenu = value;
        }

        /// <summary>
        /// The original TabPage of the open tab, so comparisons like "SelectedTab == tabStatus" work.
        /// </summary>
        public TabPage SelectedTab
        {
            get
            {
                var content = GetTabContent(_strip.Selected);
                TabPage page;
                return content != null && _originalTabPages.TryGetValue(content, out page) ? page : null;
            }
        }

        /// <summary>The TabPages added, for code that iterates the tabs.</summary>
        public IReadOnlyList<TabPage> TabPages => _tabPagesList;

        public int SelectedIndex
        {
            get => _strip.Selected;
            set
            {
                if (value >= 0 && value < _contents.Count)
                    _strip.Selected = value;
            }
        }

        public void AddTab(string text, Control content)
        {
            // Don't change content's Dock - let it fill naturally
            content.Dock = DockStyle.Fill;
            content.Visible = false;

            _contents.Add(content);
            _contentPanel.SuspendLayout();
            _contentPanel.Controls.Add(content);
            _contentPanel.ResumeLayout(false);

            // the first tab opens (FlatTabs), which shows its page
            _strip.AddTab(new FlatTabs.Tab {Text = text});
        }

        public void AddTab(TabPage tabPage)
        {
            // Reuse the panel if we've already wrapped this TabPage before
            // (stored in Tag to survive Clear/Add cycles)
            Panel panel = null;
            if (tabPage.Tag is Panel existingPanel)
            {
                panel = existingPanel;
                // ensure it's detached from any previous parent before re-adding
                if (panel.Parent != null)
                {
                    panel.Parent.Controls.Remove(panel);
                }
            }
            else
            {
                // Create a panel to hold the tab page's controls
                // (TabPage can only be parented to TabControl, so we need a wrapper)
                panel = new Panel();
                panel.Dock = DockStyle.Fill;
                panel.BackColor = tabPage.BackColor != System.Drawing.Color.Empty ? tabPage.BackColor : ThemeManager.BGColor;
                panel.Name = tabPage.Name + "_content";
                panel.Tag = tabPage;
                panel.Padding = tabPage.Padding;
                panel.AutoScroll = true;

                // Forward Paint events from the panel to the original TabPage's Paint handler
                // This is needed for tabs like tabStatus that render via Paint instead of controls
                panel.Paint += (sender, e) =>
                {
                    // Invoke the TabPage's OnPaint via reflection since it may have Paint event handlers
                    var paintEvent = tabPage.GetType().GetEvent("Paint");
                    if (paintEvent != null)
                    {
                        var field = typeof(Control).GetField("EventPaint", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
                        if (field != null)
                        {
                            var key = field.GetValue(null);
                            var eventsProperty = typeof(System.ComponentModel.Component).GetProperty("Events", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                            if (eventsProperty != null)
                            {
                                var events = eventsProperty.GetValue(tabPage) as System.ComponentModel.EventHandlerList;
                                if (events != null)
                                {
                                    var handler = events[key] as PaintEventHandler;
                                    handler?.Invoke(panel, e);
                                }
                            }
                        }
                    }
                };

                // Suspend layout during control transfer
                panel.SuspendLayout();

                // Move all controls from TabPage to Panel, preserving their properties
                var controls = new List<Control>();
                foreach (Control ctl in tabPage.Controls)
                {
                    controls.Add(ctl);
                }

                tabPage.Controls.Clear();

                foreach (var ctl in controls)
                {
                    panel.Controls.Add(ctl);
                }

                panel.ResumeLayout(true);

                // Remember the panel so we can reuse it on Clear/Add cycles
                tabPage.Tag = panel;
            }

            // Track the original TabPage for compatibility
            _originalTabPages[panel] = tabPage;
            _tabPagesList.Add(tabPage);

            AddTab(tabPage.Text, panel);
        }

        // the tab's page shown in place of the last
        private void ShowTab(int index)
        {
            if (index == _shown)
                return;

            var previous = GetTabContent(_shown);
            if (previous != null)
                previous.Visible = false;

            _shown = index;
            var content = GetTabContent(index);
            if (content != null)
            {
                content.Visible = true;
                content.BringToFront();

                // the tab's controls keep their own visibility: a tab shows one of several pages, or hides a
                // control until it applies, and showing them all here would paint the hidden ones first
                content.PerformLayout();
                content.Invalidate(true);
                content.Refresh();
            }

            SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
        }

        public void SelectTabByContent(Control content)
        {
            int index = _contents.IndexOf(content);
            if (index >= 0)
                _strip.Selected = index;
        }

        public Control GetTabContent(int index)
        {
            return index >= 0 && index < _contents.Count ? _contents[index] : null;
        }

        public int TabCount => _contents.Count;

        /// <summary>
        /// Selects a tab by its original TabPage reference.
        /// </summary>
        public void SelectTabByTabPage(TabPage tabPage)
        {
            foreach (var kvp in _originalTabPages)
            {
                if (kvp.Value == tabPage)
                {
                    SelectTabByContent(kvp.Key);
                    return;
                }
            }
        }

        /// <summary>
        /// Clears all tabs.
        /// </summary>
        public void Clear()
        {
            // Detach content controls without disposing so they can be reused
            foreach (var content in _contents.ToList())
            {
                if (content.Parent != null)
                {
                    content.Parent.Controls.Remove(content);
                }
                content.Visible = false;
            }

            _strip.ClearTabs();
            _contents.Clear();
            _originalTabPages.Clear();
            _tabPagesList.Clear();
            _shown = FlatTabs.None;
        }

        public void ApplyTheme()
        {
            _contentPanel.BackColor = ThemeManager.BGColor;
            foreach (var content in _contents)
                content.BackColor = ThemeManager.BGColor;

            // the strip reads the theme's colors as it draws
            _strip.Invalidate();
        }
    }

    /// <summary>
    /// Custom renderer for themed ToolStrip
    /// </summary>
    public class ThemedToolStripRenderer : ToolStripProfessionalRenderer
    {
        public ThemedToolStripRenderer() : base(new ThemedColorTable()) { }

        private static Color DarkenColor(Color color, double factor = 0.85)
        {
            return Color.FromArgb(
                color.A,
                (int)(color.R * factor),
                (int)(color.G * factor),
                (int)(color.B * factor));
        }

        public static Color TabStripBackColor => DarkenColor(ThemeManager.BGColor, 0.85);

        protected override void OnRenderButtonBackground(ToolStripItemRenderEventArgs e)
        {
            var button = e.Item as ToolStripButton;
            if (button == null)
            {
                base.OnRenderButtonBackground(e);
                return;
            }

            var g = e.Graphics;
            var bounds = new Rectangle(Point.Empty, e.Item.Size);

            Color bgColor;
            if (button.Checked)
            {
                bgColor = ThemeManager.ControlBGColor;
            }
            else if (button.Selected)
            {
                bgColor = Color.FromArgb(100, ThemeManager.ControlBGColor);
            }
            else
            {
                bgColor = TabStripBackColor;
            }

            using (var brush = new SolidBrush(bgColor))
            {
                g.FillRectangle(brush, bounds);
            }
        }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using (var brush = new SolidBrush(TabStripBackColor))
            {
                e.Graphics.FillRectangle(brush, e.AffectedBounds);
            }
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            // Don't draw border
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = ThemeManager.TextColor;
            base.OnRenderItemText(e);
        }
    }

    public class ThemedColorTable : ProfessionalColorTable
    {
        public override Color ToolStripGradientBegin => ThemedToolStripRenderer.TabStripBackColor;
        public override Color ToolStripGradientMiddle => ThemedToolStripRenderer.TabStripBackColor;
        public override Color ToolStripGradientEnd => ThemedToolStripRenderer.TabStripBackColor;
        public override Color MenuStripGradientBegin => ThemedToolStripRenderer.TabStripBackColor;
        public override Color MenuStripGradientEnd => ThemedToolStripRenderer.TabStripBackColor;
        public override Color ToolStripBorder => ThemeManager.BGColor;
    }
}
