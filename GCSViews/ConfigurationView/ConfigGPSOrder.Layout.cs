using System;
using System.Linq;
using MissionPlanner.Controls;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    // the page: a choice of the node for each of the two
    public partial class ConfigGPSOrder
    {
        private readonly SettingsCard _order = new SettingsCard("Order");
        private readonly CardText _none = new CardText("This vehicle has no GPS on a CAN port, or its firmware can't set their order.", 9.5F);
        private SettingsRow[] _rows;
        private ActionCard _reboot;

        private void BuildPage()
        {
            Name = "ConfigGPSOrder";
            _rows = new[] {"First GPS", "Second GPS"}.Select((a, i) => _order.Add(a, Choice(i))).ToArray();
            _reboot = PageParams.RebootCard("The flight controller only gives them their places as it starts.");

            var page = new CardPage("CAN GPS Order",
                "With two GPSs on CAN, the one that answers first is the first GPS, which can change from one start to the next. Pick them here to keep them in order.");
            page.Add(_order, 20);
            page.Add(_reboot);
            page.Add(_none, 20);
            Controls.Add(page);
        }

        private Cell Choice(int gps)
        {
            return new ChoiceCell(
                () => new[] {new DropItem("Whichever answers first", 0)}.Concat(Nodes().Select(a => new DropItem("Node " + a, a))),
                () => Set(gps), a => Pick(gps, (int) a))
            {
                VisibleWhen = () => Has(gps), FaintWhen = () => Set(gps) == 0,
                ToolTipWhen = () => Cell.Description(Override[gps], MainV2.comPort.MAV.cs.firmware.ToString())
            };
        }

        private void ShowOrder()
        {
            _order.Visible = Has(0);
            _none.Visible = !Has(0);
            _order.About = Has(0) && !Has(1) ? "There is only one GPS. A second one shows here once its type is set, in the full parameter list." : null;
            for (int i = 0; i < _rows.Length; i++)
                _rows[i].Hint = Found(i) == 0 ? "None has answered." : "Node " + Found(i) + " now.";
            _order.LayOut();
        }
    }
}
