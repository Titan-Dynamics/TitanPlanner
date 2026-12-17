using System.Drawing;
using System.Windows.Forms;
using MissionPlanner.ArduPilot;
using MissionPlanner.Controls;
using MissionPlanner.Utilities;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    // the page as cards: what comes first, what the vehicle has, and the button. The designer's fields hold the values, off
    // the page.
    public partial class ConfigInitialParams
    {
        private ActionCard _calculate;

        private void BuildPage()
        {
            bool quadplane = MainV2.comPort.MAV.cs.firmware == Firmwares.ArduPlane;
            var before = new ActionCard("Before you start", textBox1.Text, 0,
                ActionCard.Button<SecondaryButton>("Read the Guide", () => linkLabel1_LinkClicked(linkLabel1, null)));

            cmb_batterytype.DropDownStyle = ComboBoxStyle.DropDownList;
            var craft = new SettingsCard("Props and battery");
            craft.Add(quadplane ? "Lift propeller diameter" : "Propeller diameter", Number(t_prop, 1, 80, 1, 1, "in"))
                .WithHint("The first number on it: 10 for a 10x4.5");
            craft.Add("Battery cells in series", Number(t_cellcount, 1, 40, 1, 0, null)).WithHint("4 for a 4S battery");
            craft.Add("Battery type", Cell.Of(cmb_batterytype)).WithHint("Sets the cell voltages below");
            craft.Add("Cell voltage when full", Number(t_cellmax, 2, 5, 0.05, 2, "V"));
            craft.Add("Cell voltage when empty", Number(t_cellmin, 2, 5, 0.05, 2, "V"));

            var options = new SettingsCard("Options");
            options.Add("T-Motor Flame ESCs", Cell.Of(cb_tmotor)).WithHint("Sets the output range and the thrust curve these have");
            // only ArduCopter 4's are known
            var suggested = Cell.Of(cb_suggested);
            suggested.VisibleWhen = () => !quadplane && MainV2.comPort.MAV.cs.version.Major == 4;
            options.Add("Battery failsafe and fence", suggested)
                .WithHint("Comes home when the battery is low and lands when it is critical, and stays under 120 m and within 150 m of home");

            btn_docalc.Text = "Calculate";
            btn_docalc.Font = Look.Text;
            btn_docalc.Size = new Size(120, 28);
            _calculate = new ActionCard("Calculate", "Shows the new values beside the vehicle's, to choose which to write.", 0, btn_docalc);

            var page = new CardPage("Initial Tune Parameters",
                "Values to start tuning a new " + (quadplane ? "quadplane" : "copter") + " from, worked out from its props and battery.");
            page.Add(before, 20);
            page.Add(new CardGrid(400, craft, options));
            page.Add(_calculate);
            Controls.Clear();
            Controls.Add(page);
        }

        // a number that is kept in a text box
        private static Cell Number(TextBox box, double least, double most, double step, int decimals, string units)
        {
            return Cell.Number(() => box.Text.ConvertToDouble(), a => box.Text = a.ToString(), least, most, step, decimals, units);
        }
    }
}
