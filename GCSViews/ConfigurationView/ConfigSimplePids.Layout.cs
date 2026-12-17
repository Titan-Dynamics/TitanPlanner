using System;
using MissionPlanner.Controls;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    // the page as a card with a slider for each thing the file has that the vehicle has too
    public partial class ConfigSimplePids
    {
        private readonly CardGrid _items = new CardGrid(300);
        private readonly CardText _none = new CardText("This vehicle has none of these settings. Extended Tuning has the ones it has.", 9.5F);
        private readonly CardText _written = new CardText("", 9F, dim: true);

        private void BuildPage()
        {
            var page = new CardPage(Strings.BasicTuning,
                "How the copter answers, without the numbers behind it. A change is written at once. The marked part of a slider is where most copters are.");
            page.Add(new CardWarning {Text = TXT_info.Text, Mild = true}, 16);
            page.Add(_none, 20);
            page.Add(_items);
            page.Add(_written);
            Controls.Clear();
            Controls.Add(page);
        }

        private void ShowItems()
        {
            var card = new SettingsCard();
            foreach (var item in piditems)
            {
                int decimals = BitConverter.GetBytes(decimal.GetBits(item.increment)[3])[2];
                Func<double> get = () => Math.Round(item.paramvalue, 6), least = () => Math.Round(item.least, 6), most = () => Math.Round(item.most, 6);
                void Set(double value) => Write(item, (float) Math.Round(value, 6));

                var slider = new SliderCell(get, Set, least, most) {Grain = (double) item.increment, Range = () => (item.min, item.max), Width = 280};
                var number = new NumberCell(get, Set, least, most, (double) item.increment, decimals);
                slider.ToolTip = number.ToolTip = Cell.Description(item.paramname, MainV2.comPort.MAV.cs.firmware.ToString());
                card.Add(item.title.Trim().TrimEnd(':'), slider, number).WithHint(item.desc.Trim());
            }

            _items.SetCards(card);
            _items.Visible = piditems.Count > 0;
            _none.Visible = piditems.Count == 0;
            _written.Text = "";
        }

        private void ShowWritten(string what)
        {
            _written.Text = "Written: " + what;
        }

        // back at what the vehicle has
        private void ShowRefused(configitem item)
        {
            item.paramvalue = (float) (MainV2.comPort.MAV.param[item.paramname]?.Value ?? item.paramvalue);
            _items.Invalidate(true);
        }
    }
}
