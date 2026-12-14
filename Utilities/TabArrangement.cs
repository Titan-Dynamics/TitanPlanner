using System;
using System.Collections.Generic;
using System.Linq;

namespace MissionPlanner.Utilities
{
    /// <summary>
    /// Which of the FLY screen's tabs are under the HUD and which under the map, each side in its order, from the lists
    /// kept in the settings (tab names joined by ';'): one for each side and one of the tabs the user removed. Until
    /// any are kept (a first launch, an upgrade, or after Reset Tabs) both sides are their defaults, the tabs removed by
    /// default left off and any other tab (a plugin's) at the end of the HUD's. A tab none of the kept lists names (one
    /// added to the application since, or one the display configuration hid when they were kept) goes where it would
    /// by default: at the end of its side, or removed.
    /// </summary>
    public static class TabArrangement
    {
        /// <param name="tabs">The tabs that can show, in the screen's order.</param>
        /// <param name="hudDefaults">The tabs under the HUD by default, in their order.</param>
        /// <param name="mapDefaults">The tabs under the map by default, in their order.</param>
        /// <param name="removedDefaults">The tabs removed by default, for the + to add.</param>
        /// <param name="hud">The tabs kept under the HUD, in their order; null if never kept.</param>
        /// <param name="map">The tabs kept under the map, in their order; null if never kept.</param>
        /// <param name="removed">The tabs the user removed; null if never kept.</param>
        public static (List<string> Hud, List<string> Map) Arrange(IList<string> tabs, IList<string> hudDefaults,
            IList<string> mapDefaults, IList<string> removedDefaults, string hud, string map, string removed)
        {
            var hudTabs = new List<string>();
            var mapTabs = new List<string>();
            var available = new HashSet<string>(tabs);
            var placed = new HashSet<string>();

            if (hud == null && map == null && removed == null)
            {
                foreach (var name in mapDefaults)
                {
                    if (available.Contains(name) && placed.Add(name))
                        mapTabs.Add(name);
                }

                foreach (var name in hudDefaults)
                {
                    if (available.Contains(name) && placed.Add(name))
                        hudTabs.Add(name);
                }

                foreach (var name in tabs)
                {
                    if (!removedDefaults.Contains(name) && placed.Add(name))
                        hudTabs.Add(name);
                }

                return (hudTabs, mapTabs);
            }

            // a tab named on both sides is under the map
            foreach (var name in Split(map))
            {
                if (available.Contains(name) && placed.Add(name))
                    mapTabs.Add(name);
            }

            foreach (var name in Split(hud))
            {
                if (available.Contains(name) && placed.Add(name))
                    hudTabs.Add(name);
            }

            // the rest where they'd be by default
            var off = new HashSet<string>(Split(removed));
            foreach (var name in tabs)
            {
                if (off.Contains(name) || removedDefaults.Contains(name) || !placed.Add(name))
                    continue;
                (mapDefaults.Contains(name) ? mapTabs : hudTabs).Add(name);
            }

            return (hudTabs, mapTabs);
        }

        /// <summary>Tab names as a list is kept: each followed by ';'.</summary>
        public static string Join(IEnumerable<string> names)
        {
            return string.Concat(names.Select(a => a + ";"));
        }

        private static List<string> Split(string list)
        {
            return string.IsNullOrEmpty(list)
                ? new List<string>()
                : list.Split(new[] {';'}, StringSplitOptions.RemoveEmptyEntries).ToList();
        }
    }
}
