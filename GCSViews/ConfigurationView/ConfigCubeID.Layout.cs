using MissionPlanner.Controls;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    // the page as one card of steps: the designer's controls hold the values, off the page
    public partial class ConfigCubeID
    {
        private SettingsCard _steps;

        private void BuildPage()
        {
            var firmware = MainV2.comPort.MAV.cs.firmware.ToString();
            var port = Cell.Of(mavpasscombo, 0, Cell.Description("SERIAL_PASS2", firmware));
            var timeout = (NumberCell) Cell.Of(mavnumtimeout, 0, Cell.Description("SERIAL_PASSTIMO", firmware));
            timeout.Units = "s";
            but_upfw.Text = "Latest firmware";
            but_customfw.Text = "From a file";
            var latest = (ButtonCell) Cell.Of(but_upfw);
            latest.Tone = ButtonTone.Main;

            _steps = new SettingsCard("Update the CubeID");
            _steps.AddStep("Pass its port through",
                "Have the autopilot pass this link through to the port the CubeID is wired to. Set these with the autopilot picked.");
            _steps.Add("Port the CubeID is on", port).Indented = true;
            _steps.Add("Timeout", timeout)
                .WithHint("Seconds without data before the port goes back to what it was; 0 for none.").Indented = true;
            _steps.Add("Run the port at 57600 baud", Cell.Of(CHK_forcebaud))
                .WithHint("The speed of this link while it updates, which the autopilot gives the CubeID's port.").Indented = true;
            _steps.AddStep("Pick the CubeID", "Pick its Remote ID component in the list of vehicles at the top right.",
                Cell.Value(() => CubeIDPicked ? "Picked" : "Not picked"));
            _steps.AddStep("Update it", "To CubePilot's latest firmware, or to a file of your own.", latest, Cell.Of(but_customfw));

            var page = new CardPage("CubeID Update",
                "Updates the firmware of a CubePilot CubeID, the Remote ID module, through the autopilot it is wired to.");
            page.Add(_steps);
            Controls.Clear();
            Controls.Add(page);
        }
    }
}
