using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using OSDConfigurator;
using OSDConfigurator.GUI;
using OSDConfigurator.Models;

namespace MissionPlanner.Controls.Osd
{
    /// <summary>
    /// The OSD's settings, and its screens, as tabs. It has what the OSD configurator (ExtLibs/OSDConfigurator) makes of the
    /// parameters and draws the screens with it, in place of that project's own controls.
    /// </summary>
    public sealed class OsdScreens : Panel
    {
        private readonly ThemedTabStrip _tabs = new ThemedTabStrip {Dock = DockStyle.Fill};
        private readonly List<Control> _pages = new List<Control>();

        public OsdScreens()
        {
            Controls.Add(_tabs);
            _tabs.SelectedIndexChanged += (s, e) =>
            {
                if (_tabs.SelectedIndex >= 0 && (_pages[_tabs.SelectedIndex] as OsdScreenView)?.OfParameters == true)
                    ParametersShown?.Invoke();
            };
        }

        /// <summary>What the items are called in the preview.</summary>
        public IItemCaptionProvider CaptionProvider { get; set; }

        /// <summary>The vehicle's parameter that an item of screens 5 and 6 is for; empty for none, null while it isn't known.</summary>
        public Func<OSDItem, string> ParameterOf { get; set; }

        /// <summary>A screen of the vehicle's parameters was opened.</summary>
        public event Action ParametersShown;

        /// <summary>The screen whose layout was copied, to paste to another.</summary>
        internal OSDScreen Copied { get; set; }

        /// <summary>Shows these, and the screens in them, on the tab that was open.</summary>
        public void ApplySettings(IList<IOSDSetting> settings)
        {
            int open = _tabs.SelectedIndex;
            _tabs.Clear();
            _pages.ForEach(a => a.Dispose());
            _pages.Clear();
            Copied = null;

            var config = ConfigFactory.Create(settings, Enumerable.Range(1, 6));
            var all = new Panel {Padding = new Padding(10, 10, 10, 0)};
            var table = new OsdSettingTable("Setting", config.Options) {Dock = DockStyle.Fill};
            if (config.Screens.Length == 0)
            {
                // under the table, which docks first: the last one added
                table.Dock = DockStyle.Top;
                table.Height = table.FullHeight;
                all.Controls.Add(new Label
                {
                    Text = "Its screens are here once its type is set and the vehicle has restarted.",
                    Dock = DockStyle.Top, Height = 48, Font = Look.Text, TextAlign = ContentAlignment.MiddleCenter
                });
            }

            all.Controls.Add(table);
            AddPage("Settings", all);
            foreach (var screen in config.Screens)
                AddPage(screen.Name, new OsdScreenView(this, screen, CaptionProvider));
            _tabs.SelectedIndex = open;
        }

        private void AddPage(string name, Control page)
        {
            _pages.Add(page);
            _tabs.AddTab(name, page);
        }

        /// <summary>Draws the screens again, with what their items are called now.</summary>
        public void Redraw()
        {
            foreach (var page in _pages.OfType<OsdScreenView>())
                page.Redraw();
        }

        /// <summary>What an item shows.</summary>
        internal string AboutItem(OSDItem item)
        {
            if (!IsParameter(item))
                return OsdParameter.Shows(item.Enabled.Name);
            var parameter = ParameterOf?.Invoke(item);
            return parameter == null ? "" : parameter.Length == 0 ? "Not set" : parameter;
        }

        internal static bool IsParameter(OSDItem item)
        {
            return item.Name.StartsWith("PARAM");
        }
    }
}
