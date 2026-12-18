using DirectShowLib;
using Dowding.Model;
using GMap.NET;
using GMap.NET.WindowsForms;
using GMap.NET.WindowsForms.Markers;
using log4net;
using Microsoft.Scripting.Utils;
using MissionPlanner.ArduPilot;
using MissionPlanner.Controls;
using MissionPlanner.Controls.Logs;
using MissionPlanner.GeoRef;
using MissionPlanner.Joystick;
using MissionPlanner.Log;
using MissionPlanner.Maps;
using MissionPlanner.Utilities;
using MissionPlanner.Warnings;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using WebCamService;
using ZedGraph;
using LogAnalyzer = MissionPlanner.Utilities.LogAnalyzer;
using TableLayoutPanelCellPosition = System.Windows.Forms.TableLayoutPanelCellPosition;
using UnauthorizedAccessException = System.UnauthorizedAccessException;
using MethodInvoker = System.Windows.Forms.MethodInvoker;

// written by michael oborne

namespace MissionPlanner.GCSViews
{
    [KeyboardShortcutScope("FLY screen", 1)]
    public partial class FlightData : MyUserControl, IActivate, IDeactivate
    {
        public static FlightData instance;
        public static GMapOverlay kmlpolygons;
        public static HUD myhud;
        public static readonly GStreamer hudGStreamer = new GStreamer();
        private static System.Threading.Thread _hudGStreamerThread = null;
        private static bool _hudGStreamerFirstFrame = false;

        /// <summary>
        /// Starts the HUD GStreamer with the given pipeline, showing a loading indicator.
        /// Ignores calls if GStreamer is already starting or running.
        /// </summary>
        /// <returns>The GStreamer background thread, or null if already starting/running</returns>
        public static System.Threading.Thread StartHudGStreamer(string pipeline)
        {
            // Ignore if already starting or running
            if (_hudGStreamerThread != null && _hudGStreamerThread.IsAlive)
                return null;

            // a stopped stream still finishing ends first, so its clearing of the HUD can't land after this
            hudGStreamer.Stop();

            // Show loading state on HUD immediately, fitted to the current aspect ratio
            myhud.bgimage = CreateFittedNoVideoImage();
            _hudGStreamerFirstFrame = true;

            _hudGStreamerThread = hudGStreamer.Start(pipeline);
            return _hudGStreamerThread;
        }

        /// <summary>
        /// Called on the stream's thread when a new frame arrives. On first frame, triggers resize to fix aspect ratio
        /// (which the HUD does on the UI thread).
        /// </summary>
        public static void OnHudGStreamerNewFrame()
        {
            if (_hudGStreamerFirstFrame)
            {
                _hudGStreamerFirstFrame = false;
                myhud.doResize();
            }
        }

        /// <summary>
        /// Creates a no_video image fitted to the HUD's current aspect ratio.
        /// </summary>
        private static System.Drawing.Image CreateFittedNoVideoImage()
        {
            var source = global::MissionPlanner.Properties.Resources.no_video;

            // Determine target aspect ratio based on HUD setting (freeform, the HUD's own shape)
            float targetAspect = myhud.Freeform && myhud.Width > 0 && myhud.Height > 0
                ? (float) myhud.Width / myhud.Height
                : myhud.SixteenXNine ? 16f / 9f : 4f / 3f;

            // Use HUD width as base, calculate height for target aspect ratio
            int targetWidth = myhud.Width > 0 ? myhud.Width : 640;
            int targetHeight = (int)(targetWidth / targetAspect);

            var result = new System.Drawing.Bitmap(targetWidth, targetHeight);
            using (var g = System.Drawing.Graphics.FromImage(result))
            {
                // Fill with black background
                g.Clear(System.Drawing.Color.Black);

                // Calculate zoom-crop-fit (cover) dimensions
                float sourceAspect = (float)source.Width / source.Height;
                int drawWidth, drawHeight, drawX, drawY;

                if (sourceAspect > targetAspect)
                {
                    // Source is wider - fit height, crop width
                    drawHeight = targetHeight;
                    drawWidth = (int)(targetHeight * sourceAspect);
                    drawX = (targetWidth - drawWidth) / 2;
                    drawY = 0;
                }
                else
                {
                    // Source is taller - fit width, crop height
                    drawWidth = targetWidth;
                    drawHeight = (int)(targetWidth / sourceAspect);
                    drawX = 0;
                    drawY = (targetHeight - drawHeight) / 2;
                }

                g.DrawImage(source, drawX, drawY, drawWidth, drawHeight);
            }

            return result;
        }

        /// <summary>
        /// Returns true if HUD GStreamer is currently starting or running.
        /// </summary>
        public static bool IsHudGStreamerRunning => _hudGStreamerThread != null && _hudGStreamerThread.IsAlive;

        /// <summary>
        /// Stops the HUD GStreamer and clears the background image.
        /// </summary>
        public static void StopHudGStreamer()
        {
            _hudGStreamerFirstFrame = false;

            // Stops at once, without waiting for the stream's thread to end: it shows no more frames, and a later
            // Start waits for it. Stopping from a background task instead could land after that Start and stop it.
            hudGStreamer.RequestStop();
            _hudGStreamerThread = null;
            myhud.bgimage = null;
        }
        public static myGMAP mymap;
        public static bool threadrun;
        public SplitContainer MainHcopy;
        private SplitterPanel MapPanel => splitContainer1.Panel1;
        private SplitContainer map3DSplitContainer;
        private Control MapContentPanel => map3DSplitContainer?.Panel1 ?? (Control)MapPanel;
        private Panel map3DHost;
        private Map3D map3DControl;
        internal static GMapOverlay geofence;
        internal static GMapOverlay photosoverlay;
        internal static GMapOverlay poioverlay = new GMapOverlay("POI");
        // the orbit centre chosen for the Swarm tab. Only the UI thread touches it.
        internal static GMapOverlay swarmoverlay = new GMapOverlay("swarm");
        internal static GMapOverlay cameraBounds;
        internal static GMapOverlay rallypointoverlay;
        internal static GMapOverlay tfrpolygons;
        private readonly NoFly.TfrLayer _tfrLayer;
        internal GMapMarker CurrentGMapMarker;

        internal PointLatLng MouseDownStart;
        internal Point MouseDownStartLocal;

        //The file path of the selected script
        internal string selectedscript = "";

        // Track param count to detect when params are loaded
        private int _lastParamCount = 0;

        // the map's scale bar, and its buttons, zoom, wind and position drawn over it
        private Controls.MapScaleBar _mapScaleBar;
        private Controls.DataMapOverlay _mapOverlay;

        // Following the vehicle (the map's Follow button), the map is eased towards it every frame (AutoPanTick). A
        // drag on the map stops it until the button is clicked again; only the button's own changes are saved.
        private bool _follow = true;
        // where the left button went down on the map, for telling a drag from a click
        private Point _mapPressedAt;
        private readonly System.Windows.Forms.Timer _autoPanTimer = new System.Windows.Forms.Timer { Interval = 15 };
        private readonly Stopwatch _autoPanClock = new Stopwatch();
        // the last position fix and how old it is, to carry the target along between fixes
        private PointLatLng _autoPanFix;
        private readonly Stopwatch _autoPanFixAge = new Stopwatch();
        // what OffsetMap left over below a whole pixel, applied with the next offset
        private double _offsetCarryX, _offsetCarryY;

        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);
        AviWriter aviwriter;
        private bool CameraOverlap;
        GMapMarker center = new GMarkerGoogle(new PointLatLng(0.0, 0.0), GMarkerGoogleType.none);
        bool huddropout;

        /// <summary>
        /// Try to reduce the number of map position changes generated by the code
        /// </summary>
        DateTime lastmapposchange = DateTime.MinValue;

        DateTime lastscreenupdate = DateTime.UtcNow;
        RollingPointPairList list1 = new RollingPointPairList(1200);
        CurveItem list1curve;
        PropertyInfo list1item;
        RollingPointPairList list2 = new RollingPointPairList(1200);
        CurveItem list2curve;
        PropertyInfo list2item;
        RollingPointPairList list3 = new RollingPointPairList(1200);
        CurveItem list3curve;
        PropertyInfo list3item;
        RollingPointPairList list4 = new RollingPointPairList(1200);
        CurveItem list4curve;
        PropertyInfo list4item;
        RollingPointPairList list5 = new RollingPointPairList(1200);
        CurveItem list5curve;
        PropertyInfo list5item;
        RollingPointPairList list6 = new RollingPointPairList(1200);
        CurveItem list6curve;
        PropertyInfo list6item;
        RollingPointPairList list7 = new RollingPointPairList(1200);
        CurveItem list7curve;
        PropertyInfo list7item;
        RollingPointPairList list8 = new RollingPointPairList(1200);
        CurveItem list8curve;
        PropertyInfo list8item;
        RollingPointPairList list9 = new RollingPointPairList(1200);
        CurveItem list9curve;
        PropertyInfo list9item;
        RollingPointPairList list10 = new RollingPointPairList(1200);
        CurveItem list10curve;
        PropertyInfo list10item;
        RollingPointPairList list11 = new RollingPointPairList(1200);
        CurveItem list11curve;
        PropertyInfo list11item;
        RollingPointPairList list12 = new RollingPointPairList(1200);
        CurveItem list12curve;
        PropertyInfo list12item;
        RollingPointPairList list13 = new RollingPointPairList(1200);
        CurveItem list13curve;
        PropertyInfo list13item;
        RollingPointPairList list14 = new RollingPointPairList(1200);
        CurveItem list14curve;
        PropertyInfo list14item;
        RollingPointPairList list15 = new RollingPointPairList(1200);
        CurveItem list15curve;
        PropertyInfo list15item;
        RollingPointPairList list16 = new RollingPointPairList(1200);
        CurveItem list16curve;
        PropertyInfo list16item;
        RollingPointPairList list17 = new RollingPointPairList(1200);
        CurveItem list17curve;
        PropertyInfo list17item;
        RollingPointPairList list18 = new RollingPointPairList(1200);
        CurveItem list18curve;
        PropertyInfo list18item;
        RollingPointPairList list19 = new RollingPointPairList(1200);
        CurveItem list19curve;
        PropertyInfo list19item;
        RollingPointPairList list20 = new RollingPointPairList(1200);
        CurveItem list20curve;
        PropertyInfo list20item;
        double LogPlayBackSpeed = 1.0;
        GMapMarker marker;

        //whether or not the output console has already started
        bool outputwindowstarted;

        bool playingLog;
        GMapOverlay polygons;
        private Propagation prop;

        GMapRoute route;
        GMapOverlay routes;
        GMapOverlay adsbais;

        Script script;

        //whether or not a script is running
        bool scriptrunning;
        // A simple variable does not work on release builds...
        Semaphore scriptstarted = new Semaphore(1,1);

        //the thread the script is running on
        Thread scriptthread;

        public readonly List<TabPage> TabListOriginal = new List<TabPage>();
        public Dictionary<string,bool> TabListDisplay = new Dictionary<string, bool>();

        // Default colors for QuickView items (used when no color specified in CSV)
        Color[] colorsForDefaultQuickView = new Color[] { Color.Blue, Color.Yellow, Color.Pink, Color.LimeGreen, Color.Orange, Color.Aqua, Color.LightCoral, Color.LightSteelBlue, Color.DarkKhaki, Color.LightYellow, Color.Violet, Color.YellowGreen, Color.OrangeRed, Color.Tomato, Color.Teal, Color.CornflowerBlue };

        // Drag and drop for QuickView rearrangement
        private QuickView _draggedQuickView = null;
        private Point _dragStartPoint;
        private Form _dragPreviewForm = null;
        private System.Windows.Forms.Timer _dragPreviewTimer = null;

        Thread thisthread;

        int tickStart;
        //      private DockStateSerializer _serializer = null;

        List<PointLatLng> trackPoints = new List<PointLatLng>();
        volatile int updateBindingSourcecount;

        object updateBindingSourcelock = new object();

        string updateBindingSourceThreadName = "";

        public enum actions
        {
            Loiter_Unlim,
            Return_To_Launch,
            Preflight_Calibration,
            Mission_Start,
            Preflight_Reboot_Shutdown,
            Trigger_Camera,
            System_Time,
            Battery_Reset,
            ADSB_Out_Ident,
            Scripting_cmd_stop_and_restart,
            Scripting_cmd_stop,
            HighLatency_Enable,
            HighLatency_Disable,
            Toggle_Safety_Switch,
            Parachute_Release,
            Engine_Start,
            Engine_Stop,
            Terminate_Flight,
            Format_SD_Card,
            Reboot_Mass_Storage,
        }

        private BindingList<string> ActionList=new BindingList<string>(Enum.GetNames(typeof(actions)).ToList());
         
        private Dictionary<string, Action<string>> CustomActions = new Dictionary<string, Action<string>>();

        private Dictionary<int, string> NIC_table = new Dictionary<int, string>()
        {
            {0, "UNKNOWN" },
            {1, "<20.0NM" },
            {2, "<8.0NM" },
            {3, "<4.0NM" },
            {4, "<2.0NM" },
            {5, "<1.0NM" },
            {6, "<0.3NM" },
            {7, "<0.2NM" },
            {8, "<0.1NM" },
            {9, "<75m" },
            {10, "<25m" },
            {11, "<7.5m" }
        };
        private Dictionary<int, string> NACp_table = new Dictionary<int, string>()
        {
            {0, "UNKNOWN" },
            {1, "<10.0NM" },
            {2, "<4.0NM" },
            {3, "<2.0NM" },
            {4, "<1.0NM" },
            {5, "<0.5NM" },
            {6, "<0.3NM" },
            {7, "<0.1NM" },
            {8, "<0.05NM" },
            {9, "<30m" },
            {10, "<10m" },
            {11, "<3m" }
        };

        private bool transponderNeverConnected = true;
        private bool linuxActionLayoutConfigured;

        // Themed tab strip to replace the TabControl
        private Controls.ThemedTabStrip _themedTabStrip;

        // Status tab control
        private Controls.StatusControl _statusControl;

        // the Swarm tab is built in code and joins the designer's tabs when they move to the ThemedTabStrip
        public TabPage tabSwarm;
        private Controls.SwarmControl _swarmControl;

        // the Logs tab, Dataflash Logs and Telemetry Logs, and the telemetry log open for playback
        private LogsPanel _logsPanel;
        private string _tlogOpen;

        // The tabs under the map: the screen's tabs as under the HUD, each under one or the other or removed (dragged
        // from one to the other, removed with a right-click, added back with the +). Their pages are in the pane between
        // them and the map, which closes with none open.
        private Controls.ThemedTabStrip _mapTabStrip;
        private const string SettingsKeyHudTabs = "FlightData_HudTabs";
        private const string SettingsKeyMapTabs = "FlightData_MapTabs";
        private const string SettingsKeyRemovedTabs = "FlightData_RemovedTabs";
        private const string SettingsKeyMapTabOpen = "FlightData_MapTabOpen";

        // Each side's tabs at first (a new install, an upgrade, Reset Tabs), in their order, the first under the HUD and
        // the 3D map open (of the two Actions tabs the display configuration shows one, the simple one in Basic). The
        // others start removed, for the + to add, but for any these don't name (a plugin's), at the end of the HUD's.
        private static readonly string[] HudTabDefaults =
        {
            "tabQuick", "tabActions", "tabActionsSimple", "tabVideo", "tabTuning", "tabStatus", "tabInspector",
            "tabPagePreFlight", "tabScripts", "tabTLogs"
        };

        private static readonly string[] MapTabDefaults = {"tab3DMap", "tabPagemessages", "tabParams", "tabLiveData"};
        private static readonly string[] RemovedTabDefaults = {"tabGauges", "tabTransponder", "tabSwarm"};
        private const string MapTabOpenDefault = "tab3DMap";
        // the group the two strips share, for their tabs to be dragged between them
        private static readonly object TabGroup = new object();

        // Live Data and the 3D map as tabs, built in code as Swarm is, on either side
        public TabPage tabLiveData;
        public TabPage tab3DMap;

        // the tabs showing (one under the HUD, one under the map), each started as it shows and stopped as it hides
        private HashSet<TabPage> _tabsShowing;
        // as read by the update loop
        private volatile bool _liveDataShowing, _paramsShowing, _map3DShowing;
        // the tabs being put on their sides again (ArrangeTabs), changes that aren't the user's
        private bool _arrangingTabs;

        // the DATA map's zoom at first, at the field the SITL tab starts at: about 2 km across
        private const double FirstMapZoom = 16;

        // Split ratio persistence
        private const double MinSplitRatio = 0.2;
        private const string SettingsKeyMainH = "Split.MainH";
        private const string SettingsKeySubMainLeft = "Split.SubMainLeft";
        private const string SettingsKeyMapBottom = "Split.MapBottom";

        private void MoveMapControlsAboveTuning()
        {
            splitContainer1.Panel2.Resize -= splitContainer1_Panel2_Resize;
            MapPanel.Resize -= splitContainer1_Panel2_Resize;

            var mapControls = splitContainer1.Panel2.Controls.Cast<Control>().ToList();

            MapPanel.Controls.Clear();
            splitContainer1.Panel2.Controls.Clear();

            // the designer's graph and parameters split (splitContainer2) is left out: the pane under the map holds the
            // open page of the tabs under it (AddMapTabs)
            splitContainer1.Panel1.Controls.Clear();

            map3DSplitContainer = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Horizontal,
                FixedPanel = FixedPanel.Panel2,
                Panel2Collapsed = true,
                SplitterWidth = 4,
                Name = "map3DSplitContainer"
            };

            MapPanel.Controls.Add(map3DSplitContainer);
            map3DSplitContainer.BringToFront();

            foreach (var control in mapControls)
            {
                map3DSplitContainer.Panel1.Controls.Add(control);
            }

            map3DSplitContainer.Panel1.ContextMenuStrip = contextMenuStripMap;
            MapPanel.ContextMenuStrip = null;
            splitContainer1.Panel2.ContextMenuStrip = null;

            map3DSplitContainer.Panel1.Resize += splitContainer1_Panel2_Resize;

            // the 3D map's host, in a tab of its own that can be on either side (shown while the map is: Toggle3DMap)
            map3DHost = new Panel { Dock = DockStyle.Fill, Visible = false, Name = "map3DHost" };
            tab3DMap = new TabPage
            {
                Name = "tab3DMap", Text = "3D Map", ToolTipText = "The vehicle, its mission and the terrain in 3D"
            };
            tab3DMap.Controls.Add(map3DHost);
        }

        /// <summary>
        /// The tabs under the map, at the bottom of the screen in the designer's strip (panel1), with their pages in the
        /// pane between them and the map: the screen's tabs as under the HUD, each on one side. A click on the open tab
        /// closes it, and the pane with it.
        /// </summary>
        private void AddMapTabs()
        {
            // closable, and joined to the pane over them; a row of them as tall as the designer's strip, which is as tall
            // as the rows they wrap onto
            var header = new Controls.FlatTabs {Closable = true, AccentAtTop = true, Dock = DockStyle.Fill};
            var bar = tableMap.RowStyles[1];
            header.RowHeight = (int) bar.Height;
            header.PreferredHeightChanged += (s, e) => bar.Height = header.PreferredHeight;
            panel1.Controls.Add(header);
            _mapTabStrip = new Controls.ThemedTabStrip(header) {Dock = DockStyle.Fill, Name = "mapTabStrip"};
            splitContainer1.Panel2.Controls.Add(_mapTabStrip);
            _mapTabStrip.SelectedIndexChanged += (s, e) =>
            {
                if (_arrangingTabs)
                    return;

                // the one open kept, the pane opened or closed, and what it shows started
                Settings.Instance[SettingsKeyMapTabOpen] = _mapTabStrip.SelectedTab?.Name ?? "";
                UpdateSplitContainerLayout();
                tabControl1_SelectedIndexChanged(s, e);
            };
            SetUpTabStrip(_mapTabStrip);
        }

        // a strip's tabs dragged within it and to the other, removed with a right-click, added back with the +, and
        // both put back as at a first launch with a right-click off them
        private void SetUpTabStrip(Controls.ThemedTabStrip strip)
        {
            strip.DragGroup = TabGroup;
            strip.TabsRearranged += (s, e) => SaveTabs();
            strip.TabRightClicked += (page, at) => ShowTabMenu(strip, page, at);
            strip.Header.EmptyRightClicked += at => ShowStripMenu(strip, at);
            strip.Header.AddMenuOpening += items => FillAddMenu(strip, items);
        }

        // the tab open under the map as it was left ("" for none), at first the 3D map
        private static string SavedMapTab()
        {
            return Settings.Instance[SettingsKeyMapTabOpen] ?? MapTabOpenDefault;
        }

        // the tab open under the map as it was left, or none
        private void OpenSavedMapTab()
        {
            var name = SavedMapTab();
            var tab = _mapTabStrip.TabPages.FirstOrDefault(a => a.Name == name);
            if (tab != null)
                _mapTabStrip.SelectTabByTabPage(tab);
            else
                _mapTabStrip.Header.Selected = FlatTabs.None;
        }

        // Live Data, a graph in a tab of its own (on either side), and the Status values it follows, in the order chosen
        private Controls.MAVLinkFieldGraph _liveData;
        private readonly List<string> _liveDataValues = new List<string>();
        private const int MaxLiveDataValues = 20;
        // the key the tuning graph kept its values under
        private const string SettingsKeyLiveData = "Tuning_Graph_Selected";
        private const string CustomField = "customfield";

        /// <summary>
        /// Live Data: the graph the Multi Plot and the MAVLink Inspector use (MAVLinkFieldGraph), following the
        /// Status values picked with Choose Values, a line each, in place of the designer's tuning graph (zg1, left
        /// hidden). The values are kept as the tuning graph kept them; roll, pitch and their targets until any are chosen.
        /// </summary>
        private void AddLiveData()
        {
            var saved = Settings.Instance[SettingsKeyLiveData];
            if (saved != null)
            {
                foreach (var option in saved.Split(new[] {'|'}, StringSplitOptions.RemoveEmptyEntries))
                {
                    var name = option;
                    // a custom field is kept with its name after its key (customfield0Name), and listed under that
                    // name until the vehicle sends its own
                    if (option.StartsWith(CustomField, StringComparison.Ordinal))
                    {
                        int end = CustomField.Length;
                        while (end < option.Length && char.IsDigit(option[end]))
                            end++;
                        name = option.Substring(0, end);
                        if (!CurrentState.custom_field_names.ContainsKey(name))
                            CurrentState.custom_field_names[name] = end < option.Length ? option.Substring(end) : "Unknown";
                    }

                    if (!_liveDataValues.Contains(name) && _liveDataValues.Count < MaxLiveDataValues)
                        _liveDataValues.Add(name);
                }
            }
            else
            {
                _liveDataValues.AddRange(new[] {"roll", "pitch", "nav_roll", "nav_pitch"});
            }

            zg1.Visible = false;
            // its legend has each line's minimum, maximum and mean, so not the statistics under it too
            _liveData = new Controls.MAVLinkFieldGraph(false) {Dock = DockStyle.Fill, ShowStatistics = false};
            // Choose Values before Smooth, of less weight (SecondaryButton) than the Multi Plot (a window of graphs,
            // of these values and of MAVLink fields) at the right end of the row
            _liveData.AddLeadingButton("Choose Values\u2026", "Choose the values to graph", (s, e) => ChooseLiveData(),
                secondary: true);
            _liveData.AddTrailingButton("Multi Plot", "A window of graphs of Status values and MAVLink fields",
                (s, e) => MultiPlot.ShowWindow());
            tabLiveData = new TabPage
            {
                Name = "tabLiveData", Text = "Live Data", ToolTipText = "A live graph of the values you choose"
            };
            tabLiveData.Controls.Add(_liveData);
            FollowLiveData();
        }

        // the graph following the values chosen, from no readings
        private void FollowLiveData()
        {
            _liveData.FollowStatus(_liveDataValues, _liveDataValues.Select(LiveDataLabel).ToList());
        }

        // a value's name on its line: a custom field's own name, else the value's
        private static string LiveDataLabel(string name)
        {
            string custom;
            return name.StartsWith(CustomField, StringComparison.Ordinal) &&
                   CurrentState.custom_field_names.TryGetValue(name, out custom)
                ? custom
                : name;
        }

        // Choose Values: every Status value with a box, those graphed ticked
        private void ChooseLiveData()
        {
            var form = new Controls.DisplayThisForm(name => _liveDataValues.Contains(name), LiveDataChecked);
            form.Show();
        }

        // a box in Choose Values ticked or unticked: the value added to the graph or taken off it, and kept
        private void LiveDataChecked(object sender, EventArgs e)
        {
            var box = sender as CheckBox;
            if (box == null)
                return;

            if (box.Checked)
            {
                if (_liveDataValues.Contains(box.Name))
                    return;
                if (_liveDataValues.Count >= MaxLiveDataValues)
                {
                    CustomMessageBox.Show("Max " + MaxLiveDataValues + " at a time.");
                    return;
                }

                _liveDataValues.Add(box.Name);
            }
            else if (!_liveDataValues.Remove(box.Name))
            {
                return;
            }

            // a custom field with its name, for it to be listed again before the vehicle sends it
            Settings.Instance[SettingsKeyLiveData] = string.Concat(_liveDataValues.Select(name =>
            {
                var label = LiveDataLabel(name);
                return (label != name ? name + label : name) + "|";
            }));
            FollowLiveData();
        }

        private void SaveSplitRatio(SplitContainer split, string settingsKey)
        {
            if (split == null)
                return;

            // a closed pane (the map's with no tab open) has no place of its own to keep
            if (split.Panel1Collapsed || split.Panel2Collapsed)
                return;

            double total = split.Orientation == Orientation.Horizontal ? split.Height : split.Width;
            if (total <= 0)
                return;

            double ratio = split.SplitterDistance / total;
            ratio = Math.Max(MinSplitRatio, Math.Min(1.0 - MinSplitRatio, ratio));
            Settings.Instance[settingsKey] = ratio.ToString(System.Globalization.CultureInfo.InvariantCulture);
            log.InfoFormat("Split {0} saved {1:0.000} ({2} of {3})", settingsKey, ratio, split.SplitterDistance, total);
        }

        // whether the user has moved a split since the launch, after which the saved ratios aren't applied again
        private bool _splitsMovedByUser;

        // the splits' sizes when the saved ratios were last applied
        private Size[] _appliedSplitSizes;

        private Size[] SplitSizes()
        {
            return new[] {MainH.Size, SubMainLeft.Size, splitContainer1.Size};
        }

        /// <summary>
        /// Every split's place kept, and the settings written, as soon as the user lets a split bar go: all of them, as
        /// one bar moves the others (the middle one the HUD's, freeform). Kept then rather than at close, when the
        /// screen is being taken apart.
        /// </summary>
        private void SaveSplitRatios()
        {
            _splitsMovedByUser = true;
            SaveSplitRatio(MainH, SettingsKeyMainH);
            SaveSplitRatio(SubMainLeft, SettingsKeySubMainLeft);
            SaveSplitRatio(splitContainer1, SettingsKeyMapBottom);
            try
            {
                Settings.Instance.Save();
            }
            catch (Exception ex)
            {
                log.Error(ex);
            }
        }

        // the saved ratios applied to the splits as they are now, the HUD's freeform within its limits
        private void ApplySavedSplits()
        {
            ApplySplitRatio(MainH, SettingsKeyMainH);
            ApplySplitRatio(SubMainLeft, SettingsKeySubMainLeft);
            ApplySplitRatio(splitContainer1, SettingsKeyMapBottom);
        }

        /// <summary>
        /// The saved split ratios applied again if a split's size has changed since they were (the window, or a plugin,
        /// laying the screen out again before it's used: the middle split keeps its left side's width as the screen
        /// changes size, so its share would drift), until the user moves a split. MainV2 calls it once the window is
        /// on screen and once the plugins have loaded.
        /// </summary>
        public void ReapplySplitsIfResized()
        {
            if (_pendingSplitLayout != null || _splitsMovedByUser || _appliedSplitSizes == null || IsDisposed)
                return;
            if (SplitSizes().SequenceEqual(_appliedSplitSizes))
                return;

            log.Info("Splits resized since the saved ratios were applied: applying them again");
            ApplySavedSplits();
            if (hud1.Freeform && hud1.Parent == SubMainLeft.Panel1)
                ApplyFreeformHudSplit();
            _appliedSplitSizes = SplitSizes();
        }

        private void ApplySplitRatio(SplitContainer split, string settingsKey, double defaultRatio = 0.5)
        {
            if (split == null)
                return;

            double total = split.Orientation == Orientation.Horizontal ? split.Height : split.Width;
            if (total <= 0)
                return;

            double ratio = defaultRatio;
            if (Settings.Instance.ContainsKey(settingsKey))
            {
                if (double.TryParse(Settings.Instance[settingsKey], System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out double savedRatio))
                {
                    ratio = savedRatio;
                }
            }

            // For SubMainLeft when HUD is on left (not swapped), don't enforce 20% min on bottom pane
            bool isSubMainLeftWithHud = split == SubMainLeft &&
                (!Settings.Instance.ContainsKey("HudSwap") || Settings.Instance["HudSwap"] != "true");

            if (isSubMainLeftWithHud)
            {
                // Allow HUD to use more space - no minimum ratio constraint
                split.Panel1MinSize = 0;
                split.Panel2MinSize = 0;

                // At 4:3 or 16:9 the HUD sets the split (hud1_Resize); freeform, ApplyFreeformHudSplit, once the
                // panels have their widths
                return;
            }

            ratio = Math.Max(MinSplitRatio, Math.Min(1.0 - MinSplitRatio, ratio));

            int minSize = (int)(total * MinSplitRatio);
            split.Panel1MinSize = minSize;
            split.Panel2MinSize = minSize;

            int distance = (int)Math.Round(total * ratio);
            distance = Math.Max(minSize, Math.Min((int)total - minSize, distance));
            split.SplitterDistance = distance;
            log.InfoFormat("Split {0} applied {1:0.000}: {2} of {3}, now {4}", settingsKey, ratio, distance, total,
                split.SplitterDistance);
        }

        // set once the startup layout has given the panels their sizes: until then the HUD's are the designer's
        private bool _hudLayoutReady;

        /// <summary>
        /// Freeform, the split over the actions as it was left, kept to the HUD's 2:1 to 1:1 across the panel's width.
        /// Run once the startup layout has given the panels their widths, which the HUD's limits depend on.
        /// </summary>
        private void ApplyFreeformHudSplit()
        {
            var split = SubMainLeft;
            int total = split.Height;
            if (total <= 0 || split.Width <= 0)
                return;

            var hudHeight = split.SplitterDistance;
            if (double.TryParse(Settings.Instance[SettingsKeySubMainLeft], System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out double ratio))
                hudHeight = (int) Math.Round(total * Math.Max(MinSplitRatio, Math.Min(1.0 - MinSplitRatio, ratio)));

            hudHeight = Math.Max(split.Width / 2, Math.Min(split.Width, hudHeight));
            hudHeight = Math.Max(0, Math.Min(total - split.SplitterWidth, hudHeight));
            try
            {
                split.SplitterDistance = hudHeight;
            }
            catch (InvalidOperationException)
            {
                // no room
            }

            log.InfoFormat("Split {0} applied freeform: {1} of {2} (HUD {3} wide), now {4}", SettingsKeySubMainLeft,
                hudHeight, total, split.Width, split.SplitterDistance);
        }

        public FlightData()
        {
            log.Info("Ctor Start");

            InitializeComponent();
            MoveMapControlsAboveTuning();
            AddMapTabs();
            AddAspectRatioItems();
            AddHudStyleItems();
            // the satellites the Titan HUD shows with the GPS fix
            hud1.DataBindings.Add(new System.Windows.Forms.Binding("satcount", bindingSourceHud, "satcount", true));

            // the map's side and the HUD's go to the screen's edges and the bars between them, with no outline round them or
            // their cells and no gap inside those
            MainH.BorderStyle = SubMainLeft.BorderStyle = BorderStyle.None;
            tableMap.CellBorderStyle = TableLayoutPanelCellBorderStyle.None;
            splitContainer1.Margin = Padding.Empty;

            // swapped with the map, the HUD is letterboxed in the map's panel (CenterHudInPanel), the bars black as
            // in its own window
            MainH.Panel2.Paint += (sender, e) =>
            {
                if (MainH.Panel2.Controls.Contains(hud1))
                    e.Graphics.Clear(Color.Black);
            };

            // swapped with the map or back, the bar under the HUD's panel is held or freed (UpdateHudSplitLock)
            hud1.ParentChanged += (sender, e) => UpdateHudSplitLock();

            log.Info("Components Done");

            // Initialize and add StatusControl to tabStatus BEFORE replacing with ThemedTabStrip
            _statusControl = new Controls.StatusControl();
            _statusControl.Dock = DockStyle.Fill;
            tabStatus.Controls.Add(_statusControl);

            // and the Swarm tab
            _swarmControl = new Controls.SwarmControl();
            _swarmControl.Dock = DockStyle.Fill;
            _swarmControl.MapChanged += (sender, e) => UpdateSwarmOverlay();
            tabSwarm = new TabPage {Name = "tabSwarm", Text = "Swarm"};
            tabSwarm.Controls.Add(_swarmControl);

            // and Live Data's, a tab built here too
            log.Info("Live Data Settings");
            AddLiveData();

            // and the Logs tab's pages, the playback controls moved onto Telemetry Logs
            BuildLogsTab();

            // Replace TabControl with ThemedTabStrip
            ReplaceTabControlWithThemedTabStrip();
            ArrangeMapMenu();
            PoiMenu.Fill(addPoiToolStripMenuItem, () => MouseDownStart);
            contextMenuStripMap.Opening += contextMenuStripMap_Opening;

            instance = this;

            ConfigureScriptsButtonsLayout();

            this.SubMainLeft.Panel1.ControlAdded += (sender, e) => ManageLeftPanelVisibility();
            this.SubMainLeft.Panel1.ControlRemoved += (sender, e) => ManageLeftPanelVisibility();
            this._themedTabStrip.ControlAdded += (sender, e) => ManageLeftPanelVisibility();
            this._themedTabStrip.ControlRemoved += (sender, e) => ManageLeftPanelVisibility();
            this.panel_persistent.ControlAdded += (sender, e) => ManageLeftPanelVisibility();
            this.panel_persistent.ControlRemoved += (sender, e) => ManageLeftPanelVisibility();

            //    _serializer = new DockStateSerializer(dockContainer1);
            //    _serializer.SavePath = Application.StartupPath + Path.DirectorySeparatorChar + "FDscreen.xml";
            //    dockContainer1.PreviewRenderer = new PreviewRenderer();
            //
            mymap = gMapControl1;
            myhud = hud1;
            MainHcopy = MainH;

            mymap.Paint += mymap_Paint;

            // populate the unmodified base list
            foreach (var tabPage in _themedTabStrip.TabPages)
            {
                TabListOriginal.Add(tabPage);
            }

            //  mymap.Manager.UseMemoryCache = false;

            /* It comes from the Theme not from the settings
            if (!string.IsNullOrEmpty(Settings.Instance["hudcolor"]))
            {
                hud1.hudcolor = Color.FromName(Settings.Instance["hudcolor"]);
            }
            */

            log.Info("HUD Settings");
            foreach (string item in Settings.Instance.Keys)
            {
                if (item.StartsWith("hud1_useritem_"))
                {
                    string selection = item.Replace("hud1_useritem_", "");

                    HUD.Custom cust = new HUD.Custom();
                    cust.Header = Settings.Instance[item];
                    HUD.Custom.src = MainV2.comPort.MAV.cs;

                    addHudUserItem(ref cust, selection);

                }
            }

            // Initialize FlightDataActions control
            flightDataActions1.Initialize();

            // Set up action combobox through FlightDataActions
            flightDataActions1.CMB_action.DataSource = ActionList;

            flightDataActions1.CMB_modes.DataSource = ArduPilot.Common.getModesList(MainV2.comPort.MAV);
            flightDataActions1.CMB_modes.ValueMember = "Key";
            flightDataActions1.CMB_modes.DisplayMember = "Value";

            //default to auto
            flightDataActions1.CMB_modes.Text = "Auto";

            // Add initial waypoint item and select it
            flightDataActions1.CMB_setwp.Items.Add("0 (Home)");
            flightDataActions1.CMB_setwp.SelectedIndex = 0;

            // Wire up event handlers to FlightDataActions controls
            flightDataActions1.BUT_ARM.Click += BUT_ARM_Click;
            flightDataActions1.BUT_quickauto.Click += BUT_quickauto_Click;
            flightDataActions1.BUT_quickmanual.Click += BUT_quickmanual_Click;
            flightDataActions1.BUT_quickrtl.Click += BUT_quickrtl_Click;
            flightDataActions1.BUTactiondo.Click += BUTactiondo_Click;
            flightDataActions1.BUT_setwp.Click += BUT_setwp_Click;
            flightDataActions1.BUT_setmode.Click += BUT_setmode_Click;
            flightDataActions1.BUT_mountmode.Click += BUT_mountmode_Click;
            flightDataActions1.BUTrestartmission.Click += BUTrestartmission_Click;
            flightDataActions1.BUT_resumemis.Click += BUT_resumemis_Click;
            flightDataActions1.modifyandSetSpeed.Click += modifyandSetSpeed_Click;
            flightDataActions1.modifyandSetAlt.Click += modifyandSetAlt_Click;
            flightDataActions1.modifyandSetLoiterRad.Click += modifyandSetLoiterRad_Click;
            flightDataActions1.BUT_Homealt.Click += BUT_Homealt_Click;
            flightDataActions1.BUT_RAWSensor.Click += BUT_RAWSensor_Click;
            flightDataActions1.BUT_joystick.Click += BUT_joystick_Click;
            flightDataActions1.BUT_SendMSG.Click += BUT_SendMSG_Click;
            flightDataActions1.BUT_clear_track.Click += BUT_clear_track_Click;
            flightDataActions1.BUT_Reboot.Click += BUT_Reboot_Click;
            flightDataActions1.BUT_abortland.Click += BUT_abortland_Click;
            flightDataActions1.CMB_setwp.DropDown += CMB_setwp_Click;
            flightDataActions1.CMB_modes.Click += CMB_modes_Click;

            log.Info("Graph Setup");
            CreateChart(zg1);

            // config map
            log.Info("Map Setup");
            gMapControl1.CacheLocation = Settings.GetDataDirectory() +
                                         "gmapcache" + Path.DirectorySeparatorChar;
            gMapControl1.MinZoom = 4;
            gMapControl1.MaxZoom = 24;
            gMapControl1.Zoom = 3;

            gMapControl1.OnMapZoomChanged += gMapControl1_OnMapZoomChanged;

            gMapControl1.DisableFocusOnMouseEnter = true;

            gMapControl1.OnMarkerEnter += gMapControl1_OnMarkerEnter;
            gMapControl1.OnMarkerLeave += gMapControl1_OnMarkerLeave;

            gMapControl1.RoutesEnabled = true;
            gMapControl1.PolygonsEnabled = true;

            tfrpolygons = new GMapOverlay("tfrpolygons");
            gMapControl1.Overlays.Add(tfrpolygons);
            _tfrLayer = new NoFly.TfrLayer(gMapControl1, tfrpolygons);

            kmlpolygons = new GMapOverlay("kmlpolygons");
            gMapControl1.Overlays.Add(kmlpolygons);

            geofence = new GMapOverlay("geofence");
            gMapControl1.Overlays.Add(geofence);

            polygons = new GMapOverlay("polygons");
            gMapControl1.Overlays.Add(polygons);

            photosoverlay = new GMapOverlay("photos overlay");
            gMapControl1.Overlays.Add(photosoverlay);

            cameraBounds = new GMapOverlay("camera bounds");
            gMapControl1.Overlays.Add(cameraBounds);

            routes = new GMapOverlay("routes");
            gMapControl1.Overlays.Add(routes);

            adsbais = new GMapOverlay("adsb/ais");
            gMapControl1.Overlays.Add(adsbais);

            rallypointoverlay = new GMapOverlay("rally points");
            gMapControl1.Overlays.Add(rallypointoverlay);

            gMapControl1.Overlays.Add(poioverlay);

            gMapControl1.Overlays.Add(swarmoverlay);

            float gspeedMax = Settings.Instance.GetFloat("GspeedMAX");
            if (gspeedMax != 0)
            {
                Gspeed.MaxValue = gspeedMax;
            }

            MainV2.comPort.ParamListChanged += FlightData_ParentChanged;

            //HUD Theming, color setup
            myhud.groundColor1 = ThemeManager.HudGroundTop;
            myhud.groundColor2 = ThemeManager.HudGroundBot;
            myhud.skyColor1 = ThemeManager.HudSkyTop;
            myhud.skyColor2 = ThemeManager.HudSkyBot;
            myhud.hudcolor = ThemeManager.HudText;
            myhud.targetHeadingColor = ThemeManager.ButBG;

            hud1.SixteenXNine = Settings.Instance.GetBoolean("HUD_SixteenXNine", hud1.SixteenXNine);
            hud1.Freeform = Settings.Instance.GetBoolean("HUD_Freeform", false);
            hud1.displayicons = Settings.Instance.GetBoolean("HUD_showicons", false);
            hud1.Style = Settings.Instance["HUD_Style"] == nameof(HudStyle.Legacy) ? HudStyle.Legacy : HudStyle.Titan;

            // Note: ThemedTabStrip wraps the tabs that don't fit onto more rows (FlatTabs), no need for Multiline

            // The settings and Follow buttons, the mission's progress, the zoom, the wind and the vehicle's position are
            // drawn on the map (DataMapOverlay), which takes the mouse over them; the rest of the map's settings are in
            // its settings window (Map2DSettingsDialog). The designer's wind compass, zoom slider, zoom box and label and
            // distance bar stay, hidden, to hold their values (the distance bar's, its progress, drawn by the overlay).
            _mapOverlay = new Controls.DataMapOverlay(gMapControl1, distanceBar1)
            {
                Wind = () => (MainV2.comPort.MAV.cs.wind_dir, MainV2.comPort.MAV.cs.wind_vel),
                ShowWind = () => Map2DSettings.ShowWind,
                ShowProgress = () => Map2DSettings.ShowMissionProgress,
                Following = () => _follow,
                // the position in the bottom-left corner: a click changes its coordinates, a right-click copies it
                Readout = () => Map2DSettings.ShowPosition ? PositionReadout() : default((string, string, string)),
                ReadoutToolTip = "The vehicle's position and its height above home.\n" +
                                 "Click for GEO, UTM or MGRS; right-click to copy it."
            };
            _mapOverlay.SettingsClicked += (s, e) => ShowMap2DSettings();
            _mapOverlay.FollowClicked += (s, e) => SetFollow(!_follow, true);
            _mapOverlay.ReadoutClicked += (s, e) =>
            {
                Map2DSettings.CoordinateSystem = Map2DSettings.NextCoordinateSystem(Map2DSettings.CoordinateSystem);
                ((Control) gMapControl1).Invalidate();
            };
            _mapOverlay.ReadoutRightClicked += (s, e) => ShowPositionMenu();
            // the imagery's attribution drawn by the overlay, clear of the position, not in blue under it by the map
            gMapControl1.ShowCopyright = false;
            _mapOverlay.Zoom.ZoomTo = ZoomMapTo;
            gMapControl1.OverlayPanel = new Controls.MapPanels(gMapControl1, _mapOverlay.Zoom, _mapOverlay);
            TRK_zoom.Visible = false;
            Zoomlevel.Visible = false;
            label1.Visible = false;
            distanceBar1.Visible = false;
            windDir1.Visible = false;

            // Double-click flies there (the overlay keeps double-clicks on its own buttons), but not on a waypoint, which
            // a click takes to (GoToWaypointAt)
            gMapControl1.DoubleClick += (s, e) =>
            {
                var me = e as MouseEventArgs;
                if (me != null && Map2DSettings.ClickWaypointGoThere && WaypointAt(me.Location) != null)
                {
                    return; // Don't fly-to-here when double-clicking a waypoint
                }
                if (Map2DSettings.DoubleClickFlyToHere)
                {
                    goHereToolStripMenuItem_Click(null, null);
                }
            };

            // the scale bar in the bottom-left corner, drawn on the map
            _mapScaleBar = new Controls.MapScaleBar();
            _mapScaleBar.DrawX = 8;
            _mapScaleBar.DrawY = 20;
            _mapScaleBar.SetMapControl(gMapControl1);

            _autoPanTimer.Tick += AutoPanTick;
        }

        public void Activate()
        {
            log.Info("Activate Called");

            OnResize(EventArgs.Empty);

            hud1.altunit = CurrentState.AltUnit;
            hud1.speedunit = CurrentState.SpeedUnit;
            hud1.distunit = CurrentState.DistanceUnit;

            if (MainV2.MONO)
            {
                if (!hud1.Visible)
                    hud1.Visible = true;
                if (!hud1.Enabled)
                    hud1.Enabled = true;

                hud1.Dock = DockStyle.Fill;
            }

            // Load dashboard items
            LoadDashboardItems();

            CheckBatteryShow();

            // Enable drag and drop for all existing QuickView controls
            EnableQuickViewDragDrop();

            // make sure the hud user items/warnings/checklist are using the current state
            HUD.Custom.src = MainV2.comPort.MAV.cs;
            CustomWarning.defaultsrc = MainV2.comPort.MAV.cs;
            MissionPlanner.Controls.PreFlight.CheckListItem.defaultsrc = MainV2.comPort.MAV.cs;

            // The map where it was left (Deactivate keeps it, and the PLAN map takes it from there). At first, with
            // nothing kept (or 0,0, from before there was a position), at Apollo XI Field, where the SITL tab starts.
            try
            {
                double lat = Settings.Instance.GetDouble("maplast_lat"), lng = Settings.Instance.GetDouble("maplast_lng");
                double zoom;
                if (lat != 0 || lng != 0)
                {
                    gMapControl1.Position = new PointLatLng(lat, lng);
                    zoom = Settings.Instance.GetDouble("maplast_zoom", FirstMapZoom);
                }
                else
                {
                    gMapControl1.Position = new PointLatLng(SITL.ApolloXIFieldLocation.Lat, SITL.ApolloXIFieldLocation.Lng);
                    zoom = FirstMapZoom;
                }

                zoom = Math.Max((double) Zoomlevel.Minimum, Math.Min((double) Zoomlevel.Maximum, zoom));
                Zoomlevel.Value = (decimal) zoom;
                TRK_zoom.Value = (float) Zoomlevel.Value;
            }
            catch
            {
            }

            // update tabs displayed
            updateDisplayView();

            hud1.doResize();
        }

        private void LoadDashboardItems()
        {
            tableLayoutPanelQuick.SuspendLayout();

            try
            {
                // Check if we have saved dashboard items
                bool hasDashboardItems = Settings.Instance.ContainsKey("dashboardItem0");

                if (!hasDashboardItems)
                {
                    // No saved config - load defaults from CSV directly
                    var defaults = LoadQuickViewDefaultsFromCSV();
                    if (defaults != null)
                    {
                        int defaultRows = defaults.GetLength(0);
                        int defaultCols = defaults.GetLength(1);
                        setQuickViewRowsCols(defaultCols.ToString(), defaultRows.ToString());

                        // Apply defaults to each QuickView
                        foreach (Control ctrl in tableLayoutPanelQuick.Controls)
                        {
                            if (ctrl is QuickView qv)
                            {
                                var pos = tableLayoutPanelQuick.GetPositionFromControl(qv);
                                if (pos.Row < defaultRows && pos.Column < defaultCols)
                                {
                                    var cellDefault = defaults[pos.Row, pos.Column];
                                    if (cellDefault != null)
                                    {
                                        ApplyQuickViewDefault(qv, cellDefault);
                                    }
                                }
                            }
                        }

                        // Save in new format for next time
                        SaveQuickViewArrangement();
                    }
                    else
                    {
                        // Fallback to default 5x3 grid
                        setQuickViewRowsCols("5", "3");
                    }
                    return;
                }

                // Load layout dimensions from saved settings
                string rows = Settings.Instance["dashboardRows"] ?? "3";
                string cols = Settings.Instance["dashboardCols"] ?? "5";
                setQuickViewRowsCols(cols, rows);

                // Load each dashboard item
                // Format: row|col|source|label|color|format|scale|offset|isGauge|gaugeMin|gaugeMax
                for (int i = 0; i < 30; i++)
                {
                    string itemData = Settings.Instance["dashboardItem" + i];
                    if (string.IsNullOrEmpty(itemData))
                        continue;

                    string[] parts = itemData.Split('|');
                    if (parts.Length < 11)
                        continue;

                    int row = int.Parse(parts[0]);
                    int col = int.Parse(parts[1]);
                    string source = parts[2];
                    string label = parts[3];
                    string color = parts[4];
                    string format = parts[5];
                    double scale = double.Parse(parts[6]);
                    double offset = double.Parse(parts[7]);
                    bool isGauge = parts[8] == "1";
                    double gaugeMin = double.Parse(parts[9]);
                    double gaugeMax = double.Parse(parts[10]);

                    // Optional color-coding fields (older configs won't have these)
                    bool isColorCoded = false;
                    double colorRedValue = 0;
                    double colorYellowValue = 50;
                    double colorGreenValue = 100;
                    if (parts.Length >= 15)
                    {
                        isColorCoded = parts[11] == "1";
                        double.TryParse(parts[12], out colorRedValue);
                        double.TryParse(parts[13], out colorYellowValue);
                        double.TryParse(parts[14], out colorGreenValue);
                    }

                    // Find the control at this position
                    var ctrl = tableLayoutPanelQuick.GetControlFromPosition(col, row);
                    if (ctrl is QuickView qv)
                    {
                        // Handle customfield source
                        string desc = source;
                        if (desc.StartsWith("customfield:"))
                        {
                            desc = CurrentState.GetCustomField(desc.Substring(12));
                        }

                        qv.Tag = desc;
                        qv.desc = !string.IsNullOrEmpty(label) ? label : MainV2.comPort.MAV.cs.GetNameandUnit(desc);
                        qv.numberformat = !string.IsNullOrEmpty(format) ? format : "0.00";

                        try
                        {
                            qv.numberColor = ColorTranslator.FromHtml(color);
                            qv.numberColorBackup = qv.numberColor;
                        }
                        catch { }

                        qv.scale = scale;
                        qv.offset = offset;
                        qv.isGauge = isGauge;
                        qv.gaugeMin = gaugeMin;
                        qv.gaugeMax = gaugeMax;
                        qv.isColorCoded = isColorCoded;
                        qv.colorRedValue = colorRedValue;
                        qv.colorYellowValue = colorYellowValue;
                        qv.colorGreenValue = colorGreenValue;

                        qv.DataBindings.Clear();
                        BindQuickView(qv);
                    }
                }

                // For any controls that weren't loaded from settings, set up their bindings
                foreach (Control ctrl in tableLayoutPanelQuick.Controls)
                {
                    if (ctrl is QuickView qv && qv.Tag != null && qv.DataBindings.Count == 0)
                    {
                        qv.DataBindings.Clear();
                        BindQuickView(qv);
                    }
                }
            }
            finally
            {
                tableLayoutPanelQuick.ResumeLayout(true);
            }
        }

        /// <summary>
        /// Replaces the TabControl with a ThemedTabStrip for better theme support.
        /// </summary>
        private void ReplaceTabControlWithThemedTabStrip()
        {
            // Create the themed tab strip
            _themedTabStrip = new Controls.ThemedTabStrip();
            _themedTabStrip.Name = "themedTabStrip";
            _themedTabStrip.Dock = DockStyle.Fill;  // Force Fill like original TabControl
            SetUpTabStrip(_themedTabStrip);

            // Copy all tab pages from the TabControl
            var tabPages = new List<TabPage>();
            foreach (TabPage tabPage in tabControlactions.TabPages)
            {
                tabPages.Add(tabPage);
            }

            // the tab built in code, after Params
            tabPages.Insert(tabPages.IndexOf(tabParams) + 1, tabSwarm);

            // Status before Inspector
            tabPages.Remove(tabStatus);
            tabPages.Insert(tabPages.IndexOf(tabInspector), tabStatus);

            // Live Data and the 3D map, built here, at the end of the screen's order (ArrangeTabs puts each on its side)
            tabPages.Add(tabLiveData);
            tabPages.Add(tab3DMap);

            // Remove all tab pages from old control (so controls aren't disposed)
            tabControlactions.TabPages.Clear();

            var parent = tabControlactions.Parent;
            var tabControlIndex = parent.Controls.GetChildIndex(tabControlactions);

            parent.SuspendLayout();
            parent.Controls.Remove(tabControlactions);
            parent.Controls.Add(_themedTabStrip);
            parent.Controls.SetChildIndex(_themedTabStrip, tabControlIndex);
            parent.ResumeLayout(true);

            foreach (var tabPage in tabPages)
            {
                _themedTabStrip.AddTab(tabPage);
            }

            _themedTabStrip.SelectedIndexChanged += tabControl1_SelectedIndexChanged;
        }

        public void BUT_playlog_Click(object sender, EventArgs e)
        {
            if (MainV2.comPort.logreadmode)
            {
                MainV2.comPort.logreadmode = false;
                ZedGraphTimer.Stop();
                playingLog = false;
            }
            else
            {
                // BUT_clear_track_Click(sender, e);
                MainV2.comPort.logreadmode = true;
                list1.Clear();
                list2.Clear();
                list3.Clear();
                list4.Clear();
                list5.Clear();
                list6.Clear();
                list7.Clear();
                list8.Clear();
                list9.Clear();
                list10.Clear();
                list11.Clear();
                list12.Clear();
                list13.Clear();
                list14.Clear();
                list15.Clear();
                list16.Clear();
                list17.Clear();
                list18.Clear();
                list19.Clear();
                list20.Clear();
                tickStart = Environment.TickCount;

                zg1.GraphPane.XAxis.Scale.Min = 0;
                zg1.GraphPane.XAxis.Scale.Max = 1;
                ZedGraphTimer.Start();
                playingLog = true;
            }
        }

        public void CheckBatteryShow()
        {
            //Check if we want to display calculated battery cell voltage
            hud1.displayCellVoltage = Settings.Instance.GetBoolean("HUD_showbatterycell", false);
            hud1.batterycellcount = Settings.Instance.GetInt32("HUD_batterycellcount", 0);
        }

        public void CreateChart(ZedGraphControl zgc)
        {
            if (zgc == null) throw new ArgumentNullException(nameof(zgc));

            GraphPane myPane = zgc.GraphPane;

            // Set the titles and axis labels
            myPane.Title.IsVisible = false;
            myPane.XAxis.Title.Text = "Time (s)";
            myPane.YAxis.Title.Text = "Unit";
            myPane.YAxis.Title.FontSpec.Size += 2;

            // Show the x axis grid
            myPane.XAxis.MajorGrid.IsVisible = true;

            myPane.XAxis.Scale.Min = 0;
            myPane.XAxis.Scale.Max = 5;

            // Make the Y axis scale red
            myPane.YAxis.Scale.FontSpec.FontColor = Color.White;
            myPane.YAxis.Title.FontSpec.FontColor = Color.White;
            // turn off the opposite tics so the Y tics don't show up on the Y2 axis
            myPane.YAxis.MajorTic.IsOpposite = false;
            myPane.YAxis.MinorTic.IsOpposite = false;
            // Don't display the Y zero line
            myPane.YAxis.MajorGrid.IsZeroLine = true;
            // Align the Y axis labels so they are flush to the axis
            myPane.YAxis.Scale.Align = AlignP.Inside;
            // Manually set the axis range
            //myPane.YAxis.Scale.Min = -1;
            //myPane.YAxis.Scale.Max = 1;

            // Fill the axis background with a gradient
            //myPane.Chart.Fill = new Fill(Color.White, Color.LightGray, 45.0f);

            // Sample at 50ms intervals
            ZedGraphTimer.Interval = 200;
            //timer1.Enabled = true;
            //timer1.Start();


            // Calculate the Axis Scale Ranges
            //zgc.AxisChange();

            tickStart = Environment.TickCount;
        }

        public void Deactivate()
        {
            if (MainV2.MONO)
            {
                hud1.Dock = DockStyle.None;
                hud1.Size = new Size(5, 5);
                hud1.Enabled = false;
                hud1.Visible = false;
            }
            //     hud1.Location = new Point(-1000,-1000);

            Settings.Instance["maplast_lat"] = gMapControl1.Position.Lat.ToString();
            Settings.Instance["maplast_lng"] = gMapControl1.Position.Lng.ToString();
            Settings.Instance["maplast_zoom"] = gMapControl1.Zoom.ToString();

            ZedGraphTimer.Stop();
        }

        public void LoadLogFile(string file)
        {
            if (file != "")
            {
                try
                {
                    tlogdir = Path.GetDirectoryName(file);

                    BUT_clear_track_Click(null, null);

                    MainV2.comPort.logreadmode = true;
                    MainV2.comPort.logplaybackfile = new BinaryReader(File.OpenRead(file));
                    MainV2.comPort.lastlogread = DateTime.MinValue;

                    LBL_logfn.Text = Path.GetFileName(file);

                    log.Info("Open logfile " + file);

                    // the GCS that recorded the log may have another sysid than ours, and if its heartbeat comes
                    // first it becomes the current MAV; getHeartBeat skips GCS heartbeats, so take the vehicle from it
                    var hb = MainV2.comPort.getHeartBeat();
                    if (hb.Length > 5)
                    {
                        MainV2.comPort.sysidcurrent = hb.sysid;
                        MainV2.comPort.compidcurrent = hb.compid;
                    }

                    tracklog.Value = 0;
                    tracklog.Minimum = 0;
                    tracklog.Maximum = 100;

                    _tlogOpen = file;
                    _logsPanel?.Telemetry.ShowLoaded(file);
                }
                catch
                {
                    CustomMessageBox.Show(Strings.PleaseLoadValidFile, Strings.ERROR);
                }
            }
        }

        private void updateDisplayTabControlActions()
        {
            TabListDisplay.Clear();

            TabListDisplay.Add(tabQuick.Name, MainV2.DisplayConfiguration.displayQuickTab);

            TabListDisplay.Add(tabPagePreFlight.Name, MainV2.DisplayConfiguration.displayPreFlightTab);

            TabListDisplay.Add(tabActions.Name, MainV2.DisplayConfiguration.displayAdvActionsTab);

            TabListDisplay.Add(tabActionsSimple.Name, MainV2.DisplayConfiguration.displaySimpleActionsTab);

            TabListDisplay.Add(tabGauges.Name, MainV2.DisplayConfiguration.displayGaugesTab);

            TabListDisplay.Add(tabStatus.Name, MainV2.DisplayConfiguration.displayStatusTab);

            TabListDisplay.Add(tabScripts.Name, MainV2.DisplayConfiguration.displayScriptsTab);

            TabListDisplay.Add(tabTLogs.Name, MainV2.DisplayConfiguration.displayTelemetryTab);

            TabListDisplay.Add(tabPagemessages.Name, MainV2.DisplayConfiguration.displayMessagesTab);

            TabListDisplay.Add(tabTransponder.Name, MainV2.DisplayConfiguration.displayTransponderTab);

            TabListDisplay.Add(tabParams.Name, MainV2.DisplayConfiguration.displayParamsTab);

            TabListDisplay.Add(tabVideo.Name, MainV2.DisplayConfiguration.displayVideoTab);

            TabListDisplay.Add(tabTuning.Name, MainV2.DisplayConfiguration.displayTuningTab);

            TabListDisplay.Add(tabInspector.Name, MainV2.DisplayConfiguration.displayInspectorTab);

            TabListDisplay.Add(tabSwarm.Name, MainV2.DisplayConfiguration.displaySwarmTab);
        }

        // whether a tab is shown at all, as the display configuration has it
        private bool Displayed(TabPage tabPage)
        {
            return !TabListDisplay.ContainsKey(tabPage.Name) || TabListDisplay[tabPage.Name];
        }

        /// <summary>
        /// The tabs on each side as kept (TabArrangement), the open one under the map as it was left. They are put back
        /// only when that differs from what they show, so what's open stays open as the screen comes back.
        /// </summary>
        private void ArrangeTabs()
        {
            if (TabListOriginal == null || TabListOriginal.Count == 0)
                return;

            // the tabs that can show, in the screen's order
            var byName = new Dictionary<string, TabPage>();
            var names = new List<string>();
            foreach (var page in TabListOriginal.Where(Displayed))
            {
                if (string.IsNullOrEmpty(page.Name) || byName.ContainsKey(page.Name))
                    continue;
                byName[page.Name] = page;
                names.Add(page.Name);
            }

            var sides = TabArrangement.Arrange(names, HudTabDefaults, MapTabDefaults, RemovedTabDefaults,
                Settings.Instance[SettingsKeyHudTabs], Settings.Instance[SettingsKeyMapTabs],
                Settings.Instance[SettingsKeyRemovedTabs]);

            bool same = _themedTabStrip.TabPages.Select(a => a.Name).SequenceEqual(sides.Hud) &&
                        _mapTabStrip.TabPages.Select(a => a.Name).SequenceEqual(sides.Map);
            if (!same)
            {
                var open = _themedTabStrip.SelectedTab;
                _arrangingTabs = true;
                try
                {
                    _themedTabStrip.Clear();
                    _mapTabStrip.Clear();
                    foreach (var name in sides.Hud)
                        _themedTabStrip.AddTab(byName[name]);
                    foreach (var name in sides.Map)
                        _mapTabStrip.AddTab(byName[name]);

                    if (open != null && _themedTabStrip.HasTab(open))
                        _themedTabStrip.SelectTabByTabPage(open);
                    OpenSavedMapTab();
                }
                finally
                {
                    _arrangingTabs = false;
                }
            }

            UpdateAddButtons();
            UpdateSplitContainerLayout();
            tabControl1_SelectedIndexChanged(this, EventArgs.Empty);
        }

        public void updateDisplayView()
        {
            updateDisplayTabControlActions();

            ArrangeTabs();

            _themedTabStrip.ApplyTheme();
            _mapTabStrip.ApplyTheme();
        }

        // the tabs the display configuration shows that are on neither side, in the screen's order
        private List<TabPage> RemovedTabs()
        {
            return TabListOriginal
                .Where(a => Displayed(a) && !_themedTabStrip.HasTab(a) && !_mapTabStrip.HasTab(a))
                .ToList();
        }

        // the + on both strips while there are tabs to add back
        private void UpdateAddButtons()
        {
            bool removed = RemovedTabs().Count > 0;
            _themedTabStrip.Header.ShowAdd = removed;
            _mapTabStrip.Header.ShowAdd = removed;
        }

        private ContextMenuStrip _tabMenu;

        // a tab's right-click menu: Remove, which takes it off its side (the + adds it back)
        private void ShowTabMenu(Controls.ThemedTabStrip strip, TabPage page, Point at)
        {
            if (page == null)
                return;

            _tabMenu?.Dispose();
            _tabMenu = new ContextMenuStrip();
            _tabMenu.Items.Add(new ToolStripMenuItem("Remove", null, (s, e) =>
            {
                strip.RemoveTab(page);
                SaveTabs();
            }));
            ThemeManager.ApplyThemeTo(_tabMenu);
            _tabMenu.Show(strip.Header, at);
        }

        // the right-click menu off the tabs: Reset Tabs, both sides as at a first launch, and that tabs drag between them
        private void ShowStripMenu(Controls.ThemedTabStrip strip, Point at)
        {
            _tabMenu?.Dispose();
            _tabMenu = new ContextMenuStrip();
            _tabMenu.Items.Add(new ToolStripMenuItem("Reset Tabs", null, (s, e) => ResetTabs()));
            _tabMenu.Items.Add(new ToolStripSeparator());
            _tabMenu.Items.Add(ThemedMenuRenderer.Hint("Drag a tab to move it between the left and right strips"));
            ThemeManager.ApplyThemeTo(_tabMenu);
            _tabMenu.Show(strip.Header, at);
        }

        /// <summary>
        /// Both sides' tabs as at a first launch: what was kept of them forgotten, each side its defaults, the first tab
        /// under the HUD open and the 3D map under the map. They are kept again as they are then (plugins read the old
        /// list SaveTabs writes).
        /// </summary>
        private void ResetTabs()
        {
            foreach (var key in new[] {SettingsKeyHudTabs, SettingsKeyMapTabs, SettingsKeyRemovedTabs, SettingsKeyMapTabOpen})
                Settings.Instance.Remove(key);

            ArrangeTabs();
            if (_themedTabStrip.TabCount > 0)
                _themedTabStrip.SelectedIndex = 0;
            OpenSavedMapTab();
            SaveTabs();
        }

        // the + menu: the tabs removed, each added at the end of this side and opened
        private void FillAddMenu(Controls.ThemedTabStrip strip, ToolStripItemCollection items)
        {
            foreach (var page in RemovedTabs())
            {
                var tab = page;
                items.Add(new ToolStripMenuItem(string.IsNullOrEmpty(tab.Text) ? tab.Name : tab.Text, null, (s, e) =>
                {
                    strip.InsertTab(strip.TabCount, tab, true);
                    SaveTabs();
                }));
            }
        }

        /// <summary>
        /// Opens a tab where it is, or adds it back at the end of the tabs under the HUD if it was removed; false if the
        /// display configuration doesn't show it.
        /// </summary>
        public bool ShowTabPage(TabPage page)
        {
            if (_themedTabStrip.HasTab(page))
                _themedTabStrip.SelectTabByTabPage(page);
            else if (_mapTabStrip.HasTab(page))
                _mapTabStrip.SelectTabByTabPage(page);
            else if (Displayed(page))
            {
                _themedTabStrip.InsertTab(_themedTabStrip.TabCount, page, true);
                SaveTabs();
            }
            else
                return false;

            return true;
        }

        // whether a tab's page is showing, under the HUD or under the map
        private bool IsShowing(TabPage page)
        {
            return page != null && (_themedTabStrip?.SelectedTab == page || _mapTabStrip?.SelectedTab == page);
        }

        internal void BUT_run_script_Click(object sender, EventArgs e)
        {
            if (File.Exists(selectedscript))
            {
                scriptthread = new Thread(run_selected_script)
                {
                    IsBackground = true,
                    Name = "Script Thread (new)"
                };
                labelScriptStatus.Text = "Script Status: Running";

                script = null;
                outputwindowstarted = false;
                scriptstarted.WaitOne();

                scriptthread.Start();
                scriptrunning = true;
                BUT_run_script.Enabled = false;
                BUT_select_script.Enabled = false;
                BUT_abort_script.Visible = true;
                BUT_edit_selected.Enabled = false;
                scriptChecker.Enabled = true;
                checkBoxRedirectOutput.Enabled = false;

                scriptstarted.WaitOne();
                scriptstarted.Release();

                scriptChecker_Tick(null, null);

                MissionPlanner.Utilities.Tracking.AddPage(
                    System.Reflection.MethodBase.GetCurrentMethod().DeclaringType.ToString(),
                    System.Reflection.MethodBase.GetCurrentMethod().Name);
            }
            else
            {
                CustomMessageBox.Show("Please select a valid script", "Bad Script");
            }
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);

            MainV2.comPort.logreadmode = false;
            try
            {
                // the split ratios are kept as the user leaves each bar (SaveSplitRatios), not here, where the screen
                // has already been taken apart
                Dispose3DMap();
            }
            catch
            {
            }

            if (polygons != null)
                polygons.Dispose();
            if (routes != null)
                routes.Dispose();
            if (route != null)
                route.Dispose();
            if (marker != null)
                marker.Dispose();
            if (aviwriter != null)
                aviwriter.Dispose();

            if (prop != null)
                prop.Stop();

            if (disposing && (components != null))
            {
                components.Dispose();
            }
        }

        protected override void OnInvalidated(InvalidateEventArgs e)
        {
            base.OnInvalidated(e);
            updateBindingSourceWork();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            // the shortcuts are the [KeyboardShortcut] methods below
            return KeyboardShortcuts.Handle(this, ref msg, keyData);
        }

        [KeyboardShortcut(Keys.Alt | Keys.F, "Swap the 3D map between FPV and the chase view")]
        internal bool ShortcutFpv()
        {
            if (map3DControl == null || !map3DControl.Visible)
                return false;

            map3DControl.ToggleFpvMode();
            return true;
        }

        [KeyboardShortcut(Keys.Alt | Keys.H, "Show or hide the HUD over the video (the Video tab's HUD Overlay)")]
        internal void ShortcutHudOverlay()
        {
            flightPlannerVideoOptions1.ToggleHudOverlay();
        }

        [KeyboardShortcut(Keys.Control | Keys.D1, "Open the tab at that place along the tabs (0 for the tenth)")]
        [KeyboardShortcut(Keys.Control | Keys.D2, "Open the tab at that place along the tabs (0 for the tenth)")]
        [KeyboardShortcut(Keys.Control | Keys.D3, "Open the tab at that place along the tabs (0 for the tenth)")]
        [KeyboardShortcut(Keys.Control | Keys.D4, "Open the tab at that place along the tabs (0 for the tenth)")]
        [KeyboardShortcut(Keys.Control | Keys.D5, "Open the tab at that place along the tabs (0 for the tenth)")]
        [KeyboardShortcut(Keys.Control | Keys.D6, "Open the tab at that place along the tabs (0 for the tenth)")]
        [KeyboardShortcut(Keys.Control | Keys.D7, "Open the tab at that place along the tabs (0 for the tenth)")]
        [KeyboardShortcut(Keys.Control | Keys.D8, "Open the tab at that place along the tabs (0 for the tenth)")]
        [KeyboardShortcut(Keys.Control | Keys.D9, "Open the tab at that place along the tabs (0 for the tenth)")]
        [KeyboardShortcut(Keys.Control | Keys.D0, "Open the tab at that place along the tabs (0 for the tenth)")]
        private void ShortcutTabAt(Keys keys)
        {
            int digit = (keys & Keys.KeyCode) - Keys.D0;
            _themedTabStrip.SelectedIndex = digit == 0 ? 9 : digit - 1;
        }

        [KeyboardShortcut(Keys.Space, "Play or pause the log being played back")]
        private bool ShortcutPlayLog()
        {
            if (MainV2.comPort.logplaybackfile == null || TelemetryLogs.PlaybackLocked)
                return false;

            BUT_playlog_Click(null, null);
            return true;
        }

        // the playback speed keys go on to the focused control too
        [KeyboardShortcut(Keys.Subtract, "Slow the log playback down")]
        private bool ShortcutPlaybackSlower()
        {
            SetPlaybackSpeed(LogPlayBackSpeed > 1 ? LogPlayBackSpeed - 1 : LogPlayBackSpeed / 2);

            updateLogPlayPosition();
            return false;
        }

        [KeyboardShortcut(Keys.Add, "Speed the log playback up")]
        private bool ShortcutPlaybackFaster()
        {
            SetPlaybackSpeed(LogPlayBackSpeed > 1 ? LogPlayBackSpeed + 1 : LogPlayBackSpeed * 2);

            updateLogPlayPosition();
            return false;
        }

        void addHudUserItem(ref HUD.Custom cust, string name)
        {
            setupPropertyInfo(ref cust.Item, name, MainV2.comPort.MAV.cs);

            hud1.CustomItems[name] = cust;

            hud1.Invalidate();
        }

        private void addMissionPhotoMarker(GMapMarker marker)
        {
            BeginInvoke((Action) delegate { photosoverlay.Markers.Add(marker); });
        }

        private void addMAVMarker(MAVState MAV)
        {
            this.BeginInvokeIfRequired(() =>
            {
                var marker = Common.getMAVMarker(MAV, routes);

                if (marker == null || marker.Position.Lat == 0 && marker.Position.Lng == 0)
                    return;

                addMissionRouteMarker(marker);
            });
        }

        /// <summary>
        /// Adds a vehicle that has a position (a GPS fix or a position estimate, Map3D.HasPosition) to the 3D map's set,
        /// on the 3D map's ground at home plus its height above home. So it sits on the terrain at home, flies at the
        /// height above home it reports over any ground, and meets the mission's waypoints, whose relative altitudes
        /// count from there too. Without home, on the ground under it.
        /// </summary>
        private static bool Add3DMapVehicle(List<Map3D.VehicleFeed> vehicles, MAVState MAV)
        {
            var cs = MAV.cs;
            if (cs.lat == 0 || cs.lng == 0 || !Map3D.HasPosition(MAV))
                return false;

            var home = cs.HomeLocation;
            var ground = home != null && (home.Lat != 0 || home.Lng != 0)
                ? srtm.getAltitude(home.Lat, home.Lng)
                : null;
            if (ground == null || ground.currenttype == srtm.tiletype.invalid)
                ground = srtm.getAltitude(cs.lat, cs.lng);

            vehicles.Add(new Map3D.VehicleFeed(MAV,
                new PointLatLngAlt(cs.lat, cs.lng, ground.alt + cs.alt / CurrentState.multiplieralt, "here"),
                new Vector3(cs.roll, cs.pitch, cs.yaw), new Vector3(cs.vx, cs.vy, cs.vz)));
            return true;
        }

        private void addMissionRouteMarker(GMapMarker marker)
        {
            if (marker == null) return;

            this.BeginInvokeIfRequired((Action) delegate
            {
                routes.Markers.InsertSorted(marker, Comparer<GMapMarker>.Create((a, b) =>
                {
                    var bvalue = 0;
                    if (b is GMapMarkerBoat)
                        bvalue = 0;
                    else if (b is GMapMarkerRover)
                        bvalue = 1;
                    else if (b is GMapMarkerPlane)
                        bvalue = 2;
                    else if (b is GMapMarkerQuad)
                        bvalue = 3;

                    if (a is GMapMarkerBoat)
                        return 0.CompareTo(bvalue);
                    else if (a is GMapMarkerRover)
                        return 1.CompareTo(bvalue);
                    else if (a is GMapMarkerPlane)
                        return 2.CompareTo(bvalue);
                    else if (a is GMapMarkerQuad)
                        return 3.CompareTo(bvalue);

                    return a.GetType().Name.CompareTo(b.GetType().Name);
                }));
            });
        }

        private void BUT_abort_script_Click(object sender, EventArgs e)
        {
            if (scriptthread == null || !scriptthread.IsAlive)
            {
                scriptrunning = false;
                return;
            }

            try
            {
                scriptthread.Abort();
            }
            catch (ThreadStateException)
            {
                // ignore if thread is not in a state that can be aborted
            }

            scriptrunning = false;
        }

        private void BUT_abortland_Click(object sender, EventArgs e)
        {
            if (!MainV2.comPort.BaseStream.IsOpen)
                return;

            try
            {
                MainV2.comPort.doAbortLand();
            }
            catch
            {
                CustomMessageBox.Show(Strings.CommandFailed, Strings.ERROR);
            }
        }

        private void BUT_ARM_Click(object sender, EventArgs e)
        {
            if (!MainV2.comPort.BaseStream.IsOpen)
                return;

            // arm the MAV
            try
            {
                var isitarmed = MainV2.comPort.MAV.cs.armed;
                var action = MainV2.comPort.MAV.cs.armed ? "Disarm" : "Arm";

                if (isitarmed)
                    if (CustomMessageBox.Show("Are you sure you want to " + action, action,
                            CustomMessageBox.MessageBoxButtons.YesNo) !=
                        CustomMessageBox.DialogResult.Yes)
                        return;
                // as the toolbar's button asks, until either is told not to again (ToolStripVehicleState)
                if (!isitarmed && Common.MessageShowAgain("Arm Vehicle", "Please confirm you'd like to ARM the vehicle.", true,
                        "ArmVehicleConfirmation") != DialogResult.OK)
                    return;
                StringBuilder sb = new StringBuilder();
                var sub = MainV2.comPort.SubscribeToPacketType(MAVLink.MAVLINK_MSG_ID.STATUSTEXT, message =>
                {
                    // the vehicle's text is shown in the dialog below, so it must not be able to add a link
                    sb.AppendLine(CustomMessageBox.NeutraliseLinkMarkup(
                        Encoding.ASCII.GetString(((MAVLink.mavlink_statustext_t) message.data).text)
                            .TrimEnd('\0')));
                    return true;
                }, MainV2.comPort.sysidcurrent, (byte)MainV2.comPort.compidcurrent);
                bool ans = MainV2.comPort.doARM(!isitarmed);
                MainV2.comPort.UnSubscribeToPacketType(sub);
                if (ans == false)
                {
                    if (CustomMessageBox.Show(
                            action + " failed.\n" + sb.ToString() + "\nForce " + action +
                            " can bypass safety checks,\nwhich can lead to the vehicle crashing\nand causing serious injuries.\n\nDo you wish to Force " +
                            action + "?", Strings.ERROR, CustomMessageBox.MessageBoxButtons.YesNo,
                            CustomMessageBox.MessageBoxIcon.Exclamation, "Force " + action, "Cancel") ==
                        CustomMessageBox.DialogResult.Yes)
                    {
                        ans = MainV2.comPort.doARM(!isitarmed, true);
                        if (ans == false)
                        {
                            CustomMessageBox.Show(Strings.ErrorRejectedByMAV, Strings.ERROR);
                        }
                    }
                }
            }
            catch
            {
                CustomMessageBox.Show(Strings.ErrorNoResponse, Strings.ERROR);
            }
        }

        private void but_bintolog_Click(object sender, EventArgs e)
        {
            using (OpenFileDialog ofd = new OpenFileDialog())
            {
                ofd.Filter = "Binary Log|*.bin;*.BIN";
                ofd.Multiselect = true;

                ofd.ShowDialog();

                foreach (string logfile in ofd.FileNames)
                {
                    string outfilename = Path.GetDirectoryName(logfile) + Path.DirectorySeparatorChar +
                                         Path.GetFileNameWithoutExtension(logfile) + ".log";

                    BinaryLog.ConvertBin(logfile, outfilename);
                }
            }
        }

        private void BUT_clear_track_Click(object sender, EventArgs e)
        {
            if (route != null)
                route.Points.Clear();

            foreach (var camstate in MainV2.comPort.MAVlist.GetSystem(MainV2.comPort.MAV.sysid))
                camstate.camerapoints?.Clear();
        }

        void but_Click(object sender, EventArgs e)
        {
            foreach (MainSwitcher.Screen sc in MainV2.View.screens)
            {
                if (sc.Name == "FlightPlanner")
                {
                    MapContentPanel.Controls.Remove(sc.Control);
                    MapContentPanel.Controls.Remove((Control) sender);
                    sc.Control.Visible = false;

                    if (sc.Control is IDeactivate)
                    {
                        ((IDeactivate) (sc.Control)).Deactivate();
                    }

                    break;
                }
            }

            foreach (Control ctl in MapContentPanel.Controls)
            {
                ctl.Visible = true;
            }
        }

        private void but_dflogtokml_Click(object sender, EventArgs e)
        {
            using (OpenFileDialog openFileDialog1 = new OpenFileDialog())
            {
                openFileDialog1.Filter = "Log Files|*.log;*.bin;*.BIN;*.LOG";
                openFileDialog1.FilterIndex = 2;
                openFileDialog1.RestoreDirectory = true;
                openFileDialog1.Multiselect = true;
                try
                {
                    openFileDialog1.InitialDirectory = tlogdir;
                }
                catch
                {
                } // incase dir doesnt exist

                if (openFileDialog1.ShowDialog() == DialogResult.OK)
                {
                    foreach (string logfile in openFileDialog1.FileNames)
                    {
                        LogOutput lo = new LogOutput();
                        try
                        {
                            StreamReader tr;

                            if (logfile.EndsWith(".bin", StringComparison.OrdinalIgnoreCase))
                            {
                                using (tr = new StreamReader(logfile))
                                {
                                    GC.Collect();
                                    DFLogBuffer temp = new DFLogBuffer(tr.BaseStream);

                                    uint a = 0;
                                    foreach (var line in temp)
                                    {
                                        lo.processLine(line);
                                        a++;

                                        if ((a % 100000) == 0)
                                            Console.WriteLine(a);
                                    }

                                    temp.Dispose();
                                }
                            }
                            else
                            {
                                using (tr = new StreamReader(logfile))
                                {
                                    while (!tr.EndOfStream)
                                    {
                                        lo.processLine(tr.ReadLine());
                                    }

                                    tr.Close();
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            CustomMessageBox.Show("Error processing file. Make sure the file is not in use.\n" + ex);
                        }

                        lo.writeKML(logfile + ".kml");
                    }
                }
            }
        }

        private void BUT_DFMavlink_Click(object sender, EventArgs e)
        {
            var form = new LogDownloadMavLink();

            form.Show();
        }

        private void BUT_edit_selected_Click(object sender, EventArgs e)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(selectedscript);
                psi.UseShellExecute = true;
                Process.Start(psi);
            }
            catch
            {
            }
        }

        private void BUT_Homealt_Click(object sender, EventArgs e)
        {
            if (MainV2.comPort.MAV.cs.altoffsethome != 0)
            {
                MainV2.comPort.MAV.cs.altoffsethome = 0;
            }
            else
            {
                MainV2.comPort.MAV.cs.altoffsethome =
                    (float) (-MainV2.comPort.MAV.cs.HomeAlt / CurrentState.multiplieralt);
            }
        }

        private void BUT_joystick_Click(object sender, EventArgs e)
        {
            JoystickSetup.Open();
        }


        private void BUT_SendMSG_Click(object sender, EventArgs e)
        {
            if (!MainV2.comPort.BaseStream.IsOpen)
                return;

            // Send a message
            try
            {
                string txt = "";
                if (DialogResult.Cancel == InputBox.Show("Enter Message", "Enter Message to be logged", ref txt))
                    return;
                MainV2.comPort.send_text(5, txt);
            }
            catch
            {
                CustomMessageBox.Show(Strings.ErrorNoResponse, Strings.ERROR);
            }
        }

        private string tlogdir = Settings.Instance.LogDir;

        private void BUT_loadtelem_Click(object sender, EventArgs e)
        {
            if (TelemetryLogs.PlaybackLocked)
                return;

            using (OpenFileDialog fd = new OpenFileDialog())
            {
                fd.AddExtension = true;
                fd.Filter = "Telemetry log (*.tlog)|*.tlog;*.tlog.*|Mavlink Log (*.mavlog)|*.mavlog";
                fd.InitialDirectory = tlogdir;
                fd.DefaultExt = ".tlog";
                // the log open stays open unless another is picked
                if (fd.ShowDialog() == DialogResult.OK && fd.FileName != "")
                    OpenTelemetryLog(fd.FileName);
            }
        }

        private void BUT_log2kml_Click(object sender, EventArgs e)
        {
            Form frm = new MavlinkLog();
            ThemeManager.ApplyThemeTo(frm);
            frm.Show();
        }

        private void BUT_loganalysis_Click(object sender, EventArgs e)
        {
            using (OpenFileDialog ofd = new OpenFileDialog())
            {
                ofd.Filter = "*.log;*.bin|*.log;*.bin;*.BIN;*.LOG";
                ofd.InitialDirectory = tlogdir;
                ofd.ShowDialog();

                if (ofd.FileName != "")
                {
                    string newlogfile = null;

                    if (ofd.FileName.EndsWith(".bin", StringComparison.OrdinalIgnoreCase))
                    {
                        newlogfile = Path.GetTempFileName() + ".log";

                        try
                        {
                            BinaryLog.ConvertBin(ofd.FileName, newlogfile);
                        }
                        catch (IOException ex)
                        {
                            CustomMessageBox.Show("File access issue: " + ex.Message, Strings.ERROR);
                            return;
                        }

                        ofd.FileName = newlogfile;
                    }

                    string xmlfile = LogAnalyzer.CheckLogFile(ofd.FileName);

                    GC.Collect();

                    if (File.Exists(xmlfile))
                    {
                        try
                        {
                            var out1 = LogAnalyzer.Results(xmlfile);

                            Controls.LogAnalyzer frm = new Controls.LogAnalyzer(out1);

                            ThemeManager.ApplyThemeTo(frm);

                            frm.Show();
                        }
                        catch (Exception ex)
                        {
                            CustomMessageBox.Show("Failed to load analyzer results\n" + ex.ToString());
                        }
                    }
                    else
                    {
                        CustomMessageBox.Show("Bad input file");
                    }

                    if (!String.IsNullOrEmpty(newlogfile))
                    {
                        try
                        {
                            File.Delete(newlogfile);
                        }
                        catch
                        {
                        }
                    }
                }
            }
        }

        // the folder View Log last opened a log from, kept between runs
        private const string ViewLogFolderSetting = "FlightData_ViewLogFolder";

        // View Log: pick a log, then the UAV Log Viewer website, in a window of its own, opens it. The picker opens in the
        // folder the last log came from (the log folder until there is one, or if that folder has gone)
        private void BUT_logbrowse_Click(object sender, EventArgs e)
        {
            using (OpenFileDialog ofd = new OpenFileDialog())
            {
                ofd.Title = "View Log";
                ofd.Filter = "Logs (*.bin, *.tlog)|*.bin;*.tlog|All files (*.*)|*.*";
                var last = Settings.Instance[ViewLogFolderSetting];
                ofd.InitialDirectory = !string.IsNullOrEmpty(last) && Directory.Exists(last) ? last : tlogdir;
                if (ofd.ShowDialog() == DialogResult.OK && ofd.FileName != "")
                {
                    Settings.Instance[ViewLogFolderSetting] = Path.GetDirectoryName(ofd.FileName);
                    LogViewerWindow.ShowLog(ofd.FileName);
                }
            }
        }

        // Review Log [Legacy]: the log browser View Log used to open
        private void ReviewLogLegacy()
        {
            Form logbrowse = new LogBrowse();
            ThemeManager.ApplyThemeTo(logbrowse);
            logbrowse.Show();
        }

        private void BUT_matlab_Click(object sender, EventArgs e)
        {
            MatLabForms.ProcessLog();
        }

        private void BUT_mountmode_Click(object sender, EventArgs e)
        {
            try
            {
                if (MainV2.comPort.MAV.param.ContainsKey("MNT_MODE"))
                {
                    MainV2.comPort.setParam(MainV2.comPort.sysidcurrent, (byte) MainV2.comPort.compidcurrent,
                        "MNT_MODE", (int) flightDataActions1.CMB_mountmode.SelectedValue);
                }
                else
                {
                    // copter 3.3 acks with an error, but is ok
                    MainV2.comPort.doCommand(MainV2.comPort.sysidcurrent, (byte) MainV2.comPort.compidcurrent,
                        MAVLink.MAV_CMD.DO_MOUNT_CONTROL, 0, 0, 0, 0, 0, 0,
                        (int) flightDataActions1.CMB_mountmode.SelectedValue);
                }
            }
            catch
            {
                CustomMessageBox.Show(Strings.ErrorNoResponse, Strings.ERROR);
            }
        }

        private void BUT_Reboot_Click(object sender, EventArgs e)
        {
            if (CustomMessageBox.Show("Are you sure you want to reboot the autopilot?", "Reboot", MessageBoxButtons.YesNo) == (int)DialogResult.Yes)
            {
                try
                {
                    MainV2.comPort.doReboot(false, true);
                }
                catch
                {
                    CustomMessageBox.Show(Strings.CommandFailed, Strings.ERROR);
                }
            }
        }

        private void BUT_quickauto_Click(object sender, EventArgs e)
        {
            try
            {
                ((Control) sender).Enabled = false;
                MainV2.comPort.setMode("Auto");
            }
            catch
            {
                CustomMessageBox.Show(Strings.CommandFailed, Strings.ERROR);
            }

            ((Control) sender).Enabled = true;
        }

        private void BUT_quickmanual_Click(object sender, EventArgs e)
        {
            try
            {
                ((Control) sender).Enabled = false;
                if (MainV2.comPort.MAV.cs.firmware == Firmwares.ArduPlane ||
                    MainV2.comPort.MAV.cs.firmware == Firmwares.Ateryx ||
                    MainV2.comPort.MAV.cs.firmware == Firmwares.ArduRover ||
                    MainV2.comPort.MAV.cs.firmware == Firmwares.ArduCopter2)
                    MainV2.comPort.setMode("Loiter");
            }
            catch
            {
                CustomMessageBox.Show(Strings.CommandFailed, Strings.ERROR);
            }

            ((Control) sender).Enabled = true;
        }

        private void BUT_quickrtl_Click(object sender, EventArgs e)
        {
            try
            {
                ((Control) sender).Enabled = false;
                MainV2.comPort.setMode("RTL");
            }
            catch
            {
                CustomMessageBox.Show(Strings.CommandFailed, Strings.ERROR);
            }

            ((Control) sender).Enabled = true;
        }

        private void BUT_RAWSensor_Click(object sender, EventArgs e)
        {
            Form temp = new RAW_Sensor();
            ThemeManager.ApplyThemeTo(temp);
            temp.Show();
        }

        private void BUT_resetGimbalPos_Click(object sender, EventArgs e)
        {
            flightDataActions1.TrackBarPitch.Value = 0;
            flightDataActions1.TrackBarRoll.Value = 0;
            flightDataActions1.TrackBarYaw.Value = 0;
            MainV2.comPort.setMountConfigure(MAVLink.MAV_MOUNT_MODE.MAVLINK_TARGETING, false, false, false);
            MainV2.comPort.setMountControl((float) flightDataActions1.TrackBarPitch.Value * 100.0f, (float) flightDataActions1.TrackBarRoll.Value * 100.0f,
                (float) flightDataActions1.TrackBarYaw.Value * 100.0f, false);
        }

        private void BUT_resumemis_Click(object sender, EventArgs e)
        {
            if (
                Common.MessageShowAgain("Resume Mission",
                    "Warning this will reprogram your mission, arm and issue a takeoff command (copter)") !=
                DialogResult.OK)
                return;

            try
            {
                if (MainV2.comPort.BaseStream.IsOpen)
                {
                    string lastwp = MainV2.comPort.MAV.cs.lastautowp.ToString();
                    if (lastwp == "-1")
                        lastwp = "1";

                    if (InputBox.Show("Resume at", "Resume mission at waypoint#", ref lastwp) == DialogResult.OK)
                    {
                        int timeout = 0;
                        int lastwpno = int.Parse(lastwp);

                        // scan and check wp's we are skipping
                        // get our target wp
                        var lastwpdata = MainV2.comPort.getWP((ushort) lastwpno);

                        // get all
                        List<Locationwp> cmds = new List<Locationwp>();

                        var wpcount = MainV2.comPort.getWPCount();

                        for (ushort a = 0; a < wpcount; a++)
                        {
                            var wpdata = MainV2.comPort.getWP(a);

                            if (a < lastwpno && a != 0) // allow home
                            {
                                if (wpdata.id != (ushort) MAVLink.MAV_CMD.TAKEOFF)
                                    if (wpdata.id < (ushort) MAVLink.MAV_CMD.LAST)
                                        continue;

                                if (wpdata.id > (ushort) MAVLink.MAV_CMD.DO_LAST)
                                    continue;
                            }

                            cmds.Add(wpdata);
                        }

                        ushort wpno = 0;
                        // upload from wp 0 to end
                        MainV2.comPort.setWPTotal((ushort) (cmds.Count));

                        // add our do commands
                        foreach (var loc in cmds)
                        {
                            MAVLink.MAV_MISSION_RESULT ans = MainV2.comPort.setWP(loc, wpno,
                                (MAVLink.MAV_FRAME) (loc.frame));
                            if (ans != MAVLink.MAV_MISSION_RESULT.MAV_MISSION_ACCEPTED)
                            {
                                CustomMessageBox.Show("Upload wps failed " +
                                                      Enum.Parse(typeof(MAVLink.MAV_CMD), loc.id.ToString()) + " " +
                                                      Enum.Parse(typeof(MAVLink.MAV_MISSION_RESULT), ans.ToString()));
                                return;
                            }

                            wpno++;
                        }

                        MainV2.comPort.setWPACK();

                        FlightPlanner.instance.BUT_read_Click(this, null);

                        // set index back to 1
                        MainV2.comPort.setWPCurrent(MainV2.comPort.MAV.sysid, MainV2.comPort.MAV.compid, 1);

                        if (MainV2.comPort.MAV.cs.firmware == Firmwares.ArduCopter2)
                        {
                            while (MainV2.comPort.MAV.cs.mode.ToLower() != "Guided".ToLower())
                            {
                                MainV2.comPort.setMode("GUIDED");
                                Thread.Sleep(1000);
                                Application.DoEvents();
                                timeout++;

                                if (timeout > 30)
                                {
                                    CustomMessageBox.Show(Strings.ErrorNoResponse, Strings.ERROR);
                                    return;
                                }
                            }

                            timeout = 0;
                            while (!MainV2.comPort.MAV.cs.armed)
                            {
                                MainV2.comPort.doARM(true);
                                Thread.Sleep(1000);
                                Application.DoEvents();
                                timeout++;

                                if (timeout > 30)
                                {
                                    CustomMessageBox.Show(Strings.ErrorNoResponse, Strings.ERROR);
                                    return;
                                }
                            }

                            timeout = 0;
                            while (MainV2.comPort.MAV.cs.alt < (lastwpdata.alt - 2))
                            {
                                if(!MainV2.comPort.doCommand(MainV2.comPort.sysidcurrent,
                                    (byte) MainV2.comPort.compidcurrent, MAVLink.MAV_CMD.TAKEOFF, 0, 0, 0, 0, 0, 0,
                                    lastwpdata.alt)) {
                                        CustomMessageBox.Show(Strings.CommandFailed, Strings.ERROR);
                                        return;
                                    }
                                Thread.Sleep(1000);
                                Application.DoEvents();
                                timeout++;

                                if (timeout > 40)
                                {
                                    CustomMessageBox.Show(Strings.ErrorNoResponse, Strings.ERROR);
                                    return;
                                }
                            }
                        }

                        timeout = 0;
                        while (MainV2.comPort.MAV.cs.mode.ToLower() != "AUTO".ToLower())
                        {
                            MainV2.comPort.setMode("AUTO");
                            Thread.Sleep(1000);
                            Application.DoEvents();
                            timeout++;

                            if (timeout > 30)
                            {
                                CustomMessageBox.Show(Strings.ErrorNoResponse, Strings.ERROR);
                                return;
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                CustomMessageBox.Show(Strings.CommandFailed + "\n" + ex.ToString(), Strings.ERROR);
            }
        }

        private void BUT_select_script_Click(object sender, EventArgs e)
        {
            if (openScriptDialog.ShowDialog() == DialogResult.OK)
            {
                selectedscript = openScriptDialog.FileName;
                BUT_run_script.Visible = BUT_edit_selected.Visible = true;
                labelSelectedScript.Text = "Selected Script: " + selectedscript;
            }
            else
            {
                selectedscript = "";
            }
        }

        private void BUT_setmode_Click(object sender, EventArgs e)
        {
            if (MainV2.comPort.MAV.cs.failsafe)
            {
                var confirmResult = Common.MessageShowAgain(
                    "Failsafe",
                    "You are in failsafe, are you sure you want to change mode?",
                    true,
                    "FailsafeModeChangeConfirmation");

                if (confirmResult != DialogResult.OK)
                {
                    return;
                }
            }

            MainV2.comPort.setMode(flightDataActions1.CMB_modes.Text);
        }

        private void BUT_setwp_Click(object sender, EventArgs e)
        {
            try
            {
                ((Control) sender).Enabled = false;
                MainV2.comPort.setWPCurrent(MainV2.comPort.MAV.sysid, MainV2.comPort.MAV.compid,
                    (ushort) flightDataActions1.CMB_setwp.SelectedIndex); // set nav to
            }
            catch
            {
                CustomMessageBox.Show(Strings.CommandFailed, Strings.ERROR);
            }

            ((Control) sender).Enabled = true;
        }

        private void BUT_speed1_Click(object sender, EventArgs e)
        {
            if (sender is MyButton btn && double.TryParse(btn.Tag.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var speed))
            {
                SetPlaybackSpeed(speed);
            }
        }

        private void comboPlaybackSpeed_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (double.TryParse(comboPlaybackSpeed.SelectedItem?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var speed))
            {
                SetPlaybackSpeed(speed);
            }
        }

        private void SetPlaybackSpeed(double speed)
        {
            LogPlayBackSpeed = speed;
            if (comboPlaybackSpeed != null)
            {
                var formatted = speed.ToString(CultureInfo.InvariantCulture);
                int idx = comboPlaybackSpeed.Items.IndexOf(formatted);
                // a speed the + and - keys reach between the choices goes in among them, so the box shows it
                if (idx < 0)
                {
                    idx = 0;
                    while (idx < comboPlaybackSpeed.Items.Count &&
                           double.TryParse(comboPlaybackSpeed.Items[idx].ToString(), NumberStyles.Float,
                               CultureInfo.InvariantCulture, out var choice) && choice < speed)
                        idx++;
                    comboPlaybackSpeed.Items.Insert(idx, formatted);
                }

                if (comboPlaybackSpeed.SelectedIndex != idx)
                    comboPlaybackSpeed.SelectedIndex = idx;
            }
            UpdatePlaybackSpeedLabel();
        }

        private void UpdatePlaybackSpeedLabel()
        {
            lbl_playbackspeed.Text = "x " + LogPlayBackSpeed.ToString(CultureInfo.InvariantCulture);
        }

        private void BUTactiondo_Click(object sender, EventArgs e)
        {
            // Custom action handling. Only actions registered by a plugin are in the
            // dictionary, so an indexer lookup would throw for every built in action.
            if (CustomActions.TryGetValue(flightDataActions1.CMB_action.Text, out var customAction) && customAction != null)
            {
                try
                {
                    customAction.Invoke(flightDataActions1.CMB_action.Text);
                }
                catch (Exception ex)
                {
                    CustomMessageBox.Show(Strings.CommandFailed + "\n" + ex.ToString(), Strings.ERROR);
                }
                return;
            }

            if (flightDataActions1.CMB_action.Text == actions.Format_SD_Card.ToString())
            {
                 try
                {
                    //p1 and p2 must be 1 to initate SD card format
                    MainV2.comPort.doCommandInt(MainV2.comPort.MAV.sysid, MainV2.comPort.MAV.compid, MAVLink.MAV_CMD.STORAGE_FORMAT, 1, 1, 0, 0, 0, 0, 0);
                    return;
                }
                catch
                {
                    CustomMessageBox.Show(Strings.CommandFailed, Strings.ERROR);
                    return;
                }
            }


            try
            {
                if (flightDataActions1.CMB_action.Text == actions.Trigger_Camera.ToString())
                {
                    MainV2.comPort.setDigicamControl(true);
                    return;
                }
            }
            catch
            {
                CustomMessageBox.Show(Strings.CommandFailed, Strings.ERROR);
                return;
            }

            if (flightDataActions1.CMB_action.Text == actions.Scripting_cmd_stop_and_restart.ToString())
            {
                try
                {
                    MainV2.comPort.doCommandInt(MainV2.comPort.MAV.sysid, MainV2.comPort.MAV.compid, MAVLink.MAV_CMD.SCRIPTING, (int)MAVLink.SCRIPTING_CMD.STOP_AND_RESTART, 0, 0, 0, 0, 0, 0);
                    return;
                }
                catch
                {
                    CustomMessageBox.Show(Strings.CommandFailed, Strings.ERROR);
                    return;
                }
            }

            if (flightDataActions1.CMB_action.Text == actions.Scripting_cmd_stop.ToString())
            {
                try
                {
                    MainV2.comPort.doCommandInt(MainV2.comPort.MAV.sysid, MainV2.comPort.MAV.compid, MAVLink.MAV_CMD.SCRIPTING, (int)MAVLink.SCRIPTING_CMD.STOP, 0, 0, 0, 0, 0, 0);
                    return;
                }
                catch
                {
                    CustomMessageBox.Show(Strings.CommandFailed, Strings.ERROR);
                    return;
                }
            }

            if (flightDataActions1.CMB_action.Text == actions.System_Time.ToString())
            {
                var now = DateTime.UtcNow;
                var epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
                ulong time_unix_us = Convert.ToUInt64((now - epoch).TotalMilliseconds * 1000);
                try
                {
                    MainV2.comPort.sendPacket(
                        new MAVLink.mavlink_system_time_t() {time_unix_usec = time_unix_us, time_boot_ms = 0},
                        MainV2.comPort.sysidcurrent, MainV2.comPort.compidcurrent);
                }
                catch
                {
                    CustomMessageBox.Show(Strings.CommandFailed, Strings.ERROR);
                }

                return;
            }

            if (
                CustomMessageBox.Show("Are you sure you want to do " + flightDataActions1.CMB_action.Text.Replace('_', ' ') + "?", "Action",
                    MessageBoxButtons.YesNo) == (int) DialogResult.Yes)
            {
                try
                {
                    ((Control) sender).Enabled = false;

                    int param1 = 0;
                    int param2 = 0;
                    int param3 = 0;

                    // request gyro
                    if (flightDataActions1.CMB_action.Text == actions.Preflight_Calibration.ToString())
                    {
                        if (MainV2.comPort.MAV.cs.firmware == Firmwares.ArduCopter2)
                            param1 = 1; // gyro
                        param3 = 1; // baro / airspeed
                    }

                    if (flightDataActions1.CMB_action.Text == actions.Terminate_Flight.ToString())
                    {
                        MainV2.comPort.doCommand(MainV2.comPort.MAV.sysid, MainV2.comPort.MAV.compid, MAVLink.MAV_CMD.DO_FLIGHTTERMINATION, 1.0f, 0, 0, 0, 0, 0, 0);
                        ((Control)sender).Enabled = true;
                        return;
                    }

                    if (flightDataActions1.CMB_action.Text == actions.Parachute_Release.ToString())
                    {
                        if (!MainV2.comPort.doCommand(MAVLink.MAV_CMD.DO_PARACHUTE,
                                (float) MAVLink.PARACHUTE_ACTION.PARACHUTE_RELEASE, 0, 0, 0, 0, 0, 0))
                        {
                            CustomMessageBox.Show(Strings.CommandFailed + " " + MAVLink.MAV_CMD.DO_PARACHUTE, Strings.ERROR);
                        }
                        ((Control) sender).Enabled = true;
                        return;
                    }

                    if (flightDataActions1.CMB_action.Text == actions.Preflight_Reboot_Shutdown.ToString())
                    {
                        MainV2.comPort.doReboot();
                        ((Control) sender).Enabled = true;
                        return;
                    }
                    if (flightDataActions1.CMB_action.Text == actions.Reboot_Mass_Storage.ToString())
                    {
                        const float rebootToMassStorage = 5f; // ArduPilot REBOOT_TO_MASS_STORAGE action
                        MainV2.comPort.doCommand(MainV2.comPort.MAV.sysid, MainV2.comPort.MAV.compid,
                            MAVLink.MAV_CMD.PREFLIGHT_REBOOT_SHUTDOWN, rebootToMassStorage, 0, 0, 0, 0, 0, 0);
                        ((Control) sender).Enabled = true;
                        return;
                    }
                    if (flightDataActions1.CMB_action.Text == actions.HighLatency_Enable.ToString())
                    {
                        MainV2.comPort.doHighLatency(true);
                        ((Control)sender).Enabled = true;
                        return;
                    }
                    if (flightDataActions1.CMB_action.Text == actions.HighLatency_Disable.ToString())
                    {
                        MainV2.comPort.doHighLatency(false);
                        ((Control)sender).Enabled = true;
                        return;
                    }
                    if (flightDataActions1.CMB_action.Text == actions.Toggle_Safety_Switch.ToString())
                    {
                        var target_system = MainV2.comPort.sysidcurrent;
                        if (target_system == 0) {
                            log.Info("Not toggling safety on sysid 0");
                            return;
                        }
                        var custom_mode = (MainV2.comPort.MAV.cs.sensors_enabled.motor_control && MainV2.comPort.MAV.cs.sensors_enabled.seen) ? 1u : 0u;
                        var mode = new MAVLink.mavlink_set_mode_t() { custom_mode = custom_mode, target_system = (byte)(target_system )};
                        MainV2.comPort.setMode(mode, MAVLink.MAV_MODE_FLAG.SAFETY_ARMED);
                        ((Control)sender).Enabled = true;
                        return;
                    }
                    if (flightDataActions1.CMB_action.Text == actions.Engine_Start.ToString())
                    {
                        MainV2.comPort.doEngineControl(MainV2.comPort.sysidcurrent, (byte)MainV2.comPort.compidcurrent, true);
                        ((Control)sender).Enabled = true;
                        return;
                    }
                    if (flightDataActions1.CMB_action.Text == actions.Engine_Stop.ToString())
                    {
                        MainV2.comPort.doEngineControl(MainV2.comPort.sysidcurrent, (byte)MainV2.comPort.compidcurrent, false);
                        ((Control)sender).Enabled = true;
                        return;
                    }

                    if (flightDataActions1.CMB_action.Text == actions.Battery_Reset.ToString())
                    {
                        param1 = 0xff; // batt 1
                        param2 = 100; // 100%
                        param3 = 0;
                    }

                    MAVLink.MAV_CMD cmd;
                    try
                    {
                        cmd = (MAVLink.MAV_CMD) Enum.Parse(typeof(MAVLink.MAV_CMD), flightDataActions1.CMB_action.Text.ToUpper(CultureInfo.InvariantCulture));
                    }
                    catch (ArgumentException ex)
                    {
                        cmd = (MAVLink.MAV_CMD) Enum.Parse(typeof(MAVLink.MAV_CMD),
                            "DO_START_" + flightDataActions1.CMB_action.Text.ToUpper(CultureInfo.InvariantCulture));
                    }

                    if (MainV2.comPort.doCommand(cmd, param1, param2, param3, 0, 0, 0, 0))
                    {

                    }
                    else
                    {
                        CustomMessageBox.Show(Strings.CommandFailed + " " + cmd, Strings.ERROR);
                    }
                }
                catch
                {
                    CustomMessageBox.Show(Strings.CommandFailed, Strings.ERROR);
                }

                ((Control) sender).Enabled = true;
            }
        }

        private void BUTrestartmission_Click(object sender, EventArgs e)
        {
            try
            {
                ((Control) sender).Enabled = false;

                MainV2.comPort.setWPCurrent(MainV2.comPort.MAV.sysid, MainV2.comPort.MAV.compid, 0); // set nav to
            }
            catch
            {
                CustomMessageBox.Show(Strings.CommandFailed, Strings.ERROR);
            }

            ((Control) sender).Enabled = true;
        }

        public void cam_camimage(Image camimage)
        {
            hud1.bgimage = camimage;
        }

        /// <summary>Whether the 3D map's tab is showing, under the HUD or under the map.</summary>
        public bool Is3DMapEnabled => _map3DShowing;

        // Force-hide the 3D map (used during app shutdown to ensure GL resources are released cleanly); its tab stays
        // open, to show it again at the next launch
        public void ForceHide3DMap()
        {
            try
            {
                Toggle3DMap(false);
            }
            catch
            {
            }
        }

        public void Toggle3DMap(bool enable)
        {
            if (enable)
            {
                if (map3DControl == null || map3DControl.IsDisposed)
                {
                    Create3DMap();
                    return;
                }

                if (map3DHost != null)
                    map3DHost.Visible = true;

                // Kept from the last time it was shown (Hide3DMap), GL context and all.
                if (map3DHost != null && !map3DHost.Controls.Contains(map3DControl))
                {
                    map3DHost.Controls.Clear();
                    map3DHost.Controls.Add(map3DControl);
                }

                map3DControl.Resume();
            }
            else
            {
                Hide3DMap();
            }
        }

        /// <summary>
        /// Hides the 3D map without disposing it: it stops drawing and loading, and frees its terrain after a minute, but
        /// keeps its GL context, which took the driver about 1.5 s on the UI thread to create every time the map was shown.
        /// </summary>
        public void Hide3DMap()
        {
            if (map3DControl != null && !map3DControl.IsDisposed)
                map3DControl.Suspend();
            if (map3DHost != null)
                map3DHost.Visible = false;
        }

        private void Create3DMap()
        {
            Dispose3DMap();
            map3DControl = new Map3D();
            map3DControl.Dock = DockStyle.Fill;
            ThemeManager.ApplyThemeTo(map3DControl);

            // Initialize with current 2D map position so tiles load immediately
            if (gMapControl1 != null && gMapControl1.Position.Lat != 0 && gMapControl1.Position.Lng != 0)
            {
                var pos = gMapControl1.Position;
                // Non-blocking: showing the map must not wait on a 26 MB elevation cell load.
                double terrainAlt;
                srtm.TryGetLoadedAltitude(pos.Lat, pos.Lng, out terrainAlt);
                map3DControl.LocationCenter = new PointLatLngAlt(pos.Lat, pos.Lng, terrainAlt + 100, "init");
            }

            if (map3DHost != null)
            {
                map3DHost.Controls.Clear();
                map3DHost.Controls.Add(map3DControl);
                map3DHost.Visible = true;
            }
        }

        public void Dispose3DMap()
        {
            if (map3DControl != null)
            {
                map3DHost?.Controls.Remove(map3DControl);
                try { map3DControl.Dispose(); } catch { }
                map3DControl = null;
            }

            Map3D.instance = null;
        }

        // the pane under the map open while one of the tabs under it is
        private void UpdateSplitContainerLayout()
        {
            splitContainer1.Panel1Collapsed = false;
            splitContainer1.Panel2Collapsed = _mapTabStrip == null || _mapTabStrip.SelectedTab == null;

            // the designer's tuning graph stays hidden: Live Data is _liveData
            ZedGraphTimer.Enabled = false;
            ZedGraphTimer.Stop();
            zg1.Visible = false;

            splitContainer1_Panel2_Resize(null, null);
        }

        private void CheckAndBindPreFlightData()
        {
            //this.Invoke((Action) delegate { preFlightChecklist1.BindData(); });
        }

        /// <summary>
        /// Starts or stops following the vehicle (the map's Follow button). <paramref name="save"/> keeps it for the next
        /// launch, under the key the Auto Pan checkbox had: the button saves, a drag on the map doesn't.
        /// </summary>
        private void SetFollow(bool follow, bool save)
        {
            _follow = follow;
            _autoPanTimer.Enabled = follow;
            if (save)
                Settings.Instance["CHK_autopan"] = follow.ToString();
            ((Control) gMapControl1).Invalidate();
        }

        // the vehicle's position, its altitude the height above home, or null before a fix
        private PointLatLngAlt VehiclePosition()
        {
            var cs = MainV2.comPort?.MAV?.cs;
            if (cs == null || (cs.lat == 0 && cs.lng == 0))
                return null;
            return new PointLatLngAlt(cs.lat, cs.lng, cs.alt);
        }

        // the position in the map's bottom-left corner (DataMapOverlay): the coordinate system, the position in it, the
        // height
        private (string Tag, string Text, string Note) PositionReadout()
        {
            var system = Map2DSettings.CoordinateSystem;
            var at = VehiclePosition();
            if (at == null)
                return (system, null, "No position");

            return (system, Coords.Text(at.Lat, at.Lng, system) ?? "-",
                "Alt " + at.Alt.ToString("0.0", CultureInfo.CurrentCulture) + " " + CurrentState.AltUnit);
        }

        // the readout's coordinates, in its coordinate system (GEO as "lat, lng"), or null before a fix
        private string LocationText()
        {
            var at = VehiclePosition();
            if (at == null)
                return null;

            var system = Map2DSettings.CoordinateSystem;
            return system == Coords.CoordsSystems.GEO.ToString()
                ? at.Lat.ToString("0.0000000", CultureInfo.InvariantCulture) + ", " +
                  at.Lng.ToString("0.0000000", CultureInfo.InvariantCulture)
                : Coords.Text(at.Lat, at.Lng, system);
        }

        // the whole readout as it reads, single-spaced ("GEO 37.4219983 -122.0840001 Alt 12.3 m"), or null before a fix
        private string ReadoutText()
        {
            if (VehiclePosition() == null)
                return null;

            var readout = PositionReadout();
            var text = string.Join(" ", new[] {readout.Tag, readout.Text, readout.Note});
            return string.Join(" ", text.Split((char[]) null, StringSplitOptions.RemoveEmptyEntries));
        }

        private ContextMenuStrip _positionMenu;
        private ToolStripMenuItem _copyLocation, _copyAll;

        // the readout's right-click menu: Copy Location (the coordinates) and Copy All (the whole line)
        private void ShowPositionMenu()
        {
            if (_positionMenu == null)
            {
                _positionMenu = new ContextMenuStrip();
                _copyLocation = new ToolStripMenuItem("Copy Location", null, (s, e) => CopyText(LocationText()));
                _copyAll = new ToolStripMenuItem("Copy All", null, (s, e) => CopyText(ReadoutText()));
                _positionMenu.Items.Add(_copyLocation);
                _positionMenu.Items.Add(_copyAll);
                ThemeManager.ApplyThemeTo(_positionMenu);
            }

            // nothing to copy before a fix
            bool fix = VehiclePosition() != null;
            _copyLocation.Enabled = fix;
            _copyAll.Enabled = fix;
            _positionMenu.Show(MousePosition);
        }

        private void CopyText(string text)
        {
            if (string.IsNullOrEmpty(text))
                return;

            try
            {
                Clipboard.SetText(text);
            }
            catch (Exception ex)
            {
                // the clipboard can be held by another program
                log.Error(ex);
            }
        }

        /// <summary>
        /// Moves the drawn map by pixels in the map's unrotated space, as GMap's own drag does: the overlays are drawn
        /// shifted, not re-projected. Setting Position instead re-projects every overlay (fences, KML, no-fly zones)
        /// and repaints at once, which made dragging this map slow.
        /// </summary>
        private void OffsetMap(double x, double y)
        {
            _offsetCarryX += x;
            _offsetCarryY += y;
            double stepX = Math.Truncate(_offsetCarryX), stepY = Math.Truncate(_offsetCarryY);
            if (stepX == 0 && stepY == 0)
                return;

            _offsetCarryX -= stepX;
            _offsetCarryY -= stepY;
            gMapControl1.Pan(new GPoint((long)stepX, (long)stepY));
            // Control.Invalidate, not GMap's: GMap's goes through its invalidator, which repaints at most every 111 ms
            // (about 9 fps). Windows merges pending repaints, so this paints as often as painting allows.
            ((Control)gMapControl1).Invalidate();
        }

        /// <summary>
        /// Autopan: eases the map towards the vehicle each frame. The target is the last fix carried along at the
        /// vehicle's ground speed and course, so the map glides at the vehicle's pace instead of stepping at the
        /// telemetry rate; a vehicle far off screen is recentred at once.
        /// </summary>
        private void AutoPanTick(object sender, EventArgs e)
        {
            double dt = _autoPanClock.IsRunning ? _autoPanClock.Elapsed.TotalSeconds : 0;
            _autoPanClock.Restart();

            var cs = MainV2.comPort?.MAV?.cs;
            // the map holds the mouse capture while the user drags it, even once the pointer leaves the map
            if (cs == null || (cs.lat == 0 && cs.lng == 0) || !gMapControl1.Visible || gMapControl1.IsDragging ||
                gMapControl1.Capture)
                return;

            var fix = new PointLatLng(cs.lat, cs.lng);
            if (fix != _autoPanFix)
            {
                _autoPanFix = fix;
                _autoPanFixAge.Restart();
            }

            // carry the fix along for up to a second (the next fix normally arrives well before)
            double travelled = (cs.groundspeed / CurrentState.multiplierspeed) *
                               Math.Min(1.0, _autoPanFixAge.Elapsed.TotalSeconds);
            double course = cs.groundcourse * Math.PI / 180;
            var target = new PointLatLng(
                fix.Lat + travelled * Math.Cos(course) / 111320.0,
                fix.Lng + travelled * Math.Sin(course) / (111320.0 * Math.Max(0.01, Math.Cos(fix.Lat * Math.PI / 180))));

            // in the frame the map pans in, with the fractional zoom applied, so the vehicle lands on the centre
            var vehicle = gMapControl1.FromLatLngToMapLocal(target);
            double dx = gMapControl1.Core.Width / 2.0 - vehicle.X, dy = gMapControl1.Core.Height / 2.0 - vehicle.Y;

            if (Math.Abs(dx) > gMapControl1.Width || Math.Abs(dy) > gMapControl1.Height)
            {
                gMapControl1.Position = target;
                return;
            }

            // cover the same share of the gap per second whatever the frame rate (a quarter-second time constant)
            double share = 1 - Math.Exp(-Math.Min(dt, 0.1) / 0.25);

            // how far the view moves this frame
            double moveX = -dx * share, moveY = -dy * share;

            // Don't back the view up along the vehicle's course for the small steps new fixes make: one landing behind
            // the carried-along target would otherwise reverse the pan for a moment, so the view waits for the vehicle
            // to catch up. A vehicle well behind the centre (the map was dragged ahead of it) is panned back to as
            // usual. The map's local space is north-up whatever its rotation, so the course gives the direction.
            if (cs.groundspeed / CurrentState.multiplierspeed > 0.5)
            {
                double alongX = Math.Sin(course), alongY = -Math.Cos(course);
                double behind = dx * alongX + dy * alongY;
                double jitter = Math.Max(15, Math.Min(gMapControl1.Width, gMapControl1.Height) / 2.0 * 0.1);
                double along = moveX * alongX + moveY * alongY;
                if (along < 0 && behind < jitter)
                {
                    moveX -= along * alongX;
                    moveY -= along * alongY;
                }
            }

            OffsetMap(-moveX, -moveY);
        }

        void chk_box_tunningCheckedChanged(object sender, EventArgs e)
        {
            ThemeManager.ApplyThemeTo((Control) sender);

            if (((CheckBox) sender).Checked)
            {
                ((CheckBox) sender).BackColor = Color.Green;

                if (list1item == null)
                {
                    if (setupPropertyInfo(ref list1item, ((CheckBox) sender).Name, MainV2.comPort.MAV.cs))
                    {
                        list1.Clear();
                        list1curve = zg1.GraphPane.AddCurve(((CheckBox) sender).Text, list1, Color.Red,
                            SymbolType.None);
                        list1curve.Tag = ((CheckBox) sender).Name;
                        if (tuningwasrightclick)
                        {
                            list1curve.Label.Text += " R";
                            list1curve.IsY2Axis = true;
                            list1curve.YAxisIndex = 0;
                            zg1.GraphPane.Y2Axis.IsVisible = true;
                        }
                    }
                }
                else if (list2item == null)
                {
                    if (setupPropertyInfo(ref list2item, ((CheckBox) sender).Name, MainV2.comPort.MAV.cs))
                    {
                        list2.Clear();
                        list2curve = zg1.GraphPane.AddCurve(((CheckBox) sender).Text, list2, Color.Blue,
                            SymbolType.None);
                        list2curve.Tag = ((CheckBox) sender).Name;
                        if (tuningwasrightclick)
                        {
                            list2curve.Label.Text += " R";
                            list2curve.IsY2Axis = true;
                            list2curve.YAxisIndex = 0;
                            zg1.GraphPane.Y2Axis.IsVisible = true;
                        }
                    }
                }
                else if (list3item == null)
                {
                    if (setupPropertyInfo(ref list3item, ((CheckBox) sender).Name, MainV2.comPort.MAV.cs))
                    {
                        list3.Clear();
                        list3curve = zg1.GraphPane.AddCurve(((CheckBox) sender).Text, list3, Color.Green,
                            SymbolType.None);
                        list3curve.Tag = ((CheckBox) sender).Name;
                        if (tuningwasrightclick)
                        {
                            list3curve.Label.Text += " R";
                            list3curve.IsY2Axis = true;
                            list3curve.YAxisIndex = 0;
                            zg1.GraphPane.Y2Axis.IsVisible = true;
                        }
                    }
                }
                else if (list4item == null)
                {
                    if (setupPropertyInfo(ref list4item, ((CheckBox) sender).Name, MainV2.comPort.MAV.cs))
                    {
                        list4.Clear();
                        list4curve = zg1.GraphPane.AddCurve(((CheckBox) sender).Text, list4, Color.Orange,
                            SymbolType.None);
                        list4curve.Tag = ((CheckBox) sender).Name;
                        if (tuningwasrightclick)
                        {
                            list4curve.Label.Text += " R";
                            list4curve.IsY2Axis = true;
                            list4curve.YAxisIndex = 0;
                            zg1.GraphPane.Y2Axis.IsVisible = true;
                        }
                    }
                }
                else if (list5item == null)
                {
                    if (setupPropertyInfo(ref list5item, ((CheckBox) sender).Name, MainV2.comPort.MAV.cs))
                    {
                        list5.Clear();
                        list5curve = zg1.GraphPane.AddCurve(((CheckBox) sender).Text, list5, Color.Yellow,
                            SymbolType.None);
                        list5curve.Tag = ((CheckBox) sender).Name;
                        if (tuningwasrightclick)
                        {
                            list5curve.Label.Text += " R";
                            list5curve.IsY2Axis = true;
                            list5curve.YAxisIndex = 0;
                            zg1.GraphPane.Y2Axis.IsVisible = true;
                        }
                    }
                }
                else if (list6item == null)
                {
                    if (setupPropertyInfo(ref list6item, ((CheckBox) sender).Name, MainV2.comPort.MAV.cs))
                    {
                        list6.Clear();
                        list6curve = zg1.GraphPane.AddCurve(((CheckBox) sender).Text, list6, Color.Magenta,
                            SymbolType.None);
                        list6curve.Tag = ((CheckBox) sender).Name;
                        if (tuningwasrightclick)
                        {
                            list6curve.Label.Text += " R";
                            list6curve.IsY2Axis = true;
                            list6curve.YAxisIndex = 0;
                            zg1.GraphPane.Y2Axis.IsVisible = true;
                        }
                    }
                }
                else if (list7item == null)
                {
                    if (setupPropertyInfo(ref list7item, ((CheckBox) sender).Name, MainV2.comPort.MAV.cs))
                    {
                        list7.Clear();
                        list7curve = zg1.GraphPane.AddCurve(((CheckBox) sender).Text, list7, Color.Purple,
                            SymbolType.None);
                        list7curve.Tag = ((CheckBox) sender).Name;
                        if (tuningwasrightclick)
                        {
                            list7curve.Label.Text += " R";
                            list7curve.IsY2Axis = true;
                            list7curve.YAxisIndex = 0;
                            zg1.GraphPane.Y2Axis.IsVisible = true;
                        }
                    }
                }
                else if (list8item == null)
                {
                    if (setupPropertyInfo(ref list8item, ((CheckBox) sender).Name, MainV2.comPort.MAV.cs))
                    {
                        list8.Clear();
                        list8curve = zg1.GraphPane.AddCurve(((CheckBox) sender).Text, list8, Color.LimeGreen,
                            SymbolType.None);
                        list8curve.Tag = ((CheckBox) sender).Name;
                        if (tuningwasrightclick)
                        {
                            list8curve.Label.Text += " R";
                            list8curve.IsY2Axis = true;
                            list8curve.YAxisIndex = 0;
                            zg1.GraphPane.Y2Axis.IsVisible = true;
                        }
                    }
                }
                else if (list9item == null)
                {
                    if (setupPropertyInfo(ref list9item, ((CheckBox) sender).Name, MainV2.comPort.MAV.cs))
                    {
                        list9.Clear();
                        list9curve = zg1.GraphPane.AddCurve(((CheckBox) sender).Text, list9, Color.Cyan,
                            SymbolType.None);
                        list9curve.Tag = ((CheckBox) sender).Name;
                        if (tuningwasrightclick)
                        {
                            list9curve.Label.Text += " R";
                            list9curve.IsY2Axis = true;
                            list9curve.YAxisIndex = 0;
                            zg1.GraphPane.Y2Axis.IsVisible = true;
                        }
                    }
                }
                else if (list10item == null)
                {
                    if (setupPropertyInfo(ref list10item, ((CheckBox) sender).Name, MainV2.comPort.MAV.cs))
                    {
                        list10.Clear();
                        list10curve = zg1.GraphPane.AddCurve(((CheckBox) sender).Text, list10, Color.Violet,
                            SymbolType.None);
                        list10curve.Tag = ((CheckBox) sender).Name;
                        if (tuningwasrightclick)
                        {
                            list10curve.Label.Text += " R";
                            list10curve.IsY2Axis = true;
                            list10curve.YAxisIndex = 0;
                            zg1.GraphPane.Y2Axis.IsVisible = true;
                        }
                    }
                }
                else if (list11item == null)
                {
                    if (setupPropertyInfo(ref list11item, ((CheckBox) sender).Name, MainV2.comPort.MAV.cs))
                    {
                        list11.Clear();
                        list11curve = zg1.GraphPane.AddCurve(((CheckBox) sender).Text, list11, Color.Violet,
                            SymbolType.None);
                        list11curve.Tag = ((CheckBox) sender).Name;
                        if (tuningwasrightclick)
                        {
                            list11curve.Label.Text += " R";
                            list11curve.IsY2Axis = true;
                            list11curve.YAxisIndex = 0;
                            zg1.GraphPane.Y2Axis.IsVisible = true;
                        }
                    }
                }
                else if (list12item == null)
                {
                    if (setupPropertyInfo(ref list12item, ((CheckBox) sender).Name, MainV2.comPort.MAV.cs))
                    {
                        list12.Clear();
                        list12curve = zg1.GraphPane.AddCurve(((CheckBox) sender).Text, list12, Color.Violet,
                            SymbolType.None);
                        list12curve.Tag = ((CheckBox) sender).Name;
                        if (tuningwasrightclick)
                        {
                            list12curve.Label.Text += " R";
                            list12curve.IsY2Axis = true;
                            list12curve.YAxisIndex = 0;
                            zg1.GraphPane.Y2Axis.IsVisible = true;
                        }
                    }
                }
                else if (list13item == null)
                {
                    if (setupPropertyInfo(ref list13item, ((CheckBox) sender).Name, MainV2.comPort.MAV.cs))
                    {
                        list13.Clear();
                        list13curve = zg1.GraphPane.AddCurve(((CheckBox) sender).Text, list13, Color.Violet,
                            SymbolType.None);
                        list13curve.Tag = ((CheckBox) sender).Name;
                        if (tuningwasrightclick)
                        {
                            list13curve.Label.Text += " R";
                            list13curve.IsY2Axis = true;
                            list13curve.YAxisIndex = 0;
                            zg1.GraphPane.Y2Axis.IsVisible = true;
                        }
                    }
                }
                else if (list14item == null)
                {
                    if (setupPropertyInfo(ref list14item, ((CheckBox) sender).Name, MainV2.comPort.MAV.cs))
                    {
                        list14.Clear();
                        list14curve = zg1.GraphPane.AddCurve(((CheckBox) sender).Text, list14, Color.Violet,
                            SymbolType.None);
                        list14curve.Tag = ((CheckBox) sender).Name;
                        if (tuningwasrightclick)
                        {
                            list14curve.Label.Text += " R";
                            list14curve.IsY2Axis = true;
                            list14curve.YAxisIndex = 0;
                            zg1.GraphPane.Y2Axis.IsVisible = true;
                        }
                    }
                }
                else if (list15item == null)
                {
                    if (setupPropertyInfo(ref list15item, ((CheckBox) sender).Name, MainV2.comPort.MAV.cs))
                    {
                        list15.Clear();
                        list15curve = zg1.GraphPane.AddCurve(((CheckBox) sender).Text, list15, Color.Violet,
                            SymbolType.None);
                        list15curve.Tag = ((CheckBox) sender).Name;
                        if (tuningwasrightclick)
                        {
                            list15curve.Label.Text += " R";
                            list15curve.IsY2Axis = true;
                            list15curve.YAxisIndex = 0;
                            zg1.GraphPane.Y2Axis.IsVisible = true;
                        }
                    }
                }
                else if (list16item == null)
                {
                    if (setupPropertyInfo(ref list16item, ((CheckBox) sender).Name, MainV2.comPort.MAV.cs))
                    {
                        list16.Clear();
                        list16curve = zg1.GraphPane.AddCurve(((CheckBox) sender).Text, list16, Color.Violet,
                            SymbolType.None);
                        list16curve.Tag = ((CheckBox) sender).Name;
                        if (tuningwasrightclick)
                        {
                            list16curve.Label.Text += " R";
                            list16curve.IsY2Axis = true;
                            list16curve.YAxisIndex = 0;
                            zg1.GraphPane.Y2Axis.IsVisible = true;
                        }
                    }
                }
                else if (list17item == null)
                {
                    if (setupPropertyInfo(ref list17item, ((CheckBox) sender).Name, MainV2.comPort.MAV.cs))
                    {
                        list17.Clear();
                        list17curve = zg1.GraphPane.AddCurve(((CheckBox) sender).Text, list17, Color.Violet,
                            SymbolType.None);
                        list17curve.Tag = ((CheckBox) sender).Name;
                        if (tuningwasrightclick)
                        {
                            list17curve.Label.Text += " R";
                            list17curve.IsY2Axis = true;
                            list17curve.YAxisIndex = 0;
                            zg1.GraphPane.Y2Axis.IsVisible = true;
                        }
                    }
                }
                else if (list18item == null)
                {
                    if (setupPropertyInfo(ref list18item, ((CheckBox) sender).Name, MainV2.comPort.MAV.cs))
                    {
                        list18.Clear();
                        list18curve = zg1.GraphPane.AddCurve(((CheckBox) sender).Text, list18, Color.Violet,
                            SymbolType.None);
                        list18curve.Tag = ((CheckBox) sender).Name;
                        if (tuningwasrightclick)
                        {
                            list18curve.Label.Text += " R";
                            list18curve.IsY2Axis = true;
                            list18curve.YAxisIndex = 0;
                            zg1.GraphPane.Y2Axis.IsVisible = true;
                        }
                    }
                }
                else if (list19item == null)
                {
                    if (setupPropertyInfo(ref list19item, ((CheckBox) sender).Name, MainV2.comPort.MAV.cs))
                    {
                        list19.Clear();
                        list19curve = zg1.GraphPane.AddCurve(((CheckBox) sender).Text, list19, Color.Violet,
                            SymbolType.None);
                        list19curve.Tag = ((CheckBox) sender).Name;
                        if (tuningwasrightclick)
                        {
                            list19curve.Label.Text += " R";
                            list19curve.IsY2Axis = true;
                            list19curve.YAxisIndex = 0;
                            zg1.GraphPane.Y2Axis.IsVisible = true;
                        }
                    }
                }
                else if (list20item == null)
                {
                    if (setupPropertyInfo(ref list20item, ((CheckBox) sender).Name, MainV2.comPort.MAV.cs))
                    {
                        list20.Clear();
                        list20curve = zg1.GraphPane.AddCurve(((CheckBox) sender).Text, list20, Color.Violet,
                            SymbolType.None);
                        list20curve.Tag = ((CheckBox) sender).Name;
                        if (tuningwasrightclick)
                        {
                            list20curve.Label.Text += " R";
                            list20curve.IsY2Axis = true;
                            list20curve.YAxisIndex = 0;
                            zg1.GraphPane.Y2Axis.IsVisible = true;
                        }
                    }
                }
                else
                {
                    CustomMessageBox.Show("Max 20 at a time.");
                    ((CheckBox) sender).Checked = false;
                }

                string selected = "";
                try
                {
                    foreach (var curve in zg1.GraphPane.CurveList)
                    {
                        string curve_name = curve.Tag.ToString();
                        if (curve_name.Contains("customfield"))
                        {
                            curve_name += ((CheckBox)sender).Text;
                        }
                        selected = selected + curve_name + "|";
                    }
                }
                catch
                {
                }

                Settings.Instance["Tuning_Graph_Selected"] = selected;
            }
            else
            {
                ((CheckBox) sender).BackColor = Color.Transparent;

                // reset old stuff
                if (list1item != null && list1item.Name == ((CheckBox) sender).Name)
                {
                    list1item = null;
                    zg1.GraphPane.CurveList.Remove(list1curve);
                }

                if (list2item != null && list2item.Name == ((CheckBox) sender).Name)
                {
                    list2item = null;
                    zg1.GraphPane.CurveList.Remove(list2curve);
                }

                if (list3item != null && list3item.Name == ((CheckBox) sender).Name)
                {
                    list3item = null;
                    zg1.GraphPane.CurveList.Remove(list3curve);
                }

                if (list4item != null && list4item.Name == ((CheckBox) sender).Name)
                {
                    list4item = null;
                    zg1.GraphPane.CurveList.Remove(list4curve);
                }

                if (list5item != null && list5item.Name == ((CheckBox) sender).Name)
                {
                    list5item = null;
                    zg1.GraphPane.CurveList.Remove(list5curve);
                }

                if (list6item != null && list6item.Name == ((CheckBox) sender).Name)
                {
                    list6item = null;
                    zg1.GraphPane.CurveList.Remove(list6curve);
                }

                if (list7item != null && list7item.Name == ((CheckBox) sender).Name)
                {
                    list7item = null;
                    zg1.GraphPane.CurveList.Remove(list7curve);
                }

                if (list8item != null && list8item.Name == ((CheckBox) sender).Name)
                {
                    list8item = null;
                    zg1.GraphPane.CurveList.Remove(list8curve);
                }

                if (list9item != null && list9item.Name == ((CheckBox) sender).Name)
                {
                    list9item = null;
                    zg1.GraphPane.CurveList.Remove(list9curve);
                }

                if (list10item != null && list10item.Name == ((CheckBox) sender).Name)
                {
                    list10item = null;
                    zg1.GraphPane.CurveList.Remove(list10curve);
                }

                if (list11item != null && list11item.Name == ((CheckBox) sender).Name)
                {
                    list11item = null;
                    zg1.GraphPane.CurveList.Remove(list11curve);
                }

                if (list12item != null && list12item.Name == ((CheckBox) sender).Name)
                {
                    list12item = null;
                    zg1.GraphPane.CurveList.Remove(list12curve);
                }

                if (list13item != null && list13item.Name == ((CheckBox) sender).Name)
                {
                    list13item = null;
                    zg1.GraphPane.CurveList.Remove(list13curve);
                }

                if (list14item != null && list14item.Name == ((CheckBox) sender).Name)
                {
                    list14item = null;
                    zg1.GraphPane.CurveList.Remove(list14curve);
                }

                if (list15item != null && list15item.Name == ((CheckBox) sender).Name)
                {
                    list15item = null;
                    zg1.GraphPane.CurveList.Remove(list15curve);
                }

                if (list16item != null && list16item.Name == ((CheckBox) sender).Name)
                {
                    list16item = null;
                    zg1.GraphPane.CurveList.Remove(list16curve);
                }

                if (list17item != null && list17item.Name == ((CheckBox) sender).Name)
                {
                    list17item = null;
                    zg1.GraphPane.CurveList.Remove(list17curve);
                }

                if (list18item != null && list18item.Name == ((CheckBox) sender).Name)
                {
                    list18item = null;
                    zg1.GraphPane.CurveList.Remove(list18curve);
                }

                if (list19item != null && list19item.Name == ((CheckBox) sender).Name)
                {
                    list19item = null;
                    zg1.GraphPane.CurveList.Remove(list19curve);
                }

                if (list20item != null && list20item.Name == ((CheckBox) sender).Name)
                {
                    list20item = null;
                    zg1.GraphPane.CurveList.Remove(list20curve);
                }
            }
        }

        void chk_box_hud_UserItem_CheckedChanged(object sender, EventArgs e)
        {
            CheckBox checkbox = (CheckBox) sender;

            if (checkbox.Checked)
            {
                checkbox.BackColor = Color.Green;

                HUD.Custom cust = new HUD.Custom();
                HUD.Custom.src = MainV2.comPort.MAV.cs;

                string prefix = checkbox.Text + ": ";
                if (Settings.Instance["hud1_useritem_" + checkbox.Name] != null)
                    prefix = Settings.Instance["hud1_useritem_" + checkbox.Name];

                if (DialogResult.Cancel == InputBox.Show("Hud Header", "Please enter your item prefix", ref prefix))
                {
                    checkbox.Checked = false;
                    return;
                }

                Settings.Instance["hud1_useritem_" + checkbox.Name] = prefix;

                cust.Header = prefix;

                addHudUserItem(ref cust, checkbox.Name);
            }
            else
            {
                checkbox.BackColor = Color.Transparent;

                if (hud1.CustomItems.ContainsKey(checkbox.Name))
                    hud1.CustomItems.Remove(checkbox.Name);

                Settings.Instance.Remove("hud1_useritem_" + checkbox.Name);
                hud1.Invalidate();
            }
        }

        private void NumberToBindingType(object sender, ConvertEventArgs e)
        {

        }

        private void BindingTypeToNumber(object sender, ConvertEventArgs e)
        {
            if(e.Value is Boolean)
            {
                var ans = (bool)e.Value;
                e.Value = ans ? 1 : 0;
            }
        }

        void chk_log_CheckedChanged(object sender, EventArgs e)
        {
            if (((CheckBox) sender).Checked)
            {
                zg1.GraphPane.YAxis.Type = AxisType.Log;
            }
            else
            {
                zg1.GraphPane.YAxis.Type = AxisType.Linear;
            }
        }

        private void CMB_modes_Click(object sender, EventArgs e)
        {
            string current_value = flightDataActions1.CMB_modes.Text;
            flightDataActions1.CMB_modes.DataSource = ArduPilot.Common.getModesList(MainV2.comPort.MAV);
            flightDataActions1.CMB_modes.ValueMember = "Key";
            flightDataActions1.CMB_modes.DisplayMember = "Value";
            flightDataActions1.CMB_modes.Text = current_value;
        }

        private void CMB_setwp_Click(object sender, EventArgs e)
        {
            UpdateWaypointDropdown();
        }

        private int _lastWaypointCount = -1;

        private void UpdateWaypointDropdown()
        {
            int count = MainV2.comPort.MAV.wps.Count;

            if (count == _lastWaypointCount)
                return;

            // the main loop asks for it too; the list itself, as it opens, needs it filled at once
            if (InvokeRequired)
            {
                BeginInvoke((Action) UpdateWaypointDropdown);
                return;
            }

            _lastWaypointCount = count;

            // the one picked stays, if the mission still goes that far
            var list = flightDataActions1.CMB_setwp;
            int picked = list.SelectedIndex;
            list.Items.Clear();
            list.Items.Add("0 (Home)");
            for (int z = 1; z < count; z++)
                list.Items.Add(z.ToString());

            list.SelectedIndex = picked > 0 && picked < list.Items.Count ? picked : 0;
        }

        /// <summary>
        /// The HUD's own window (double-click the HUD): any size and shape, the HUD centered in it at its aspect ratio
        /// with black bars around it, whatever the theme.
        /// </summary>
        private sealed class HudWindow : Form
        {
            protected override void OnPaintBackground(PaintEventArgs e)
            {
                e.Graphics.Clear(Color.Black);
            }
        }

        void dropout_FormClosed(object sender, FormClosedEventArgs e)
        {
            (sender as Form).SaveStartupLocation();

            // back where it came from: filling the panel over the actions, or centered in the map's
            var parent = (sender as Form).Tag as Control;
            parent.Controls.Add(hud1);
            if (parent == MainH.Panel2)
            {
                CenterHudInPanel(MainH.Panel2);
            }
            else
            {
                hud1.Dock = DockStyle.Fill;
                if (parent == SubMainLeft.Panel1)
                    SubMainLeft.Panel1Collapsed = false;
            }

            huddropout = false;
            hud1.doResize();
        }

        void dropout_Resize(object sender, EventArgs e)
        {
            CenterHudInPanel((Form) sender);
            hud1.Refresh();
        }

        private void dropOutToolStripMenuItem_Click(object sender, EventArgs e)
        {
        }

        private void FlightData_FormClosing(object sender, FormClosingEventArgs e)
        {
            threadrun = false;

            // Ensure 3D map is torn down to avoid hanging threads
            try { Toggle3DMap(false); } catch { }

            DateTime end = DateTime.Now.AddSeconds(5);

            if (thisthread == null)
                return;

            while (thisthread.IsAlive && DateTime.Now < end)
            {
                Application.DoEvents();
            }

            // you cannot call join on the main thread, and invoke on the thread. as it just hangs on the invoke.

            //thisthread.Join();
        }

        private void ConfigureScriptsButtonsLayout()
        {
            var buttons = new[] {BUT_select_script, BUT_run_script, BUT_abort_script, BUT_edit_selected};

            if (buttons.Any(b => b == null))
                return;

            foreach (var button in buttons)
            {
                button.AutoSize = true;
                button.AutoSizeMode = AutoSizeMode.GrowAndShrink;
                button.Size = button.GetPreferredSize(Size.Empty);
            }

            int startX = buttons.Min(b => b.Location.X);
            int y = buttons.Min(b => b.Location.Y);
            int currentX = startX;

            foreach (var button in buttons)
            {
                button.Location = new Point(currentX, y);
                currentX += button.Width + 8;
            }
        }

        /// <summary>
        /// The Logs tab, built before the tab strips take the pages: Dataflash Logs (the vehicle's logs downloaded, the
        /// ways to view a log, and this screen's log tools under their translated names) and Telemetry Logs (the tlogs in
        /// the log folder, and this screen's playback controls, moved there). The designer's group boxes and tables of
        /// them are left unused. Play plays the log picked in the list when it isn't the one open (PlayClicked).
        /// </summary>
        private void BuildLogsTab()
        {
            comboPlaybackSpeed.Items.Clear();
            comboPlaybackSpeed.Items.AddRange(new object[] {"0.1", "0.25", "0.5", "1", "2", "5", "10"});
            SetPlaybackSpeed(LogPlayBackSpeed);
            // the box shows the speed, the + and - keys' too
            lbl_playbackspeed.Visible = false;

            var dataflash = new DataflashLogs();
            dataflash.SetActions(
                new[]
                {
                    new LogAction(BUT_logbrowse.Text,
                        "Pick a log (.bin or .tlog) and open it in the UAV Log Viewer, in a window of its own",
                        () => BUT_logbrowse_Click(BUT_logbrowse, EventArgs.Empty)) {Primary = true}
                },
                new[]
                {
                    new LogAction("Log Index",
                        "List the logs of a folder with each one's flight on the map, how long and how far it went",
                        LogIndex.ShowWindow),
                    new LogAction("Review Log [Legacy]", "Open a log in the planner's own log browser",
                        ReviewLogLegacy),
                    new LogAction(but_dflogtokml.Text, "Make KML and GPX files of the flights in .bin or .log logs",
                        () => but_dflogtokml_Click(but_dflogtokml, EventArgs.Empty)) {SeparatorBefore = true},
                    dataflash.FirstPersonKml,
                    new LogAction(but_bintolog.Text, "Convert .bin logs to text .log files beside them",
                        () => but_bintolog_Click(but_bintolog, EventArgs.Empty)),
                    new LogAction(BUT_matlab.Text, "Convert a log to a MATLAB file",
                        () => BUT_matlab_Click(BUT_matlab, EventArgs.Empty)),
                    new LogAction(BUT_loganalysis.Text, "Check a log for common problems",
                        () => BUT_loganalysis_Click(BUT_loganalysis, EventArgs.Empty)) {SeparatorBefore = true},
                    new LogAction(BUT_georefimage.Text, "Geotag a flight's photos from its log",
                        () => BUT_georefimage_Click(BUT_georefimage, EventArgs.Empty))
                });

            var telemetry = new TelemetryLogs(new TelemetryLogs.Playback
            {
                Play = BUT_playlog,
                Track = tracklog,
                Position = lbl_logpercent,
                SpeedLabel = label2,
                Speed = comboPlaybackSpeed
            });
            telemetry.SetActions(
                new LogAction(BUT_loadtelem.Text, "Play a telemetry log from anywhere",
                    () => BUT_loadtelem_Click(BUT_loadtelem, EventArgs.Empty)),
                new[]
                {
                    new LogAction(BUT_log2kml.Text, "Make KML of telemetry logs, or graph them",
                        () => BUT_log2kml_Click(BUT_log2kml, EventArgs.Empty))
                });
            telemetry.OpenLog += OpenTelemetryLog;

            BUT_playlog.Click -= BUT_playlog_Click;
            BUT_playlog.Click += PlayClicked;

            tabTLogs.Controls.Remove(tableLayoutPanelLogs);
            _logsPanel = new LogsPanel(dataflash, telemetry) {Dock = DockStyle.Fill};
            tabTLogs.Controls.Add(_logsPanel);
        }

        /// <summary>Adds a log tool to the Logs tab's Tools menu, for plugins.</summary>
        public void AddLogTool(LogAction tool)
        {
            _logsPanel.Dataflash.AddTool(tool);
        }

        // Play: the log picked in the Logs tab's list if it isn't the one open, else the one open played or paused
        private void PlayClicked(object sender, EventArgs e)
        {
            // not over the link of an armed vehicle (the page is off then too)
            if (TelemetryLogs.PlaybackLocked)
                return;

            var picked = _logsPanel?.Telemetry.SelectedFile;
            if (picked != null && !SameFile(picked, _tlogOpen))
                OpenTelemetryLog(picked);
            else
                BUT_playlog_Click(sender, e);
        }

        private static bool SameFile(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b))
                return false;

            try
            {
                return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
            }
        }

        // a telemetry log played in place of the one open
        private void OpenTelemetryLog(string file)
        {
            if (TelemetryLogs.PlaybackLocked)
                return;

            CloseTelemetryLog();
            LoadLogFile(file);
        }

        // the telemetry log open for playback closed
        private void CloseTelemetryLog()
        {
            LBL_logfn.Text = "";
            if (MainV2.comPort.logplaybackfile != null)
            {
                try
                {
                    MainV2.comPort.logplaybackfile.Close();
                }
                catch
                {
                }

                MainV2.comPort.logplaybackfile = null;
            }

            _tlogOpen = null;
            _logsPanel?.Telemetry.ShowLoaded(null);
        }

        private void FlightData_Load(object sender, EventArgs e)
        {
            // Suspend layout on split containers early to prevent visual flickering during initialization
            MainH.SuspendLayout();
            SubMainLeft.SuspendLayout();
            splitContainer1.SuspendLayout();

            // the dividers as themed bars that resize the panels live as they are dragged
            SplitterBar.Apply(MainH, SubMainLeft, splitContainer1, map3DSplitContainer);
            UpdateHudSplitLock();
            foreach (var split in new[] {MainH, SubMainLeft, splitContainer1})
                SplitterBar.OnDragEnded(split, SaveSplitRatios);

            POI.POIModified += POI_POIModified;

            if (!Settings.Instance.ContainsKey("ShowNoFly") || Settings.Instance.GetBoolean("ShowNoFly"))
                NoFly.NoFly.NoFlyEvent += NoFly_NoFlyEvent;

            TRK_zoom.Minimum = gMapControl1.MapProvider.MinZoom;
            TRK_zoom.Maximum = 24;
            TRK_zoom.Value = (float) gMapControl1.Zoom;

            gMapControl1.EmptyTileColor = Color.Gray;

            Zoomlevel.Minimum = gMapControl1.MapProvider.MinZoom;
            Zoomlevel.Maximum = 24;
            Zoomlevel.Value = Convert.ToDecimal(gMapControl1.Zoom);


            var mnt_mode_paramnames = new List<string> { "MNT1_DEFLT_MODE", "MNT_DEFLT_MODE", "MNT_MODE" };
            foreach (var name in mnt_mode_paramnames)
            {
                var item = ParameterMetaDataRepository.GetParameterOptionsInt(name, MainV2.comPort.MAV.cs.firmware.ToString());
                if (item.Count > 0)
                {
                    flightDataActions1.CMB_mountmode.DataSource = item;
                    flightDataActions1.CMB_mountmode.DisplayMember = "Value";
                    flightDataActions1.CMB_mountmode.ValueMember = "Key";
                    break;
                }
            }

            SetFollow(Settings.Instance.GetBoolean("CHK_autopan", true), false);

            // the tabs on their sides, and the one under the map open as it was left (opening the pane under the map),
            // before the splits are applied
            updateDisplayView();

            // ConfigureLinuxActionLayout() is not called: it resizes the legacy action table and the
            // HUD splitter, which FlightDataActions and the split-ratio persistence replace.

            if (Settings.Instance.ContainsKey("HudSwap") && Settings.Instance["HudSwap"] == "true")
                SwapHud1AndMap();

            //Remove it later, do not need
            groundColorToolStripMenuItem.Checked = Settings.Instance.GetBoolean("groundColorToolStripMenuItem");
            groundColorToolStripMenuItem_Click(null, null);

            hud1.doResize();

            prop = new Propagation(gMapControl1);

            // Set up panel collapsed states (but don't apply ratios yet)
            UpdateSplitContainerLayout();

            try
            {
                thisthread = new Thread(mainloop);
                thisthread.Name = "FD Mainloop";
                thisthread.IsBackground = true;
                thisthread.Start();
            }
            catch (NotSupportedException)
            {
                mainloop();
            }

            // Apply theme to the themed tab strip
            _themedTabStrip.ApplyTheme();

            // Defer ratio application until form is fully laid out, then resume layout. MainV2 applies it once the
            // screen is shown, before the window first appears (ApplyPendingLayout), so it doesn't jump into place.
            _pendingSplitLayout = () =>
            {
                try
                {
                    // the middle (left/right) split first, then the HUD's, the map's and the pane's
                    ApplySavedSplits();
                }
                finally
                {
                    // Resume layout (suspended at start of FlightData_Load)
                    splitContainer1.ResumeLayout(true);
                    SubMainLeft.ResumeLayout(true);
                    MainH.ResumeLayout(true);
                }

                // The HUD's panel laid out again: it widened while the split containers were held, and only the
                // HUD setting its own height (4:3 or 16:9) would make it fill the width otherwise. Freeform, its
                // split is set now the widths are known.
                _hudLayoutReady = true;
                if (hud1.Freeform && hud1.Parent == SubMainLeft.Panel1)
                    ApplyFreeformHudSplit();
                SubMainLeft.Panel1.PerformLayout();
                if (hud1.Parent == SubMainLeft.Panel1 && hud1.Dock == DockStyle.Fill &&
                    hud1.Bounds != SubMainLeft.Panel1.DisplayRectangle)
                    hud1.Bounds = SubMainLeft.Panel1.DisplayRectangle;
                hud1.doResize();

                // the sizes the ratios went on, to apply them again if the screen is laid out again before it's used
                // (ReapplySplitsIfResized), and the HUD's bar held or free for the aspect it starts in
                _appliedSplitSizes = SplitSizes();
                UpdateHudSplitLock();
            };
            BeginInvoke((Action) ApplyPendingLayout);
        }

        // FlightData_Load's split ratios, until applied
        private Action _pendingSplitLayout;

        /// <summary>
        /// Applies the saved split ratios FlightData_Load left for when the form is laid out, if it hasn't yet: MainV2
        /// calls it once the screen is shown, before the window first appears; FlightData_Load's own BeginInvoke is
        /// the fallback.
        /// </summary>
        public void ApplyPendingLayout()
        {
            var layout = _pendingSplitLayout;
            _pendingSplitLayout = null;
            layout?.Invoke();
        }

        private void FlightData_ParentChanged(object sender, EventArgs e)
        {
            if (MainV2.cam != null)
            {
                MainV2.cam.camimage += cam_camimage;
            }

            // the speed it flies at, to change it from: in m/s, as it is sent (modifyandSetSpeed_Click)
            try
            {
                var param = MainV2.comPort.MAV.param;
                double speed = Utilities.Mission.MissionEstimate.Vehicle
                    .Of(MainV2.comPort.MAV.cs.vehicleClass, 0, name => param[name]?.Value).Speed;
                flightDataActions1.modifyandSetSpeed.Value =
                    (decimal) Math.Min(speed, (double) flightDataActions1.modifyandSetSpeed.Maximum);
            }
            catch (Exception ex)
            {
                // a parameter read gives up while a download holds the list, which raises this again once done
                log.Warn("Could not read the vehicle's speed", ex);
            }

            try
            {
                if (MainV2.comPort.MAV.param.ContainsKey("LOITER_RAD"))
                    flightDataActions1.modifyandSetLoiterRad.Value =
                        (decimal) ((float) MainV2.comPort.MAV.param["LOITER_RAD"] * CurrentState.multiplierdist);
            }
            catch
            {
                flightDataActions1.modifyandSetLoiterRad.Enabled = false;
            }

            try
            {
                if (MainV2.comPort.MAV.param.ContainsKey("WP_LOITER_RAD"))
                {
                    flightDataActions1.modifyandSetLoiterRad.Value =
                        (decimal) ((float) MainV2.comPort.MAV.param["WP_LOITER_RAD"] * CurrentState.multiplierdist);
                }
            }
            catch
            {
                flightDataActions1.modifyandSetLoiterRad.Enabled = false;
            }
        }

        private void FlightData_Resize(object sender, EventArgs e)
        {
            // Update minimum panel sizes to 25% of width on resize
            if (MainH != null && MainH.Width > 0)
            {
                int minPanelSize = MainH.Width / 4;
                MainH.Panel1MinSize = minPanelSize;
                MainH.Panel2MinSize = minPanelSize;
            }
        }

        private void flightPlannerToolStripMenuItem_Click(object sender, EventArgs e)
        {
            foreach (Control ctl in MapContentPanel.Controls)
            {
                ctl.Visible = false;
            }

            foreach (MainSwitcher.Screen sc in MainV2.View.screens)
            {
                if (sc.Name == "FlightPlanner")
                {
                    MyButton but = new MyButton
                    {
                        Location = new Point(MapContentPanel.Width / 2, 0),
                        Text = "Close"
                    };
                    but.Click += but_Click;

                    MapContentPanel.Controls.Add(but);
                    MapContentPanel.Controls.Add(sc.Control);
                    ThemeManager.ApplyThemeTo(sc.Control);
                    ThemeManager.ApplyThemeTo(this);

                    sc.Control.Dock = DockStyle.Fill;
                    sc.Control.Visible = true;

                    if (sc.Control is IActivate)
                    {
                        ((IActivate) (sc.Control)).Activate();
                    }

                    but.BringToFront();
                    break;
                }
            }
        }

        private void flyToHereAltToolStripMenuItem_Click(object sender, EventArgs e)
        {
            string alt = "100";
            MAVLink.MAV_FRAME frame = MAVLink.MAV_FRAME.GLOBAL_RELATIVE_ALT;

            if (MainV2.comPort.MAV.cs.firmware == Firmwares.ArduCopter2)
            {
                alt = (10 * CurrentState.multiplieralt).ToString("0");
            }
            else
            {
                alt = (100 * CurrentState.multiplieralt).ToString("0");
            }

            if (Settings.Instance.ContainsKey("guided_alt"))
                alt = Settings.Instance["guided_alt"];
            if (Settings.Instance.ContainsKey("guided_alt_frame"))
                frame = (MAVLink.MAV_FRAME)byte.Parse(Settings.Instance["guided_alt_frame"]);

            if (DialogResult.Cancel == AltInputBox.Show("Enter Alt", "Enter Guided Mode Alt", ref alt, ref frame))
                return;

            Settings.Instance["guided_alt"] = alt;
            Settings.Instance["guided_alt_frame"] = ((byte)frame).ToString();

            int intalt = (int) (100 * CurrentState.multiplieralt);
            if (!int.TryParse(alt, out intalt))
            {
                CustomMessageBox.Show("Bad Alt");
                return;
            }

            MainV2.comPort.MAV.GuidedMode.z = intalt / CurrentState.multiplieralt;
            MainV2.comPort.MAV.GuidedMode.frame = (byte) frame;

            if (MainV2.comPort.MAV.cs.mode == "Guided")
            {
                MainV2.comPort.setGuidedModeWP(new Locationwp
                {
                    alt = MainV2.comPort.MAV.GuidedMode.z,
                    lat = MainV2.comPort.MAV.GuidedMode.x / 1e7,
                    lng = MainV2.comPort.MAV.GuidedMode.y / 1e7,
                    frame = (byte)frame
                });
            }
        }

        private void gimbalTrackbar_Scroll(object sender, EventArgs e)
        {
            MainV2.comPort.setMountControl((float) flightDataActions1.TrackBarPitch.Value * 100.0f, (float) flightDataActions1.TrackBarRoll.Value * 100.0f,
                (float) flightDataActions1.TrackBarYaw.Value * 100.0f, false);
        }

        private void gMapControl1_Click(object sender, EventArgs e)
        {
        }

        private void gMapControl1_MouseDown(object sender, MouseEventArgs e)
        {
            MouseDownStart = gMapControl1.FromLocalToLatLng(e.X, e.Y);
            MouseDownStartLocal = e.Location;
            _mapPressedAt = e.Location;
            Console.WriteLine("gMapControl1_MouseDown "+ MouseDownStart);

            if (ModifierKeys == Keys.Control)
            {
                goHereToolStripMenuItem_Click(null, null);
                return;
            }

            if (CurrentGMapMarker is GMapMarkerADSBPlane)
            {
                var marker = CurrentGMapMarker as GMapMarkerADSBPlane;
                if (marker.Tag is adsb.PointLatLngAltHdg)
                {
                    var plla = marker.Tag as adsb.PointLatLngAltHdg;
                    plla.DisplayICAO = !plla.DisplayICAO;
                }
            }
        }

        private void gMapControl1_MouseLeave(object sender, EventArgs e)
        {
            if (marker != null)
            {
                try
                {
                    if (routes.Markers.Contains(marker))
                        routes.Markers.Remove(marker);
                }
                catch
                {
                }
            }
        }

        private void gMapControl1_MouseMove(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                // incremental delta avoids direction lock near pole/singularity regions
                int dx = e.X - MouseDownStartLocal.X;
                int dy = e.Y - MouseDownStartLocal.Y;

                if (dx == 0 && dy == 0)
                    return;

                // dragging the map to look around stops following the vehicle (a click's jitter doesn't)
                if (_follow && (Math.Abs(e.X - _mapPressedAt.X) > SystemInformation.DragSize.Width ||
                                Math.Abs(e.Y - _mapPressedAt.Y) > SystemInformation.DragSize.Height))
                    SetFollow(false, false);

                // Move the drawn map by the mouse's pixels (pixel space has no pole singularity). On a rotated map
                // the screen delta is turned back into the map's unrotated space: GMap draws it at -Bearing.
                double x = dx, y = dy;
                if (gMapControl1.IsRotated)
                {
                    double bearing = gMapControl1.Bearing * Math.PI / 180;
                    x = dx * Math.Cos(bearing) - dy * Math.Sin(bearing);
                    y = dx * Math.Sin(bearing) + dy * Math.Cos(bearing);
                }

                OffsetMap(x, y);

                // consume this step (critical for stable drag)
                MouseDownStartLocal = e.Location;
            }
            else
            {
                // setup a ballon with home distance
                if (marker != null)
                {
                    if (routes.Markers.Contains(marker))
                        routes.Markers.Remove(marker);
                }

                if (Settings.Instance.GetBoolean("CHK_disttohomeflightdata") != false)
                {
                    PointLatLng point = gMapControl1.FromLocalToLatLng(e.X, e.Y);

                    marker = new GMapMarkerRect(point);
                    marker.ToolTip = new GMapToolTip(marker);
                    marker.ToolTipMode = MarkerTooltipMode.Always;
                    marker.ToolTipText = "Dist to Home: " +
                                         ((gMapControl1.MapProvider.Projection.GetDistance(point,
                                              MainV2.comPort.MAV.cs.HomeLocation.Point()) * 1000) *
                                          CurrentState.multiplierdist).ToString("0");

                    routes.Markers.Add(marker);
                }
            }
        }

        void gMapControl1_OnMapZoomChanged()
        {
            try
            {
                // Exception System.Runtime.InteropServices.SEHException: External component has thrown an exception.
                // show where an animated zoom is heading, so a slider being dragged isn't pulled back
                TRK_zoom.Value = (float) gMapControl1.ZoomTarget;
                Zoomlevel.Value = Convert.ToDecimal(gMapControl1.ZoomTarget);
            }
            catch
            {
            }

            center.Position = gMapControl1.Position;

            UpdateOverlayVisibility();
        }

        void gMapControl1_OnMarkerEnter(GMapMarker item)
        {
            CurrentGMapMarker = item;
        }

        void gMapControl1_OnMarkerLeave(GMapMarker item)
        {
            CurrentGMapMarker = null;
        }

        private void gMapControl1_OnPositionChanged(PointLatLng point)
        {
            center.Position = point;

            UpdateOverlayVisibility();
        }

        private void gMapControl1_Resize(object sender, EventArgs e)
        {
            gMapControl1.Zoom = gMapControl1.Zoom + 0.01;
        }

        private void goHereToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (!MainV2.comPort.BaseStream.IsOpen)
            {
                CustomMessageBox.Show(Strings.PleaseConnect, Strings.ERROR);
                return;
            }

            if (MainV2.comPort.MAV.GuidedMode.z == 0f)
            {
                flyToHereAltToolStripMenuItem_Click(null, null);

                if (MainV2.comPort.MAV.GuidedMode.z == 0f)
                    return;
            }

            if (MouseDownStart.Lat == 0.0 || MouseDownStart.Lng == 0.0)
            {
                CustomMessageBox.Show(Strings.BadCoords, Strings.ERROR);
                return;
            }

            // Capture values on UI thread
            Locationwp gotohere = new Locationwp();
            gotohere.id = (ushort) MAVLink.MAV_CMD.WAYPOINT;
            gotohere.alt = MainV2.comPort.MAV.GuidedMode.z; // back to m
            gotohere.lat = (MouseDownStart.Lat);
            gotohere.lng = (MouseDownStart.Lng);
            gotohere.frame = MainV2.comPort.MAV.GuidedMode.frame;

            // Run MAVLink command async to prevent GUI freeze
            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    MainV2.comPort.setGuidedModeWP(gotohere);
                }
                catch (Exception ex)
                {
                    this.BeginInvoke((Action)(() =>
                    {
                        CustomMessageBox.Show(Strings.CommandFailed + ex.Message, Strings.ERROR);
                    }));
                }
            });
        }

        private void groundColorToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (groundColorToolStripMenuItem.Checked)
            {
                // brown
                hud1.groundColor1 = Color.FromArgb(147, 78, 1);
                hud1.groundColor2 = Color.FromArgb(60, 33, 4);
            }
            else
            {
                // use theme colors
                hud1.groundColor1 = ThemeManager.HudGroundTop;
                hud1.groundColor2 = ThemeManager.HudGroundBot;
            }

            Settings.config["groundColorToolStripMenuItem"] = groundColorToolStripMenuItem.Checked.ToString();
        }

        private void Gspeed_DoubleClick(object sender, EventArgs e)
        {
            string max = "60";
            if (DialogResult.OK == InputBox.Show("Enter Max Speed", "Enter Max Speed", ref max))
            {
                Gspeed.MaxValue = float.Parse(max);
                Settings.Instance["GspeedMAX"] = Gspeed.MaxValue.ToString();
            }
        }

        private void hud_UserItem(object sender, EventArgs e)
        {
            var form = new Controls.DisplayThisForm(
                isChecked: fieldName => hud1.CustomItems.ContainsKey(fieldName),
                checkChangedHandler: chk_box_hud_UserItem_CheckedChanged);
            form.ShowDialog(this);
        }

        private void hud1_DoubleClick(object sender, EventArgs e)
        {
            if (huddropout)
                return;

            if(hud1.Parent == SubMainLeft.Panel1)
                SubMainLeft.Panel1Collapsed = true;
            // the title is also the key its size and place are remembered by
            Form dropout = new HudWindow();
            dropout.Text = "HUD Dropout";
            dropout.ClientSize = hud1.Size;
            dropout.Tag = hud1.Parent;
            hud1.Parent.Controls.Remove(hud1);
            // placed by CenterHudInPanel, letterboxed in whatever shape the window is given
            hud1.Dock = DockStyle.None;
            hud1.Anchor = AnchorStyles.None;
            dropout.Controls.Add(hud1);
            dropout.Resize += dropout_Resize;
            dropout.FormClosed += dropout_FormClosed;
            dropout.RestoreStartupLocation();
            dropout.Show();
            huddropout = true;
            CenterHudInPanel(dropout);
        }

        private void hud1_ekfclick(object sender, EventArgs e)
        {
            EKFStatus frm = new EKFStatus();
            frm.RestoreStartupLocation();
            frm.WindowState = FormWindowState.Normal;
            frm.FormClosed += (a, e2) => frm.SaveStartupLocation();
            frm.TopMost = true;
            frm.Show();
        }

        private void ConfigureLinuxActionLayout()
        {
            if (linuxActionLayoutConfigured)
                return;
            linuxActionLayoutConfigured = true;

            // Mono keeps the 300-pixel designer splitter and does not grow the
            // action table to fit its children. Measure the controls before
            // choosing a default HUD width, and allow scrolling in narrow panes.
            var columnWidths = new int[tableLayoutPanel1.ColumnCount];
            int rowHeight = 0;
            foreach (Control control in tableLayoutPanel1.Controls)
            {
                Size preferred;
                var modify = control as ModifyandSet;
                var combo = control as ComboBox;
                if (modify != null)
                {
                    var number = modify.NumericUpDown;
                    string format = "F" + number.DecimalPlaces;
                    number.Width = Math.Max(
                        TextRenderer.MeasureText(number.Minimum.ToString(format), number.Font).Width,
                        TextRenderer.MeasureText(number.Maximum.ToString(format), number.Font).Width) +
                        SystemInformation.VerticalScrollBarWidth + 6;
                    var buttonSize = modify.Button.GetPreferredSize(Size.Empty);
                    preferred = new Size(number.Width + buttonSize.Width,
                        Math.Max(number.Height, buttonSize.Height));
                    modify.Margin = BUTactiondo.Margin;
                    // Keep the number and its button on the same row.
                    modify.AutoSize = false;
                    modify.MinimumSize = preferred;
                }
                else if (combo != null)
                {
                    preferred = new Size(Math.Max(combo.Width,
                        TextRenderer.MeasureText(combo.Text, combo.Font).Width +
                        SystemInformation.VerticalScrollBarWidth + 6), combo.PreferredHeight);
                    combo.DropDown += ActionComboDropDown;
                }
                else
                {
                    preferred = TextRenderer.MeasureText(control.Text, control.Font,
                        Size.Empty, TextFormatFlags.SingleLine);
                    preferred += new Size(12, 12);
                }

                int column = tableLayoutPanel1.GetColumn(control);
                columnWidths[column] = Math.Max(columnWidths[column], preferred.Width + control.Margin.Horizontal);
                rowHeight = Math.Max(rowHeight, preferred.Height + control.Margin.Vertical);
            }

            int tableWidth = columnWidths.Sum();
            for (int column = 0; column < columnWidths.Length; column++)
            {
                tableLayoutPanel1.ColumnStyles[column].SizeType = SizeType.Percent;
                tableLayoutPanel1.ColumnStyles[column].Width = 100f * columnWidths[column] / tableWidth;
            }
            foreach (RowStyle row in tableLayoutPanel1.RowStyles)
            {
                row.SizeType = SizeType.Absolute;
                row.Height = rowHeight;
            }

            tableLayoutPanel1.MinimumSize = new Size(tableWidth, rowHeight * tableLayoutPanel1.RowCount);
            tableLayoutPanel1.Height = tableLayoutPanel1.MinimumSize.Height;
            // Right anchoring prevents WinForms AutoScroll from exposing clipped controls.
            tableLayoutPanel1.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            tabActions.AutoScroll = true;
            tabActions.Resize += (sender, e) => ResizeLinuxActionTable();
            ResizeLinuxActionTable();

            if (!Settings.Instance.ContainsKey("FlightSplitter"))
            {
                int borders = MainH.SplitterDistance - tabActions.ClientSize.Width;
                int actionHeight = tableLayoutPanel1.Height + tabControlactions.Height -
                    tabActions.ClientSize.Height + SystemInformation.HorizontalScrollBarHeight;
                int hudHeight = Math.Max(0, SubMainLeft.Height - actionHeight - SubMainLeft.SplitterWidth - 2);
                int widthForHeight = (int)(hudHeight * (hud1.SixteenXNine ? 16f / 9f : 4f / 3f)) +
                    MainH.SplitterDistance - hud1.Width;
                int maximumWidth = Math.Max(MainH.Panel1MinSize,
                    Math.Min((MainH.Width - MainH.SplitterWidth) * 2 / 3, widthForHeight));
                MainH.SplitterDistance = Math.Min(tableWidth + borders, maximumWidth);
            }
        }

        private void ResizeLinuxActionTable()
        {
            tableLayoutPanel1.Width = Math.Max(tableLayoutPanel1.MinimumSize.Width,
                tabActions.ClientSize.Width - tabActions.Padding.Horizontal);
        }

        private void ActionComboDropDown(object sender, EventArgs e)
        {
            var combo = (ComboBox)sender;
            int width = combo.Width;
            foreach (var item in combo.Items)
                width = Math.Max(width, TextRenderer.MeasureText(combo.GetItemText(item), combo.Font).Width +
                    SystemInformation.VerticalScrollBarWidth + 6);
            combo.DropDownWidth = width;
        }

        private void hud1_Resize(object sender, EventArgs e)
        {
            Console.WriteLine("HUD resize " + hud1.Width + " " + hud1.Height); // +"\n"+ System.Environment.StackTrace);

            if (hud1.Parent == this.SubMainLeft.Panel1 && hud1.Freeform)
            {
                // until the startup layout is done the HUD has the designer's size, which would set a wrong split
                if (!_hudLayoutReady)
                    return;

                // freeform, the HUD takes the split's height, and the split is moved by as much as keeps it from
                // 2:1 to 1:1 (by the difference, so the panel's edges don't count)
                int change = 0;
                if (hud1.Height < hud1.Width / 2)
                    change = hud1.Width / 2 - hud1.Height;
                else if (hud1.Height > hud1.Width)
                    change = hud1.Width - hud1.Height;

                if (change != 0)
                {
                    try
                    {
                        SubMainLeft.SplitterDistance = Math.Max(0, SubMainLeft.SplitterDistance + change);
                    }
                    catch (InvalidOperationException)
                    {
                        // no room
                    }
                }

                // The HUD put in its panel as moved: this comes in the middle of the panel's layout, which doesn't lay
                // the HUD out again, so it would keep the size past its limits (a split bar dragged step by step, the
                // HUD's own or the one beside it, left it so).
                if (hud1.Dock == DockStyle.Fill && hud1.Bounds != SubMainLeft.Panel1.DisplayRectangle)
                    hud1.Bounds = SubMainLeft.Panel1.DisplayRectangle;

                return;
            }

            // at 4:3 or 16:9 the HUD sets its height and the split follows it
            if (hud1.Parent == this.SubMainLeft.Panel1)
            {
                var ht = SubMainLeft.SplitterDistance;
                if (ht >= hud1.Height + 5 || ht <= hud1.Height - 5)
                    SubMainLeft.SplitterDistance = hud1.Height;
            }
        }

        private void hud1_vibeclick(object sender, EventArgs e)
        {
            Vibration frm = new Vibration();
            frm.RestoreStartupLocation();
            frm.WindowState = FormWindowState.Normal;
            frm.FormClosed += (a, e2) => frm.SaveStartupLocation();
            frm.TopMost = true;
            frm.Show();
        }

        private void hud1_prearmclick(object sender, EventArgs e)
        {
            PrearmStatus frm = new PrearmStatus();
            frm.RestoreStartupLocation();
            frm.WindowState = FormWindowState.Normal;
            frm.FormClosed += (a, e2) => frm.SaveStartupLocation();
            frm.TopMost = true;
            frm.Show();
        }

        /// <summary>
        /// <para>Collapses or expands MainH.Panel1 depending on no. of controls within.</para>
        /// If you add controls to <b>SubMainLeft</b> that can be hidden, displaced or removed, add their first parent control here. <br/>
        /// Otherwise they'll prevent the collapsing of <b>SubMainLeft</b>.
        /// </summary>
        private void ManageLeftPanelVisibility()
        {
            // Define controls to check, ADD THEM HERE
            List<Control> controlsToCheck = new List<Control>()
            {
                SubMainLeft.Panel1, // contains hud1
                panel_persistent,   // might contain plugin controls
                _themedTabStrip     // contains the tabs
            };

            bool controlsEmpty = controlsToCheck.Sum(x => x.Controls.Count) == 0;
            bool panelVisible = !MainH.Panel1Collapsed;

            // if controls are empty, but panel is visible -> hide
            if (controlsEmpty && panelVisible)
                MainH.Panel1Collapsed = true;

            // if controls have content, but panel is hidden -> show
            if (!controlsEmpty && !panelVisible)
                MainH.Panel1Collapsed = false;
        }

        private void mainloop()
        {
            threadrun = true;
            EndPoint Remote = new IPEndPoint(IPAddress.Any, 0);

            DateTime tracklast = DateTime.Now.AddSeconds(0);

            DateTime tunning = DateTime.Now.AddSeconds(0);


            DateTime vidrec = DateTime.Now.AddSeconds(0);

            DateTime waypoints = DateTime.Now.AddSeconds(0);
            // the vehicle's mission as last drawn (MissionSignature), to draw it again as soon as it changes
            int drawnMission = 0;

            DateTime updatescreen = DateTime.Now;

            DateTime transponderUpdate = DateTime.Now;

            DateTime tsreal = DateTime.Now;
            double taketime = 0;
            double timeerror = 0;

            while (!IsHandleCreated)
            {
                //await Task.Delay(1000);
                Thread.Sleep(1000);
            }

            while (threadrun)
            {
                if (MainV2.comPort.giveComport)
                {
                    //await Task.Delay(50);
                    Thread.Sleep(50);
                    updateBindingSource();
                    continue;
                }

                if (!MainV2.comPort.logreadmode)
                {
                    //await Task.Delay(50); // max is only ever 10 hz but we go a little faster to empty the serial queue
                    Thread.Sleep(50);
                }

                if (this.IsDisposed)
                {
                    threadrun = false;
                    break;
                }

                try
                {
                    if (aviwriter != null && vidrec.AddMilliseconds(1000 / 25.0) <= DateTime.Now)
                    {
                        vidrec = DateTime.Now;

                        hud1.streamjpgenable = true;

                        //aviwriter.avi_start("test.avi");
                        // add a frame
                        aviwriter.avi_add(hud1.streamjpg.GetBuffer(), (uint) hud1.streamjpg.Length);
                        // write header - so even partial files will play
                        aviwriter.avi_end(hud1.Width, hud1.Height, 25);
                    }
                }
                catch
                {
                    log.Error("Failed to write avi");
                }

                // log playback
                if (MainV2.comPort.logreadmode && MainV2.comPort.logplaybackfile != null)
                {
                    if (MainV2.comPort.BaseStream.IsOpen)
                    {
                        MainV2.comPort.logreadmode = false;
                        try
                        {
                            MainV2.comPort.logplaybackfile.Close();
                        }
                        catch
                        {
                            log.Error("Failed to close logfile");
                        }

                        MainV2.comPort.logplaybackfile = null;
                    }


                    //Console.WriteLine(DateTime.Now.Millisecond);

                    if (updatescreen.AddMilliseconds(300) < DateTime.Now)
                    {
                        try
                        {
                            updatePlayPauseButton(true);
                            updateLogPlayPosition();
                        }
                        catch
                        {
                            log.Error("Failed to update log playback pos");
                        }

                        updatescreen = DateTime.Now;
                    }

                    //Console.WriteLine(DateTime.Now.Millisecond + " done ");

                    DateTime logplayback = MainV2.comPort.lastlogread;
                    try
                    {
                        if (!MainV2.comPort.giveComport)
                        {
                            //await MainV2.comPort.readPacketAsync().ConfigureAwait(false);
                            MainV2.comPort.readPacketAsync().AwaitSync();
                        }
                    }
                    catch
                    {
                        log.Error("Failed to read log packet");
                    }

                    // time between packets
                    double act = (MainV2.comPort.lastlogread - logplayback).TotalMilliseconds;

                    if (act > 9999 || act < 0)
                        act = 0;

                    double ts = 0;
                    if (LogPlayBackSpeed == 0)
                        LogPlayBackSpeed = 0.01;
                    try
                    {
                        ts = Math.Min((act / LogPlayBackSpeed), 1000);
                    }
                    catch
                    {
                    }

                    if (LogPlayBackSpeed >= 4 && MainV2.speechEnable)
                        MainV2.speechEngine.SpeakAsyncCancelAll();

                    double timetook = (DateTime.Now - tsreal).TotalMilliseconds;
                    if (timetook != 0)
                    {
                        //Console.WriteLine("took: " + timetook + "=" + taketime + " " + (taketime - timetook) + " " + ts);
                        //Console.WriteLine(MainV2.comPort.lastlogread.Second + " " + DateTime.Now.Second + " " + (MainV2.comPort.lastlogread.Second - DateTime.Now.Second));
                        //if ((taketime - timetook) < 0)
                        {
                            timeerror += (taketime - timetook);
                            if (ts != 0)
                            {
                                ts += timeerror;
                                timeerror = 0;
                            }
                        }
                        if (Math.Abs(ts) > 1000)
                            ts = 1000;
                    }

                    taketime = ts;
                    tsreal = DateTime.Now;

                    if (ts > 0 && ts < 1000)
                        Thread.Sleep((int) ts);

                    // update currentstate of sysids on the port
                    foreach (var MAV in MainV2.comPort.MAVlist)
                    {
                        try
                        {
                            MAV.cs.UpdateCurrentSettings(null, false, MainV2.comPort, MAV);
                        }
                        catch (Exception ex)
                        {
                            log.Error(ex);
                        }
                    }

                    tracklast = tracklast.AddMilliseconds(ts - act);
                    tunning = tunning.AddMilliseconds(ts - act);

                    if (tracklast.Month != DateTime.Now.Month)
                    {
                        tracklast = DateTime.Now;
                        tunning = DateTime.Now;
                    }

                    try
                    {
                        if (MainV2.comPort.logplaybackfile != null &&
                            MainV2.comPort.logplaybackfile.BaseStream.Position ==
                            MainV2.comPort.logplaybackfile.BaseStream.Length)
                        {
                            MainV2.comPort.logreadmode = false;
                        }
                    }
                    catch
                    {
                        MainV2.comPort.logreadmode = false;
                    }
                }
                else
                {
                    // ensure we know to stop
                    if (MainV2.comPort.logreadmode)
                        MainV2.comPort.logreadmode = false;
                    updatePlayPauseButton(false);

                    if (!playingLog && MainV2.comPort.logplaybackfile != null)
                    {
                        continue;
                    }
                }

                try
                {
                    //CheckAndBindPreFlightData();
                    //Console.WriteLine(DateTime.Now.Millisecond);
                    //int fixme;
                    updateBindingSource();
                    // Console.WriteLine(DateTime.Now.Millisecond + " done ");

                    // the parameters just loaded: the Params tab filled in, if it's showing
                    int currentParamCount = MainV2.comPort.MAV.param.Count;
                    if (currentParamCount > 0 && _lastParamCount == 0 && _paramsShowing)
                    {
                        this.BeginInvoke((Action)(() =>
                        {
                            if (!IsShowing(tabParams))
                                return;
                            configRawParams1.InitialTreeCollapsed = true;
                            configRawParams1.Activate();
                        }));
                    }
                    _lastParamCount = currentParamCount;

                    // battery warning.
                    // Use speech settings only if the following parameters are not set
                    // BATT_LOW_VOLT
                    // BATT_LOW_MAH
                    // BATT_CRT_VOLT
                    // BATT_CRT_MAH

                    double warnvolt = 0;
                    double warnpercent = 0;
                    double critvolt = 0;
                    double critpercent = 0;


                    if (MainV2.comPort.MAV.param.ContainsKey("BATT_LOW_VOLT")) warnvolt = MainV2.comPort.MAV.param["BATT_LOW_VOLT"].Value;
                    if (MainV2.comPort.MAV.param.ContainsKey("BATT_LOW_MAH") && MainV2.comPort.MAV.param.ContainsKey("BATT_CAPACITY"))
                    {
                        if (MainV2.comPort.MAV.param["BATT_LOW_MAH"].Value > 0)
                        {
                            warnpercent = MainV2.comPort.MAV.param["BATT_LOW_MAH"].Value / MainV2.comPort.MAV.param["BATT_CAPACITY"].Value * 100 ;
                        }
                    }

                    if (MainV2.comPort.MAV.param.ContainsKey("BATT_CRT_VOLT")) critvolt = MainV2.comPort.MAV.param["BATT_CRT_VOLT"].Value;
                    if (MainV2.comPort.MAV.param.ContainsKey("BATT_CRT_MAH") && MainV2.comPort.MAV.param.ContainsKey("BATT_CAPACITY"))
                    {
                        if (MainV2.comPort.MAV.param["BATT_CRT_MAH"].Value > 0)
                        {
                            critpercent = MainV2.comPort.MAV.param["BATT_CRT_MAH"].Value / MainV2.comPort.MAV.param["BATT_CAPACITY"].Value * 100 ;
                        }
                    }

                    if (warnvolt == 0)
                    {
                        warnvolt = Settings.Instance.GetDouble("speechbatteryvolt");
                    }
                    if (warnpercent == 0)
                    {
                        warnpercent = Settings.Instance.GetDouble("speechbatterypercent");
                    }

                    if (critvolt == 0) critvolt = warnvolt;
                    if (critpercent == 0) critpercent = warnpercent;

                    if (MainV2.comPort.MAV.cs.battery_voltage <= warnvolt)
                    {
                        hud1.lowvoltagealert = true;
                    }
                    else if ((MainV2.comPort.MAV.cs.battery_remaining) < warnpercent)
                    {
                        hud1.lowvoltagealert = true;
                    }
                    else
                    {
                        hud1.lowvoltagealert = false;
                    }

                    if (MainV2.comPort.MAV.cs.battery_voltage <= critvolt)
                    {
                        hud1.criticalvoltagealert = true;
                    }
                    else if ((MainV2.comPort.MAV.cs.battery_remaining) < critpercent)
                    {
                        hud1.criticalvoltagealert = true;
                    }
                    else
                    {
                        hud1.criticalvoltagealert = false;
                    }


                    // update opengltest
                    if (OpenGLtest.instance != null)
                    {
                        OpenGLtest.instance.rpy = new Vector3(MainV2.comPort.MAV.cs.roll,
                            MainV2.comPort.MAV.cs.pitch,
                            MainV2.comPort.MAV.cs.yaw);
                        OpenGLtest.instance.LocationCenter = new PointLatLngAlt(MainV2.comPort.MAV.cs.lat,
                            MainV2.comPort.MAV.cs.lng, MainV2.comPort.MAV.cs.altasl / CurrentState.multiplieralt,
                            "here");
                    }

                    // update 3D map: every vehicle with a position, on a link or in a log playing, as the 2D map
                    // (disconnected, it follows the 2D map's centre). Not while it is hidden: the terrain lookup would
                    // load back an SRTM cell the hide just freed.
                    if (Map3D.instance != null && Map3D.instance.IsActive)
                    {
                        var selectedPort = MainV2.comPort;
                        var selected = selectedPort.MAV;
                        var vehicles = new List<Map3D.VehicleFeed>();
                        foreach (var port in MainV2.Comports.ToArray())
                        {
                            if (!HasVehicleData(port))
                                continue;
                            foreach (var MAV in port.MAVlist)
                                if (MAV != selected)
                                    Add3DMapVehicle(vehicles, MAV);
                        }

                        if (HasVehicleData(selectedPort) && Add3DMapVehicle(vehicles, selected))
                            Map3D.instance.WPs = selected.wps.Values.Select(a => (Locationwp) a).ToList();

                        Map3D.instance.SetVehicles(vehicles);
                    }

                    // update vario info
                    Vario.SetValue(MainV2.comPort.MAV.cs.climbrate);

                    // udpate tunning tab
                    if (tunning.AddMilliseconds(75) < DateTime.Now && _liveDataShowing)
                    {
                        double time = (Environment.TickCount - tickStart) / 1000.0;
                        if (list1item != null)
                            list1.Add(time, (list1item.GetValue(MainV2.comPort.MAV.cs, null).ConvertToDouble()));
                        if (list2item != null)
                            list2.Add(time, (list2item.GetValue(MainV2.comPort.MAV.cs, null).ConvertToDouble()));
                        if (list3item != null)
                            list3.Add(time, (list3item.GetValue(MainV2.comPort.MAV.cs, null).ConvertToDouble()));
                        if (list4item != null)
                            list4.Add(time, (list4item.GetValue(MainV2.comPort.MAV.cs, null).ConvertToDouble()));
                        if (list5item != null)
                            list5.Add(time, (list5item.GetValue(MainV2.comPort.MAV.cs, null).ConvertToDouble()));
                        if (list6item != null)
                            list6.Add(time, (list6item.GetValue(MainV2.comPort.MAV.cs, null).ConvertToDouble()));
                        if (list7item != null)
                            list7.Add(time, (list7item.GetValue(MainV2.comPort.MAV.cs, null).ConvertToDouble()));
                        if (list8item != null)
                            list8.Add(time, (list8item.GetValue(MainV2.comPort.MAV.cs, null).ConvertToDouble()));
                        if (list9item != null)
                            list9.Add(time, (list9item.GetValue(MainV2.comPort.MAV.cs, null).ConvertToDouble()));
                        if (list10item != null)
                            list10.Add(time, (list10item.GetValue(MainV2.comPort.MAV.cs, null).ConvertToDouble()));
                        if (list11item != null)
                            list11.Add(time, (list11item.GetValue(MainV2.comPort.MAV.cs, null).ConvertToDouble()));
                        if (list12item != null)
                            list12.Add(time, (list12item.GetValue(MainV2.comPort.MAV.cs, null).ConvertToDouble()));
                        if (list13item != null)
                            list13.Add(time, (list13item.GetValue(MainV2.comPort.MAV.cs, null).ConvertToDouble()));
                        if (list14item != null)
                            list14.Add(time, (list14item.GetValue(MainV2.comPort.MAV.cs, null).ConvertToDouble()));
                        if (list15item != null)
                            list15.Add(time, (list15item.GetValue(MainV2.comPort.MAV.cs, null).ConvertToDouble()));
                        if (list16item != null)
                            list16.Add(time, (list16item.GetValue(MainV2.comPort.MAV.cs, null).ConvertToDouble()));
                        if (list17item != null)
                            list17.Add(time, (list17item.GetValue(MainV2.comPort.MAV.cs, null).ConvertToDouble()));
                        if (list18item != null)
                            list18.Add(time, (list18item.GetValue(MainV2.comPort.MAV.cs, null).ConvertToDouble()));
                        if (list19item != null)
                            list19.Add(time, (list19item.GetValue(MainV2.comPort.MAV.cs, null).ConvertToDouble()));
                        if (list20item != null)
                            list20.Add(time, (list20item.GetValue(MainV2.comPort.MAV.cs, null).ConvertToDouble()));
                    }

                    // update map - 0.3sec if connected , 2 sec if not connected
                    if (((MainV2.comPort.BaseStream.IsOpen || MainV2.comPort.logreadmode) &&
                         tracklast.AddSeconds(Settings.Instance.GetDouble("FD_MapUpdateDelay", 0.3)) < DateTime.Now) ||
                        tracklast.AddSeconds(2) < DateTime.Now)
                    {
                        if (MainV2.comPort.MAV.cs.Location != PointLatLngAlt.Zero)
                        {
                            adsb.CurrentPosition = MainV2.comPort.MAV.cs.Location;
                        }
                        else
                        {
                            adsb.CurrentPosition = gMapControl1.Position;
                        }

                        // show proximity screen
                        if (MainV2.comPort.MAV?.Proximity != null && MainV2.comPort.MAV.Proximity.DataAvailable)
                        {
                            //this.BeginInvoke((MethodInvoker)delegate { new ProximityControl(MainV2.comPort.MAV).Show(); });
                        }

                        if (Settings.Instance.GetBoolean("CHK_maprotation"))
                        {
                            ////Check if we have more than one vehicle connected and disable CHK_maprotation if so
                            if (MainV2.comPort.MAVlist.Count > 1)
                            {
                                Settings.Instance["CHK_maprotation"] = "false";
                                //And set maprotation to zero
                                BeginInvoke((Action)delegate { gMapControl1.Bearing = 0; });
                            }
                            //gMapControl1.HoldInvalidation = true;
                            setMapBearing();

                        }

                        if (route == null)
                        {
                            route = new GMapRoute(trackPoints, "track");
                            routes.Routes.Add(route);
                        }

                        PointLatLng currentloc = new PointLatLng(MainV2.comPort.MAV.cs.lat, MainV2.comPort.MAV.cs.lng);

                        gMapControl1.HoldInvalidation = true;

                        int numTrackLength = Settings.Instance.GetInt32("NUM_tracklength", 200);
                        // maintain route history length
                        if (route.Points.Count > numTrackLength)
                        {
                            route.Points.RemoveRange(0,
                                route.Points.Count - numTrackLength);
                        }

                        // add new route point
                        if (MainV2.comPort.MAV.cs.lat != 0 && MainV2.comPort.MAV.cs.lng != 0)
                        {
                            route.Points.Add(currentloc);
                        }

                        if (!this.IsHandleCreated)
                            continue;

                        updateRoutePosition();

                        // the mission: every 5 s, for the distance flown along it, and at once when it changes (read,
                        // written, another vehicle chosen), which polling alone showed up to 5 s late, or later still
                        // after the read had paused this loop
                        var mission = MissionSignature(MainV2.comPort.MAV);
                        if (waypoints.AddSeconds(5) < DateTime.Now || mission != drawnMission)
                        {
                            drawnMission = mission;
                            //Console.WriteLine("Doing FD WP's");
                            updateClearMissionRouteMarkers();

                            UpdateWaypointDropdown();

                            var wps = MainV2.comPort.MAV.wps.Values.ToList();
                            if (wps.Count >= 1)
                            {
                                var homeplla = new PointLatLngAlt(MainV2.comPort.MAV.cs.HomeLocation.Lat,
                                    MainV2.comPort.MAV.cs.HomeLocation.Lng,
                                    MainV2.comPort.MAV.cs.HomeLocation.Alt / CurrentState.multiplieralt, "H");

                                if (homeplla.Lat == 0 && homeplla.Lng == 0)
                                {
                                    homeplla = new PointLatLngAlt(MainV2.comPort.MAV.cs.PlannedHomeLocation.Lat,
                                        MainV2.comPort.MAV.cs.PlannedHomeLocation.Lng,
                                        MainV2.comPort.MAV.cs.PlannedHomeLocation.Alt / CurrentState.multiplieralt, "H");
                                }

                                // in order, which the dictionary doesn't keep; the first is home
                                var mission_items = MainV2.comPort.MAV.wps.OrderBy(a => a.Key).Skip(1)
                                    .Select(a => (Locationwp) a.Value).ToList();

                                GMapOverlay activeOverlay;

                                if (Settings.Instance.GetBoolean("UseWPOverlay2", true))
                                {
                                    var wpOverlay2 = new WPOverlay2()
                                    {
                                        VehicleClass = MainV2.comPort.MAV.cs.vehicleClass,
                                        ShowPlusMarkers = false,
                                    };
                                    // same id as the legacy overlay, so toggling "Use Legacy Overlay" replaces it
                                    wpOverlay2.overlay.Id = "WPOverlay";
                                    activeOverlay = wpOverlay2.overlay;

                                    // the radius of the loiters that don't have their own
                                    wpOverlay2.CreateOverlay(homeplla,
                                        mission_items,
                                        0, MainV2.comPort.MAV.param["WP_LOITER_RAD"]?.Value ?? 0,
                                        CurrentState.multiplieralt);
                                }
                                else
                                {
                                    var wpOverlay = new WPOverlay();
                                    activeOverlay = wpOverlay.overlay;

                                    wpOverlay.CreateOverlay(homeplla,
                                        mission_items,
                                        0 / CurrentState.multiplieralt, 0 / CurrentState.multiplieralt,
                                        CurrentState.multiplieralt);
                                }

                                var existing = gMapControl1.Overlays.Where(a => a.Id == activeOverlay.Id).ToList();
                                foreach (var b in existing)
                                {
                                    gMapControl1.Overlays.Remove(b);
                                }

                                gMapControl1.Overlays.Insert(1, activeOverlay);

                                activeOverlay.ForceUpdate();

                                try
                                {
                                    distanceBar1.ClearWPDist();

                                    var legs = MissionProgress.Legs(homeplla, mission_items,
                                        (int) MainV2.comPort.MAV.cs.wpno, out var travdist);
                                    foreach (var leg in legs)
                                    {
                                        distanceBar1.AddWPDist((float) leg);
                                    }

                                    // which is in the planner's distance unit
                                    travdist -= MainV2.comPort.MAV.cs.wp_dist / CurrentState.multiplierdist;

                                    if (MainV2.comPort.MAV.cs.mode.ToUpper() == "AUTO")
                                        distanceBar1.traveleddist = (float) travdist;

                                }
                                catch (Exception ex)
                                {
                                    log.Error(ex);
                                }
                            }

                            RegeneratePolygon();

                            // update rally points

                            rallypointoverlay.Markers.Clear();

                            foreach (var mark in MainV2.comPort.MAV.rallypoints.Values)
                            {
                                rallypointoverlay.Markers.Add(new GMapMarkerRallyPt(new PointLatLngAlt(mark), CurrentState.multiplieralt));
                            }

                            geofence.Clear();

                            var fenceoverlay = new WPOverlay();
                            fenceoverlay.overlay.Id = "fence";

                            fenceoverlay.CreateOverlay(PointLatLngAlt.Zero,
                                MainV2.comPort.MAV.fencepoints.Values.Select(a => (Locationwp) a).ToList(), 0, 0,
                                CurrentState.multiplieralt, MainV2.comPort.MAV.cs.HomeLocation);

                            var fence = mymap.Overlays.Where(a => a.Id == "fence");
                            if (fence.Count() > 0)
                                mymap.Overlays.Remove(fence.First());
                            mymap.Overlays.Add(fenceoverlay.overlay);

                            fenceoverlay.overlay.ForceUpdate();

                            // optional on Flight data
                            if (MainV2.ShowAirports)
                            {
                                // airports
                                foreach (var item in Airports.getAirports(gMapControl1.Position).ToArray())
                                {
                                    try
                                    {
                                        rallypointoverlay.Markers.Add(new GMapMarkerAirport(item)
                                        {
                                            ToolTipText = item.Tag,
                                            ToolTipMode = MarkerTooltipMode.OnMouseOver
                                        });
                                    }
                                    catch (Exception e)
                                    {
                                        log.Error(e);
                                    }
                                }
                            }

                            //nofly
                            NoFly.NoFly.UpdateNoFlyZone(this, gMapControl1.Position);

                            waypoints = DateTime.Now;
                        }

                        //updateClearRoutesMarkers();

                        // add this after the mav icons are drawn
                        if (MainV2.comPort.MAV.cs.Base != null &&
                            MainV2.comPort.MAV.cs.Base != PointLatLngAlt.Zero)
                        {
                            addMissionRouteMarker(new GMarkerGoogle(currentloc, GMarkerGoogleType.blue_dot)
                            {
                                Position = MainV2.comPort.MAV.cs.Base,
                                ToolTipText = "Base",
                                ToolTipMode = MarkerTooltipMode.OnMouseOver
                            });
                        }

                        // add gimbal point center

                        try
                        {
                            if (MainV2.comPort.MAV.param.ContainsKey("MNT_STAB_TILT")
                                && MainV2.comPort.MAV.param.ContainsKey("MNT_STAB_ROLL")
                                && MainV2.comPort.MAV.param.ContainsKey("MNT_TYPE"))
                            {
                                float temp1 = (float) MainV2.comPort.MAV.param["MNT_STAB_TILT"];
                                float temp2 = (float) MainV2.comPort.MAV.param["MNT_STAB_ROLL"];

                                float temp3 = (float) MainV2.comPort.MAV.param["MNT_TYPE"];

                                if (MainV2.comPort.MAV.param.ContainsKey("MNT_STAB_PAN") &&
                                    // (float)MainV2.comPort.MAV.param["MNT_STAB_PAN"] == 1 &&
                                    ((float) MainV2.comPort.MAV.param["MNT_STAB_TILT"] == 1 &&
                                     (float) MainV2.comPort.MAV.param["MNT_STAB_ROLL"] == 0) ||
                                    (float) MainV2.comPort.MAV.param["MNT_TYPE"] == 4) // storm driver
                                {
                                    var marker = GimbalPoint.ProjectPoint(MainV2.comPort);

                                    if (marker != PointLatLngAlt.Zero)
                                    {
                                        MainV2.comPort.MAV.cs.GimbalPoint = marker;

                                        addMissionRouteMarker(new GMarkerGoogle(marker, GMarkerGoogleType.blue_dot)
                                        {
                                            ToolTipText = "Camera Target\n" + marker,
                                            ToolTipMode = MarkerTooltipMode.OnMouseOver
                                        });
                                    }
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            log.Error(ex);
                        }

                        try
                        {

                            var min_interval = 0.0;
                            if (MainV2.comPort.MAV.param.ContainsKey("CAM_MIN_INTERVAL"))
                                min_interval = MainV2.comPort.MAV.param["CAM_MIN_INTERVAL"].Value / 1000.0;

                            // gather shots from every component of the vehicle (autopilot CAMERA_FEEDBACK,
                            // MAVLink camera CAMERA_IMAGE_CAPTURED). Each component has its own clock, so
                            // the interval check is per component, and dedup between components is by
                            // position only: a shot within ~1m of one already reported by an earlier
                            // component (the selected vehicle first) is the same shot.
                            var camerapoints = new List<(MAVLink.mavlink_camera_feedback_t shot, bool belowmin)>();
                            var shotcells = new Dictionary<long, List<MAVLink.mavlink_camera_feedback_t>>();
                            Func<long, long, long> cellkey = (clat, clng) => (clat << 32) ^ (clng & 0xffffffffL);
                            var camstates = MainV2.comPort.MAVlist.GetSystem(MainV2.comPort.MAV.sysid)
                                .OrderBy(s => s == MainV2.comPort.MAV ? 0 : 1).ThenBy(s => s.compid);
                            foreach (var camstate in camstates)
                            {
                                var added = new List<(long key, MAVLink.mavlink_camera_feedback_t shot)>();
                                double oldtime = double.MinValue;
                                foreach (var campt in camstate.camerapoints.ToArray().OrderBy(s => s.time_usec))
                                {
                                    var shottime = (campt.time_usec / 1000.0) / 1000.0;
                                    var timesincelastshot = shottime - oldtime;
                                    oldtime = shottime;
                                    if (camstate == MainV2.comPort.MAV)
                                        MainV2.comPort.MAV.cs.timesincelastshot = timesincelastshot;

                                    // 100 = 1e-5 deg, ~1m
                                    long clat = (long) Math.Floor(campt.lat / 100.0);
                                    long clng = (long) Math.Floor(campt.lng / 100.0);
                                    bool duplicate = false;
                                    for (long dlat = -1; dlat <= 1 && !duplicate; dlat++)
                                    for (long dlng = -1; dlng <= 1 && !duplicate; dlng++)
                                    {
                                        if (shotcells.TryGetValue(cellkey(clat + dlat, clng + dlng), out var cell))
                                            duplicate = cell.Any(prev =>
                                                Math.Abs(prev.lat - campt.lat) < 100 &&
                                                Math.Abs(prev.lng - campt.lng) < 100);
                                    }

                                    if (duplicate)
                                        continue;

                                    camerapoints.Add((campt, timesincelastshot < min_interval));
                                    added.Add((cellkey(clat, clng), campt));
                                }

                                // only after the whole component, so a component never dedups its own shots
                                foreach (var item in added)
                                {
                                    if (!shotcells.TryGetValue(item.key, out var cell))
                                        shotcells[item.key] = cell = new List<MAVLink.mavlink_camera_feedback_t>();
                                    cell.Add(item.shot);
                                }
                            }

                            // cleanup old - no markers where added, so remove all old
                            if (camerapoints.Count < photosoverlay.Markers.Count)
                                photosoverlay.Markers.Clear();

                            // set fov's based on last grid calc
                            if (Settings.Instance["camera_fovh"] != null)
                            {
                                GMapMarkerPhoto.hfov = Settings.Instance.GetDouble("camera_fovh");
                                GMapMarkerPhoto.vfov = Settings.Instance.GetDouble("camera_fovv");
                            }

                            // add new - populate camera_feedback to map
                            // the photos already on the map, by their time
                            var photosshown = new HashSet<object>();
                            foreach (var p in photosoverlay.Markers)
                                photosshown.Add(p.Tag);
                            foreach (var mark in camerapoints)
                            {
                                if (photosshown.Add(mark.shot.time_usec))
                                    addMissionPhotoMarker(new GMapMarkerPhoto(mark.shot, mark.belowmin));
                            }

                            var GMapMarkerOverlapCount = new GMapMarkerOverlapCount(PointLatLng.Empty);

                            // age current
                            int camcount = camerapoints.Count;
                            int a = 0;
                            foreach (var mark in photosoverlay.Markers)
                            {
                                if (mark is GMapMarkerPhoto)
                                {
                                    if (CameraOverlap)
                                    {
                                        var marker = ((GMapMarkerPhoto) mark);
                                        // abandon roll higher than 25 degrees
                                        if (Math.Abs(marker.Roll) < 25)
                                        {
                                            GMapMarkerOverlapCount.Add(
                                                ((GMapMarkerPhoto) mark).footprintpoly);
                                        }
                                    }

                                    if (a < (camcount - 4))
                                        ((GMapMarkerPhoto) mark).drawfootprint = false;
                                    else
                                        ((GMapMarkerPhoto) mark).drawfootprint = true;
                                }

                                a++;
                            }

                            if (CameraOverlap)
                            {
                                if (!kmlpolygons.Markers.Contains(GMapMarkerOverlapCount) &&
                                    camcount > 0)
                                {
                                    kmlpolygons.Markers.Clear();
                                    kmlpolygons.Markers.Add(GMapMarkerOverlapCount);
                                }
                            }
                            else if (kmlpolygons.Markers.Contains(GMapMarkerOverlapCount))
                            {
                                kmlpolygons.Markers.OfType<GMapMarkerOverlapCount>().ToArray()
                                    .ForEach(c => kmlpolygons.Markers.Remove(c));
                            }
                        }
                        catch (Exception ex)
                        {
                            log.Error(ex);
                        }

                        // draw AIS
                        updateMarkersAsNeeded<MAVLink.mavlink_ais_vessel_t, GMapMarkerAISBoat>(AIS.Vessels, adsbais,
                            (item) => { return item.MMSI.ToString(); },
                            (marker) => { return ((MAVLink.mavlink_ais_vessel_t) marker.Tag).MMSI.ToString(); },
                            (item) =>
                            {
                                return new GMapMarkerAISBoat(new PointLatLngAlt(item.lat / 1e7, item.lon / 1e7, 0),
                                    item.heading / 100.0f)
                                {
                                    Tag = item
                                };
                            }, (item, markerin) =>
                            {
                                var marker = markerin as GMapMarkerAISBoat;
                                marker.Position = new PointLatLngAlt(item.lat / 1e7, item.lon / 1e7, 0);
                                marker.heading = item.heading / 100.0f;
                                marker.ToolTipText = "MMSI: " + item.MMSI + "\n" +
                                                     "Speed: " + (item.velocity / 100).ToString("0 m/s") + "\n" +
                                                     "TurnRate: " + (item.turn_rate / 100).ToString("0");
                                marker.ToolTipMode = MarkerTooltipMode.OnMouseOver;
                                marker.Tag = item;
                            });

                        lock (MainV2.instance.adsblock)
                        {
                            // draw OA_DB
                            foreach (adsb.PointLatLngAltHdg plla in MainV2.instance.adsbPlanes.Values)
                            {
                                if (plla.Raw != null)
                                {
                                    var msg = ((MAVLink.mavlink_adsb_vehicle_t) plla.Raw);
                                    if (msg.emitter_type == 255 &&
                                        Encoding.ASCII.GetString(msg.callsign).Trim('\0') == "OA_DB")
                                    {
                                        // cm
                                        var radius = msg.squawk;

                                        if (((DateTime) plla.Time) > DateTime.Now.AddSeconds(-10))
                                            addMissionRouteMarker(new GMapMarkerDistance(plla, radius / 100.0, 0)
                                                {Pen = new Pen(Color.Red, 3)});
                                        continue;
                                    }
                                }
                            }

                            // filter out OA_DB adsb
                            var adsbitems = MainV2.instance.adsbPlanes.Values.Where(a =>
                            {
                                if (a.Raw != null)
                                {
                                    var msg = ((MAVLink.mavlink_adsb_vehicle_t) a.Raw);
                                    if (msg.emitter_type == 255 &&
                                        Encoding.ASCII.GetString(msg.callsign).Trim('\0') == "OA_DB")
                                    {
                                        return false;
                                    }
                                }

                                return true;
                            });

                            //draw ADSB
                            updateMarkersAsNeeded<adsb.PointLatLngAltHdg, GMapMarkerADSBPlane>(adsbitems, adsbais,
                                (plla) => { return plla.Tag; },
                                (marker) => { return ((adsb.PointLatLngAltHdg) marker?.Tag)?.Tag; },
                                (pllac) =>
                                {
                                    return new GMapMarkerADSBPlane(pllac, pllac.Heading)
                                    {
                                        Tag = pllac
                                    };
                                },
                                (pllau, marker) =>
                                {
                                    var adsbplane = marker as GMapMarkerADSBPlane;

                                    if (adsbplane == null || pllau == null)
                                        return;

                                    string typeCategory = "";
                                    if (pllau.Type != "") {
                                        typeCategory = pllau.Type + " / ";
                                    }
                                    typeCategory += pllau.GetCategoryFriendlyString();

                                    adsbplane.ToolTipText = "ICAO: " + pllau.Tag + "\n" +
                                                            "Callsign: " + pllau.CallSign + "\n" +
                                                            "Type/Category: " + typeCategory + "\n" +
                                                            "Squawk: " + pllau.Squawk.ToString() + "\n" +
                                                            "Alt: " + (pllau.Alt * CurrentState.multiplieralt).ToString("0") + " " + CurrentState.AltUnit + "\n" +
                                                            "Speed: " + (pllau.Speed / 100 /* cm to m */ * CurrentState.multiplierspeed).ToString("0") + " " + CurrentState.SpeedUnit + "\n" +
                                                            "VSpeed: " + (pllau.VerticalSpeed / 100 /* cm to m */ * CurrentState.multiplierspeed).ToString("F1") + " " + CurrentState.SpeedUnit + "\n" +
                                                            "Heading: " + pllau.Heading.ToString("0") + "°" +
                                                            (pllau.IsOnGround ? " (On Ground)" : "") + "\n";
                                    // Add distance and altitude delta
                                    if (MainV2.comPort.MAV.cs.Location.Lat != 0 && MainV2.comPort.MAV.cs.Location.Lng != 0)
                                    {
                                        double distanceM = pllau.GetDistance(MainV2.comPort.MAV.cs.Location);
                                        string distanceStr;
                                        if (distanceM >= 1000)
                                            distanceStr = (distanceM / 1000).ToString("0.#") + " km";
                                        else
                                            distanceStr = (distanceM * CurrentState.multiplierdist).ToString("0") + " " + CurrentState.DistanceUnit;
                                        adsbplane.ToolTipText += "\n" + "Distance: " + distanceStr;
                                        // Altitude delta (ADSB plane alt - my alt), positive means ADSB plane is above
                                        double altDelta = (pllau.Alt - MainV2.comPort.MAV.cs.alt) * CurrentState.multiplieralt;
                                        string altDeltaStr = (altDelta >= 0 ? "+" : "") + altDelta.ToString("0");
                                        adsbplane.ToolTipText += "\n" + "Alt Delta: " + altDeltaStr + " " + CurrentState.AltUnit;
                                    }
                                    // Add collision threat level
                                    if (pllau.ThreatLevel != MAVLink.MAV_COLLISION_THREAT_LEVEL.NONE)
                                        adsbplane.ToolTipText += "\n" + "Collision risk: " + (pllau.ThreatLevel == MAVLink.MAV_COLLISION_THREAT_LEVEL.LOW ? "Warning" : "Danger");
                                    adsbplane.ToolTipMode = MarkerTooltipMode.OnMouseOver;
                                    // Carried forward between feed updates so the plane moves smoothly.
                                    adsbplane.Position = pllau.Predict(DateTime.Now);
                                    adsbplane.heading = pllau.Heading;
                                    adsbplane.Tag = pllau;
                                    adsbplane.EmitterCategory = pllau.GetEmitterCategory();
                                    adsbplane.IsOnGround = pllau.IsOnGround;

                                    if (((DateTime) pllau.Time) > DateTime.Now.AddSeconds(-30))
                                    {
                                        adsbplane.IsVisible = true;

                                        switch (pllau.ThreatLevel)
                                        {
                                            case MAVLink.MAV_COLLISION_THREAT_LEVEL.NONE:
                                                adsbplane.AlertLevel = GMapMarkerADSBPlane.AlertLevelOptions.Orange;
                                                break;
                                            case MAVLink.MAV_COLLISION_THREAT_LEVEL.LOW:
                                                adsbplane.AlertLevel = GMapMarkerADSBPlane.AlertLevelOptions.Orange;
                                                break;
                                            case MAVLink.MAV_COLLISION_THREAT_LEVEL.HIGH:
                                                adsbplane.AlertLevel = GMapMarkerADSBPlane.AlertLevelOptions.Red;
                                                break;
                                        }
                                    }
                                    else
                                    {
                                        adsbplane.IsVisible = false;
                                    }
                                });
                        }


                        if (route.Points.Count > 0)
                        {
                            // add primary route icon

                            // draw guide mode point for only main mav
                            FlightPlanner.UpdateGuidedMarker(this, routes);

                            // draw all icons for all connected mavs
                            foreach (var port in MainV2.Comports.ToArray())
                            {
                                // draw the mavs seen on this port
                                foreach (var MAV in port.MAVlist)
                                {
                                    if (MAV == MainV2.comPort?.MAV)
                                    {
                                        // We will draw this last
                                        continue;
                                    }
                                    addMAVMarker(MAV);
                                }
                            }

                            // Draw the active aircraft
                            addMAVMarker(MainV2.comPort.MAV);

                            // autopan follows the vehicle every frame (AutoPanTick) rather than jumping here
                            if (route.Points.Count == 0)
                            {
                                updateMapPosition(currentloc);
                            }

                            if (route.Points.Count == 1 && gMapControl1.Zoom == 3) // 3 is the default load zoom
                            {
                                updateMapPosition(currentloc);
                                updateMapZoom(17);
                            }
                        }

                        prop.Update(MainV2.comPort.MAV.cs.HomeLocation, MainV2.comPort.MAV.cs.Location,
                            MainV2.comPort.MAV.cs.battery_kmleft);

                        // in metres, like the terrain they are compared with
                        prop.alt = MainV2.comPort.MAV.cs.alt / CurrentState.multiplieralt;
                        prop.altasl = MainV2.comPort.MAV.cs.altasl / CurrentState.multiplieralt;
                        prop.center = gMapControl1.Position;

                        // Update camera bounds
                        cameraBounds.Polygons.Clear();
                        if (MainV2.comPort?.MAV?.Camera != null)
                        {
                            var cam = MainV2.comPort.MAV.Camera;
                            var p1 = cam?.CalculateImagePointLocation(-1, -1);
                            var p2 = cam?.CalculateImagePointLocation(-1, 1);
                            var p3 = cam?.CalculateImagePointLocation(1, 1);
                            var p4 = cam?.CalculateImagePointLocation(1, -1);

                            if(p1 != null && p2 != null && p3 != null && p4 != null)
                            {
                                cameraBounds.Polygons.Add(
                                    new GMap.NET.WindowsForms.GMapPolygon(
                                        new List<GMap.NET.PointLatLng>
                                        {
                                            new GMap.NET.PointLatLng(p1.Lat, p1.Lng),
                                            new GMap.NET.PointLatLng(p2.Lat, p2.Lng),
                                            new GMap.NET.PointLatLng(p3.Lat, p3.Lng),
                                            new GMap.NET.PointLatLng(p4.Lat, p4.Lng)
                                        },
                                        "CameraBounds"
                                    )
                                    {
                                        Fill = Brushes.Transparent,
                                        Stroke = new Pen(Color.DarkBlue, 3)
                                    }
                                );
                            }
                        }

                        gMapControl1.HoldInvalidation = false;

                        if (gMapControl1.Visible)
                        {
                            this.BeginInvokeIfRequired(()=>
                            {
                                gMapControl1.Invalidate();
                            });
                        }

                        tracklast = DateTime.Now;
                    }
                }
                catch (Exception ex)
                {
                    log.Error(ex);
                    Tracking.AddException(ex);
                    Console.WriteLine("FD Main loop exception " + ex);
                }

                if (MainV2.comPort.MAV.cs.xpdr_status_pending || transponderUpdate.AddMilliseconds(5000) < DateTime.Now)
                {
                    BeginInvoke((Action) updateTransponder);
                    transponderUpdate = DateTime.Now;
                }
            }

            Console.WriteLine("FD Main loop exit");
        }


        public void updateMarkersAsNeeded<TBuilder, TMarker>(IEnumerable<TBuilder> list, GMapOverlay gMapOverlay,
            Func<TBuilder, string> GetTagSource, Func<GMapMarker, string> GetTagMarker,
            Func<TBuilder, GMapMarker> create, Action<TBuilder, GMapMarker> update)
        {
            if (list == null || gMapOverlay == null || GetTagSource == null
                || GetTagMarker == null || create == null || update == null)
                return;

            var markers = gMapOverlay.Markers.Where(a => a is TMarker).ToArray();

            foreach (var item in list)
            {
                if (item == null)
                    continue;

                if (markers.Any(a => a is TMarker && GetTagMarker(a) == GetTagSource(item)))
                {
                    update(item, markers.First(a => a is TMarker && GetTagMarker(a) == GetTagSource(item)));
                }
                else
                {
                    // skip invalid tags
                    if (GetTagSource(item) == null)
                        continue;
                    // new marker
                    var marker = create(item);
                    if (marker == null)
                        continue;
                    update(item, marker);
                    BeginInvoke((Action) delegate { gMapOverlay.Markers.Add(marker); });
                }
            }

            // run cleanup
            var sourcelist = list.Select(item => GetTagSource(item));
            markers.ForEach(a =>
            {
                if (a is TMarker && !sourcelist.Contains(GetTagMarker(a)))
                    BeginInvoke((Action) delegate { gMapOverlay.Markers.Remove(a); });
            });
            // remove dups - can happen because the delayed invoke on first create
            sourcelist.Distinct().ForEach(a =>
            {
                var sublist = markers.Where(b => b.Tag != null && GetTagMarker(b) == a);
                if (sublist.Count() > 1)
                    BeginInvoke((Action) delegate { gMapOverlay.Markers.Remove(sublist.Last()); });
            });
        }

        private void Messagetabtimer_Tick(object sender, EventArgs e)
        {
            // MessagesList works out whether anything changed. Gating on the newest message's second here missed
            // messages that arrived in the same second as the last update.
            try
            {
                messagesList1.UpdateMessages(MainV2.comPort.MAV.cs.messages);
            }
            catch (Exception ex)
            {
                log.Error(ex);
            }
        }

        private void modifyandSetAlt_Click(object sender, EventArgs e)
        {
            int newalt = (int) flightDataActions1.modifyandSetAlt.Value;
            try
            {
                MainV2.comPort.setNewWPAlt(new Locationwp {alt = newalt / CurrentState.multiplieralt});
            }
            catch
            {
                CustomMessageBox.Show(Strings.ErrorCommunicating, Strings.ERROR);
            }
        }

        private void modifyandSetLoiterRad_Click(object sender, EventArgs e)
        {
            int newrad = (int) flightDataActions1.modifyandSetLoiterRad.Value;

            try
            {
                MainV2.comPort.setParam(new[] {"LOITER_RAD", "WP_LOITER_RAD"}, newrad / CurrentState.multiplierdist);
            }
            catch
            {
                CustomMessageBox.Show(Strings.ErrorCommunicating, Strings.ERROR);
            }
        }

        private async void modifyandSetSpeed_Click(object sender, EventArgs e)
        {
            try
            {
                // a plane only takes it in Auto and Guided, within its airspeed limits
                if (!await MainV2.comPort.doCommandAsync(MainV2.comPort.MAV.sysid, MainV2.comPort.MAV.compid,
                        MAVLink.MAV_CMD.DO_CHANGE_SPEED, 0, (float) flightDataActions1.modifyandSetSpeed.Value, 0, 0, 0, 0, 0)
                    .ConfigureAwait(true))
                    CustomMessageBox.Show(Strings.CommandFailed, Strings.ERROR);
            }
            catch
            {
                CustomMessageBox.Show(Strings.ErrorCommunicating, Strings.ERROR);
            }
        }

        private void modifyandSetSpeed_ParentChanged(object sender, EventArgs e)
        {
        }

        void mymap_Paint(object sender, PaintEventArgs e)
        {
            if (_mapScaleBar != null)
            {
                // over the position in the bottom-left corner while it shows
                _mapScaleBar.DrawY = Map2DSettings.ShowPosition ? DataMapOverlay.ReadoutSpace + 14 : 20;
                _mapScaleBar.DoPaintRemote(e, gMapControl1);
            }

            _mapOverlay?.Draw(e.Graphics);
        }

        // zooms the map (animated) from the map's zoom, keeping the hidden zoom slider and box at the level it's heading to
        private void ZoomMapTo(double level)
        {
            gMapControl1.AnimateZoom(level);
            try
            {
                TRK_zoom.Value = (float) gMapControl1.ZoomTarget;
                Zoomlevel.Value = Convert.ToDecimal(gMapControl1.ZoomTarget);
            }
            catch
            {
            }

            UpdateOverlayVisibility();
        }

        /// <summary>The DATA map's settings window (its gear, and Config, Planner's 2D Map Settings).</summary>
        public void ShowMap2DSettings()
        {
            Map2DSettingsDialog.Show(this);
            ((Control) gMapControl1).Invalidate();
        }

        /// <summary>
        /// The 3D map's settings window (Config, Planner's 3D Map Settings): the 3D map's own while it is open, so its
        /// changes show at once, else the saved settings, which it loads when it opens.
        /// </summary>
        public void ShowMap3DSettings()
        {
            if (map3DControl != null && !map3DControl.IsDisposed)
                map3DControl.ShowSettings();
            else
                Map3DSettingsDialog.Show(this, Map3DSettings.Load());
        }

        /// <summary>
        /// The mission waypoint whose marker is at a point on the map (the topmost), or null: a navigation command of
        /// the vehicle's mission, not home or an ROI.
        /// </summary>
        private int? WaypointAt(Point location)
        {
            int? found = null;
            GMapOverlay[] overlays;
            try
            {
                // the update loop changes the overlays on its own thread
                overlays = gMapControl1.Overlays.ToArray();
            }
            catch
            {
                return null;
            }

            foreach (var overlay in overlays)
            {
                if (overlay == null || !overlay.IsVisibile)
                    continue;

                GMapMarker[] markers;
                try
                {
                    markers = overlay.Markers.ToArray();
                }
                catch
                {
                    continue;
                }

                foreach (var marker in markers)
                {
                    if (!(marker is GMapMarkerWP) || !marker.IsVisible ||
                        !int.TryParse(marker.Tag as string, out var seq) || seq < 1)
                        continue;

                    // the marker's picture: its point is the pin's tip, the picture offset from it
                    var tip = gMapControl1.FromLatLngToMapLocal(marker.Position);
                    var box = new RectangleF(tip.X + marker.Offset.X, tip.Y + marker.Offset.Y, marker.Size.Width,
                        marker.Size.Height);
                    if (!box.Contains(location))
                        continue;

                    if (MainV2.comPort.MAV.wps.TryGetValue(seq, out var item) &&
                        item.command < (ushort) MAVLink.MAV_CMD.LAST)
                        found = seq;
                }
            }

            return found;
        }

        /// <summary>
        /// What the map's mission drawing is made from, as one number that changes when it does: the vehicle, its
        /// mission's items and home.
        /// </summary>
        private static int MissionSignature(MAVState mav)
        {
            unchecked
            {
                int hash = (int) mav.sysid * 397 ^ mav.compid;
                foreach (var pair in mav.wps.ToArray().OrderBy(a => a.Key))
                {
                    var wp = pair.Value;
                    hash = hash * 31 + pair.Key;
                    hash = hash * 31 + wp.command;
                    hash = hash * 31 + wp.x;
                    hash = hash * 31 + wp.y;
                    hash = hash * 31 + wp.z.GetHashCode();
                    hash = hash * 31 + wp.frame;
                }

                var home = mav.cs.HomeLocation;
                hash = hash * 31 + home.Lat.GetHashCode();
                hash = hash * 31 + home.Lng.GetHashCode();
                return hash;
            }
        }

        // the waypoint last gone to by a click, and when: the second click of a double-click doesn't send it again
        private int _clickedWaypoint;
        private DateTime _clickedWaypointAt;

        /// <summary>
        /// A click on a mission waypoint (Map2DSettings.ClickWaypointGoThere): once confirmed (the prompt can be turned
        /// off), it becomes the current waypoint and the vehicle switches to Auto, so it heads there.
        /// </summary>
        private void GoToWaypoint(int seq)
        {
            if (MainV2.comPort.BaseStream == null || !MainV2.comPort.BaseStream.IsOpen)
                return;
            if (seq == _clickedWaypoint && DateTime.Now - _clickedWaypointAt < TimeSpan.FromSeconds(1))
                return;

            if (Common.MessageShowAgain("Go to Waypoint",
                    "Go to waypoint " + seq + "?\n\nIt becomes the current waypoint and the vehicle switches to Auto.",
                    true, "Map2DClickWaypointGoThere") != DialogResult.OK)
                return;

            _clickedWaypoint = seq;
            _clickedWaypointAt = DateTime.Now;
            try
            {
                MainV2.comPort.setWPCurrent(MainV2.comPort.MAV.sysid, MainV2.comPort.MAV.compid, (ushort) seq);
                MainV2.comPort.setMode(MainV2.comPort.MAV.sysid, MainV2.comPort.MAV.compid, "AUTO");
            }
            catch
            {
                CustomMessageBox.Show(Strings.CommandFailed, Strings.ERROR);
            }
        }

        /// <summary>The map's TFRs shown or hidden as their setting (<see cref="MainV2.ShowTFR"/>) changes.</summary>
        internal void UpdateTfrs()
        {
            _tfrLayer.Update();
        }

        void NoFly_NoFlyEvent(object sender, NoFly.NoFly.NoFlyEventArgs e)
        {
            BeginInvoke((Action) delegate
            {
                gMapControl1.Overlays.Add(e.NoFlyZones);
                _noFlyOverlay = e.NoFlyZones;
                UpdateOverlayVisibility();
            });
        }

        private void onOffCameraOverlapToolStripMenuItem_Click(object sender, EventArgs e)
        {
            CameraOverlap = onOffCameraOverlapToolStripMenuItem.Checked;

            foreach (var mark in photosoverlay.Markers.ToArray())
            {
                if (mark is GMapMarkerPhoto)
                {
                    if (!CameraOverlap)
                    {
                        photosoverlay.Markers.Remove(mark);
                    }
                }
            }
        }

        void POI_POIModified(object sender, EventArgs e)
        {
            POI.UpdateOverlay(poioverlay);
            // one that was under the pointer is another now, or gone
            if (CurrentGMapMarker is GMapMarkerPOI)
                CurrentGMapMarker = null;
        }

        // one on the 2D map has a menu of its own; the 3D map opens this one too
        private void contextMenuStripMap_Opening(object sender, CancelEventArgs e)
        {
            if (contextMenuStripMap.SourceControl != gMapControl1)
                return;

            PoiMenu.ShowInstead(gMapControl1, poioverlay, e, goHereToolStripMenuItem.Text, point =>
            {
                MouseDownStart = point.Position;
                goHereToolStripMenuItem_Click(this, EventArgs.Empty);
            });
        }

        // The map's menu by what its items are for. The designer's list is upstream's, left for its changes to merge: under
        // the fly-to items and the POIs, which stay as they are there, the rest of flying, then the camera and home
        private void ArrangeMapMenu()
        {
            var camera = new ToolStripMenuItem("Camera/gimbal") {Name = "cameraToolStripMenuItem"};
            camera.DropDownItems.AddRange(new ToolStripItem[]
            {
                pointCameraHereToolStripMenuItem, PointCameraCoordsToolStripMenuItem1, triggerCameraToolStripMenuItem,
                onOffCameraOverlapToolStripMenuItem, new ToolStripSeparator(), gimbalVideoFullSizedToolStripMenuItem,
                gimbalVideoMiniToolStripMenuItem, gimbalVideoPopOutToolStripMenuItem
            });

            // the point clicked becomes the center the Swarm tab stacks its aircraft around
            var orbit = new ToolStripMenuItem("Stacked orbit here", null, stackedOrbitHereToolStripMenuItem_Click)
                {Name = "stackedOrbitHereToolStripMenuItem"};

            // upstream's, which opens the planner in place of this map: the PLAN screen is for that here
            flightPlannerToolStripMenuItem.Visible = false;
            // its items are the camera's
            gimbalVideoToolStripMenuItem.Visible = false;
            // a copter's, but there for every vehicle
            takeOffToolStripMenuItem.Visible = false;

            // added again, an item moves to the end
            contextMenuStripMap.Items.AddRange(new ToolStripItem[]
            {
                new ToolStripSeparator(), orbit, jumpToTagToolStripMenuItem,
                new ToolStripSeparator(), camera, setHomeHereToolStripMenuItem, flightPlannerToolStripMenuItem,
                gimbalVideoToolStripMenuItem, takeOffToolStripMenuItem
            });
        }

        private void stackedOrbitHereToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (MouseDownStart.Lat == 0.0 || MouseDownStart.Lng == 0.0)
            {
                CustomMessageBox.Show(Strings.BadCoords, Strings.ERROR);
                return;
            }

            _swarmControl.SetCentre(new PointLatLngAlt(MouseDownStart.Lat, MouseDownStart.Lng));

            // nothing is sent from here: the tab shows the stack and has the Send button (added back if it was removed)
            if (!ShowTabPage(tabSwarm))
                CustomMessageBox.Show("The center is set. The display configuration hides the Swarm tab, which sends the stack.",
                    "Stacked Orbit");
        }

        // the orbit centre on the map, with the circle the widest of the ticked aircraft will fly
        private void UpdateSwarmOverlay()
        {
            if (InvokeRequired)
            {
                BeginInvoke((Action) UpdateSwarmOverlay);
                return;
            }

            swarmoverlay.Markers.Clear();

            var centre = _swarmControl.Centre;
            if (centre != null)
            {
                var point = new PointLatLng(centre.Lat, centre.Lng);
                var marker = new GMarkerGoogle(point, GMarkerGoogleType.orange)
                {
                    ToolTipMode = MarkerTooltipMode.OnMouseOver,
                    ToolTipText = "Stacked Orbit",
                    Tag = "Stacked Orbit"
                };
                swarmoverlay.Markers.Add(marker);
                swarmoverlay.Markers.Add(new GMapMarkerRect(point)
                {
                    InnerMarker = marker,
                    wprad = _swarmControl.OrbitRadiusM ?? 0,
                    Color = Color.Orange
                });
            }

            gMapControl1.Invalidate();
        }

        private void PointCameraCoordsToolStripMenuItem1_Click(object sender, EventArgs e)
        {
            var location = "";
            InputBox.Show("Enter Coords", "Please enter the coords 'lat;long;alt(abs)' or 'lat;long'", ref location);

            var split = location.Split(';');

            if (split.Length == 3)
            {
                var lat = float.Parse(split[0], CultureInfo.InvariantCulture);
                var lng = float.Parse(split[1], CultureInfo.InvariantCulture);
                var alt = float.Parse(split[2], CultureInfo.InvariantCulture);

                MainV2.comPort.doCommandInt(MainV2.comPort.sysidcurrent, (byte) MainV2.comPort.compidcurrent,
                    MAVLink.MAV_CMD.DO_SET_ROI, 0, 0, 0, 0, (int) (lat * 1e7),
                    (int) (lng * 1e7),  ((alt / CurrentState.multiplieralt) ));
            }
            else if (split.Length == 2)
            {
                var lat = float.Parse(split[0], CultureInfo.InvariantCulture);
                var lng = float.Parse(split[1], CultureInfo.InvariantCulture);
                var alt = (float)srtm.getAltitude(lat, lng).alt;

                MainV2.comPort.doCommandInt(MainV2.comPort.sysidcurrent, (byte) MainV2.comPort.compidcurrent,
                    MAVLink.MAV_CMD.DO_SET_ROI, 0, 0, 0, 0, (int) (lat * 1e7),
                    (int) (lng * 1e7),  ((alt)));
            }
            else
            {
                CustomMessageBox.Show(Strings.InvalidField, Strings.ERROR);
            }
        }

        private void pointCameraHereToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (!MainV2.comPort.BaseStream.IsOpen)
            {
                CustomMessageBox.Show("Please Connect First");
                return;
            }

            string alt = "0";
            if (DialogResult.Cancel == InputBox.Show("Enter Alt",
                "Enter Target Alt (Relative to home)", ref alt))
                return;

            if (!float.TryParse(alt, out var intalt))
            {
                CustomMessageBox.Show("Bad Alt");
                return;
            }

            if (MouseDownStart.Lat == 0.0 || MouseDownStart.Lng == 0.0)
            {
                CustomMessageBox.Show("Bad Lat/Long");
                return;
            }

            try
            {
                MainV2.comPort.doCommandInt(MainV2.comPort.sysidcurrent, (byte) MainV2.comPort.compidcurrent,
                    MAVLink.MAV_CMD.DO_SET_ROI, 0, 0, 0, 0, (int) (MouseDownStart.Lat * 1e7),
                    (int) (MouseDownStart.Lng * 1e7),  ((intalt / CurrentState.multiplieralt)),
                    frame: MAVLink.MAV_FRAME.GLOBAL_RELATIVE_ALT);
            }
            catch
            {
                CustomMessageBox.Show(Strings.CommandFailed, Strings.ERROR);
            }
        }

        private void quickView_DoubleClick(object sender, EventArgs e)
        {
            if (MainV2.DisplayConfiguration.lockQuickView)
                return;

            new QuickViewOptions((QuickView)sender).ShowDialog();
            ThemeManager.ApplyThemeTo(tabQuick); // Reset color to theme default if needed
            Activate(); // Update new settings
        }

        /// <summary>
        /// Whether the HUD, with its video, is being recorded to an AVI in the log folder.
        /// </summary>
        public bool IsHudRecording => aviwriter != null;

        /// <summary>
        /// Starts recording the HUD, with its video, to a new AVI in the log folder.
        /// </summary>
        public void StartHudRecording()
        {
            StopHudRecording();

            var writer = new AviWriter();
            try
            {
                Directory.CreateDirectory(Settings.Instance.LogDir);
                writer.avi_start(Settings.Instance.LogDir + Path.DirectorySeparatorChar +
                                 DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss") + ".avi");
                aviwriter = writer;
            }
            catch (UnauthorizedAccessException ex)
            {
                CustomMessageBox.Show(ex.Message, Strings.ERROR);
            }
        }

        /// <summary>
        /// Stops the HUD recording, if there is one, and closes its file.
        /// </summary>
        public void StopHudRecording()
        {
            try
            {
                if (aviwriter != null)
                    aviwriter.avi_close();
            }
            catch (Exception ex)
            {
                CustomMessageBox.Show(Strings.ERROR + " " + ex, Strings.ERROR);
            }

            aviwriter = null;
        }

        /// <summary>
        /// used to redraw the polygon
        /// </summary>
        void RegeneratePolygon()
        {
            List<PointLatLng> polygonPoints = new List<PointLatLng>();

            if (routes == null)
                return;

            foreach (GMapMarker m in polygons.Markers)
            {
                if (m is GMapMarkerRect)
                {
                    m.Tag = polygonPoints.Count;
                    polygonPoints.Add(m.Position);
                }
            }

            if (polygonPoints.Count < 2)
                return;

            GMapRoute homeroute = new GMapRoute("homepath");
            homeroute.Stroke = new Pen(Color.Yellow, 2);
            homeroute.Stroke.DashStyle = DashStyle.Dash;
            // add first point past home
            homeroute.Points.Add(polygonPoints[1]);
            // add home location
            homeroute.Points.Add(polygonPoints[0]);
            // add last point
            homeroute.Points.Add(polygonPoints[polygonPoints.Count - 1]);

            GMapRoute wppath = new GMapRoute("wp path");
            wppath.Stroke = new Pen(Color.Yellow, 4);
            wppath.Stroke.DashStyle = DashStyle.Custom;

            for (int a = 1; a < polygonPoints.Count; a++)
            {
                wppath.Points.Add(polygonPoints[a]);
            }

            BeginInvoke((Action) delegate
            {
                polygons.Routes.Add(homeroute);
                polygons.Routes.Add(wppath);
            });
        }

        private void resetToolStripMenuItem_Click(object sender, EventArgs e)
        {
            Refresh();
        }

        void run_selected_script()
        {
            script = new Script(checkBoxRedirectOutput.Checked);
            scriptstarted.Release();
            script.runScript(selectedscript);
            scriptrunning = false;
        }

        /// <summary>The tabs on each side kept in their order, and those removed, as they are now.</summary>
        public void saveTabControlActions()
        {
            SaveTabs();
        }

        // The tabs kept as the user leaves them (TabArrangement reads them back), and the + shown if any were removed.
        // The old list of the tabs under the HUD is written too, for plugins (OpenDroneID asks for a restart while it is
        // missing); nothing here reads it.
        private void SaveTabs()
        {
            Settings.Instance["tabcontrolactions"] = TabArrangement.Join(_themedTabStrip.TabPages.Select(a => a.Name));
            Settings.Instance[SettingsKeyHudTabs] = TabArrangement.Join(_themedTabStrip.TabPages.Select(a => a.Name));
            Settings.Instance[SettingsKeyMapTabs] = TabArrangement.Join(_mapTabStrip.TabPages.Select(a => a.Name));
            Settings.Instance[SettingsKeyRemovedTabs] = TabArrangement.Join(RemovedTabs().Select(a => a.Name));
            UpdateAddButtons();
            try
            {
                Settings.Instance.Save();
            }
            catch (Exception ex)
            {
                log.Error(ex);
            }
        }

        private void scriptChecker_Tick(object sender, EventArgs e)
        {
            if (!scriptrunning)
            {
                labelScriptStatus.Text = "Script Status: Finished (or aborted)";
                scriptChecker.Enabled = false;
                BUT_select_script.Enabled = true;
                BUT_run_script.Enabled = true;
                BUT_abort_script.Visible = false;
                BUT_edit_selected.Enabled = true;
                checkBoxRedirectOutput.Enabled = true;
            }
            else if ((script != null) && (checkBoxRedirectOutput.Checked) && (!outputwindowstarted))
            {
                outputwindowstarted = true;

                ScriptConsole console = new ScriptConsole();
                console.SetScript(script);
                ThemeManager.ApplyThemeTo(console);
                console.Show();
                console.BringToFront();
                components.Add(console);
            }
        }

        /// <summary>
        /// The HUD's right-click Aspect Ratio: 4:3 or 16:9, the HUD keeping that shape with the video stretched to it,
        /// or Freeform, the HUD taking the space it's given (the split under it moves freely) with the video
        /// center-cropped to fill it.
        /// </summary>
        private void AddAspectRatioItems()
        {
            var choices = new[]
            {
                (Text: "4:3", SixteenXNine: false, Freeform: false),
                (Text: "16:9", SixteenXNine: true, Freeform: false),
                (Text: "Freeform", SixteenXNine: false, Freeform: true)
            };

            foreach (var choice in choices)
            {
                var item = new ToolStripMenuItem(choice.Text);
                item.Click += (s, e) => SetHudAspect(choice.SixteenXNine, choice.Freeform);
                setAspectRatioToolStripMenuItem.DropDownItems.Add(item);
            }

            setAspectRatioToolStripMenuItem.DropDownOpening += (s, e) =>
            {
                for (int i = 0; i < choices.Length; i++)
                {
                    ((ToolStripMenuItem) setAspectRatioToolStripMenuItem.DropDownItems[i]).Checked = choices[i].Freeform
                        ? hud1.Freeform
                        : !hud1.Freeform && hud1.SixteenXNine == choices[i].SixteenXNine;
                }
            };
        }

        /// <summary>
        /// The HUD's right-click HUD Style: Titan (HUD.Titan.cs) or Legacy, the HUD drawn by HUD.cs. Both take their
        /// colors from the theme, Alt Ground Color's too.
        /// </summary>
        private void AddHudStyleItems()
        {
            var choices = new[]
            {
                (Text: "Titan", Style: HudStyle.Titan),
                (Text: "Legacy", Style: HudStyle.Legacy)
            };

            var styleItem = new ToolStripMenuItem("HUD Style");
            foreach (var choice in choices)
            {
                var item = new ToolStripMenuItem(choice.Text);
                item.Click += (s, e) => SetHudStyle(choice.Style);
                styleItem.DropDownItems.Add(item);
            }

            styleItem.DropDownOpening += (s, e) =>
            {
                for (int i = 0; i < choices.Length; i++)
                    ((ToolStripMenuItem) styleItem.DropDownItems[i]).Checked = hud1.Style == choices[i].Style;
            };

            contextMenuStripHud.Items.Insert(0, styleItem);
        }

        private void SetHudStyle(HudStyle style)
        {
            hud1.Style = style;
            Settings.Instance["HUD_Style"] = style.ToString();
        }

        private void SetHudAspect(bool sixteenXNine, bool freeform)
        {
            hud1.Freeform = freeform;
            if (!freeform)
                hud1.SixteenXNine = sixteenXNine;
            Settings.Instance["HUD_SixteenXNine"] = hud1.SixteenXNine.ToString();
            Settings.Instance["HUD_Freeform"] = hud1.Freeform.ToString();

            if (MainH.Panel2.Controls.Contains(hud1))
                CenterHudInPanel(MainH.Panel2);
            hud1.doResize();
            hud1.Invalidate();
            UpdateHudSplitLock();
        }

        /// <summary>
        /// The bar under the HUD is held while the HUD is above the tabs at 4:3 or 16:9, where its shape sets the split
        /// (hud1_Resize); freeform, or swapped with the map, it moves.
        /// </summary>
        private void UpdateHudSplitLock()
        {
            bool held = hud1.Parent == SubMainLeft.Panel1 && !hud1.Freeform;
            SplitterBar.SetLocked(SubMainLeft, held);
            log.InfoFormat("HUD split bar {0} (freeform {1}, HUD above the tabs {2})", held ? "held" : "free",
                hud1.Freeform, hud1.Parent == SubMainLeft.Panel1);
        }

        private void setEKFHomeHereToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (!MainV2.comPort.BaseStream.IsOpen)
                return;

            var alt = srtm.getAltitude(MouseDownStart.Lat, MouseDownStart.Lng);

            if (alt.currenttype != srtm.tiletype.valid)
            {
                CustomMessageBox.Show("No SRTM data for this area", Strings.ERROR);
                return;
            }

            MAVLink.mavlink_set_gps_global_origin_t go = new MAVLink.mavlink_set_gps_global_origin_t()
            {
                latitude = (int) (MouseDownStart.Lat * 1e7),
                longitude = (int) (MouseDownStart.Lng * 1e7),
                altitude = (int) alt.alt * 1000, // in mm
                target_system = (byte)(MainV2.comPort.MAV.sysid)
            };

            MainV2.comPort.sendPacket(go, MainV2.comPort.MAV.sysid, MainV2.comPort.MAV.compid);
        }

        private async void setHomeHereToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (MainV2.comPort.BaseStream.IsOpen)
            {
                try
                {
                    var alt = srtm.getAltitude(MouseDownStart.Lat, MouseDownStart.Lng);

                    if (alt.currenttype != srtm.tiletype.valid && alt.currenttype != srtm.tiletype.ocean)
                    {
                        CustomMessageBox.Show("No SRTM data for this area", Strings.ERROR);
                        return;
                    }

                    if (CustomMessageBox.Show(
                            "This will reset the onboard home position (effects RTL etc). Are you Sure?",
                            "Are you sure?", CustomMessageBox.MessageBoxButtons.OKCancel) ==
                        CustomMessageBox.DialogResult.OK)
                    {
                        MainV2.comPort.doCommandInt(MainV2.comPort.sysidcurrent,
                            (byte) MainV2.comPort.compidcurrent,
                            MAVLink.MAV_CMD.DO_SET_HOME, 0, 0, 0, 0, (int)(MouseDownStart.Lat * 1e7),
                            (int)(MouseDownStart.Lng * 1e7), (float)(alt.alt));
                    }

                    await MainV2.comPort.getHomePositionAsync(MainV2.comPort.sysidcurrent,
                        (byte) MainV2.comPort.compidcurrent);
                }
                catch
                {
                    CustomMessageBox.Show(Strings.CommandFailed, Strings.ERROR);
                }
            }
        }

        private void setMapBearing()
        {
            BeginInvoke((Action) delegate { gMapControl1.Bearing = (int) ((MainV2.comPort.MAV.cs.yaw + 360) % 360); });
        }

        private void setQuickViewRowsCols(string cols, string rows)
        {
            tableLayoutPanelQuick.SuspendLayout();

            // Clear all existing controls
            tableLayoutPanelQuick.Controls.Clear();

            tableLayoutPanelQuick.ColumnCount = Math.Max(1, int.Parse(cols));
            tableLayoutPanelQuick.RowCount = Math.Max(1, int.Parse(rows));

            Settings.Instance["dashboardRows"] = tableLayoutPanelQuick.RowCount.ToString();
            Settings.Instance["dashboardCols"] = tableLayoutPanelQuick.ColumnCount.ToString();

            // Randomizer for colors
            Random random = new Random();

            // Create controls for each cell
            int controlNum = 1;
            for (int row = 0; row < tableLayoutPanelQuick.RowCount; row++)
            {
                for (int col = 0; col < tableLayoutPanelQuick.ColumnCount; col++)
                {
                    var randomColor = colorsForDefaultQuickView[random.Next(colorsForDefaultQuickView.Length)];

                    var QV = new QuickView()
                    {
                        Name = "quickView" + controlNum,
                        numberColor = randomColor,
                    };
                    controlNum++;

                    if (!MainV2.DisplayConfiguration.lockQuickView)
                        QV.DoubleClick += quickView_DoubleClick;
                    QV.ContextMenuStrip = contextMenuStripQuickView;
                    QV.Dock = DockStyle.Fill;
                    QV.numberColorBackup = QV.numberColor;
                    QV.number = 0;
                    QV.IsConnected = HasVehicleData(MainV2.comPort);

                    // Enable drag and drop for rearranging
                    QV.AllowDrop = true;
                    QV.MouseDown += QuickView_MouseDown;
                    QV.MouseMove += QuickView_MouseMove;
                    QV.DragEnter += QuickView_DragEnter;
                    QV.DragDrop += QuickView_DragDrop;

                    tableLayoutPanelQuick.Controls.Add(QV, col, row);
                }
            }
            for (int i = 0; i < tableLayoutPanelQuick.ColumnCount; i++)
            {
                if (tableLayoutPanelQuick.ColumnStyles.Count <= i)
                    tableLayoutPanelQuick.ColumnStyles.Add(new ColumnStyle());
                tableLayoutPanelQuick.ColumnStyles[i].SizeType = SizeType.Percent;
                tableLayoutPanelQuick.ColumnStyles[i].Width = 100.0f / tableLayoutPanelQuick.ColumnCount;
            }

            for (int j = 0; j < tableLayoutPanelQuick.RowCount; j++)
            {
                if (tableLayoutPanelQuick.RowStyles.Count <= j)
                    tableLayoutPanelQuick.RowStyles.Add(new RowStyle());
                tableLayoutPanelQuick.RowStyles[j].SizeType = SizeType.Percent;
                tableLayoutPanelQuick.RowStyles[j].Height = 100.0f / tableLayoutPanelQuick.RowCount;
            }

            tableLayoutPanelQuick.Controls.ForEach(a => ((Control) a).Invalidate());

            tableLayoutPanelQuick.ResumeLayout(true);
        }

        bool setupPropertyInfo(ref PropertyInfo input, string name, object source)
        {
            Type test = source.GetType();

            foreach (var field in test.GetProperties())
            {
                if (field.Name == name)
                {
                    input = field;
                    return true;
                }
            }

            return false;
        }

        private void setViewCountToolStripMenuItem_Click(object sender, EventArgs e)
        {
            string cols = "2", rows = "3";

            if (Settings.Instance["dashboardRows"] != null)
            {
                rows = Settings.Instance["dashboardRows"];
                cols = Settings.Instance["dashboardCols"];
            }

            if (InputBox.Show("Columns", "Enter number of columns to have.", ref cols) == DialogResult.OK)
            {
                if (InputBox.Show("Rows", "Enter number of rows to have.", ref rows) == DialogResult.OK)
                {
                    if (rows.IsNumber() && cols.IsNumber())
                        setQuickViewRowsCols(cols, rows);

                    Activate();
                }
            }
        }

        #region QuickView Drag and Drop / Move

        // Form that allows mouse events to pass through (click-through)
        private class DragPreviewForm : Form
        {
            protected override CreateParams CreateParams
            {
                get
                {
                    const int WS_EX_TRANSPARENT = 0x20;
                    const int WS_EX_LAYERED = 0x80000;
                    CreateParams cp = base.CreateParams;
                    cp.ExStyle |= WS_EX_TRANSPARENT | WS_EX_LAYERED;
                    return cp;
                }
            }
        }

        private void EnableQuickViewDragDrop()
        {
            foreach (Control ctrl in tableLayoutPanelQuick.Controls)
            {
                if (ctrl is QuickView qv)
                {
                    qv.AllowDrop = true;
                    qv.MouseDown -= QuickView_MouseDown;
                    qv.MouseMove -= QuickView_MouseMove;
                    qv.DragEnter -= QuickView_DragEnter;
                    qv.DragDrop -= QuickView_DragDrop;
                    qv.MouseDown += QuickView_MouseDown;
                    qv.MouseMove += QuickView_MouseMove;
                    qv.DragEnter += QuickView_DragEnter;
                    qv.DragDrop += QuickView_DragDrop;
                }
            }
        }

        private void QuickView_MouseDown(object sender, MouseEventArgs e)
        {
            if (MainV2.DisplayConfiguration.lockQuickView)
                return;

            if (e.Button == MouseButtons.Left)
            {
                _draggedQuickView = sender as QuickView;
                _dragStartPoint = e.Location;
            }
        }

        private void QuickView_MouseMove(object sender, MouseEventArgs e)
        {
            if (MainV2.DisplayConfiguration.lockQuickView)
                return;

            if (_draggedQuickView != null && e.Button == MouseButtons.Left)
            {
                // Check if we've moved far enough to start a drag
                if (Math.Abs(e.X - _dragStartPoint.X) > 10 || Math.Abs(e.Y - _dragStartPoint.Y) > 10)
                {
                    // Create visual preview that follows cursor
                    CreateDragPreview(_draggedQuickView);

                    _draggedQuickView.DoDragDrop(_draggedQuickView, DragDropEffects.Move);

                    // Clean up preview after drag ends
                    DisposeDragPreview();
                    _draggedQuickView = null;
                }
            }
        }

        private void CreateDragPreview(QuickView source)
        {
            if (_dragPreviewForm != null)
                return;

            _dragPreviewForm = new DragPreviewForm
            {
                FormBorderStyle = FormBorderStyle.None,
                ShowInTaskbar = false,
                TopMost = true,
                Size = source.Size,
                Opacity = 0.7,
                StartPosition = FormStartPosition.Manual,
                BackColor = source.BackColor
            };

            // Take a bitmap snapshot of the QuickView
            using (Bitmap bmp = new Bitmap(source.Width, source.Height))
            {
                source.DrawToBitmap(bmp, new Rectangle(0, 0, source.Width, source.Height));
                _dragPreviewForm.BackgroundImage = new Bitmap(bmp);
                _dragPreviewForm.BackgroundImageLayout = ImageLayout.Stretch;
            }

            // Position at cursor
            var cursorPos = Cursor.Position;
            _dragPreviewForm.Location = new Point(cursorPos.X - source.Width / 2, cursorPos.Y - source.Height / 2);
            _dragPreviewForm.Show();

            // Use a timer to update position during drag
            _dragPreviewTimer = new System.Windows.Forms.Timer();
            _dragPreviewTimer.Interval = 16; // ~60fps
            _dragPreviewTimer.Tick += DragPreviewTimer_Tick;
            _dragPreviewTimer.Start();
        }

        private void DragPreviewTimer_Tick(object sender, EventArgs e)
        {
            if (_dragPreviewForm != null && !_dragPreviewForm.IsDisposed)
            {
                var cursorPos = Cursor.Position;
                _dragPreviewForm.Location = new Point(
                    cursorPos.X - _dragPreviewForm.Width / 2,
                    cursorPos.Y - _dragPreviewForm.Height / 2);
            }
        }

        private void DisposeDragPreview()
        {
            if (_dragPreviewTimer != null)
            {
                _dragPreviewTimer.Stop();
                _dragPreviewTimer.Tick -= DragPreviewTimer_Tick;
                _dragPreviewTimer.Dispose();
                _dragPreviewTimer = null;
            }

            if (_dragPreviewForm != null)
            {
                if (_dragPreviewForm.BackgroundImage != null)
                {
                    _dragPreviewForm.BackgroundImage.Dispose();
                    _dragPreviewForm.BackgroundImage = null;
                }
                _dragPreviewForm.Close();
                _dragPreviewForm.Dispose();
                _dragPreviewForm = null;
            }
        }

        private void QuickView_DragEnter(object sender, DragEventArgs e)
        {
            if (MainV2.DisplayConfiguration.lockQuickView)
                return;

            if (e.Data.GetDataPresent(typeof(QuickView)))
            {
                e.Effect = DragDropEffects.Move;
            }
            else
            {
                e.Effect = DragDropEffects.None;
            }
        }

        private void QuickView_DragDrop(object sender, DragEventArgs e)
        {
            if (MainV2.DisplayConfiguration.lockQuickView)
                return;

            var targetQV = sender as QuickView;
            var sourceQV = e.Data.GetData(typeof(QuickView)) as QuickView;

            if (targetQV == null || sourceQV == null || targetQV == sourceQV)
                return;

            SwapQuickViews(sourceQV, targetQV);
        }

        private void SwapQuickViews(QuickView source, QuickView target)
        {
            // Get positions in the table layout
            var sourcePos = tableLayoutPanelQuick.GetPositionFromControl(source);
            var targetPos = tableLayoutPanelQuick.GetPositionFromControl(target);

            // Swap positions in the table
            tableLayoutPanelQuick.SuspendLayout();
            tableLayoutPanelQuick.SetCellPosition(source, targetPos);
            tableLayoutPanelQuick.SetCellPosition(target, sourcePos);
            tableLayoutPanelQuick.ResumeLayout(true);

            // Save the new arrangement
            SaveQuickViewArrangement();
        }

        private void MoveQuickView(QuickView qv, int colDelta, int rowDelta)
        {
            if (MainV2.DisplayConfiguration.lockQuickView)
                return;

            var currentPos = tableLayoutPanelQuick.GetPositionFromControl(qv);
            int newCol = currentPos.Column + colDelta;
            int newRow = currentPos.Row + rowDelta;

            // Bounds check
            if (newCol < 0 || newCol >= tableLayoutPanelQuick.ColumnCount ||
                newRow < 0 || newRow >= tableLayoutPanelQuick.RowCount)
                return;

            // Find the control at the target position
            var targetControl = tableLayoutPanelQuick.GetControlFromPosition(newCol, newRow);
            if (targetControl is QuickView targetQV)
            {
                SwapQuickViews(qv, targetQV);
            }
        }

        private void SaveQuickViewArrangement()
        {
            // Save layout dimensions
            Settings.Instance["dashboardRows"] = tableLayoutPanelQuick.RowCount.ToString();
            Settings.Instance["dashboardCols"] = tableLayoutPanelQuick.ColumnCount.ToString();

            // Clear old dashboard item settings
            for (int i = 0; i < 30; i++)
            {
                Settings.Instance.Remove("dashboardItem" + i);
            }

            // Save each QuickView as a single setting with all properties
            // Format: row|col|source|label|color|format|scale|offset|isGauge|gaugeMin|gaugeMax|isColorCoded|redValue|yellowValue|greenValue
            int itemIndex = 0;
            foreach (Control ctrl in tableLayoutPanelQuick.Controls)
            {
                if (ctrl is QuickView qv)
                {
                    var pos = tableLayoutPanelQuick.GetPositionFromControl(qv);

                    // Build the item string with all properties
                    var parts = new List<string>
                    {
                        pos.Row.ToString(),
                        pos.Column.ToString(),
                        qv.Tag?.ToString() ?? "",
                        qv.desc ?? "",
                        ColorTranslator.ToHtml(qv.numberColor),
                        qv.numberformat ?? "0.00",
                        qv.scale.ToString(),
                        qv.offset.ToString(),
                        qv.isGauge ? "1" : "0",
                        qv.gaugeMin.ToString(),
                        qv.gaugeMax.ToString(),
                        qv.isColorCoded ? "1" : "0",
                        qv.colorRedValue.ToString(),
                        qv.colorYellowValue.ToString(),
                        qv.colorGreenValue.ToString()
                    };

                    // Use pipe as delimiter since it's unlikely to appear in values
                    Settings.Instance["dashboardItem" + itemIndex] = string.Join("|", parts);

                    // Update control name based on position
                    int posIndex = pos.Row * tableLayoutPanelQuick.ColumnCount + pos.Column + 1;
                    qv.Name = "quickView" + posIndex;

                    itemIndex++;
                }
            }
        }

        private void moveLeftToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (sender is ToolStripMenuItem menuItem && menuItem.Owner is ContextMenuStrip menu)
            {
                if (menu.SourceControl is QuickView qv)
                {
                    MoveQuickView(qv, -1, 0);
                }
            }
        }

        private void moveRightToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (sender is ToolStripMenuItem menuItem && menuItem.Owner is ContextMenuStrip menu)
            {
                if (menu.SourceControl is QuickView qv)
                {
                    MoveQuickView(qv, 1, 0);
                }
            }
        }

        private void moveUpToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (sender is ToolStripMenuItem menuItem && menuItem.Owner is ContextMenuStrip menu)
            {
                if (menu.SourceControl is QuickView qv)
                {
                    MoveQuickView(qv, 0, -1);
                }
            }
        }

        private void moveDownToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (sender is ToolStripMenuItem menuItem && menuItem.Owner is ContextMenuStrip menu)
            {
                if (menu.SourceControl is QuickView qv)
                {
                    MoveQuickView(qv, 0, 1);
                }
            }
        }

        private void contextMenuStripQuickView_Opening(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (sender is ContextMenuStrip menu && menu.SourceControl is QuickView qv)
            {
                var pos = tableLayoutPanelQuick.GetPositionFromControl(qv);

                // Enable/disable move options based on position
                moveLeftToolStripMenuItem.Enabled = pos.Column > 0;
                moveRightToolStripMenuItem.Enabled = pos.Column < tableLayoutPanelQuick.ColumnCount - 1;
                moveUpToolStripMenuItem.Enabled = pos.Row > 0;
                moveDownToolStripMenuItem.Enabled = pos.Row < tableLayoutPanelQuick.RowCount - 1;
            }
        }

        private void editQuickViewToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (sender is ToolStripMenuItem menuItem && menuItem.Owner is ContextMenuStrip menu)
            {
                if (menu.SourceControl is QuickView qv)
                {
                    if (MainV2.DisplayConfiguration.lockQuickView)
                        return;

                    new QuickViewOptions(qv).ShowDialog();
                    Activate(); // Update new settings
                }
            }
        }

        private void resetQuickViewToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (sender is ToolStripMenuItem menuItem && menuItem.Owner is ContextMenuStrip menu)
            {
                if (menu.SourceControl is QuickView qv)
                {
                    if (MainV2.DisplayConfiguration.lockQuickView)
                        return;

                    var pos = tableLayoutPanelQuick.GetPositionFromControl(qv);
                    ResetQuickViewToDefault(qv, pos.Row, pos.Column);
                }
            }
        }

        private void resetAllQuickViewToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (MainV2.DisplayConfiguration.lockQuickView)
                return;

            // Load defaults from CSV and apply to all QuickViews
            var defaults = LoadQuickViewDefaultsFromCSV();
            if (defaults == null)
                return;

            tableLayoutPanelQuick.SuspendLayout();

            try
            {
                // Reset rows and columns to defaults
                int defaultRows = defaults.GetLength(0);
                int defaultCols = defaults.GetLength(1);

                // Rebuild the grid with default dimensions
                setQuickViewRowsCols(defaultCols.ToString(), defaultRows.ToString());

                // Apply defaults to each QuickView
                foreach (Control ctrl in tableLayoutPanelQuick.Controls)
                {
                    if (ctrl is QuickView qv)
                    {
                        var pos = tableLayoutPanelQuick.GetPositionFromControl(qv);
                        if (pos.Row < defaultRows && pos.Column < defaultCols)
                        {
                            var cellDefault = defaults[pos.Row, pos.Column];
                            if (cellDefault != null)
                            {
                                ApplyQuickViewDefault(qv, cellDefault);
                            }
                        }
                    }
                }

                // Save in new dashboard format
                SaveQuickViewArrangement();
            }
            finally
            {
                tableLayoutPanelQuick.ResumeLayout(true);
            }
        }

        private void ResetQuickViewToDefault(QuickView qv, int row, int col)
        {
            var parentTable = qv.Parent as TableLayoutPanel;
            parentTable?.SuspendLayout();
            qv.SuspendLayout();

            try
            {
                var defaults = LoadQuickViewDefaultsFromCSV();
                if (defaults == null || row >= defaults.GetLength(0) || col >= defaults.GetLength(1))
                {
                    // Fallback to battery_voltage if no default exists
                    qv.Tag = "battery_voltage";
                    qv.desc = MainV2.comPort.MAV.cs.GetNameandUnit("battery_voltage");
                    qv.numberformat = "0.00";
                    qv.numberColor = Color.White;
                    qv.scale = 1;
                    qv.offset = 0;
                    qv.isGauge = false;
                    BindQuickView(qv);
                    SaveQuickViewArrangement();
                    return;
                }

                var cellDefault = defaults[row, col];
                if (cellDefault != null)
                {
                    ApplyQuickViewDefault(qv, cellDefault);
                    SaveQuickViewArrangement();
                }
            }
            finally
            {
                qv.ResumeLayout(true);
                parentTable?.ResumeLayout(true);
            }
        }

        private Random _quickViewRandomColor = new Random();

        private void ApplyQuickViewDefault(QuickView qv, QuickViewDefault def)
        {
            qv.Tag = def.Field;
            qv.desc = !string.IsNullOrWhiteSpace(def.Label) ? def.Label : MainV2.comPort.MAV.cs.GetNameandUnit(def.Field);
            qv.numberformat = !string.IsNullOrWhiteSpace(def.Format) ? def.Format : "0.00";
            if (def.Color != null)
            {
                qv.numberColor = def.Color.Value;
            }
            qv.scale = def.Scale;
            qv.offset = 0;
            qv.isGauge = false;

            BindQuickView(qv);
        }

        private class QuickViewDefault
        {
            public string Field { get; set; }
            public Color? Color { get; set; }
            public string Label { get; set; }
            public double Scale { get; set; } = 1;
            public string Format { get; set; } = "0.00";
        }

        private QuickViewDefault[,] LoadQuickViewDefaultsFromCSV()
        {
            try
            {
                var assembly = System.Reflection.Assembly.GetExecutingAssembly();
                using (var stream = assembly.GetManifestResourceStream("MissionPlanner.Resources.DefaultQuickViewSettings.csv"))
                {
                    if (stream == null)
                    {
                        log.Warn("DefaultQuickViewSettings.csv not found in embedded resources");
                        return null;
                    }

                    using (var reader = new System.IO.StreamReader(stream))
                    {
                        var csvData = new List<string[]>();
                        int maxCols = 0;

                        while (!reader.EndOfStream)
                        {
                            var line = reader.ReadLine();
                            if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith("#"))
                                continue;

                            var cells = line.Split(',');
                            maxCols = Math.Max(maxCols, cells.Length);
                            csvData.Add(cells);
                        }

                        var defaults = new QuickViewDefault[csvData.Count, maxCols];
                        for (int row = 0; row < csvData.Count; row++)
                        {
                            var cells = csvData[row];
                            for (int col = 0; col < cells.Length; col++)
                            {
                                var cell = cells[col].Trim();
                                if (string.IsNullOrEmpty(cell))
                                    continue;

                                var parts = cell.Split('|');
                                var def = new QuickViewDefault
                                {
                                    Field = parts[0].Trim()
                                };

                                if (parts.Length > 1 && !string.IsNullOrWhiteSpace(parts[1]))
                                {
                                    try
                                    {
                                        def.Color = ColorTranslator.FromHtml(parts[1].Trim());
                                    }
                                    catch { }
                                }

                                if (parts.Length > 2 && !string.IsNullOrWhiteSpace(parts[2]))
                                    def.Label = parts[2].Trim();

                                if (parts.Length > 3 && double.TryParse(parts[3].Trim(), out double scale))
                                    def.Scale = scale;

                                if (parts.Length > 4 && !string.IsNullOrWhiteSpace(parts[4]))
                                    def.Format = parts[4].Trim();

                                defaults[row, col] = def;
                            }
                        }

                        return defaults;
                    }
                }
            }
            catch (Exception ex)
            {
                log.Error("Error loading QuickView defaults from CSV", ex);
                return null;
            }
        }

        #endregion

        private void SwapHud1AndMap()
        {
            if (this.huddropout)
                return;

            bool movingMapToLeft = this.SubMainLeft.Panel1.Controls.Contains(hud1);

            MainH.Panel2.SuspendLayout();
            SubMainLeft.Panel1.SuspendLayout();
            tableMap.SuspendLayout();

            if (movingMapToLeft)
            {
                Settings.Instance["HudSwap"] = "true";
                // Move HUD to the larger panel (MainH.Panel2)
                hud1.Dock = DockStyle.None;
                hud1.Anchor = AnchorStyles.None;
                MainH.Panel2.Controls.Add(hud1);
                SubMainLeft.Panel1.Controls.Add(tableMap);
                tableMap.Dock = DockStyle.Fill;
                // Center the HUD in the panel
                CenterHudInPanel(MainH.Panel2);
                MainH.Panel2.Resize += MainHPanel2_Resize;
            }
            else
            {
                Settings.Instance["HudSwap"] = "false";
                // Move HUD back to the smaller panel (SubMainLeft.Panel1)
                MainH.Panel2.Resize -= MainHPanel2_Resize;
                hud1.Dock = DockStyle.Fill;
                MainH.Panel2.Controls.Add(tableMap);
                tableMap.Dock = DockStyle.Fill;
                SubMainLeft.Panel1.Controls.Add(hud1);
            }

            tableMap.ResumeLayout(true);
            SubMainLeft.Panel1.ResumeLayout(true);
            MainH.Panel2.ResumeLayout(true);

            // When map moves to left, set SubMainLeft split ratio based on bottom panel visibility
            // 66% for map if tuning, params, or 3dmap is shown; 50% otherwise
            if (movingMapToLeft && SubMainLeft.Height > 0)
            {
                bool bottomPanelShown = _mapTabStrip.SelectedTab != null;
                double mapRatio = bottomPanelShown ? 0.66 : 0.5;

                int minSize = (int)(SubMainLeft.Height * MinSplitRatio);
                SubMainLeft.Panel1MinSize = minSize;
                SubMainLeft.Panel2MinSize = minSize;
                SubMainLeft.SplitterDistance = (int)(SubMainLeft.Height * mapRatio);
            }
            else if (!movingMapToLeft)
            {
                // HUD moving back to left - remove min size constraints
                SubMainLeft.Panel1MinSize = 0;
                SubMainLeft.Panel2MinSize = 0;
            }
        }

        private void MainHPanel2_Resize(object sender, EventArgs e)
        {
            if (MainH.Panel2.Controls.Contains(hud1))
            {
                CenterHudInPanel(MainH.Panel2);
            }
        }

        /// <summary>
        /// The HUD as large as its shape allows in <paramref name="panel"/> (the map's panel when swapped, or its own
        /// window), centered with the rest left as bars.
        /// </summary>
        private void CenterHudInPanel(Control panel)
        {
            var space = panel.ClientSize;
            // minimized: kept as it was
            if (space.Width <= 0 || space.Height <= 0)
                return;

            // freeform, it fills the panel as far as 2:1 across or 1:1 down allow, centered in the rest
            if (hud1.Freeform)
            {
                var width = Math.Min(space.Width, space.Height * 2);
                var height = Math.Min(space.Height, width);
                hud1.Size = new System.Drawing.Size(width, height);
                hud1.Location = new System.Drawing.Point((space.Width - width) / 2, (space.Height - height) / 2);
                return;
            }

            // Calculate the HUD size maintaining aspect ratio
            float aspectRatio = hud1.SixteenXNine ? 1.777f : 1.333f;
            int hudWidth = space.Width;
            int hudHeight = (int)(hudWidth / aspectRatio);

            // If calculated height exceeds panel height, calculate from height instead
            if (hudHeight > space.Height)
            {
                hudHeight = space.Height;
                hudWidth = (int)(hudHeight * aspectRatio);
            }

            hud1.Size = new System.Drawing.Size(hudWidth, hudHeight);
            hud1.Location = new System.Drawing.Point(
                (space.Width - hudWidth) / 2,
                (space.Height - hudHeight) / 2
            );
        }

        private void swapWithMapToolStripMenuItem_Click(object sender, EventArgs e)
        {
            SwapHud1AndMap();
        }

        void tabControl1_DrawItem(object sender, DrawItemEventArgs e)
        {
            var tabControl = (TabControl)sender;
            var tabPage = tabControl.TabPages[e.Index];
            var tabBounds = e.Bounds;

            // On first tab, fill the entire tab header area background
            if (e.Index == 0)
            {
                Rectangle headerRect = new Rectangle(0, 0, tabControl.Width, tabControl.ItemSize.Height + 4);
                using (var headerBrush = new SolidBrush(ThemeManager.BGColor))
                {
                    e.Graphics.FillRectangle(headerBrush, headerRect);
                }
            }

            // Use theme colors for background
            Color bgColor = ThemeManager.ControlBGColor;
            Color textColor = ThemeManager.TextColor;

            // Highlight selected tab slightly differently
            if (e.Index == tabControl.SelectedIndex)
            {
                bgColor = ThemeManager.BGColor;
            }

            // Fill background
            using (var bgBrush = new SolidBrush(bgColor))
            {
                e.Graphics.FillRectangle(bgBrush, tabBounds);
            }

            // Draw text centered
            using (var textBrush = new SolidBrush(textColor))
            {
                var textFormat = new StringFormat
                {
                    Alignment = StringAlignment.Center,
                    LineAlignment = StringAlignment.Center
                };
                e.Graphics.DrawString(tabPage.Text, e.Font, textBrush, tabBounds, textFormat);
            }
        }

        /// <summary>
        /// The tabs that started or stopped showing, under the HUD or under the map, each started or stopped as it does:
        /// there is one open on each side, and a tab is started once as it shows, not again as the other side changes.
        /// </summary>
        private void tabControl1_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_arrangingTabs)
                return;

            var showing = new HashSet<TabPage>();
            if (_themedTabStrip?.SelectedTab != null)
                showing.Add(_themedTabStrip.SelectedTab);
            if (_mapTabStrip?.SelectedTab != null)
                showing.Add(_mapTabStrip.SelectedTab);

            var was = _tabsShowing;
            _tabsShowing = showing;

            // at first, what a tab starts stopped unless it shows
            if (was == null)
            {
                was = new HashSet<TabPage>();
                foreach (var page in new[] {tabStatus, tabSwarm, tabPagemessages, tabParams, tabLiveData, tab3DMap})
                {
                    if (!showing.Contains(page))
                        TabHidden(page);
                }
            }

            foreach (var page in was.Where(a => !showing.Contains(a)).ToList())
                TabHidden(page);
            foreach (var page in showing.Where(a => !was.Contains(a)).ToList())
                TabShown(page);
        }

        // a tab's page started as it shows
        private void TabShown(TabPage tab)
        {
            if (tab == tabStatus)
            {
                _statusControl.Start();
                _statusControl.ApplyTheme();
            }
            // the aircraft list only updates while it is showing
            else if (tab == tabSwarm)
            {
                _swarmControl.Activate();
            }
            else if (tab == tabActions)
            {
                flightDataActions1.Activate();
            }
            else if (tab == tabPagemessages)
            {
                Messagetabtimer.Start();
            }
            else if (tab == tabParams)
            {
                _paramsShowing = true;
                configRawParams1.InitialTreeCollapsed = true;
                configRawParams1.Activate();
            }
            else if (tab == tabTuning)
            {
                // the vehicle's page (copter for any other firmware). Only the others are hidden, so the page the tab
                // comes up with is this one as it was left, and Activate fills it in again in place
                var firmware = MainV2.comPort.MAV.cs.firmware;
                Control page = firmware == Firmwares.ArduPlane ? configArduplane1
                    : firmware == Firmwares.ArduRover ? (Control) configArdurover1
                    : configArducopter1;

                // the tab strip moved the pages out of tabTuning into its own panel
                var pages = page.Parent;
                pages?.SuspendLayout();
                try
                {
                    foreach (var tuningPage in new Control[] {configArduplane1, configArducopter1, configArdurover1})
                        tuningPage.Visible = tuningPage == page;

                    ((IActivate) page).Activate();
                }
                finally
                {
                    pages?.ResumeLayout(true);
                }
            }
            else if (tab == tabInspector)
            {
                mavlinkInspectorControl1.Activate();
            }
            else if (tab == tabLiveData)
            {
                _liveDataShowing = true;
            }
            else if (tab == tab3DMap)
            {
                _map3DShowing = true;
                Toggle3DMap(true);
            }
            else if (tab == tabTLogs)
            {
                _logsPanel?.Activate();
            }
        }

        // a tab's page stopped as it hides
        private void TabHidden(TabPage tab)
        {
            if (tab == tabStatus)
                _statusControl.Stop();
            else if (tab == tabSwarm)
                _swarmControl.Deactivate();
            else if (tab == tabActions)
                flightDataActions1.Deactivate();
            else if (tab == tabPagemessages)
                Messagetabtimer.Stop();
            else if (tab == tabParams)
                _paramsShowing = false;
            else if (tab == tabLiveData)
                _liveDataShowing = false;
            else if (tab == tab3DMap)
            {
                _map3DShowing = false;
                Hide3DMap();
            }
            else if (tab == tabTLogs)
            {
                _logsPanel?.Deactivate();
            }
        }

        private void tabPage1_Resize(object sender, EventArgs e)
        {
            int mywidth, myheight;

            // localize it
            Control tabGauges = sender as Control;

            float scale = tabGauges.Width / (float) tabGauges.Height;

            if (scale > 0.5 && scale < 1.9)
            {
                // square
                Gvspeed.Visible = true;

                if (tabGauges.Height < tabGauges.Width)
                    myheight = tabGauges.Height / 2;
                else
                    myheight = tabGauges.Width / 2;

                Gvspeed.Height = myheight;
                Gspeed.Height = myheight;
                Galt.Height = myheight;
                Gheading.Height = myheight;

                Gvspeed.Location = new Point(0, 0);
                Gspeed.Location = new Point(Gvspeed.Right, 0);


                Galt.Location = new Point(0, Gspeed.Bottom);
                Gheading.Location = new Point(Galt.Right, Gspeed.Bottom);

                return;
            }

            if (tabGauges.Width < 500)
            {
                Gvspeed.Visible = false;
                mywidth = tabGauges.Width / 3;

                Gspeed.Height = mywidth;
                Galt.Height = mywidth;
                Gheading.Height = mywidth;

                Gspeed.Location = new Point(0, 0);
            }
            else
            {
                Gvspeed.Visible = true;
                mywidth = tabGauges.Width / 4;

                Gvspeed.Height = mywidth;
                Gspeed.Height = mywidth;
                Galt.Height = mywidth;
                Gheading.Height = mywidth;

                Gvspeed.Location = new Point(0, 0);
                Gspeed.Location = new Point(Gvspeed.Right, 0);
            }

            Galt.Location = new Point(Gspeed.Right, 0);
            Gheading.Location = new Point(Galt.Right, 0);
        }

        private void tabQuick_Resize(object sender, EventArgs e)
        {
            // Constrain dashboard to tab size - prevent it from ever going wider
            tableLayoutPanelQuick.MaximumSize = new Size(tabQuick.ClientSize.Width, tabQuick.ClientSize.Height);
            tableLayoutPanelQuick.Size = tabQuick.ClientSize;
            tableLayoutPanelQuick.AutoScroll = false;
        }

        void tabStatus_Resize(object sender, EventArgs e)
        {
        }

        private void takeOffToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (MainV2.comPort.BaseStream.IsOpen)
            {
                string alt = Settings.Instance["takeoff_alt", "5"];

                if (DialogResult.Cancel == InputBox.Show("Enter Alt", "Enter Takeoff Alt", ref alt))
                    return;

                var altf = float.Parse(alt, CultureInfo.InvariantCulture);

                Settings.Instance["takeoff_alt"] = altf.ToString();

                MainV2.comPort.setMode("GUIDED");

                try
                {
                    MainV2.comPort.doCommand(MainV2.comPort.sysidcurrent, (byte) MainV2.comPort.compidcurrent,
                        MAVLink.MAV_CMD.TAKEOFF, 0, 0, 0, 0, 0, 0, altf);
                }
                catch
                {
                    CustomMessageBox.Show(Strings.CommandFailed, Strings.ERROR);
                }
            }
        }

        private void ZedGraphTimer_Tick(object sender, EventArgs e)
        {
            try
            {
                // Make sure that the curvelist has at least one curve
                if (zg1.GraphPane.CurveList.Count <= 0)
                    return;

                // Get the first CurveItem in the graph
                LineItem curve = zg1.GraphPane.CurveList[0] as LineItem;
                if (curve == null)
                    return;

                // Get the PointPairList
                IPointListEdit list = curve.Points as IPointListEdit;
                // If this is null, it means the reference at curve.Points does not
                // support IPointListEdit, so we won't be able to modify it
                if (list == null)
                    return;

                // Time is measured in seconds
                double time = (Environment.TickCount - tickStart) / 1000.0;

                // Keep the X scale at a rolling 30 second interval, with one
                // major step between the max X value and the end of the axis
                Scale xScale = zg1.GraphPane.XAxis.Scale;
                if (time > xScale.Max - xScale.MajorStep)
                {
                    xScale.Max = time + xScale.MajorStep;
                    xScale.Min = xScale.Max - 10.0;
                }

                // Make sure the Y axis is rescaled to accommodate actual data
                zg1.AxisChange();

                // Force a redraw

                zg1.Invalidate();
            }
            catch
            {
            }
        }

        private void tracklog_Scroll(object sender, EventArgs e)
        {
            try
            {
                BUT_clear_track_Click(sender, e);

                MainV2.comPort.lastlogread = DateTime.MinValue;
                MainV2.comPort.MAV.cs.ResetInternals();

                if (MainV2.comPort.logplaybackfile != null)
                    MainV2.comPort.logplaybackfile.BaseStream.Position =
                        (long) (MainV2.comPort.logplaybackfile.BaseStream.Length * (tracklog.Value / 100.0));

                updateLogPlayPosition(false);
            }
            catch
            {
            } // ignore any invalid
        }

        private void triggerCameraToolStripMenuItem_Click(object sender, EventArgs e)
        {
            try
            {
                MainV2.comPort.setDigicamControl(true);
            }
            catch
            {
                CustomMessageBox.Show(Strings.CommandFailed, Strings.ERROR);
            }
        }

        private void TRK_zoom_Scroll(object sender, EventArgs e)
        {
            try
            {
                if (gMapControl1.MaxZoom + 1 == (double) TRK_zoom.Value)
                {
                    gMapControl1.AnimateZoom(TRK_zoom.Value - .1);
                    Zoomlevel.Value = Convert.ToDecimal(TRK_zoom.Value - .1);
                }
                else
                {
                    gMapControl1.AnimateZoom(TRK_zoom.Value);
                    Zoomlevel.Value = Convert.ToDecimal(TRK_zoom.Value);
                }

                UpdateOverlayVisibility();
            }
            catch
            {
            }
        }

        private void txt_messagebox_TextChanged(object sender, EventArgs e)
        {
            txt_messagebox.Select(txt_messagebox.Text.Length, 0);
            txt_messagebox.ScrollToCaret();
        }

        private void updateBindingSource()
        {
            //  run at 10 hz.
            if (lastscreenupdate.AddMilliseconds(100) < DateTime.UtcNow)
            {
                lock (updateBindingSourcelock)
                {
                    // this is an attempt to prevent an invoke queue on the binding update on slow machines
                    if (updateBindingSourcecount > 0)
                    {
                        if (lastscreenupdate < DateTime.UtcNow.AddSeconds(-5))
                        {
                            updateBindingSourcecount = 0;
                        }

                        return;
                    }

                    updateBindingSourcecount++;
                    updateBindingSourceThreadName = Thread.CurrentThread.Name;
                }

                if(Disposing)
                    return;

                this.BeginInvokeIfRequired(delegate
                {
                    updateBindingSourceWork();

                    lock (updateBindingSourcelock)
                    {
                        updateBindingSourcecount--;
                    }
                });
            }
        }

        private void updateBindingSourceWork()
        {
            try
            {
                if (this.Visible && !this.IsDisposed)
                {
                    // Update QuickView connection state
                    UpdateQuickViewConnectionState();

                    //Console.Write("bindingSource1 ");
                    MainV2.comPort.MAV.cs.UpdateCurrentSettings(bindingSource1.UpdateDataSource(MainV2.comPort.MAV.cs));
                    //Console.Write("bindingSourceHud ");
                    MainV2.comPort.MAV.cs.UpdateCurrentSettings(
                        bindingSourceHud.UpdateDataSource(MainV2.comPort.MAV.cs));
                    //Console.WriteLine("DONE ");

                    // the tabs showing, under the HUD and under the map (Status updates itself)
                    if (IsShowing(tabQuick))
                    {
                        MainV2.comPort.MAV.cs.UpdateCurrentSettings(
                            bindingSourceQuickTab.UpdateDataSource(MainV2.comPort.MAV.cs));
                    }

                    if (IsShowing(tabGauges) || IsShowing(tabPagePreFlight))
                    {
                        MainV2.comPort.MAV.cs.UpdateCurrentSettings(
                            bindingSourceGaugesTab.UpdateDataSource(MainV2.comPort.MAV.cs));
                    }
                }
                else
                {
                    //Console.WriteLine("Null Binding");
                    MainV2.comPort.MAV.cs.UpdateCurrentSettings(
                        bindingSourceHud.UpdateDataSource(MainV2.comPort.MAV.cs));
                }
                //if the tab is undocked we have to update it
                if (_undockedQuickForm != null && !_undockedQuickForm.IsDisposed)
                    MainV2.comPort.MAV.cs.UpdateCurrentSettings(bindingSourceQuickTab.UpdateDataSource(MainV2.comPort.MAV.cs));

                lastscreenupdate = DateTime.UtcNow;
            }
            catch (Exception ex)
            {
                log.Error(ex);
                Tracking.AddException(ex);
            }
        }

        // to prevent cross thread calls while in a draw and exception
        private void updateClearMissionRouteMarkers()
        {
            // not async
            BeginInvoke((Action) delegate
            {
                polygons.Routes.Clear();
                polygons.Markers.Clear();
                FlightPlanner.ClearMarkersExceptGuided(routes);
            });
        }

        // to prevent cross thread calls while in a draw and exception
        private void updateClearRoutes()
        {
            // not async
            BeginInvoke((Action) delegate
            {
                routes.Routes.Clear();
                routes.Routes.Add(route);
            });
        }

        private void updateClearRoutesMarkers()
        {
            BeginInvoke((Action) delegate { routes.Markers.Clear(); });
        }

        private void updateLogPlayPosition(bool updatetracklog = true)
        {
            BeginInvoke((Action) delegate
            {
                try
                {
                    if (updatetracklog && tracklog.Visible)
                    {
                        // prevent event fire
                        tracklog.ValueChanged -= tracklog_Scroll;
                        tracklog.Value = (int) (MainV2.comPort.logplaybackfile.BaseStream.Position /
                            (double) MainV2.comPort.logplaybackfile.BaseStream.Length * 100);
                        tracklog.ValueChanged += tracklog_Scroll;
                    }

                    if (lbl_logpercent.Visible)
                        lbl_logpercent.Text =
                            (MainV2.comPort.logplaybackfile.BaseStream.Position /
                             (double) MainV2.comPort.logplaybackfile.BaseStream.Length).ToString("0.00%");

                    if (lbl_playbackspeed.Visible)
                        lbl_playbackspeed.Text = "x " + LogPlayBackSpeed;
                }
                catch
                {
                }
            });
        }

        private void updateMapPosition(PointLatLng currentloc)
        {
            BeginInvoke((Action) delegate
            {
                try
                {
                    if (lastmapposchange.Second != DateTime.Now.Second)
                    {
                        if (Math.Abs(currentloc.Lat - gMapControl1.Position.Lat) > 0.0001 ||
                            Math.Abs(currentloc.Lng - gMapControl1.Position.Lng) > 0.0001)
                        {
                            gMapControl1.Position = currentloc;
                        }

                        lastmapposchange = DateTime.Now;
                    }

                    //hud1.Refresh();
                }
                catch
                {
                }
            });
        }

        private void updateMapZoom(int zoom)
        {
            BeginInvoke((Action) delegate
            {
                try
                {
                    gMapControl1.Zoom = zoom;
                }
                catch
                {
                }
            });
        }

        void UpdateOverlayVisibility()
        {
            // change overlay visability
            if (gMapControl1.ViewArea != null)
            {
                var bounds = gMapControl1.ViewArea;
                bounds.Inflate(1, 1);

                foreach (var poly in kmlpolygons.Polygons)
                {
                    if (bounds.Contains(poly.Points[0]))
                        poly.IsVisible = true;
                    else
                        poly.IsVisible = false;
                }

                if (_noFlyOverlay != null)
                {
                    // a view's size of margin on each side covers zooming out within a level and panning between passes
                    var near = gMapControl1.ViewArea;
                    near.Inflate(near.HeightLat, near.WidthLng);
                    // a pixel of the view, so shapes too small to see are left out
                    double pixelLng = gMapControl1.ViewArea.WidthLng / Math.Max(1, gMapControl1.Width);
                    double pixelLat = gMapControl1.ViewArea.HeightLat / Math.Max(1, gMapControl1.Height);

                    foreach (var poly in _noFlyOverlay.Polygons.ToArray())
                        poly.IsVisible = NoFlyShapeShown(poly, near, pixelLng, pixelLat);
                    foreach (var route in _noFlyOverlay.Routes.ToArray())
                        route.IsVisible = NoFlyShapeShown(route, near, pixelLng, pixelLat);
                }
            }
        }

        // The no-fly zones load as one overlay of shapes from around the world, and the map re-projects every visible
        // shape on each zoom change (hundreds of thousands of points), so only the shapes near the view are shown.
        private GMapOverlay _noFlyOverlay;
        private readonly Dictionary<MapRoute, RectLatLng> _noFlyBounds = new Dictionary<MapRoute, RectLatLng>();

        private bool NoFlyShapeShown(MapRoute shape, RectLatLng near, double pixelLng, double pixelLat)
        {
            if (!_noFlyBounds.TryGetValue(shape, out var bounds))
            {
                if (shape.Points.Count == 0)
                    return false;

                bounds = RectLatLng.FromLTRB(shape.Points.Min(a => a.Lng), shape.Points.Max(a => a.Lat),
                    shape.Points.Max(a => a.Lng), shape.Points.Min(a => a.Lat));
                _noFlyBounds[shape] = bounds;
            }

            return bounds.IntersectsWith(near) && (bounds.WidthLng >= pixelLng || bounds.HeightLat >= pixelLat);
        }

        private void updatePlayPauseButton(bool playing)
        {
            if (playing)
            {
                if (BUT_playlog.Text == "Pause")
                    return;

                BeginInvoke((Action) delegate
                {
                    try
                    {
                        BUT_playlog.Text = "Pause";
                    }
                    catch
                    {
                    }
                });
            }
            else
            {
                if (BUT_playlog.Text == "Play")
                    return;

                BeginInvoke((Action) delegate
                {
                    try
                    {
                        BUT_playlog.Text = "Play";
                    }
                    catch
                    {
                    }
                });
            }
        }

        private void updateRoutePosition()
        {
            // not async
            BeginInvoke((Action) delegate { gMapControl1.UpdateRouteLocalPosition(route); });
        }

        private bool IsTuningItemChecked(string fieldName)
        {
            return (list1item != null && list1item.Name == fieldName) ||
                   (list2item != null && list2item.Name == fieldName) ||
                   (list3item != null && list3item.Name == fieldName) ||
                   (list4item != null && list4item.Name == fieldName) ||
                   (list5item != null && list5item.Name == fieldName) ||
                   (list6item != null && list6item.Name == fieldName) ||
                   (list7item != null && list7item.Name == fieldName) ||
                   (list8item != null && list8item.Name == fieldName) ||
                   (list9item != null && list9item.Name == fieldName) ||
                   (list10item != null && list10item.Name == fieldName) ||
                   (list11item != null && list11item.Name == fieldName) ||
                   (list12item != null && list12item.Name == fieldName) ||
                   (list13item != null && list13item.Name == fieldName) ||
                   (list14item != null && list14item.Name == fieldName) ||
                   (list15item != null && list15item.Name == fieldName) ||
                   (list16item != null && list16item.Name == fieldName) ||
                   (list17item != null && list17item.Name == fieldName) ||
                   (list18item != null && list18item.Name == fieldName) ||
                   (list19item != null && list19item.Name == fieldName) ||
                   (list20item != null && list20item.Name == fieldName);
        }

        private void zg1_DoubleClick(object sender, EventArgs e)
        {
            var form = new Controls.DisplayThisForm(
                isChecked: IsTuningItemChecked,
                checkChangedHandler: chk_box_tunningCheckedChanged,
                mouseDownHandler: Chk_box_tunningMouseDown);
            form.Show();
        }

        private void Chk_box_tunningMouseDown(object sender, MouseEventArgs e)
        {
            tuningwasrightclick = e.Button == MouseButtons.Right;
            if (tuningwasrightclick)
            {
                var chk = sender as CheckBox;
                if (chk != null)
                    chk.Checked = !chk.Checked;
            }
        }

        private void Zoomlevel_ValueChanged(object sender, EventArgs e)
        {
            try
            {
                // animate what the user types or steps in the box, not the levels written back to it
                if (gMapControl1.MaxZoom + 1 == (double) Zoomlevel.Value)
                {
                    gMapControl1.SetZoom((double) Zoomlevel.Value - .1, Zoomlevel.ContainsFocus);
                    TRK_zoom.Value = (float)Zoomlevel.Value - (float).1;
                }
                else
                {
                    gMapControl1.SetZoom((double) Zoomlevel.Value, Zoomlevel.ContainsFocus);
                    TRK_zoom.Value = (float)Zoomlevel.Value;
                }
            }
            catch
            {
            }
        }

        private void BUT_georefimage_Click(object sender, EventArgs e)
        {
            new Georefimage().Show();
        }

        private void flyToCoordsToolStripMenuItem_Click(object sender, EventArgs e)
        {
            var location = "";
            InputBox.Show("Go to coords", "Please enter the coords 'lat;long;alt' or 'lat;long'", ref location);

            byte frame = (byte)MAVLink.MAV_FRAME.GLOBAL_RELATIVE_ALT;
            if (!MainV2.comPort.MAV.GuidedMode.Equals(new MAVLink.mavlink_mission_item_int_t()))
            {
                frame = MainV2.comPort.MAV.GuidedMode.frame;
            }
            else if (Settings.Instance.ContainsKey("guided_alt_frame"))
            {
                byte.TryParse(Settings.Instance["guided_alt_frame"], out frame);
            }

            var split = location.Split(';');

            if (split.Length == 3)
            {
                var lat = float.Parse(split[0], CultureInfo.InvariantCulture);
                var lng = float.Parse(split[1], CultureInfo.InvariantCulture);
                var alt = float.Parse(split[2], CultureInfo.InvariantCulture);

                var plla = new PointLatLngAlt(lat, lng, alt);

                Locationwp gotohere = new Locationwp();

                gotohere.id = (ushort) MAVLink.MAV_CMD.WAYPOINT;
                gotohere.alt = (float) plla.Alt / CurrentState.multiplieralt; // back to m
                gotohere.lat = (plla.Lat);
                gotohere.lng = (plla.Lng);
                gotohere.frame = frame;

                try
                {
                    MainV2.comPort.setGuidedModeWP(gotohere);
                }
                catch (Exception ex)
                {
                    CustomMessageBox.Show(Strings.CommandFailed + ex.Message, Strings.ERROR);
                }
            }
            else if (split.Length == 2)
            {
                var lat = float.Parse(split[0], CultureInfo.InvariantCulture);
                var lng = float.Parse(split[1], CultureInfo.InvariantCulture);
                var alt = srtm.getAltitude(MouseDownStart.Lat, MouseDownStart.Lng).alt / CurrentState.multiplieralt;

                var plla = new PointLatLngAlt(lat, lng, alt);

                Locationwp gotohere = new Locationwp();

                gotohere.id = (ushort) MAVLink.MAV_CMD.WAYPOINT;
                gotohere.alt = MainV2.comPort.MAV.GuidedMode.z; // back to m
                gotohere.lat = (plla.Lat);
                gotohere.lng = (plla.Lng);
                gotohere.frame = frame;

                try
                {
                    MainV2.comPort.setGuidedModeWP(gotohere);
                }
                catch (Exception ex)
                {
                    CustomMessageBox.Show(Strings.CommandFailed + ex.Message, Strings.ERROR);
                }
            }
            else
            {
                CustomMessageBox.Show(Strings.InvalidField, Strings.ERROR);
            }
        }

        private void hud1_Load(object sender, EventArgs e)
        {

        }

        private void gMapControl1_MouseUp(object sender, MouseEventArgs e)
        {
            var posstart = gMapControl1.FromLatLngToLocal(MouseDownStart);
            var MouseDownEnd = gMapControl1.FromLocalToLatLng(e.X, e.Y);
            Console.WriteLine("gMapControl1_MouseUp "+ MouseDownEnd);

            if (gMapControl1.Core.IsDragging)
                return;

            if (CurrentGMapMarker != null && CurrentGMapMarker.Tag is MAVState && MouseDownStart == MouseDownEnd && Settings.Instance.GetBoolean("ClickSwapMAV", false))
            {
                var mavstate = CurrentGMapMarker.Tag as MAVState;
                if (mavstate != null)
                {
                    MainV2.comPort = mavstate.parent;
                    MainV2.comPort.sysidcurrent = mavstate.sysid;
                    MainV2.comPort.compidcurrent = mavstate.compid;
                }
            }

            if (Math.Abs(posstart.X - e.X) <=2 && Math.Abs(posstart.Y - e.Y) <=2 && e.Button == MouseButtons.Left)
            {
               // contextMenuStripMap.Show(gMapControl1, e.Location);

                // a click on a mission waypoint goes there, once confirmed
                if (Map2DSettings.ClickWaypointGoThere && ModifierKeys == Keys.None)
                {
                    var seq = WaypointAt(e.Location);
                    if (seq != null)
                        GoToWaypoint(seq.Value);
                }
            }
        }

        private void setBatteryCellCountToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (hud1.displayCellVoltage)
            {
                hud1.displayCellVoltage = false;
                Settings.Instance["HUD_showbatterycell"] = false.ToString();
                return;
            }

            string CellCount = "4";
            int iCellCount;

            if (DialogResult.Cancel == InputBox.Show("Battery Cell Count", "Cell Count", ref CellCount))
                return;

            if (!int.TryParse(CellCount, out iCellCount))
            {
                CustomMessageBox.Show("Bad Radius");
                return;
            }
            Settings.Instance["HUD_batterycellcount"] = iCellCount.ToString();
            Settings.Instance["HUD_showbatterycell"] = true.ToString();

            hud1.displayCellVoltage = true;
            hud1.batterycellcount = iCellCount;
        }
        private bool tuningwasrightclick;

        private Form _undockedQuickForm = null;

        private void undockDockToolStripMenuItem_Click(object sender, EventArgs e)
        {
            // If already undocked, just bring the existing window to front
            if (_undockedQuickForm != null && !_undockedQuickForm.IsDisposed)
            {
                _undockedQuickForm.BringToFront();
                return;
            }

            Form dropout = new Form();
            dropout.FormBorderStyle = FormBorderStyle.Sizable;
            dropout.ShowInTaskbar = false;
            dropout.TopMost = true;
            dropout.Size = new Size(300, 450);
            dropout.Text = "Dashboard";
            dropout.BackColor = ThemeManager.BGColor;
            dropout.Icon = this.ParentForm?.Icon;

            // Create a TableLayoutPanel to hold copies of QuickViews
            var tableLayout = new TableLayoutPanel();
            tableLayout.Dock = DockStyle.Fill;
            tableLayout.BackColor = ThemeManager.BGColor;
            tableLayout.ColumnCount = tableLayoutPanelQuick.ColumnCount;
            tableLayout.RowCount = tableLayoutPanelQuick.RowCount;

            // Copy column and row styles
            tableLayout.ColumnStyles.Clear();
            foreach (ColumnStyle cs in tableLayoutPanelQuick.ColumnStyles)
                tableLayout.ColumnStyles.Add(new ColumnStyle(cs.SizeType, cs.Width));

            tableLayout.RowStyles.Clear();
            foreach (RowStyle rs in tableLayoutPanelQuick.RowStyles)
                tableLayout.RowStyles.Add(new RowStyle(rs.SizeType, rs.Height));

            // Create QuickView copies that share the same data binding
            foreach (Control ctrl in tableLayoutPanelQuick.Controls)
            {
                if (ctrl is QuickView originalQV)
                {
                    var pos = tableLayoutPanelQuick.GetPositionFromControl(originalQV);

                    var copyQV = new QuickView();
                    copyQV.Name = originalQV.Name + "_copy";
                    copyQV.desc = originalQV.desc;
                    copyQV.numberformat = originalQV.numberformat;
                    copyQV.numberColor = originalQV.numberColor;
                    copyQV.numberColorBackup = originalQV.numberColorBackup;
                    copyQV.scale = originalQV.scale;
                    copyQV.offset = originalQV.offset;
                    copyQV.isGauge = originalQV.isGauge;
                    copyQV.gaugeMin = originalQV.gaugeMin;
                    copyQV.gaugeMax = originalQV.gaugeMax;
                    copyQV.IsConnected = HasVehicleData(MainV2.comPort);
                    copyQV.Dock = DockStyle.Fill;
                    copyQV.Tag = originalQV.Tag;

                    // Bind to the same data source
                    if (originalQV.Tag != null)
                    {
                        try
                        {
                            var b = new Binding("number", bindingSourceQuickTab, (string)originalQV.Tag, true);
                            copyQV.DataBindings.Add(b);
                        }
                        catch { }
                    }

                    tableLayout.Controls.Add(copyQV, pos.Column, pos.Row);
                }
            }

            dropout.Controls.Add(tableLayout);
            dropout.FormClosed += dropoutQuick_FormClosed;
            dropout.RestoreStartupLocation();
            dropout.Show();

            _undockedQuickForm = dropout;
        }

        void dropoutQuick_FormClosed(object sender, FormClosedEventArgs e)
        {
            (sender as Form).SaveStartupLocation();
            _undockedQuickForm = null;
        }

        private void IDENT_btn_Click(object sender, EventArgs e)
        {

            MainV2.comPort.uAvionixADSBControl(int.MaxValue,
                                               (ushort)Squawk_nud.Value,
                                               /*UAVIONIX_ADSB_OUT_CONTROL_STATE*/(byte)(
                                                   8 |
                                                   (Mode_clb.GetItemChecked(0) ? 16 : 0) |
                                                   (Mode_clb.GetItemChecked(1) ? 32 : 0) |
                                                   (Mode_clb.GetItemChecked(2) ? 64 : 0) |
                                                   (Mode_clb.GetItemChecked(3) ? 128 : 0)
                                                ),
                                               0,/*UAVIONIX_ADSB_EMERGENCY_STATUS*/
                                               Encoding.ASCII.GetBytes(FlightID_tb.Text),
                                               0);
        }

        private void FlightID_tb_TextChanged(object sender, EventArgs e)
        {
            if (FlightID_tb.Text.Length > 8)
            {
                FlightID_tb.TextChanged -= new EventHandler(FlightID_tb_TextChanged);
                FlightID_tb.Text = FlightID_tb.Text.Substring(0, 8);
                FlightID_tb.TextChanged += new EventHandler(FlightID_tb_TextChanged);
            }
            MainV2.comPort.uAvionixADSBControl(int.MaxValue,
                                               (ushort)Squawk_nud.Value,
                                               /*UAVIONIX_ADSB_OUT_CONTROL_STATE*/(byte)(
                                                   (Mode_clb.GetItemChecked(0) ? 16 : 0) |
                                                   (Mode_clb.GetItemChecked(1) ? 32 : 0) |
                                                   (Mode_clb.GetItemChecked(2) ? 64 : 0) |
                                                   (Mode_clb.GetItemChecked(3) ? 128 : 0)
                                               ),
                                               0,/*UAVIONIX_ADSB_EMERGENCY_STATUS*/
                                               Encoding.ASCII.GetBytes(FlightID_tb.Text),
                                               0);
        }

        private void Squawk_nud_ValueChanged(object sender, EventArgs e)
        {
            UInt16 ones = (UInt16)(Squawk_nud.Value % 10);
            UInt16 tens = (UInt16)((Squawk_nud.Value / 10) % 10);
            UInt16 hundreds = (UInt16)((Squawk_nud.Value / 100) % 10);
            UInt16 thousands = (UInt16)((Squawk_nud.Value / 1000) % 10);

            if (ones == 9)
                ones = 7;
            if (tens == 9)
                tens = 7;
            if (hundreds == 9)
                hundreds = 7;
            if (thousands == 9)
                thousands = 7;

            if (ones > 7)
            {
                tens++;
                ones = 0;
            }
            if (tens > 7)
            {
                hundreds++;
                tens = 0;
            }
            if (hundreds > 7)
            {
                hundreds = 0;
                thousands++;
            }
            if (thousands > 7)
            {
                thousands = 7;
            }

            Squawk_nud.ValueChanged -= new EventHandler(Squawk_nud_ValueChanged);
            Squawk_nud.Value = ((thousands * 1000) + (hundreds * 100) + (tens * 10) + ones);
            Squawk_nud.ValueChanged += new EventHandler(Squawk_nud_ValueChanged);

            MainV2.comPort.uAvionixADSBControl(int.MaxValue,
                                               (ushort)Squawk_nud.Value,
                                               /*UAVIONIX_ADSB_OUT_CONTROL_STATE*/(byte)(
                                                   (Mode_clb.GetItemChecked(0) ? 16 : 0) |
                                                   (Mode_clb.GetItemChecked(1) ? 32 : 0) |
                                                   (Mode_clb.GetItemChecked(2) ? 64 : 0) |
                                                   (Mode_clb.GetItemChecked(3) ? 128 : 0)
                                               ),
                                               0,/*UAVIONIX_ADSB_EMERGENCY_STATUS*/
                                               Encoding.ASCII.GetBytes(FlightID_tb.Text),
                                               0);
        }

        private void STBY_btn_Click(object sender, EventArgs e)
        {
            Mode_clb.SetItemChecked(0, false);
            Mode_clb.SetItemChecked(1, false);
            Mode_clb.SetItemChecked(2, false);
            Mode_clb.SetItemChecked(3, false);
            MainV2.comPort.uAvionixADSBControl(int.MaxValue,
                                               (ushort)Squawk_nud.Value,
                                               /*UAVIONIX_ADSB_OUT_CONTROL_STATE*/(byte)(
                                                   (Mode_clb.GetItemChecked(0) ? 16 : 0) |
                                                   (Mode_clb.GetItemChecked(1) ? 32 : 0) |
                                                   (Mode_clb.GetItemChecked(2) ? 64 : 0) |
                                                   (Mode_clb.GetItemChecked(3) ? 128 : 0)
                                               ),
                                               0,/*UAVIONIX_ADSB_EMERGENCY_STATUS*/
                                               Encoding.ASCII.GetBytes(FlightID_tb.Text),
                                               0);
            STBY_btn.Font = new Font(STBY_btn.Font, FontStyle.Bold);
            ON_btn.Font = new Font(ON_btn.Font, FontStyle.Regular);
            ALT_btn.Font = new Font(ALT_btn.Font, FontStyle.Regular);
        }

        private void ON_btn_Click(object sender, EventArgs e)
        {
            Mode_clb.SetItemChecked(0, true);
            Mode_clb.SetItemChecked(1, false);
            Mode_clb.SetItemChecked(2, true);
            Mode_clb.SetItemChecked(3, true);
            MainV2.comPort.uAvionixADSBControl(int.MaxValue,
                                               (ushort)Squawk_nud.Value,
                                               /*UAVIONIX_ADSB_OUT_CONTROL_STATE*/(byte)(
                                                   (Mode_clb.GetItemChecked(0) ? 16 : 0) |
                                                   (Mode_clb.GetItemChecked(1) ? 32 : 0) |
                                                   (Mode_clb.GetItemChecked(2) ? 64 : 0) |
                                                   (Mode_clb.GetItemChecked(3) ? 128 : 0)
                                               ),
                                               0,/*UAVIONIX_ADSB_EMERGENCY_STATUS*/
                                               Encoding.ASCII.GetBytes(FlightID_tb.Text),
                                               0);
            STBY_btn.Font = new Font(STBY_btn.Font, FontStyle.Regular);
            ON_btn.Font = new Font(ON_btn.Font, FontStyle.Bold);
            ALT_btn.Font = new Font(ALT_btn.Font, FontStyle.Regular);
        }

        private void ALT_btn_Click(object sender, EventArgs e)
        {
            Mode_clb.SetItemChecked(0, true);
            Mode_clb.SetItemChecked(1, true);
            Mode_clb.SetItemChecked(2, true);
            Mode_clb.SetItemChecked(3, true);
            MainV2.comPort.uAvionixADSBControl(int.MaxValue,
                                               (ushort)Squawk_nud.Value,
                                               /*UAVIONIX_ADSB_OUT_CONTROL_STATE*/(byte)(
                                                   (Mode_clb.GetItemChecked(0) ? 16 : 0) |
                                                   (Mode_clb.GetItemChecked(1) ? 32 : 0) |
                                                   (Mode_clb.GetItemChecked(2) ? 64 : 0) |
                                                   (Mode_clb.GetItemChecked(3) ? 128 : 0)
                                               ),
                                               0,/*UAVIONIX_ADSB_EMERGENCY_STATUS*/
                                               Encoding.ASCII.GetBytes(FlightID_tb.Text),
                                               0);
            STBY_btn.Font = new Font(STBY_btn.Font, FontStyle.Regular);
            ON_btn.Font = new Font(ON_btn.Font, FontStyle.Regular);
            ALT_btn.Font = new Font(ALT_btn.Font, FontStyle.Bold);
        }


        private void Squawk_nud_MouseWheel(object sender, MouseEventArgs e)
        {
            NumericUpDown control = (NumericUpDown)sender;
            ((HandledMouseEventArgs)e).Handled = true;
            decimal value = control.Value + ((e.Delta > 0) ? control.Increment : -control.Increment);
            control.Value = Math.Max(control.Minimum, Math.Min(value, control.Maximum));
        }

        private void XPDRConnect_btn_Click(object sender, EventArgs e)
        {
            try
            {
                MainV2.comPort.doCommand(MAVLink.MAV_CMD.SET_MESSAGE_INTERVAL, (float) MAVLink.MAVLINK_MSG_ID.UAVIONIX_ADSB_OUT_STATUS, (float) 1000000.0, 0, 0, 0, 0, 0);
                var start = DateTime.Now;
                while (!MainV2.comPort.MAV.cs.xpdr_status_pending && (DateTime.Now - start).TotalSeconds < 3); // wait until we receive a status message
                if (MainV2.comPort.MAV.cs.xpdr_status_pending)
                {
                    updateTransponder();
                }
                else CustomMessageBox.Show("Timeout: Status message not received.");

            }
            catch (Exception ex)
            {
                CustomMessageBox.Show("Timeout.");
            }
        }

        private void updateTransponder()
        {
            if (MainV2.comPort.BaseStream == null || !MainV2.comPort.BaseStream.IsOpen)
                return;

            if (!MainV2.comPort.MAV.cs.xpdr_status_pending)
            {
                // timeout on status message
                STBY_btn.Enabled = false;
                ON_btn.Enabled = false;
                ALT_btn.Enabled = false;
                IDENT_btn.Enabled = false;
                FlightID_tb.Enabled = false;
                Squawk_nud.Enabled = false;

                if (transponderNeverConnected)
                {
                    XPDRConnect_btn.Text = "Connect To Transponder";
                    XPDRConnect_btn.Enabled = true;
                }
                else
                {
                    // if we have connected before, we should have subscribed to the status message.
                    // something must have reset the message interval (AP power cycled, etc.)
                    // so indicate that the connection reset
                    XPDRConnect_btn.Text = "Transponder Status Lost";
                    XPDRConnect_btn.Enabled = true;
                    transponderNeverConnected = true;
                }
            }
            else if (!MainV2.comPort.MAV.cs.xpdr_status_unavail)
            {
                if (transponderNeverConnected)
                {
                    // subscribe to status message on first connection
                    MainV2.comPort.doCommand(MAVLink.MAV_CMD.SET_MESSAGE_INTERVAL, (float)MAVLink.MAVLINK_MSG_ID.UAVIONIX_ADSB_OUT_STATUS, (float)1000000.0, 0, 0, 0, 0, 0);
                        transponderNeverConnected = false;
                }

                STBY_btn.Enabled = true;
                ON_btn.Enabled = true;
                ALT_btn.Enabled = true;
                IDENT_btn.Enabled = true;
                FlightID_tb.Enabled = true;
                Squawk_nud.Enabled = true;

                if (!(STBY_btn.Focused || ON_btn.Focused || ALT_btn.Focused))
                {
                    Mode_clb.SetItemChecked(0, MainV2.comPort.MAV.cs.xpdr_mode_A_enabled);
                    Mode_clb.SetItemChecked(1, MainV2.comPort.MAV.cs.xpdr_mode_C_enabled);
                    Mode_clb.SetItemChecked(2, MainV2.comPort.MAV.cs.xpdr_mode_S_enabled);
                    Mode_clb.SetItemChecked(3, MainV2.comPort.MAV.cs.xpdr_es1090_tx_enabled);
                    STBY_btn.Font = new Font(STBY_btn.Font, (!Mode_clb.GetItemChecked(0) &&
                                                             !Mode_clb.GetItemChecked(1) &&
                                                             !Mode_clb.GetItemChecked(2) &&
                                                             !Mode_clb.GetItemChecked(3)) ? FontStyle.Bold : FontStyle.Regular);
                    ON_btn.Font   = new Font(ON_btn.Font,   ( Mode_clb.GetItemChecked(0) &&
                                                             !Mode_clb.GetItemChecked(1) &&
                                                              Mode_clb.GetItemChecked(2) &&
                                                              Mode_clb.GetItemChecked(3)) ? FontStyle.Bold : FontStyle.Regular);
                    ALT_btn.Font  = new Font(ALT_btn.Font,  ( Mode_clb.GetItemChecked(0) &&
                                                              Mode_clb.GetItemChecked(1) &&
                                                              Mode_clb.GetItemChecked(2) &&
                                                              Mode_clb.GetItemChecked(3)) ? FontStyle.Bold : FontStyle.Regular);
                }

                fault_clb.SetItemChecked(0, MainV2.comPort.MAV.cs.xpdr_maint_req);
                fault_clb.SetItemChecked(1, MainV2.comPort.MAV.cs.xpdr_gps_unavail);
                fault_clb.SetItemChecked(2, MainV2.comPort.MAV.cs.xpdr_gps_no_fix);
                fault_clb.SetItemChecked(3, MainV2.comPort.MAV.cs.xpdr_adsb_tx_sys_fail);
                fault_clb.SetItemChecked(4, MainV2.comPort.MAV.cs.xpdr_airborne_status);

                if (!FlightID_tb.Focused)
                {
                    FlightID_tb.TextChanged -= new EventHandler(FlightID_tb_TextChanged);
                    FlightID_tb.Text = System.Text.Encoding.UTF8.GetString(MainV2.comPort.MAV.cs.xpdr_flight_id);
                    FlightID_tb.TextChanged += new EventHandler(FlightID_tb_TextChanged);
                }

                if (!Squawk_nud.Focused)
                {
                    Squawk_nud.ValueChanged -= new EventHandler(Squawk_nud_ValueChanged);
                    try
                    {
                        Squawk_nud.Value = (decimal)MainV2.comPort.MAV.cs.xpdr_mode_A_squawk_code;
                        // if the value is bad, we need to be able to reset it, so silent fail
                    }
                    catch
                    {
                    }
                    Squawk_nud.ValueChanged += new EventHandler(Squawk_nud_ValueChanged);
                }

                NIC_tb.Text = NIC_table[MainV2.comPort.MAV.cs.xpdr_nic];
                NACp_tb.Text = NACp_table[MainV2.comPort.MAV.cs.xpdr_nacp];

                IDENT_btn.Font = new Font(IDENT_btn.Font, MainV2.comPort.MAV.cs.xpdr_ident_active ? FontStyle.Bold : FontStyle.Regular);

                XPDRConnect_btn.Text = "Transponder Connected!";
                XPDRConnect_btn.Enabled = false;
            }
            else
            {
                STBY_btn.Enabled = false;
                ON_btn.Enabled = false;
                ALT_btn.Enabled = false;
                IDENT_btn.Enabled = false;
                FlightID_tb.Enabled = false;
                Squawk_nud.Enabled = false;

                XPDRConnect_btn.Text = "Transponder Offline";
                XPDRConnect_btn.Enabled = false;
            }
            MainV2.comPort.MAV.cs.xpdr_status_pending = false;
        }

        private void jumpToTagToolStripMenuItem_Click(object sender, EventArgs e)
        {
            string tag_str = "";
            if (InputBox.Show("Jump to Tag", "Tag Id:", ref tag_str) != DialogResult.OK)
            {
                return;
            }

            UInt16 tag;
            if (!UInt16.TryParse(tag_str, out tag) || tag < 0 || tag > 0xFFFF)
            {
                CustomMessageBox.Show("Invalid Tag. Must be a number from 0 to 65535");
                // NOTE: This is recursive to automatically re-pop up the dialog box
                // on input error for as many times as you try to enter an invalid number.
                jumpToTagToolStripMenuItem_Click(null, null);
                return;
            }

            try {
                if (!MainV2.comPort.doCommand(MAVLink.MAV_CMD.DO_JUMP_TAG, tag, 0, 0, 0, 0, 0, 0))
                {
                    CustomMessageBox.Show(Strings.CommandFailed, Strings.ERROR);
                }
            }
            catch (Exception ex)
            {
                CustomMessageBox.Show(Strings.CommandFailed + ex.ToString(), Strings.ERROR);
            }
        }

        ToolStripMenuItem gimbalVideoShowMiniMap = new ToolStripMenuItem("Mini map");
        ToolStripMenuItem gimbalVideoSwapPosition = new ToolStripMenuItem("Swap with map");
        ToolStripMenuItem gimbalVideoClose = new ToolStripMenuItem("Close");
        bool gimbalMenuHandlersInitialized = false;
        GimbalVideoControl _gimbalVideoControl;
        GimbalVideoControl gimbalVideoControl
        {
            get
            {
                // If this is the first call, create the handlers for the context menu items
                if (!gimbalMenuHandlersInitialized)
                {
                    gimbalMenuHandlersInitialized = true;
                    gimbalVideoShowMiniMap.CheckedChanged += (s, ev) =>
                    {
                        gMapControl1.Visible = gimbalVideoShowMiniMap.Checked;
                        gimbalVideoSwapPosition.Visible = gimbalVideoShowMiniMap.Checked;
                    };
                    gimbalVideoSwapPosition.Click += (s, ev) =>
                    {
                        if (gimbalVideoControl.Dock == DockStyle.None)
                        {
                            gimbalVideoFullSizedToolStripMenuItem_Click(null, null);
                        }
                        else
                        {
                            gimbalVideoMiniToolStripMenuItem_Click(null, null);
                        }
                    };
                    gimbalVideoClose.Click += (s, ev) =>
                    {
                        gimbalVideoMiniToolStripMenuItem_Click(null, null);
                        gimbalVideoControl.Visible = false;
                        gimbalVideoControl.Stop();
                        gimbalVideoControl.Dispose();
                    };
                }
                // Check if we need to construct a gimbalVideoControl
                if (_gimbalVideoControl == null || _gimbalVideoControl.IsDisposed)
                {
                    _gimbalVideoControl = new GimbalVideoControl();
                    _gimbalVideoControl.Dock = DockStyle.Fill;

                    // Add option to show/hide minimap
                    gimbalVideoShowMiniMap.CheckOnClick = true;
                    gimbalVideoShowMiniMap.Checked = true;

                    _gimbalVideoControl.VideoBoxContextMenu.Items.Add(gimbalVideoShowMiniMap);
                    _gimbalVideoControl.VideoBoxContextMenu.Items.Add(gimbalVideoSwapPosition);
                    _gimbalVideoControl.VideoBoxContextMenu.Items.Add(gimbalVideoClose);
                }

                return _gimbalVideoControl;
            }
        }

        // Resize the mini video or mini map when the container is resized
        private void splitContainer1_Panel2_Resize(object sender, EventArgs e)
        {
            bool miniVideo = MapContentPanel.Contains(_gimbalVideoControl)
                && _gimbalVideoControl?.Dock == DockStyle.None
                && _gimbalVideoControl.Visible;
            bool miniMap = gMapControl1.Dock == DockStyle.None && gMapControl1.Visible;
            if (miniVideo)
            {
                var width = (int)(MapContentPanel.Width * 0.3);
                var height = (int)(MapContentPanel.Height * 0.3);
                var aspectRatio = _gimbalVideoControl.VideoBox.Image.Width / (double)_gimbalVideoControl.VideoBox.Image.Height;
                (width, height) = (
                    Math.Min(width, (int)(height * aspectRatio)),
                    Math.Min(height, (int)(width / aspectRatio))
                );
                var x = MapContentPanel.Width - width - TRK_zoom.Width;
                var y = MapContentPanel.Height - height;
                _gimbalVideoControl.Location = new Point(x, y);
                _gimbalVideoControl.Size = new Size(width, height);
            }
            else if (miniMap)
            {
                var width = (int)(MapContentPanel.Width * 0.3);
                var height = (int)(MapContentPanel.Height * 0.3);
                var x = MapContentPanel.Width - width;
                var y = MapContentPanel.Height - height;
                gMapControl1.Location = new Point(x, y);
                gMapControl1.Size = new Size(width, height);
            }

            Invalidate();
        }

        private void gimbalVideoFullSizedToolStripMenuItem_Click(object sender, EventArgs e)
        {
            // If the gimbal video is in its own window, close it
            var containingForm = gimbalVideoControl.Parent as Form;

            // Fill the panel with the gimbal video control
            MapContentPanel.Controls.Add(gimbalVideoControl);
            gimbalVideoControl.Dock = DockStyle.Fill;
            gimbalVideoControl.BringToFront(); // Place on top of all map overlay controls
            gimbalVideoControl.Visible = true;

            // Add the map panel to the mini map panel
            gMapControl1.Dock = DockStyle.None;
            gMapControl1.BringToFront();
            gMapControl1.Visible = gimbalVideoShowMiniMap.Checked;

            // Call resize to correctly position the mini map
            splitContainer1_Panel2_Resize(null, null);

            // Reconfigure context menu controls
            gimbalVideoShowMiniMap.Visible = true;
            gimbalVideoSwapPosition.Visible = gimbalVideoShowMiniMap.Checked;
            gimbalVideoClose.Visible = true;

            containingForm?.Close();
        }

        private void gimbalVideoMiniToolStripMenuItem_Click(object sender, EventArgs e)
        {
            // If the gimbal video is in its own window, close it
            var containingForm = gimbalVideoControl.Parent as Form;

            // Fill the panel with the map
            gMapControl1.Dock = DockStyle.Fill;
            gMapControl1.Visible = true;
            gMapControl1.SendToBack(); // Behind the map overlay controls

            // Add the gimbal video control to the mini video panel
            MapContentPanel.Controls.Add(gimbalVideoControl);
            gimbalVideoControl.Dock = DockStyle.None;
            gimbalVideoControl.BringToFront();
            gimbalVideoControl.Visible = true;

            // Call resize to correctly position the mini video
            splitContainer1_Panel2_Resize(null, null);

            // Reconfigure context menu controls
            gimbalVideoShowMiniMap.Visible = false;
            gimbalVideoSwapPosition.Visible = true;
            gimbalVideoClose.Visible = true;

            containingForm?.Close();
        }

        private void gimbalVideoPopOutToolStripMenuItem_Click(object sender, EventArgs e)
        {
            // See if the gimbal video is already in its own window
            if (gimbalVideoControl.Parent is Form)
            {
                // Remove from the form and dispose the form
                // (in case the form has ended up off screen or something)
                var ParentForm = gimbalVideoControl.Parent as Form;
                ParentForm.Controls.Remove(gimbalVideoControl);
                ParentForm.Close();
            }

            // Restore the map to full sized if necessary
            gMapControl1.Dock = DockStyle.Fill;
            gMapControl1.SendToBack();
            gMapControl1.Visible = true;

            var form = new Form()
            {
                Text = "Gimbal Control",
                Size = new Size(600, 400),
                StartPosition = FormStartPosition.CenterParent
            };
            form.Controls.Add(gimbalVideoControl);
            gimbalVideoControl.Dock = DockStyle.Fill;
            gimbalVideoControl.Visible = true;

            // Reconfigure context menu controls
            gimbalVideoShowMiniMap.Visible = false;
            gimbalVideoSwapPosition.Visible = false;
            gimbalVideoClose.Visible = false;

            // Pass `this` to keep the pop-out always on top
            form.Show(this);
        }

        private void BindQuickView(QuickView qv)
        {
            qv.DataBindings.Clear();

            var fieldName = qv.Tag as string;
            var property = typeof(CurrentState).GetProperty(fieldName ?? string.Empty);
            if (property == null)
            {
                // Fallback to a safe field if the property doesn't exist
                fieldName = "battery_voltage";
                qv.Tag = fieldName;
                qv.desc = MainV2.comPort.MAV.cs.GetNameandUnit(fieldName);
            }

            try
            {
                var b = new Binding("number", bindingSourceQuickTab, fieldName, true);
                b.Format += new ConvertEventHandler(BindingTypeToNumber);
                b.Parse += new ConvertEventHandler(NumberToBindingType);
                qv.DataBindings.Add(b);
            }
            catch (Exception ex)
            {
                log.Debug(ex);
            }
        }

        // whether a port has a vehicle's data coming: an open link, or a telemetry log playing
        private static bool HasVehicleData(MAVLinkInterface port)
        {
            return port != null && (port.BaseStream?.IsOpen == true || port.logreadmode);
        }

        // the dashboard's values dimmed while no vehicle's data comes, a log playing counting as data
        private void UpdateQuickViewConnectionState()
        {
            bool isConnected = HasVehicleData(MainV2.comPort);

            foreach (Control ctrl in tableLayoutPanelQuick.Controls)
            {
                if (ctrl is QuickView qv)
                {
                    qv.IsConnected = isConnected;
                }
            }

            // Also update undocked QuickView form if it exists
            if (_undockedQuickForm != null && !_undockedQuickForm.IsDisposed)
            {
                foreach (Control ctrl in _undockedQuickForm.Controls)
                {
                    UpdateQuickViewConnectionStateRecursive(ctrl, isConnected);
                }
            }
        }

        private void UpdateQuickViewConnectionStateRecursive(Control parent, bool isConnected)
        {
            if (parent is QuickView qv)
            {
                qv.IsConnected = isConnected;
            }
            foreach (Control ctrl in parent.Controls)
            {
                UpdateQuickViewConnectionStateRecursive(ctrl, isConnected);
            }
        }

        public void RegisterCustomAction(string action, Action<string> handler, string after=null, string before=null)
        {
            if(ActionList.Contains(action))
            {
                throw new Exception($"Action {action} already exists");
            }
            int index = -1;
            if(after!=null)
            {
                var afterIndex = ActionList.IndexOf(after);
                if(afterIndex!=-1)
                {
                    index = afterIndex + 1;
                }
            }
            if(before!=null)
            {
                var beforeIndex = ActionList.IndexOf(before);
                if(beforeIndex!=-1)
                {
                    index = beforeIndex;
                }
            }
            if(index!=-1)
            {
                ActionList.Insert(index, action);
            } else
            {
                ActionList.Add(action);
            }
            CustomActions.Add(action, handler);
        }

        public bool UnregisterCustomAction(string action)
        {
            if (!CustomActions.Remove(action))
            {
                return false;
            }
            return ActionList.Remove(action);
        }
    }
}
