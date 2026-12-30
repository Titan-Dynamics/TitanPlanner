using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using log4net;
using MissionPlanner.ArduPilot;

namespace MissionPlanner.Utilities
{
    /// <summary>
    /// The usage statistics of the app's own besides the flights (<see cref="FlightTracking"/>), sent through
    /// <see cref="Tracking"/>: the build every event says it came from, app_started (how the runs before ended,
    /// <see cref="AppRuns"/>, and the settings the session starts with), update_downloaded and, the next run,
    /// update_installed, log_download, and params_written for the parameter writes made close together. Nothing in
    /// them says who or where the user is: no names they gave, no text they typed, no places.
    /// </summary>
    public static class UsageStats
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        // the parameter writes counted together until there are none for this long
        static readonly TimeSpan ParamsQuiet = TimeSpan.FromSeconds(15);

        static AppRuns runs;

        static readonly object paramsSync = new object();
        static int paramsWritten, paramsFailed;
        static readonly HashSet<string> paramsNames = new HashSet<string>();
        static Timer paramsTimer;

        /// <summary>
        /// Set before the settings are read: the app's settings weren't there yet (a new install, settings brought over
        /// from another app's folder, or reset).
        /// </summary>
        public static bool FirstRun { get; set; }

        /// <summary>Set before the settings are read: the run was started by Reset All Settings.</summary>
        public static bool SettingsReset { get; set; }

        /// <summary>
        /// As the app starts, once the settings and the user agent are set: the build every event says (its version as
        /// its release is named, not the assembly's), and this run kept until it closes.
        /// </summary>
        public static void Start()
        {
            try
            {
                Tracking.productVersion = Update.GetLocalVersion().ToString();
                Tracking.Channel = Update.Channel;
#if DEBUG
                Tracking.DebugBuild = true;
#endif

                runs = new AppRuns(RunsFolder(), IsThisAppRunning);
                using (var self = Process.GetCurrentProcess())
                    runs.Start(self.Id, Tracking.productVersion);

                MAVLinkInterface.ParamWritten += name => CountParam(name, true);
                MAVLinkInterface.ParamWriteFailed += name => CountParam(name, false);
            }
            catch (Exception ex)
            {
                log.Error(ex);
            }
        }

        /// <summary>
        /// Whether the vehicle picked is on a simulator's (SITL) link, which every event says once the main window is
        /// made.
        /// </summary>
        public static bool OnSimulator()
        {
            var port = MainV2.comPort;
            return port?.BaseStream != null && port.BaseStream.IsOpen && !port.logreadmode &&
                   FlightTracking.IsSimulator(port.MAV);
        }

        /// <summary>
        /// What an exception says the app was doing: whether it was connected or playing a log, by what kind of link, and
        /// the kind, firmware and version of the vehicle picked.
        /// </summary>
        public static IDictionary<string, object> State()
        {
            var properties = new Dictionary<string, object>();
            try
            {
                var port = MainV2.comPort;
                if (port == null)
                    return properties;

                var connected = port.BaseStream != null && port.BaseStream.IsOpen;
                properties["connected"] = connected;
                properties["log_playing"] = port.logreadmode;
                if (!connected && !port.logreadmode)
                    return properties;

                var mav = port.MAV;
                var vehicle = FlightInfo.Classify(mav.aptype);
                if (connected)
                    Put(properties, "link_type", LinkType(port));
                properties["vehicle_class"] = vehicle.ToString();
                properties["firmware"] = FlightInfo.FirmwareName(mav.apname, vehicle);
                Put(properties, "firmware_version", FlightInfo.FirmwareVersion(mav.cs.version, mav.VersionString));
                properties["armed"] = mav.cs.armed;
                properties["params"] = mav.param.Count;
            }
            catch (Exception ex)
            {
                // a link closing as it is read: what was read so far
                log.Debug(ex);
            }

            return properties;
        }

