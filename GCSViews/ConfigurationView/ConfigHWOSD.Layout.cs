using System;
using System.ComponentModel;
using MissionPlanner.Controls;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    // the page: a card with the one thing it does
    public partial class ConfigHWOSD
    {
        private MyButton BUT_osdrates;
        private ActionCard _telemetry, _reboot;

        private void BuildPage()
        {
            Name = "ConfigHWOSD";
            var texts = new ComponentResourceManager(typeof(ConfigHWOSD));
            string Text(string name) => texts.GetString(name + ".Text");

            BUT_osdrates = ActionCard.Button<MyButton>(Text("BUT_osdrates"), () => BUT_osdrates_Click(BUT_osdrates, EventArgs.Empty));
            BUT_osdrates.Width = Math.Max(120, Look.ButtonWidth(BUT_osdrates.Text));
            _telemetry = new ActionCard("Telemetry", Text("label7"), 0, BUT_osdrates);
            _reboot = PageParams.RebootCard("The flight controller only sets up its telemetry as it starts.");

            var page = new CardPage(Text("label6"),
                "For an OSD on a telemetry port, such as a MinimOSD. One on the flight controller itself is set up under Onboard OSD in CONFIG.");
            page.Add(_telemetry, 20);
            page.Add(_reboot);
            Controls.Add(page);
        }
    }
}
