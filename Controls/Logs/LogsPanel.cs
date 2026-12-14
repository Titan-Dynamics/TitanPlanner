using System;
using System.Windows.Forms;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls.Logs
{
    /// <summary>
    /// The FLY screen's Logs tab: its pages, <see cref="DataflashLogs"/> and <see cref="TelemetryLogs"/>, over flat tabs
    /// along its bottom, the one open kept in the settings. The page showing is started as the tab shows and stopped as
    /// it hides (<see cref="Activate"/>, <see cref="Deactivate"/>), as the screen's other tabs are.
    /// </summary>
    public sealed class LogsPanel : UserControl
    {
        private const string PageSetting = "FlightData_LogsPage";

        private readonly FlatTabs _tabs;
        private readonly Panel _host;
        private readonly Control[] _pages;
        // the page showing (-1 before the first), and whether the Logs tab is
        private int _shown = -1;
        private bool _active;

        public LogsPanel(DataflashLogs dataflash, TelemetryLogs telemetry)
        {
            Dataflash = dataflash;
            Telemetry = telemetry;
            _pages = new Control[] {dataflash, telemetry};
            AutoScaleMode = AutoScaleMode.None;

            _tabs = new FlatTabs(
                new FlatTabs.Tab
                {
                    Text = "Dataflash Logs",
                    ToolTip = "The vehicle's logs, downloaded over the link, and the tools for logs on this computer"
                },
                new FlatTabs.Tab
                {
                    Text = "Telemetry Logs",
                    ToolTip = "The telemetry logs this computer recorded, played back on the map and the HUD"
                })
            {
                AccentAtTop = true
            };
            // its tabs wrap onto more rows as it narrows: placed again for the height that needs
            _tabs.PreferredHeightChanged += (s, e) => PerformLayout();

            _host = new Panel();
            foreach (var page in _pages)
            {
                page.Dock = DockStyle.Fill;
                page.Visible = false;
                _host.Controls.Add(page);
            }

            Controls.Add(_host);
            Controls.Add(_tabs);
            _tabs.BringToFront();

            int open = Settings.Instance.GetInt32(PageSetting, 0);
            _tabs.Selected = open >= 0 && open < _pages.Length ? open : 0;
            ShowPage();
            _tabs.SelectedChanged += (s, e) =>
            {
                Settings.Instance[PageSetting] = _tabs.Selected.ToString();
                ShowPage();
            };
        }

        public DataflashLogs Dataflash { get; }
        public TelemetryLogs Telemetry { get; }

        /// <summary>The Logs tab shows: the strip and the page open placed and drawn, and the page started.</summary>
        public void Activate()
        {
            _active = true;
            PerformLayout();
            Invalidate(true);
            Start(_shown);
        }

        /// <summary>
        /// The strip along the bottom at the height its tabs need at this width, and the pages above it. Placed here
        /// rather than docked: the strip's height follows its width, and a height it changes to while a docked layout
        /// is under way is lost to that layout, leaving it out of place until the next.
        /// </summary>
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (_tabs == null || _host == null)
                return;

            var area = ClientSize;
            int height = _tabs.PreferredHeight;
            for (int i = 0; i < 3; i++)
            {
                _tabs.SetBounds(0, Math.Max(0, area.Height - height), area.Width, height);
                // at the width it was given its tabs may wrap otherwise, and need another height
                if (_tabs.PreferredHeight == height)
                    break;
                height = _tabs.PreferredHeight;
            }

            _host.SetBounds(0, 0, area.Width, Math.Max(0, area.Height - height));
        }

        /// <summary>The Logs tab hides: its page stopped.</summary>
        public void Deactivate()
        {
            _active = false;
            Stop(_shown);
        }

        // the page of the tab open shown, started while the Logs tab shows, and the other hidden and stopped
        private void ShowPage()
        {
            int page = _tabs.Selected;
            if (page == _shown || page < 0 || page >= _pages.Length)
                return;

            if (_shown >= 0)
            {
                if (_active)
                    Stop(_shown);
                _pages[_shown].Visible = false;
            }

            _shown = page;
            _pages[page].Visible = true;
            if (_active)
                Start(page);
        }

        private void Start(int page)
        {
            if (page == 0)
                Dataflash.Activate();
            else if (page == 1)
                Telemetry.Activate();
        }

        private void Stop(int page)
        {
            if (page == 0)
                Dataflash.Deactivate();
            else if (page == 1)
                Telemetry.Deactivate();
        }
    }
}