        /// <summary>
        /// Once the window is up and the plugins have loaded: app_started, and update_installed after an update.
        /// </summary>
        public static void AppStarted()
        {
            try
            {
                var version = Tracking.productVersion;
                var properties = new Dictionary<string, object>
                {
                    {"first_run", FirstRun},
                    {"settings_reset", SettingsReset}
                };
                Put(properties, "migrated_from", DataFolderMigration.SettingsCopiedFrom);

                if (runs != null)
                {
                    // not known of a run before runs were kept
                    if (runs.PreviousVersion != null)
                    {
                        properties["previous_run_closed"] = runs.Unclosed.Count == 0;
                        if (runs.PreviousVersion != version)
                            properties["previous_version"] = runs.PreviousVersion;
                    }

                    if (runs.Unclosed.Count > 0)
                    {
                        properties["unclosed_runs"] = runs.Unclosed.Count;
                        Put(properties, "unclosed_version", runs.Unclosed[0]);
                    }
                }

                try
                {
                    foreach (var setting in Snapshot())
                        properties[setting.Key] = setting.Value;
                }
                catch (Exception ex)
                {
                    log.Debug(ex);
                }

                Tracking.AddEvent("app_started", properties);

                var update = runs?.TakeUpdate();
                if (update != null)
                    Tracking.AddEvent("update_installed", new Dictionary<string, object>
                    {
                        {"from_version", update.From},
                        {"to_version", update.To},
                        {"installed", update.Installed(version)},
                        {"needed_admin", update.Elevated}
                    });
            }
            catch (Exception ex)
            {
                log.Error(ex);
            }
        }

        /// <summary>
        /// As the app closes cleanly: the parameter writes still being counted sent, and this run forgotten.
        /// </summary>
        public static void Closed()
        {
            SendParams(null);
            runs?.Closed();
        }

        /// <summary>
        /// The update downloaded for the Updater (update_downloaded): how it ended, how much it fetched of how much,
        /// and how long it took. Without a download, it failed before one could start (<paramref name="failure"/>).
        /// </summary>
        public static void UpdateDownloaded(UpdateDownload download, string failure = null)
        {
            try
            {
                var properties = new Dictionary<string, object>();
                var result = "failed";
                if (download != null)
                {
                    result = download.State == FileSetDownload.Stage.Done ? "done"
                        : download.State == FileSetDownload.Stage.Canceled ? "canceled"
                        : "failed";
                    failure = failure ?? download.FailureKind;
                    properties["files"] = download.FilesToGet;
                    properties["download_bytes"] = download.Done;
                    properties["update_bytes"] = download.Total;
                    if (download.ZipLength > 0)
                        properties["zip_bytes"] = download.ZipLength;
                    properties["duration_s"] = Math.Round(download.Took.TotalSeconds, 1);
                    if (result == "done")
                        Put(properties, "to_version", NewVersion() ?? Tracking.productVersion);
                }

                properties["result"] = result;
                if (result == "failed")
                    Put(properties, "failure", failure ?? "error");

                Tracking.AddEvent("update_downloaded", properties);
            }
            catch (Exception ex)
            {
                log.Error(ex);
            }
        }

        /// <summary>
        /// An update handed to the Updater as the app closes, kept for the next run to say how it went; the file the
        /// Updater adds to when it needs admin (null if there is none).
        /// </summary>
        public static string UpdateStarting()
        {
            if (runs == null)
                return null;

            var from = Tracking.productVersion;
            runs.UpdateStarting(from, NewVersion() ?? from);
            return runs.UpdatePath;
        }

        /// <summary>
        /// Logs downloaded from the vehicle (log_download): how many of how many, how many bytes and how fast, over
        /// what link, and how it ended ("done", "canceled" or "failed", with what failed).
        /// </summary>
        public static void LogDownload(int logs, int downloaded, long bytes, TimeSpan took, string result,
            string failure)
        {
            try
            {
                var properties = new Dictionary<string, object>
                {
                    {"logs", logs},
                    {"downloaded", downloaded},
                    {"bytes", bytes},
                    {"duration_s", Math.Round(took.TotalSeconds, 1)},
                    {"result", result}
                };
                if (took.TotalSeconds >= 1)
                    properties["bytes_per_s"] = (long) Math.Round(bytes / took.TotalSeconds);
                Put(properties, "failure", failure);
                Put(properties, "link_type", LinkType(MainV2.comPort));

                Tracking.AddEvent("log_download", properties);
            }
            catch (Exception ex)
            {
                log.Error(ex);
            }
        }

        /// <summary>
        /// A theme by its name where it is one that comes with the app (.mpsystheme), else "custom": a user's theme
        /// has a name they gave it.
        /// </summary>
        public static string ThemeName(string setting)
        {
            if (string.IsNullOrEmpty(setting))
                return "default";
            return string.Equals(Path.GetExtension(setting), ".mpsystheme", StringComparison.OrdinalIgnoreCase)
                ? Path.GetFileNameWithoutExtension(setting).ToLowerInvariant()
                : "custom";
        }

