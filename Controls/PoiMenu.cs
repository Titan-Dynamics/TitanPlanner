using System;
using System.ComponentModel;
using System.Linq;
using System.Windows.Forms;
using GMap.NET.WindowsForms;
using MissionPlanner.Maps;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls
{
    /// <summary>What either 2D map's right-click menu has for points of interest.</summary>
    internal static class PoiMenu
    {
        /// <summary>Puts the map's own items for them in its POI menu.</summary>
        /// <param name="here">Where the map was right-clicked.</param>
        public static void Fill(ToolStripMenuItem menu, Func<PointLatLngAlt> here)
        {
            menu.DropDownItems.Add("Insert here", null, (s, e) => POI.POIAdd(here()));
            menu.DropDownItems.Add("Import", null, (s, e) => POI.POILoad());
            var export = menu.DropDownItems.Add("Export", null, (s, e) => POI.POISave());
            var clear = menu.DropDownItems.Add("Clear all", null, (s, e) => POI.POIClear());
            menu.DropDownOpening += (s, e) => export.Enabled = clear.Enabled = POI.Count > 0;
        }

        /// <summary>
        /// Shows a point of interest's own menu in place of the map's, as that opens, where the pointer is on one. False where
        /// it isn't.
        /// </summary>
        /// <param name="first">What else it has, before Edit and Delete, or null.</param>
        public static bool ShowInstead(Control map, GMapOverlay points, CancelEventArgs e,
            string first = null, Action<GMapMarkerPOI> chosen = null)
        {
            var point = points.Markers.OfType<GMapMarkerPOI>().LastOrDefault(a => a.IsMouseOver);
            if (point == null)
                return false;

            e.Cancel = true;
            var own = new ContextMenuStrip();
            ThemedMenuRenderer.Apply(own);
            if (first != null)
                own.Items.Add(first, null, (s, a) => chosen(point));
            own.Items.Add("Edit", null, (s, a) => POI.POIEdit(point));
            own.Items.Add("Delete", null, (s, a) => POI.POIDelete(point));
            // after its click, which comes once it has closed
            own.Closed += (s, a) => map.BeginInvoke((Action) own.Dispose);
            // once this one is done opening
            var at = map.PointToClient(Control.MousePosition);
            map.BeginInvoke((Action) (() => own.Show(map, at)));
            return true;
        }
    }
}
