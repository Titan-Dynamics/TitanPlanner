using System.Collections.Generic;
using SkiaSharp;

namespace MissionPlanner.Controls.TitanHud
{
    /// <summary>
    /// What one frame of the Titan HUD shows, in the user's units, gathered by the HUD so painting needs nothing else.
    /// Angles are in degrees; NaN marks a value the vehicle hasn't reported, or one the HUD's options leave out.
    /// </summary>
    public sealed class HudFrame
    {
        public float Width;
        public float Height;

        /// <summary>The synthetic sky and ground; off over video, and on an overlay.</summary>
        public bool DrawBackground = true;

        /// <summary>Text and symbol size relative to the HUD's own size.</summary>
        public double SymbolScale = 1.0;

        /// <summary>Lines and text, light gray without a link; cautions and warnings stay orange and red.</summary>
        public SKColor SymbolColor = SKColors.White;

        /// <summary>The autopilot's targets (heading, speed, altitude, the waypoint and its track), light gray without a link.</summary>
        public SKColor TargetColor = new SKColor(0xFF, 0xA5, 0x00);

        // The sky, from its top color at the top of the view to its bottom color at the horizon, and the ground, from
        // its top color at the horizon to its bottom color at the bottom: the theme's, as the legacy HUD has them
        public SKColor SkyTop = new SKColor(0x00, 0x00, 0xFF);
        public SKColor SkyBottom = new SKColor(0xAD, 0xD8, 0xE6);
        public SKColor GroundTop = new SKColor(0x9B, 0xB8, 0x24);
        public SKColor GroundBottom = new SKColor(0x41, 0x4F, 0x07);

        /// <summary>Drives the flashing warnings.</summary>
        public long ClockMs;

        // The HUD's display options
        public bool ShowAttitude = true;
        public bool ShowHeading = true;
        public bool ShowSpeed = true;
        public bool ShowAltitude = true;

        /// <summary>A link is open (or a log playing).</summary>
        public bool HasVehicle;

        /// <summary>Packets are arriving on it.</summary>
        public bool Connected;

        public bool Armed;
        public bool Failsafe;
        public bool SafetyActive;
        public bool PrearmAvailable;
        public bool PrearmOk;

        public double Roll;
        public double Pitch;
        public double Heading;

        /// <summary>Shows the flight path marker: the HUD's AOA/SSA option, as on the legacy HUD.</summary>
        public bool FlightPathValid;

        /// <summary>
        /// The flight path marker's place from the nose, as the legacy HUD's: the angle of attack below it and the
        /// sideslip to its right, in degrees, as the autopilot reports them (AOA_SSA); zero from one that doesn't.
        /// </summary>
        public double FlightPathAoa;

        public double FlightPathSsa;

        /// <summary>Where the vehicle is moving over the ground; NaN when it isn't moving enough to say.</summary>
        public double GroundTrack = double.NaN;

        /// <summary>Degrees a second.</summary>
        public double TurnRate;

        public double TargetHeading = double.NaN;

        /// <summary>NaN, or zero, without an airspeed sensor.</summary>
        public double Airspeed = double.NaN;

        public double Groundspeed;

        /// <summary>Change of the displayed speed over the trend time.</summary>
        public double SpeedTrend;

        public double TargetSpeed = double.NaN;

        /// <summary>Half the speed tape.</summary>
        public double SpeedRange = 12.0;

        /// <summary>The speed readout in the warning color (low airspeed while armed).</summary>
        public bool LowSpeed;

        /// <summary>The ground speed line in the caution color.</summary>
        public bool LowGroundspeed;

        public double VerticalSpeed;

        /// <summary>Angle of attack; NaN for none.</summary>
        public double Aoa = double.NaN;

        public double AoaCaution = 15.0;
        public double AoaWarning = 21.0;

        /// <summary>Above home.</summary>
        public double Altitude;

        /// <summary>Change of altitude over the trend time.</summary>
        public double AltitudeTrend;

        public double TargetAltitude = double.NaN;

        /// <summary>Half the altitude tape.</summary>
        public double AltitudeRange = 15.0;

        public bool HomeSet;

        /// <summary>Meters, positive with the track to the right.</summary>
        public double XtrackMeters = double.NaN;

        public double DistanceToHome = double.NaN;
        public double HeadingToHome = double.NaN;
        public int WpNumber;
        public double WpDistance = double.NaN;
        public double WpBearing = double.NaN;

        /// <summary>Seconds.</summary>
        public double WpTimeToGo = double.NaN;

        public string Mode = "";

        /// <summary>Where the wind comes from.</summary>
        public double WindDirection = double.NaN;

        public double WindSpeed = double.NaN;

        public HudBattery Battery = HudBattery.None;
        public HudBattery Battery2 = HudBattery.None;

        /// <summary>GPS_FIX_TYPE, -1 for no row.</summary>
        public int GpsFix = -1;

        public int GpsSatellites = -1;
        public int Gps2Fix = -1;

        /// <summary>Worst axis, m/s/s.</summary>
        public double Vibration = double.NaN;

        /// <summary>0..1, worst normalized variance.</summary>
        public double EkfStatus = double.NaN;

        /// <summary>The vibration and EKF rows are drawn by a plugin (IHudIconRenderer): left empty, their place reported.</summary>
        public bool VibrationCustom;

        public bool EkfCustom;

        /// <summary>Percent.</summary>
        public double LinkQuality = double.NaN;

        /// <summary>The autopilot's processor load, percent.</summary>
        public double Load = double.NaN;

        public string Message = "";

        /// <summary>MAV_SEVERITY.</summary>
        public int MessageSeverity = 6;

        // The synthetic ground grid: the vehicle's position from home, and its height above it, in meters
        public double NorthMeters = double.NaN;
        public double EastMeters = double.NaN;
        public double HeightMeters;

        public string SpeedUnits = "";
        public string AltitudeUnits = "";
        public string DistanceUnits = "";

        /// <summary>The user's own readouts, in their order.</summary>
        public IList<HudUserItem> UserItems;

        internal HudFrame Copy()
        {
            return (HudFrame) MemberwiseClone();
        }
    }

    public struct HudBattery
    {
        public static readonly HudBattery None = new HudBattery
            {Voltage = double.NaN, Current = double.NaN, Remaining = double.NaN};

        public double Voltage;
        public double Current;

        /// <summary>Percent.</summary>
        public double Remaining;

        /// <summary>0 normal, 1 low (a caution), 2 critical (a warning).</summary>
        public int State;

        /// <summary>Its cells, to show their voltage; 0 for the pack's.</summary>
        public int Cells;
    }

    /// <summary>One of the user's readouts: a label and its value, or a line of text (no value).</summary>
    public struct HudUserItem
    {
        public HudUserItem(string label, string value)
        {
            Label = label;
            Value = value;
        }

        public readonly string Label;
        public readonly string Value;
    }

    /// <summary>Where the painter put what can be clicked, and whether something flashes.</summary>
    public sealed class HudHits
    {
        public SKRect Ekf;
        public SKRect Vibration;
        public SKRect Prearm;

        /// <summary>The text size of the system rows, for plugins drawing their own.</summary>
        public int FontSize;

        /// <summary>Something flashes: paint again within <see cref="HudPainter.BlinkMs"/>.</summary>
        public bool Blinking;

        internal void Clear()
        {
            Ekf = Vibration = Prearm = SKRect.Empty;
            FontSize = 0;
            Blinking = false;
        }
    }
}
