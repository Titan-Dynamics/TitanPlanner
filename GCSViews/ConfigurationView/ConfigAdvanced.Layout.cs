using System.Windows.Forms;
using MissionPlanner.Controls;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    // the page as cards: a tool's name is its designer button's text, and what it does the label's beside that
    public partial class ConfigAdvanced
    {
        private void BuildPage()
        {
            void Add(SettingsCard card, MyButton button, Label does, string press = "Open")
            {
                var cell = Cell.Button(press, button.PerformClick);
                cell.Width = 84;
                card.Add(() => button.Text, cell).WithHint(does.Text);
            }

            var link = new SettingsCard("Link");
            Add(link, but_mavinspector, label3);
            Add(link, BUT_outputMavlink, label6);
            Add(link, BUT_supportproxy, label14);
            Add(link, but_signkey, label5);

            var position = new SettingsCard("Position");
            Add(position, BUT_outputnmea, label7);
            Add(position, BUT_follow_me, label8);
            Add(position, BUT_movingbase, label10);

            var logs = new SettingsCard("Logs");
            Add(logs, but_fft, label12);
            Add(logs, BUT_spect, label13);
            Add(logs, but_anonlog, label11, "Pick a log");

            var planner = new SettingsCard("Warnings, sensors and parameters");
            Add(planner, but_warningmanager, label2);
            Add(planner, but_proximity, label4);
            Add(planner, BUT_paramgen, label9, "Update");

            var page = new CardPage("Tools", "For advanced users");
            page.Add(new CardGrid(420, link, position, logs, planner) {Packed = true}, 20);
            Controls.Clear();
            Controls.Add(page);
        }
    }
}
