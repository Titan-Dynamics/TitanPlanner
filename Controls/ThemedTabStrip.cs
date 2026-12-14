using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// Tabs in place of a TabControl (the FLY screen's, the LRH Dashboard's): <see cref="FlatTabs"/>, one always open,
    /// over the open tab's page, wrapping onto more rows where they don't fit in one. A designer TabPage's controls
    /// move into a panel of its own (<see cref="AddTab(TabPage)"/>), kept in its Tag, which stays that TabPage's: so
    /// comparisons such as SelectedTab == tabStatus still work, and the page can go to another strip. Its row can be
    /// placed by its owner (the FLY screen's tabs under the map: a closable row at the bottom of the screen, their pages
    /// in the pane over it). With a <see cref="DragGroup"/>, a tab is dragged to another place in the strip or to
    /// another strip of the group, its page going with it.
    /// </summary>
    public class ThemedTabStrip : UserControl
    {
        private const int StripHeight = 28;

        // the page shown taken out, for what opens in its place (none included) to be shown and told
        private const int RemovedPage = -2;

        // the strips by their rows, for a tab dropped on another strip's row
        private static readonly ConditionalWeakTable<FlatTabs, ThemedTabStrip> Strips =
            new ConditionalWeakTable<FlatTabs, ThemedTabStrip>();

        private readonly FlatTabs _strip;
        private readonly Panel _contentPanel;
        // each tab's page, in the tabs' order
        private readonly List<Control> _contents = new List<Control>();
        private readonly Dictionary<Control, TabPage> _originalTabPages = new Dictionary<Control, TabPage>();
        // the TabPages, in the tabs' order
        private readonly List<TabPage> _tabPagesList = new List<TabPage>();
        // the page showing
        private int _shown = FlatTabs.None;

        public event EventHandler SelectedIndexChanged;

        /// <summary>A tab was dragged to another place in this strip, or from it to another.</summary>
        public event EventHandler TabsRearranged;

        /// <summary>
        /// A tab was right-clicked: its TabPage (null for a page added as a control), and where in <see cref="Header"/>.
        /// </summary>
        public event Action<TabPage, Point> TabRightClicked;

        public ThemedTabStrip() : this(null)
        {
        }

        /// <param name="header">
        /// A row of tabs its owner places, which this then shows the pages of; null for its own row, over its pages.
        /// </param>
        public ThemedTabStrip(FlatTabs header)
        {
            AutoSize = false;
            AutoScaleMode = AutoScaleMode.None;

            SuspendLayout();
            _strip = header ?? new FlatTabs {Dock = DockStyle.Top, Height = StripHeight, Name = "themedTabStrip_tabs"};
            if (header == null)
            {
                // its own row as tall as the rows its tabs wrap onto
                _strip.RowHeight = StripHeight;
                _strip.PreferredHeightChanged += (s, e) => _strip.Height = _strip.PreferredHeight;
            }

            _strip.SelectedChanged += (s, e) => ShowTab(_strip.Selected);
            _strip.TabRightClicked += (index, location) => TabRightClicked?.Invoke(PageAt(index), location);
            _strip.TabDropped += TabDropped;
            Strips.Add(_strip, this);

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
            if (header == null)
                Controls.Add(_strip);
            ResumeLayout(true);
        }

        /// <summary>
        /// The tabs, its own or the ones its owner placed (which the owner makes as tall as their
        /// <see cref="FlatTabs.PreferredHeight"/>).
        /// </summary>
        public FlatTabs Header => _strip;

        /// <summary>
        /// Its tabs can be dragged within it, and to and from the strips with an equal group, their TabPages going with
        /// them; null (the default) for neither.
        /// </summary>
        public object DragGroup
        {
            get => _strip.DragGroup;
            set => _strip.DragGroup = value;
        }

        /// <summary>Whether the page is one of its tabs'.</summary>
        public bool HasTab(TabPage tabPage) => _tabPagesList.Contains(tabPage);

        /// <summary>
        /// The original TabPage of the open tab, so comparisons like "SelectedTab == tabStatus" work.
        /// </summary>
        public TabPage SelectedTab => PageAt(_strip.Selected);

        /// <summary>The TabPages added, in the tabs' order, for code that iterates the tabs.</summary>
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

        // the TabPage of the tab at index, or null
        private TabPage PageAt(int index)
        {
            var content = GetTabContent(index);
            TabPage page;
            return content != null && _originalTabPages.TryGetValue(content, out page) ? page : null;
        }

        public void AddTab(string text, Control content)
        {
            content.Dock = DockStyle.Fill;
            InsertContent(_contents.Count, text, content, null);
        }

        public void AddTab(TabPage tabPage)
        {
            InsertTab(_contents.Count, tabPage, false);
        }

        /// <summary>
        /// Puts a TabPage's tab in before the one at <paramref name="index"/> (at the end for <see cref="TabCount"/>),
        /// its page coming here from wherever it was, and opens it if <paramref name="open"/>.
        /// </summary>
        public void InsertTab(int index, TabPage tabPage, bool open)
        {
            if (tabPage == null || HasTab(tabPage))
                return;

            index = Math.Max(0, Math.Min(index, _contents.Count));
            InsertContent(index, tabPage.Text, ContentOf(tabPage), tabPage);
            if (open)
                _strip.Selected = index;
        }

        // a page's tab put in at index, the page hidden until its tab opens
        private void InsertContent(int index, string text, Control content, TabPage tabPage)
        {
            index = Math.Max(0, Math.Min(index, _contents.Count));
            if (content.Parent != null && content.Parent != _contentPanel)
                content.Parent.Controls.Remove(content);
            content.Visible = false;

            _contents.Insert(index, content);
            if (tabPage != null)
                _originalTabPages[content] = tabPage;
            UpdateTabPages();
            if (_shown >= index)
                _shown++;

            _contentPanel.SuspendLayout();
            _contentPanel.Controls.Add(content);
            _contentPanel.ResumeLayout(false);

            // the first opens in a row that keeps one open (FlatTabs), which shows its page
            _strip.InsertTab(index, new FlatTabs.Tab
            {
                Text = text,
                ToolTip = string.IsNullOrEmpty(tabPage?.ToolTipText) ? null : tabPage.ToolTipText,
                Tag = tabPage
            });
        }

        /// <summary>
        /// Takes a TabPage's tab out, its page kept (in its Tag) to go in again here or in another strip. If it was open,
        /// the one that takes its place opens (none in a closable row).
        /// </summary>
        public void RemoveTab(TabPage tabPage)
        {
            var content = tabPage?.Tag as Control;
            int index = content == null ? -1 : _contents.IndexOf(content);
            if (index < 0)
                return;

            if (index == _shown)
            {
                content.Visible = false;
                _shown = RemovedPage;
            }
            else if (_shown > index)
            {
                _shown--;
            }

            _contents.RemoveAt(index);
            _originalTabPages.Remove(content);
            UpdateTabPages();
            _contentPanel.Controls.Remove(content);

            // if it was open, what takes its place opens, and is shown (ShowTab)
            _strip.RemoveTab(index);
        }

        /// <summary>
        /// Moves a TabPage's tab to <paramref name="target"/>, before the tab at <paramref name="index"/> there as it is
        /// now, and opens it there. Within this strip it only changes place, what's open staying open.
        /// </summary>
        public void MoveTab(TabPage tabPage, ThemedTabStrip target, int index)
        {
            if (target == null)
                return;

            if (target != this)
            {
                if (!HasTab(tabPage))
                    return;
                RemoveTab(tabPage);
                target.InsertTab(index, tabPage, true);
                return;
            }

            var content = tabPage?.Tag as Control;
            int from = content == null ? -1 : _contents.IndexOf(content);
            if (from < 0)
                return;

            int at = FlatTabs.MovedTo(from, index, _contents.Count);
            if (at == from)
                return;

            _contents.RemoveAt(from);
            _contents.Insert(at, content);
            if (_shown >= 0)
                _shown = FlatTabs.MovedIndex(_shown, from, at);
            UpdateTabPages();
            _strip.MoveTab(from, index);
        }

        // a tab of this strip dropped on its row or another strip's: its page moved there
        private void TabDropped(int index, FlatTabs row, int at)
        {
            ThemedTabStrip target;
            var page = PageAt(index);
            if (page == null || row == null || !Strips.TryGetValue(row, out target))
                return;

            MoveTab(page, target, at);
            TabsRearranged?.Invoke(this, EventArgs.Empty);
        }

        // the TabPages in the tabs' order
        private void UpdateTabPages()
        {
            _tabPagesList.Clear();
            foreach (var content in _contents)
            {
                TabPage page;
                if (_originalTabPages.TryGetValue(content, out page))
                    _tabPagesList.Add(page);
            }
        }

        // A TabPage's page: the panel its controls moved into the first time it was added (kept in its Tag, to be
        // added again after Clear, or in another strip), as a TabPage can only be in a TabControl.
        private static Control ContentOf(TabPage tabPage)
        {
            var existing = tabPage.Tag as Panel;
            if (existing != null)
                return existing;

            var panel = new Panel();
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
            return panel;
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
