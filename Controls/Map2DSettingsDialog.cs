using MissionPlanner.Maps;
using MissionPlanner.Utilities;
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// The DATA (2D) map's settings window, from the gear in the map's corner or Config, Planner: the legend of the
    /// vehicle's lines (each can be hidden), the vehicle's icon, the map, its overlays, what clicks on it do, the wind
    /// compass, and Propagation. Every change applies at once, with the keys Config, Planner used for these.
    /// </summary>
    public static class Map2DSettingsDialog
    {
        private const int InputWidth = 150;

        public static void Show(IWin32Window owner)
        {
            using (var dialog = new Form())
            {
                dialog.Text = "2D Map Settings";
                dialog.FormBorderStyle = FormBorderStyle.FixedSingle;
                dialog.StartPosition = FormStartPosition.CenterParent;
                dialog.MaximizeBox = false;
                dialog.MinimizeBox = false;
                dialog.ShowInTaskbar = false;
                dialog.AutoSize = true;
                dialog.AutoSizeMode = AutoSizeMode.GrowAndShrink;
                dialog.Padding = new Padding(10);
                dialog.Icon = MainV2.instance?.Icon;

                var left = NewColumn();
                var right = NewColumn();

                AddLegend(AddGroup(left, "Legend"));
                AddVehicle(AddGroup(left, "Vehicle"), dialog);
                AddInteraction(AddGroup(left, "On the Map"));
                var rotate = AddMap(AddGroup(right, "Map"));
                AddOverlays(AddGroup(right, "Overlays"), rotate);
                AddPropagation(AddGroup(right, "Propagation"));
                EvenWidths(left);
                EvenWidths(right);

                var columns = new FlowLayoutPanel
                {
                    AutoSize = true,
                    AutoSizeMode = AutoSizeMode.GrowAndShrink,
                    FlowDirection = FlowDirection.LeftToRight,
                    WrapContents = false,
                    Margin = new Padding(0)
                };
                columns.Controls.Add(left);
                columns.Controls.Add(right);

                var close = new MyButton {Text = "Close", Width = 90, Height = 26, Anchor = AnchorStyles.Right};
                close.Click += (s, e) => dialog.Close();
                dialog.CancelButton = close;

                var root = new TableLayoutPanel
                {
                    AutoSize = true,
                    AutoSizeMode = AutoSizeMode.GrowAndShrink,
                    ColumnCount = 1,
                    Dock = DockStyle.Fill
                };
                root.Controls.Add(columns, 0, 0);
                root.Controls.Add(close, 0, 1);
                close.Margin = new Padding(3, 12, 8, 3);
                dialog.Controls.Add(root);

                ThemeManager.ApplyThemeTo(dialog);
                dialog.ShowDialog(owner);
            }
        }

        #region Building

        // a column of group boxes, one under another
        private static FlowLayoutPanel NewColumn()
        {
            return new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                Margin = new Padding(0, 0, 10, 0)
            };
        }

        // a section: a group box, its rows in a table of a label and an input, or one across both
        private static TableLayoutPanel AddGroup(FlowLayoutPanel column, string title)
        {
            var table = new TableLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 2,
                Dock = DockStyle.Fill
            };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            var group = new GroupBox
            {
                Text = title,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(8, 6, 8, 6),
                Margin = new Padding(0, 0, 0, 10)
            };
            group.Controls.Add(table);
            column.Controls.Add(group);
            return table;
        }

        // the column's group boxes as wide as its widest
        private static void EvenWidths(FlowLayoutPanel column)
        {
            int widest = 0;
            foreach (Control group in column.Controls)
                widest = Math.Max(widest, group.GetPreferredSize(Size.Empty).Width);
            foreach (Control group in column.Controls)
                group.MinimumSize = new Size(widest, 0);
        }

        private static void AddSpanning(TableLayoutPanel column, Control control)
        {
            int row = column.RowCount++;
            column.Controls.Add(control, 0, row);
            column.SetColumnSpan(control, 2);
        }

        private static void AddRow(TableLayoutPanel column, string label, Control input)
        {
            int row = column.RowCount++;
            column.Controls.Add(new Label
            {
                Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 10, 3)
            }, 0, row);
            input.Anchor = AnchorStyles.Left;
            column.Controls.Add(input, 1, row);
        }

        private static CheckBox AddCheck(TableLayoutPanel column, string text, bool value)
        {
            var check = new CheckBox
            {
                Text = text, Checked = value, AutoSize = true, Margin = new Padding(3, 3, 3, 3)
            };
            AddSpanning(column, check);
            return check;
        }

        private static Label Note(string text)
        {
            return new Label
            {
                Text = text,
                AutoSize = true,
                MaximumSize = new Size(330, 0),
                ForeColor = Color.Gray,
                Tag = "custom",
                Margin = new Padding(3, 2, 3, 4)
            };
        }

        #endregion

        #region Sections

        // The lines drawn from the vehicle, in their colors, each with whether it's drawn
        private static void AddLegend(TableLayoutPanel column)
        {

            AddLegendLine(column, "Current Heading", Color.Red, GMapMarkerBase.DisplayHeadingSetting,
                on =>
                {
                    Settings.Instance["GMapMarkerBase_DisplayHeading"] = on.ToString();
                    GMapMarkerBase.DisplayHeadingSetting = on;
                });
            AddLegendLine(column, "Direction to WP", Color.Orange, GMapMarkerBase.DisplayNavBearingSetting,
                on =>
                {
                    Settings.Instance["GMapMarkerBase_DisplayNavBearing"] = on.ToString();
                    GMapMarkerBase.DisplayNavBearingSetting = on;
                });
            AddLegendLine(column, "Target Heading", Color.Green, GMapMarkerBase.DisplayTargetSetting,
                on =>
                {
                    Settings.Instance["GMapMarkerBase_DisplayTarget"] = on.ToString();
                    GMapMarkerBase.DisplayTargetSetting = on;
                });
            AddLegendLine(column, "Ground Track", Color.Black, GMapMarkerBase.DisplayCOGSetting,
                on =>
                {
                    Settings.Instance["GMapMarkerBase_DisplayCOG"] = on.ToString();
                    GMapMarkerBase.DisplayCOGSetting = on;
                });
            AddLegendLine(column, "Turn Radius", Color.HotPink, GMapMarkerBase.DisplayRadiusSetting,
                on =>
                {
                    Settings.Instance["GMapMarkerBase_DisplayRadius"] = on.ToString();
                    GMapMarkerBase.DisplayRadiusSetting = on;
                });

            AddSpanning(column, Note("The lines drawn from the vehicle. Untick one to hide it."));
        }

        private static void AddLegendLine(TableLayoutPanel column, string name, Color color, bool shown,
            Action<bool> changed)
        {
            // the line's color on a light chip, so the black one shows on a dark theme
            var swatch = new Panel {Width = 30, Height = 16, Margin = new Padding(3, 5, 6, 3), Tag = "IgnoreTheme"};
            swatch.Paint += (s, e) =>
            {
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(swatch.Parent?.BackColor ?? Color.Transparent);
                using (var chip = MapButton.RoundedRect(new RectangleF(0.5f, 0.5f, swatch.Width - 1, swatch.Height - 1),
                           4))
                using (var back = new SolidBrush(Color.FromArgb(235, 236, 238)))
                    g.FillPath(back, chip);
                using (var pen = new Pen(color, 3f) {StartCap = LineCap.Round, EndCap = LineCap.Round})
                    g.DrawLine(pen, 6, swatch.Height / 2f, swatch.Width - 6, swatch.Height / 2f);
            };

            var check = new CheckBox {Text = name, Checked = shown, AutoSize = true, Margin = new Padding(0, 4, 3, 3)};
            check.CheckedChanged += (s, e) => changed(check.Checked);

            var line = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Margin = new Padding(0)
            };
            line.Controls.Add(swatch);
            line.Controls.Add(check);
            AddSpanning(column, line);
        }

        private static void AddVehicle(TableLayoutPanel column, Form dialog)
        {

            // its icon: the default for its class, or an image of the user's
            var icon = new MyButton {Width = InputWidth, Height = 24};
            var reset = new MyButton {Text = "Default", Width = 70, Height = 24, Margin = new Padding(6, 3, 3, 3)};
            Action showIcon = () =>
            {
                var path = Settings.Instance["custom_aircraft_icon"];
                bool custom = !string.IsNullOrEmpty(path);
                icon.Text = custom ? Path.GetFileName(path) : "Choose Image…";
                reset.Enabled = custom;
            };
            icon.Click += (s, e) =>
            {
                using (var open = new OpenFileDialog
                       {
                           Filter = "Image Files (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp",
                           Title = "Select Custom Aircraft Icon"
                       })
                {
                    if (open.ShowDialog(dialog) != DialogResult.OK)
                        return;
                    Settings.Instance["custom_aircraft_icon"] = open.FileName;
                    if (!GMapMarkerBase.LoadCustomIcon())
                        Settings.Instance["custom_aircraft_icon"] = null;
                    showIcon();
                }
            };
            reset.Click += (s, e) =>
            {
                Settings.Instance["custom_aircraft_icon"] = null;
                GMapMarkerBase.ClearCustomIcon();
                showIcon();
            };
            showIcon();
            var iconRow = new FlowLayoutPanel
            {
                AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false,
                Margin = new Padding(0)
            };
            iconRow.Controls.Add(icon);
            iconRow.Controls.Add(reset);
            AddRow(column, "Icon", iconRow);

            var length = new NumericUpDown
            {
                Minimum = 0, Maximum = 2000, Increment = 10, Width = 80,
                Value = Math.Max(0, Math.Min(2000, GMapMarkerBase.length))
            };
            length.ValueChanged += (s, e) =>
            {
                Settings.Instance["GMapMarkerBase_length"] = length.Value.ToString(CultureInfo.InvariantCulture);
                GMapMarkerBase.length = (int) length.Value;
            };
            AddRow(column, "Line Length", length);

            var inactive = new ComboBox {DropDownStyle = ComboBoxStyle.DropDownList, Width = InputWidth};
            inactive.Items.AddRange(Enum.GetNames(typeof(GMapMarkerBase.InactiveDisplayStyleEnum)));
            inactive.SelectedItem = GMapMarkerBase.InactiveDisplayStyle.ToString();
            inactive.SelectedIndexChanged += (s, e) =>
            {
                if (!Enum.TryParse(inactive.Text, out GMapMarkerBase.InactiveDisplayStyleEnum style))
                    style = GMapMarkerBase.InactiveDisplayStyleEnum.Transparent;
                Settings.Instance["GMapMarkerBase_InactiveStyle"] = style.ToString();
                GMapMarkerBase.InactiveDisplayStyle = style;
            };
            AddRow(column, "Other Vehicles", inactive);

            var tooltip = AddCheck(column, "Show a tooltip on the vehicle",
                !string.IsNullOrEmpty(Settings.Instance["mapicondesc"]));
            tooltip.CheckedChanged += (s, e) =>
            {
                if (!tooltip.Checked)
                {
                    Settings.Instance["mapicondesc"] = "";
                    return;
                }

                var text = Settings.Instance["mapicondesc_default",
                    "{alt}{altunit} {airspeed}{speedunit} id:{sysid} Sats:{satcount} HDOP:{gpshdop} Volts:{battery_voltage}"];
                if (DialogResult.Cancel == InputBox.Show("Tooltip", "What do you want it to show?", ref text))
                {
                    tooltip.Checked = false;
                    return;
                }

                Settings.Instance["mapicondesc"] = text;
                Settings.Instance["mapicondesc_default"] = text;
            };
        }

        private static void AddInteraction(TableLayoutPanel column)
        {

            var flyToHere = AddCheck(column, "Double-click Fly to Here", Map2DSettings.DoubleClickFlyToHere);
            flyToHere.CheckedChanged += (s, e) => Map2DSettings.DoubleClickFlyToHere = flyToHere.Checked;

            var waypoint = AddCheck(column, "Click on a waypoint to go there", Map2DSettings.ClickWaypointGoThere);
            waypoint.CheckedChanged += (s, e) => Map2DSettings.ClickWaypointGoThere = waypoint.Checked;
            AddSpanning(column, Note("Makes it the current waypoint and switches to Auto, after asking."));

            var wind = AddCheck(column, "Wind compass", Map2DSettings.ShowWind);
            wind.CheckedChanged += (s, e) =>
            {
                Map2DSettings.ShowWind = wind.Checked;
                GCSViews.FlightData.mymap?.Invalidate();
            };

            var progress = AddCheck(column, "Mission progress along the top", Map2DSettings.ShowMissionProgress);
            progress.CheckedChanged += (s, e) =>
            {
                Map2DSettings.ShowMissionProgress = progress.Checked;
                GCSViews.FlightData.mymap?.Invalidate();
            };
            AddSpanning(column, Note("Its waypoints, filled as far as the vehicle has come, while there is a mission."));

            // the tabs under the map read it again within a fifth of a second
            var system = new ComboBox {DropDownStyle = ComboBoxStyle.DropDownList, Width = InputWidth};
            system.Items.AddRange(Enum.GetNames(typeof(Coords.CoordsSystems)));
            system.SelectedItem = Map2DSettings.CoordinateSystem;
            system.SelectedIndexChanged += (s, e) => Map2DSettings.CoordinateSystem = system.Text;
            AddRow(column, "Coordinates", system);
            AddSpanning(column, Note("Of the vehicle's position under the map: click it to switch, right-click to copy it."));
        }

        // the map's own settings; returns the rotation box, which the no-fly zones turn off (AddOverlays)
        private static CheckBox AddMap(TableLayoutPanel column)
        {

            var rotate = AddCheck(column, "Rotate the map to follow the vehicle",
                Settings.Instance.GetBoolean("CHK_maprotation"));
            var distance = AddCheck(column, "Show the distance to home",
                Settings.Instance.GetBoolean("CHK_disttohomeflightdata"));
            distance.CheckedChanged += (s, e) =>
                Settings.Instance["CHK_disttohomeflightdata"] = distance.Checked.ToString();

            var track = new NumericUpDown
            {
                Minimum = 100, Maximum = 200000, Increment = 100, Width = 90,
                Value = Math.Max(100, Math.Min(200000, Settings.Instance.GetInt32("NUM_tracklength", 200)))
            };
            track.ValueChanged += (s, e) =>
                Settings.Instance["NUM_tracklength"] = track.Value.ToString(CultureInfo.InvariantCulture);
            AddRow(column, "Track Length", track);

            var cache = new ComboBox {DropDownStyle = ComboBoxStyle.DropDownList, Width = InputWidth};
            cache.Items.AddRange(Enum.GetNames(typeof(GMap.NET.AccessMode)));
            cache.SelectedItem = Settings.Instance["mapCache"] ?? GMap.NET.GMaps.Instance.Mode.ToString();
            cache.SelectedIndexChanged += (s, e) =>
            {
                Settings.Instance["mapCache"] = cache.Text;
                GMap.NET.GMaps.Instance.Mode = (GMap.NET.AccessMode) Enum.Parse(typeof(GMap.NET.AccessMode), cache.Text);
            };
            AddRow(column, "Map Access", cache);

            var folder = new MyButton {Text = "Open Map Cache Folder", Width = InputWidth, Height = 24};
            folder.Click += (s, e) =>
            {
                var path = MyImageCache.Instance.CacheLocation;
                if (Directory.Exists(path))
                    Process.Start(new ProcessStartInfo {FileName = "explorer.exe", Arguments = path});
                else
                    CustomMessageBox.Show(path + " doesn't exist.", Strings.ERROR);
            };
            AddRow(column, "", folder);
            return rotate;
        }

        private static void AddOverlays(TableLayoutPanel column, CheckBox rotate)
        {

            var airports = AddCheck(column, "Airports", MainV2.ShowAirports);
            airports.CheckedChanged += (s, e) =>
            {
                Settings.Instance["showairports"] = airports.Checked.ToString();
                MainV2.ShowAirports = airports.Checked;
            };

            var noFly = AddCheck(column, "No-fly zones",
                !Settings.Instance.ContainsKey("ShowNoFly") || Settings.Instance.GetBoolean("ShowNoFly"));

            var adsb = AddCheck(column, "ADS-B traffic", MainV2.instance?.EnableADSB ?? false);
            adsb.CheckedChanged += (s, e) =>
            {
                if (adsb.Checked && !AskAdsbServer())
                {
                    adsb.Checked = false;
                    return;
                }

                if (!adsb.Checked)
                    MainV2.instance?.adsbPlanes.Clear();
                Settings.Instance["enableadsb"] = adsb.Checked.ToString();
                if (MainV2.instance != null)
                    MainV2.instance.EnableADSB = adsb.Checked;
            };

            var tfr = AddCheck(column, "TFRs (US temporary flight restrictions)", MainV2.ShowTFR);
            tfr.CheckedChanged += (s, e) =>
            {
                Settings.Instance["showtfr"] = tfr.Checked.ToString();
                MainV2.ShowTFR = tfr.Checked;
            };

            // the map can't be rotated with the no-fly zones shown
            rotate.CheckedChanged += (s, e) =>
            {
                Settings.Instance["CHK_maprotation"] = rotate.Checked.ToString();
                if (rotate.Checked)
                    noFly.Checked = false;
                if (GCSViews.FlightData.mymap != null)
                    GCSViews.FlightData.mymap.Bearing = 0;
            };
            noFly.CheckedChanged += (s, e) =>
            {
                Settings.Instance["ShowNoFly"] = noFly.Checked.ToString();
                if (noFly.Checked)
                    rotate.Checked = false;
            };
            AddSpanning(column, Note("No-fly zones change after a restart, and the map can't rotate while they're shown."));
        }

        // the server ADS-B comes from, asked as Config, Planner asked it; false if canceled
        private static bool AskAdsbServer()
        {
            var server = adsb.MigrateServer(Settings.Instance["adsbserverv2"] ?? Settings.Instance["adsbserver"]) ??
                         adsb.DefaultServer;
            if (DialogResult.Cancel == InputBox.Show("ADSB Server",
                    "Server IP or API base URL (see https://ardupilot.org/planner/docs/common-adsb.html)\n" +
                    "Default: live data from adsb.fi (https://adsb.fi), for personal, non-commercial use", ref server))
                return false;
            if (server.EndsWith("/"))
                server = server.Substring(0, server.Length - 1);
            Settings.Instance["adsbserverv2"] = server;

            // not an HTTP(S) URL: a TCP server, on a port
            if (!server.StartsWith("http", StringComparison.InvariantCultureIgnoreCase))
            {
                var port = Settings.Instance["adsbport"] ?? "30003";
                if (DialogResult.Cancel == InputBox.Show("Server port", "Server port?", ref port))
                    return false;
                Settings.Instance["adsbport"] = port;
            }

            return true;
        }

        private static void AddPropagation(TableLayoutPanel column)
        {
            AddSpanning(column, Note("Terrain colors, RF coverage and the range left, drawn on the map."));
            var open = new MyButton {Text = "Propagation Settings…", Width = InputWidth, Height = 24};
            open.Click += (s, e) => PropagationSettings.ShowWindow();
            AddSpanning(column, open);
        }

        #endregion
    }
}
