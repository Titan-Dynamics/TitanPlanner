using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using MissionPlanner.Controls;
using MissionPlanner.Utilities;

namespace MissionPlanner
{
    // the Tools window's layout: a card for each section of its tools, under a search, and the vehicle's sensors beside them.
    // The designer's buttons have the handlers, and are the cells that run them
    public partial class temp
    {
        private sealed class Tool
        {
            public string SearchText;
            public bool Found = true;
        }

        private readonly List<(SettingsCard Card, List<Tool> Tools)> sections = new List<(SettingsCard, List<Tool>)>();
        private readonly CardPage page = new CardPage {Tight = true};
        private readonly CardText count = new CardText("", 9F, dim: true);
        private readonly CardText noMatch = new CardText("", 9F, dim: true) {Visible = false};
        private CardGrid grid;
        private PlaceholderTextBox search;

        /// <summary>
        /// Every tool: the section it is listed in, its name and what it does, and what its button says where that isn't Open,
        /// in the order shown. A button the designer has and this doesn't (one added upstream) is listed under Other, with its
        /// own text and the description beside it.
        /// </summary>
        private (string Section, MyButton Button, string Title, string Description, string Press)[] Catalog()
        {
            return new[]
            {
                ("Vehicle", but_lrhdashboard, "LRH Dashboard",
                    KeyboardShortcuts.Label("Power, range and link over 60 s", typeof(MainV2),
                        nameof(MainV2.ShortcutLRHDashboard)), "Open"),
                ("Vehicle", but_reboot, "Reboot Vehicle", "Restart the autopilot", "Reboot"),
                ("Vehicle", but_disablearmswitch, "Toggle Safety Switch", "Press the safety switch remotely", "Toggle"),
                ("Vehicle", BUT_QNH, "Set QNH", "Set the barometer's ground pressure", "Set"),
                ("Vehicle", but_acbarohight, "Adjust Baro Height", "Shift the height the barometer gives", "Open"),
                ("Vehicle", but_messageinterval, "Message Intervals", "Set how often a MAVLink message is sent", "Open"),
                ("Vehicle", but_signkey, "MAVLink Signing", "Set up MAVLink 2 signing keys", "Open"),
                ("Vehicle", but_paramrestore, "Restore Parameters", "Write a parameter file, enabling features first", "Pick a file"),
                ("Vehicle", BUT_forcecal_accel, "Force Accel Calibration", "Count as calibrated after a restore", "Mark"),
                ("Vehicle", BUT_forcecal_mag, "Force Compass Calibration", "Count as calibrated after a restore", "Mark"),
                ("Vehicle", but_proximity, "Proximity", "Show what the proximity sensors see", "Open"),
                ("Vehicle", but_optflowcalib, "Optical Flow Image", "Show a PX4Flow sensor's camera image", "Open"),

                ("Firmware & Hardware", but_blupdate, "Bootloader Upgrade", "Update the bootloader (can brick it)", "Upgrade"),
                ("Firmware & Hardware", but_dfumode, "DFU Mode", "Reboot into DFU mode for USB flashing", "Reboot"),
                ("Firmware & Hardware", but_apjtool, "APJ Tool", "Put default parameters in an .apj file", "Pick files"),
                ("Firmware & Hardware", but_getfw, "Download All Firmware", "Keep all current firmware in History", "Download"),
                ("Firmware & Hardware", but_hwids, "Decode Device IDs", "What a sensor ID such as COMPASS_DEV_ID is", "Decode"),
                ("Firmware & Hardware", but_driverclean, "Clean Drivers", "Remove the installed autopilot drivers", "Remove"),

                ("Logs", butlogindex, "Log Index", "Browse a folder of telemetry logs", "Open"),
                ("Logs", BUT_sorttlogs, "Sort TLogs", "Sort tlogs by vehicle type and sysid", "Pick a folder"),
                ("Logs", but_sortlogs, "Re-sort All Logs", "Re-sort every log in the log folder", "Sort"),
                ("Logs", but_maplogs, "Map Logs", "Save a map image of each log", "Pick a folder"),
                ("Logs", myButton1, "Split DataFlash Log", "Split a DataFlash log into pieces", "Pick a log"),
                ("Logs", but_anonlog, "Anonymize Log", "Copy a log with its positions moved (beta)", "Pick a log"),
                ("Logs", but_logdlscp, "Download Logs over SSH", "Download logs from APSync by SCP", "Open"),
                ("Logs", but_remotedflogger, "Remote DataFlash Log", "Stream the DataFlash log to this PC", "Start"),
                ("Logs", BUT_magfit2, "Mag Offsets from Log", "Work out compass offsets from a log", "Pick a log"),
                ("Logs", but_gpsinj, "Extract RTCM", "Extract RTCM corrections from a tlog", "Pick a log"),
                ("Logs", but_dashware, "DashWare Export", "Make a DashWare file from a .bin log", "Pick a log"),
                ("Logs", BUT_georefimage, "Geotag Images", "Geotag photos from a flight log", "Open"),

                ("Maps & Terrain", but_GDAL, "Custom GDAL Imagery", "Load GeoTIFFs as imagery and elevation", "Pick a folder"),
                ("Maps & Terrain", BUT_geinjection, "Import Map Tiles", "Import Z/Y/X tile images as imagery", "Pick a folder"),
                ("Maps & Terrain", BUT_clearcustommaps, "Clear Custom Imagery", "Delete custom imagery from the cache", "Delete"),
                ("Maps & Terrain", but_agemapdata, "Age Map Data", "Delete tiles older than 30 days", "Delete"),
                ("Maps & Terrain", but_dem, "Loaded DEMs", "List the elevation models loaded", "Open"),
                ("Maps & Terrain", BUT_shptopoly, "Shapefile to Polygon", "Convert a .shp file to a polygon file", "Pick a file"),
                ("Maps & Terrain", but_3dmap, "3D Map Window", "Open the 3D map in a window of its own", "Open"),

                ("Outputs & Links", BUT_outputMavlink, "MAVLink Mirror", "Forward MAVLink to another port", "Open"),
                ("Outputs & Links", BUT_outputnmea, "NMEA Output", "Send the vehicle's position as NMEA", "Open"),
                ("Outputs & Links", BUT_outputMD, "MicroDrone Output", "Send the position in MicroDrone format", "Open"),
                ("Outputs & Links", BUT_CoT, "Cursor on Target", "Send the position as Cursor-on-Target", "Open"),
                ("Outputs & Links", but_mavserialport, "GPS Serial Passthrough", "Pass TCP port 500 on to the GPS port", "Start or stop"),
                ("Outputs & Links", but_sitl_comb, "SITL Stream Combiner", "Merge SITL vehicles onto one link", "Start"),
                ("Outputs & Links", BUT_follow_me, "Follow Me", "Have the vehicle follow an NMEA GPS", "Open"),
                ("Outputs & Links", BUT_movingbase, "Moving Base", "Show your NMEA GPS position on the map", "Open"),

                ("Swarm", BUT_swarm, "Formation", "Fly several vehicles in formation", "Open"),
                ("Swarm", BUT_followleader, "Follow the Leader", "Vehicles follow a leader's path", "Open"),
                ("Swarm", but_followswarm, "Follow Swarm", "Swarm control with a waypoint leader", "Open"),
                ("Swarm", but_trimble, "Sequence Swarm", "Edit a swarm sequence layout", "Open"),

                ("Video", but_osdvideo, "OSD Video", "Overlay the HUD on a recorded video", "Open"),
                ("Video", myButton_vlc, "VLC Stream", "Play a stream in VLC (prefer GStreamer)", "Play"),

                ("Planner", button3, "Warning Manager", "Set up custom spoken warnings", "Open"),
                ("Planner", but_ManageCMDList, "Mission Command List", "Choose the PLAN screen's commands", "Open"),
                ("Planner", BUT_paramgen, "Parameter Descriptions", "Get the latest of them", "Download"),
                ("Planner", BUT_lang_edit, "Translation Editor", "Edit the planner's translations", "Open"),

                ("Developer", but_mavinspector, "MAVLink Inspector", "Inspect every MAVLink message", "Open"),
                ("Developer", but_hexmavlink, "Decode Hex Packet", "Decode a packet from a hex string", "Decode"),
                ("Developer", but_packetbytes, "Decode Packet Bytes", "Decode a packet from a list of bytes", "Decode"),
                ("Developer", BUT_fft, "FFT", "Find the vibration frequencies in a log", "Open"),
                ("Developer", but_td, "Fetch threads.txt", "Download @SYS/threads.txt by MAVFTP", "Download"),
                ("Developer", but_structtest, "Struct Speed Test", "Time the MAVLink struct conversions", "Run"),
                ("Developer", but_gimbaltest, "Gimbal Point Test", "Run the gimbal pointing calculation", "Run"),
                ("Developer", but_armandtakeoff, "Arm and Takeoff", "Copter: arm, Guided, take off to 10 m", "Take off"),
                ("Developer", but_lockup, "Lock Up Autopilot", "Hang the autopilot (crashes in flight)", "Hang"),
            };
        }

