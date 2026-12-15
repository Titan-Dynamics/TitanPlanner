using log4net;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MissionPlanner.Joystick
{
    /// <summary>
    /// The joysticks plugged in, listed as devices are plugged in or out: Windows' device notifications (MainV2's
    /// DeviceChanged), or /dev/input changing on Linux. A burst of notifications is listed once it settles, and again a
    /// little later, as DirectInput can list a joystick a moment after its device arrives. Each listing runs on another
    /// thread (DirectInput can take a while) and is announced on the UI thread.
    /// </summary>
    public static class JoystickDevices
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        private const int SettleMs = 500;
        private const int AgainMs = 2500;

        private static Control ui;
        private static Timer settle;
        private static Timer again;
        private static FileSystemWatcher inputWatch;

        // a listing under way, and another asked for meanwhile
        private static bool listing;
        private static bool wanted;

        /// <summary>
        /// The joysticks the last listing found, by the names JoystickBase.getDevices gives (empty until the first).
        /// </summary>
        public static IList<string> Current { get; private set; } = new List<string>();

        /// <summary>
        /// After each listing, on the UI thread, with what it found, changed or not.
        /// </summary>
        public static event Action<IList<string>> Listed;

        /// <summary>
        /// Starts listing as devices come and go, and lists them now. Called once, by the main window, whose thread the
        /// listings are announced on.
        /// </summary>
        public static void Start(MainV2 main)
        {
            if (ui != null)
                return;

            ui = main;

            settle = new Timer { Interval = SettleMs };
            settle.Tick += (s, e) =>
            {
                settle.Stop();
                Refresh();
            };
            again = new Timer { Interval = AgainMs };
            again.Tick += (s, e) =>
            {
                again.Stop();
                Refresh();
            };

            main.DeviceChanged += cause =>
            {
                // arrival and removal come for USB devices (what MainV2 registers for), and the device tree changing for
                // any device, Bluetooth controllers among them
                if (cause == MainV2.WM_DEVICECHANGE_enum.DBT_DEVICEARRIVAL ||
                    cause == MainV2.WM_DEVICECHANGE_enum.DBT_DEVICEREMOVECOMPLETE ||
                    cause == MainV2.WM_DEVICECHANGE_enum.DBT_DEVNODES_CHANGED)
                    Changed();
            };

            // Linux has no device notifications: its joysticks come and go in /dev/input/by-id
            if (JoystickBase.pid == PlatformID.Unix && Directory.Exists("/dev/input"))
            {
                try
                {
                    inputWatch = new FileSystemWatcher("/dev/input")
                    {
                        IncludeSubdirectories = true,
                        NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName
                    };
                    FileSystemEventHandler changed = (s, e) => ChangedFromAnyThread();
                    inputWatch.Created += changed;
                    inputWatch.Deleted += changed;
                    inputWatch.Renamed += (s, e) => ChangedFromAnyThread();
                    inputWatch.EnableRaisingEvents = true;
                }
                catch (Exception ex)
                {
                    log.Error(ex);
                    inputWatch?.Dispose();
                    inputWatch = null;
                }
            }

            // the ones plugged in already, once the window can be posted to
            if (main.IsHandleCreated)
                Refresh();
            else
                main.HandleCreated += (s, e) => Refresh();
        }

        /// <summary>
        /// Devices may have come or gone: listed once things settle, and again a little later.
        /// </summary>
        public static void Changed()
        {
            if (settle == null)
                return;

            settle.Stop();
            settle.Start();
            again.Stop();
            again.Start();
        }

        private static void ChangedFromAnyThread()
        {
            try
            {
                var control = ui;
                if (control != null && control.IsHandleCreated && !control.IsDisposed)
                    control.BeginInvoke((Action)Changed);
            }
            catch (InvalidOperationException)
            {
                // closing
            }
        }

        /// <summary>
        /// Lists the joysticks now, on another thread; asked again while it runs, it lists again after.
        /// </summary>
        public static void Refresh()
        {
            var control = ui;
            if (control == null)
                return;

            if (listing)
            {
                wanted = true;
                return;
            }

            listing = true;
            Task.Run(() =>
            {
                IList<string> devices = null;
                try
                {
                    devices = JoystickBase.getDevices();
                }
                catch (Exception ex)
                {
                    log.Error(ex);
                }

                try
                {
                    control.BeginInvoke((Action)(() =>
                    {
                        listing = false;

                        if (devices != null)
                        {
                            Current = devices.ToList();
                            Announce(Current);
                        }

                        if (wanted)
                        {
                            wanted = false;
                            Refresh();
                        }
                    }));
                }
                catch (InvalidOperationException)
                {
                    // closing
                }
            });
        }

        private static void Announce(IList<string> devices)
        {
            var handlers = Listed;
            if (handlers == null)
                return;

            foreach (Action<IList<string>> handler in handlers.GetInvocationList())
            {
                try
                {
                    handler(devices);
                }
                catch (Exception ex)
                {
                    log.Error(ex);
                }
            }
        }
    }
}