        /// <summary>The settings a session starts with, in app_started.</summary>
        static Dictionary<string, object> Snapshot()
        {
            var properties = new Dictionary<string, object>
            {
                {"hud_style", Settings.Instance["HUD_Style"] == "Legacy" ? "Legacy" : "Titan"},
                {"theme", ThemeName(Settings.Instance["theme"])},
                {"language", Settings.Instance["language"] ?? "system"},
                {"joystick_configured", JoystickConfigured()}
            };
            Put(properties, "distance_units", CurrentState.DistanceUnit);
            Put(properties, "altitude_units", CurrentState.AltUnit);
            Put(properties, "speed_units", CurrentState.SpeedUnit);

            // each on its own, so one that fails leaves the rest
            try
            {
                var flightData = MainV2.instance?.FlightData;
                if (flightData != null)
                    properties["tabs_rearranged"] = flightData.TabsRearranged();
            }
            catch (Exception ex)
            {
                log.Debug(ex);
            }

            try
            {
                lock (Plugin.PluginLoader.Plugins)
                    properties["plugins"] = Plugin.PluginLoader.Plugins.Count;
            }
            catch (Exception ex)
            {
                log.Debug(ex);
            }

            return properties;
        }

        static bool JoystickConfigured()
        {
            try
            {
                var folder = Settings.GetUserDataDirectory();
                return Directory.Exists(folder) &&
                       (Directory.EnumerateFiles(folder, "joystickaxis*.xml").Any() ||
                        Directory.EnumerateFiles(folder, "joystickbuttons*.xml").Any());
            }
            catch
            {
                return false;
            }
        }

        // a write the vehicle confirmed, or one it didn't, counted with those close to it
        static void CountParam(string name, bool written)
        {
            lock (paramsSync)
            {
                if (written)
                {
                    paramsWritten++;
                    if (!string.IsNullOrEmpty(name))
                        paramsNames.Add(name);
                }
                else
                {
                    paramsFailed++;
                }

                if (paramsTimer == null)
                    paramsTimer = new Timer(SendParams);
                paramsTimer.Change(ParamsQuiet, Timeout.InfiniteTimeSpan);
            }
        }

        // params_written: the writes counted, how many the vehicle didn't confirm, and how many need a reboot
        static void SendParams(object state)
        {
            int written, failed;
            List<string> names;
            lock (paramsSync)
            {
                written = paramsWritten;
                failed = paramsFailed;
                names = paramsNames.ToList();
                paramsWritten = paramsFailed = 0;
                paramsNames.Clear();
            }

            if (written + failed == 0)
                return;

            try
            {
                var port = MainV2.comPort;
                var firmware = port?.MAV?.cs.firmware.ToString();
                var properties = new Dictionary<string, object>
                {
                    {"written", written},
                    {"failed", failed},
                    {
                        "reboot_needed",
                        names.Count(a => ParameterMetaDataRepository.GetParameterRebootRequired(a, firmware))
                    }
                };
                Put(properties, "link_type", LinkType(port));

                Tracking.AddEvent("params_written", properties);
            }
            catch (Exception ex)
            {
                log.Debug(ex);
            }
        }

        static string LinkType(MAVLinkInterface port)
        {
            try
            {
                return port?.BaseStream == null ? null : FlightInfo.LinkTypeName(port.BaseStream.GetType().Name);
            }
            catch
            {
                return null;
            }
        }

        // the version the downloaded update is of (its version.txt, next to the one it replaces)
        static string NewVersion()
        {
            try
            {
                var path = Path.Combine(Settings.GetRunningDirectory(), "version.txt.new");
                return File.Exists(path) ? File.ReadLines(path).FirstOrDefault()?.Trim() : null;
            }
            catch
            {
                return null;
            }
        }

        // the user's own, not brought over from another app's folder: kept in the local app data, as the startup's
        // compiled methods are (Program.StartMulticoreJit)
        static string RunsFolder()
        {
            var root = Settings.CustomUserDataDirectory != ""
                ? Settings.GetUserDataDirectory()
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    Settings.AppConfigName);
            return Path.Combine(root, "runs");
        }

        static bool IsThisAppRunning(int processId)
        {
            try
            {
                using (var process = Process.GetProcessById(processId))
                using (var self = Process.GetCurrentProcess())
                    return !process.HasExited && process.ProcessName == self.ProcessName;
            }
            catch
            {
                // gone
                return false;
            }
        }

        static void Put(Dictionary<string, object> properties, string name, string value)
        {
            if (!string.IsNullOrEmpty(value))
                properties[name] = value;
        }
    }
}