        private void BuildLayout()
        {
            SuspendLayout();

            var designed = tableLayoutPanel1;
            var tools = Catalog().ToList();
            var listed = new HashSet<MyButton>(tools.Select(t => t.Button));
            foreach (var button in designed.Controls.OfType<MyButton>().Where(b => !listed.Contains(b)).OrderBy(b => b.Text).ToList())
            {
                var at = designed.GetPositionFromControl(button);
                var beside = designed.GetControlFromPosition(at.Column + 1, at.Row) as Label;
                tools.Add(("Other", button, button.Text, beside?.Text ?? "", "Open"));
            }

            Controls.Clear();
            AutoScroll = false;
            Font = Look.Text;
            Text = "Tools";
            var area = Screen.FromPoint(Cursor.Position).WorkingArea;
            Size = new Size(Math.Min(1280, area.Width - 40), Math.Min(820, area.Height - 40));
            MinimumSize = new Size(820, 520);
            StartPosition = FormStartPosition.CenterScreen;
            KeyPreview = true;
            KeyDown += Tools_KeyDown;

            foreach (var group in tools.GroupBy(t => t.Section))
            {
                var card = new SettingsCard(group.Key);
                var found = new List<Tool>();
                foreach (var (section, button, title, description, press) in group)
                {
                    var tool = new Tool
                    {
                        // in English, and as it shows
                        SearchText = string.Join(" ", new[] {section, title, description, press}.SelectMany(a => new[] {a, Translations.Of(a)}))
                    };
                    button.Text = press;
                    var cell = (ButtonCell) Cell.Of(button, 96);
                    if (button == but_lockup || button == but_armandtakeoff || button == but_blupdate)
                        cell.Tone = ButtonTone.Danger;
                    card.Add(title, cell).VisibleWhen = () => tool.Found;
                    found.Add(tool);
                }

                sections.Add((card, found));
            }

            // a search hides cards, which leaves the rest as wide as they were
            grid = new CardGrid(390, sections.Select(a => (Control) a.Card).ToArray()) {Packed = true, Tight = true, KeepsColumns = true};
            page.Add(noMatch, 4);
            page.Add(grid, 0);
            // it has only its old labels now
            designed.Dispose();

            // the search across the window, as the parameter pages have it, the count at its end
            search = new PlaceholderTextBox
                {Height = 28, Font = new Font("Segoe UI", 9.75F), PlaceholderText = "Search tools", Dock = DockStyle.Fill};
            search.DisableAutoComplete();
            search.TextChanged += (s, e) => Filter();
            var header = new Panel {Dock = DockStyle.Top, Height = 44, Padding = new Padding(8)};
            header.Controls.Add(search);
            header.Controls.Add(new Panel {Dock = DockStyle.Right, Width = 92, Padding = new Padding(12, 6, 0, 0), Controls = {count}});
            count.Dock = DockStyle.Fill;

            controlSensorsStatus1.AutoSize = false;
            controlSensorsStatus1.Dock = DockStyle.Fill;
            var sensors = new Panel {Dock = DockStyle.Right, Width = 340, Padding = new Padding(0, 8, 8, 8)};
            sensors.Controls.Add(controlSensorsStatus1);

            // fill first, so those docked to the edges are laid out before it
            Controls.Add(page);
            Controls.Add(sensors);
            Controls.Add(header);
            // typing goes straight to the search
            Shown += (s, e) => search.Focus();

            Filter();
            ResumeLayout(true);
        }

