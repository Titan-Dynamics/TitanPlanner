using MissionPlanner.Utilities;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// The DATA (2D) map's own settings, set in its settings window (<see cref="Map2DSettingsDialog"/>) and read where
    /// they act. The map's other settings (its overlays, the vehicle's lines and icon, rotation, the cache) keep the
    /// keys Config, Planner had for them.
    /// </summary>
    public static class Map2DSettings
    {
        /// <summary>The wind compass in the bottom-right corner, left of the legend button.</summary>
        public static bool ShowWind
        {
            get => Settings.Instance.GetBoolean("Map2D_ShowWind", true);
            set => Settings.Instance["Map2D_ShowWind"] = value.ToString();
        }

        /// <summary>The mission's progress along the top while there is a mission: its waypoints, and how far along it is.</summary>
        public static bool ShowMissionProgress
        {
            get => Settings.Instance.GetBoolean("Map2D_ShowMissionProgress", true);
            set => Settings.Instance["Map2D_ShowMissionProgress"] = value.ToString();
        }

        /// <summary>Double-clicking the map flies there (Guided).</summary>
        public static bool DoubleClickFlyToHere
        {
            get => Settings.Instance.GetBoolean("DoubleClickFlyToHere", true);
            set => Settings.Instance["DoubleClickFlyToHere"] = value.ToString();
        }

        /// <summary>Clicking a mission waypoint makes it the current one and switches to Auto, once confirmed.</summary>
        public static bool ClickWaypointGoThere
        {
            get => Settings.Instance.GetBoolean("Map2D_ClickWaypointGoThere", true);
            set => Settings.Instance["Map2D_ClickWaypointGoThere"] = value.ToString();
        }
    }
}
