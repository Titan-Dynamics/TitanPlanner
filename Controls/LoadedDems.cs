using System.Diagnostics;
using System.IO;
using System.Windows.Forms;
using MissionPlanner.GCSViews;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls
{
    /// <summary>The elevation models that are loaded, each to be shown on the maps.</summary>
    public sealed class LoadedDems : CardWindow
    {
        public LoadedDems()
        {
            Text = "Loaded DEMs";
            var table = new SettingsTable {EmptyText = "None are loaded. Put GeoTIFF files in the folder, then restart the planner."};
            table.AddColumn("File", 200, 3).AddColumn("Size", 100, 0, TextFormatFlags.Right).AddColumn("Bits", 60, 0, TextFormatFlags.Right)
                .AddColumn("Projection", 160, 2, spare: true).AddColumn("", 80);
            foreach (var model in GeoTiff.index)
            {
                var name = new ValueCell(() => Path.GetFileName(model.FileName)) {Strong = true, ToolTip = model.FileName + "\n" + model.Area};
                table.AddRow(name, model.width + " x " + model.height, model.bits,
                    model.srcProjection?.Name ?? model.srcProjection?.Transform?.Name ?? "", Cell.Button("Show", () =>
                    {
                        FlightData.instance?.gMapControl1.SetZoomToFitRect(model.Area);
                        FlightPlanner.instance?.MainMap.SetZoomToFitRect(model.Area);
                    }));
            }

            Page.Add(table, 0);
            SetUp(760, Cell.Button("Open folder", () => Process.Start(new ProcessStartInfo(srtm.datadirectory) {UseShellExecute = true})));
            Say(GeoTiff.index.Count + (GeoTiff.index.Count == 1 ? " model" : " models"));
        }
    }
}
