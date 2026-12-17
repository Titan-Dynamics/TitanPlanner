namespace MissionPlanner.GCSViews.ConfigurationView
{
    /// <summary>The AM32 ESC configurator.</summary>
    public class ConfigAM32 : ConfigWebPage
    {
        protected override string Url => "https://am32.ca/configurator";

        protected override void BeforeFirstLoad()
        {
            Common.MessageShowAgain("AM32 Configurator",
                "Disconnect TitanPlanner from the vehicle before using the AM32 configurator.");
        }
    }
}