        /// <summary>Shows the tools that have every word searched for, and the sections with any.</summary>
        private void Filter()
        {
            var words = search.Text.Split(new[] {' '}, StringSplitOptions.RemoveEmptyEntries);
            int shown = 0, all = 0;

            page.SuspendLayout();
            grid.SuspendLayout();
            foreach (var (card, tools) in sections)
            {
                foreach (var tool in tools)
                    tool.Found = words.All(w => tool.SearchText.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0);
                int found = tools.Count(a => a.Found);
                card.LayOut();
                card.Visible = found > 0;
                shown += found;
                all += tools.Count;
            }

            noMatch.Text = "No tools match \"" + search.Text.Trim() + "\".";
            noMatch.Visible = shown == 0;
            grid.ResumeLayout(true);
            page.ResumeLayout(true);
            page.AutoScrollPosition = Point.Empty;

            count.Text = words.Length == 0 ? all + " tools" : shown + " of " + all;
        }

        private void Tools_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape)
            {
                // the first clears the search, the next closes the window
                if (search.Text.Length > 0)
                    search.Text = "";
                else
                    Close();
                e.Handled = e.SuppressKeyPress = true;
            }
            else if (e.KeyData == (Keys.Control | Keys.F))
            {
                search.Focus();
                search.SelectionStart = 0;
                search.SelectionLength = search.Text.Length;
                e.Handled = e.SuppressKeyPress = true;
            }
        }
    }
}
