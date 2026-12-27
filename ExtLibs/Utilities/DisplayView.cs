namespace MissionPlanner.Utilities
{
    public enum SeverityLevel
    {
        Emergency,
        Alert,
        Critical,
        Error,
        Warning,
        Notice,
        Info,
        Debug
    }

    /// <summary>
    /// What the screens show: everything the app has. Upstream's pages ask it for each of their parts, as its Layout setting,
    /// which isn't here, hides some of them.
    /// </summary>
    public class DisplayView
    {
        public bool displayRTKInject { get; } = true;
        public bool displayGPSOrder { get; } = true;
        public bool displayHWIDs { get; } = true;
        public bool displayADSB { get; } = true;

        // main window
        public bool displayTerminal { get; } = true;

        // FLY
        public bool displayQuickTab { get; } = true;
        public bool displayPreFlightTab { get; } = true;
        public bool displayAdvActionsTab { get; } = true;
        public bool displaySimpleActionsTab { get; } = false;
        public bool displayGaugesTab { get; } = false;
        public bool displayStatusTab { get; } = true;
        public bool displayScriptsTab { get; } = true;
        public bool displayTelemetryTab { get; } = true;
        public bool displayMessagesTab { get; } = true;
        public bool displayTransponderTab { get; } = true;
        public bool displayParamsTab { get; } = true;
        public bool displayVideoTab { get; } = true;
        public bool displayTuningTab { get; } = true;
        public bool displayInspectorTab { get; } = true;

        // PLAN
        public bool displayRallyPointsMenu { get; } = true;
        public bool displayGeoFenceMenu { get; } = true;
        public bool displaySplineCircleAutoWp { get; } = true;
        public bool displayTextAutoWp { get; } = true;
        public bool displayCircleSurveyAutoWp { get; } = true;
        public bool displayPoiMenu { get; } = true;
        public bool displayTrackerHomeMenu { get; } = true;
        public bool displayCheckHeightBox { get; } = true;
        public bool displayPluginAutoWp { get; } = true;

        // Setup
        public bool displayInstallFirmware { get; } = true;
        public bool displayFrameType { get; } = true;
        public bool displayAccelCalibration { get; } = true;
        public bool displayCompassConfiguration { get; } = true;
        public bool displayRadioCalibration { get; } = true;
        public bool displayEscCalibration { get; } = true;
        public bool displayFlightModes { get; } = true;
        public bool displayFailSafe { get; } = true;
        public bool displaySikRadio { get; } = true;
        public bool displayBattMonitor { get; } = true;
        public bool displayCAN { get; } = true;
        public bool displayCompassMotorCalib { get; } = true;
        public bool displayRangeFinder { get; } = true;
        public bool displayAirSpeed { get; } = true;
        public bool displayPx4Flow { get; } = true;
        public bool displayOpticalFlow { get; } = true;
        public bool displayOsd { get; } = true;
        public bool displayCameraGimbal { get; } = true;
        public bool displayMotorTest { get; } = true;
        public bool displayBluetooth { get; } = true;
        public bool displayParachute { get; } = true;
        public bool displayEsp { get; } = true;
        public bool displayAntennaTracker { get; } = true;
        public bool displaySerialPorts { get; } = true;

        // Config
        public bool displayGeoFence { get; } = true;
        public bool displayBasicTuning { get; } = true;
        public bool displayExtendedTuning { get; } = true;
        public bool displayStandardParams { get; } = false;
        public bool displayAdvancedParams { get; } = false;
        public bool displayMavFTP { get; } = true;
        public bool displayFullParamList { get; } = true;
        public bool displayParamCommitButton { get; } = false;
        public bool standardFlightModesOnly { get; } = false;
        public bool displayInitialParams { get; } = true;
        public bool isAdvancedMode { get; } = true;
        public bool displayREPL { get; } = true;
        public bool displayServoOutput { get; } = true;
        public bool displayJoystick { get; } = true;
        public bool displayOSD { get; } = true;
        public bool displayPlannerSettings { get; } = true;
        public bool displayFFTSetup { get; } = true;
        public bool displayPreFlightTabEdit { get; } = true;

        public bool lockQuickView { get; } = false;
    }
}
