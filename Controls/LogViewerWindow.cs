using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using MissionPlanner.GCSViews.ConfigurationView;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// View Log (the FLY screen's Logs tab) asks for a log and opens it here (<see cref="ShowLog"/>): the UAV Log Viewer
    /// website in a window of its own, in a WebView2 as the
    /// AM32 configurator is (<see cref="ConfigWebPage"/>, which says so with a Retry when the site can't be reached).
    /// The window is 85% of the screen's width and height, the screen's shape, in the middle of the screen the planner
    /// is on. One at a time.
    /// <para>
    /// <see cref="ShowLog"/> opens it on a log already chosen here: the log's folder is served to the page at
    /// https://<see cref="LogsHost"/>/ (a WebView2 virtual host, readable by the viewer although it is another site),
    /// and the viewer opens <c>?file=https://LogsHost/name.bin</c>, as it opens any log at a URL. Nothing is uploaded.
    /// </para>
    /// </summary>
    public class LogViewerWindow : Form
    {
        private const string ViewerUrl = "https://titan-dynamics.github.io/UAVLogViewer/";

        // a name no real site has (.example is reserved), for the folder of the log shown
        private const string LogsHost = "logs.titanplanner.example";

        // of the screen's width and height
        private const double ScreenShare = 0.85;

        private static LogViewerWindow _open;

        private readonly Page _page;

        private sealed class Page : ConfigWebPage
        {
            // the log to open (.bin, .tlog, DJI .txt); null for the viewer's own file picker
            private string logPath;

            protected override string Url => logPath == null
                ? ViewerUrl
                : ViewerUrl + "?file=" + Uri.EscapeDataString(
                    "https://" + LogsHost + "/" + Uri.EscapeDataString(Path.GetFileName(logPath)));

            protected override string UnreachableMessage =>
                "The log viewer is a website: it needs an internet connection.";

            /// <summary>Shows this log: at once, or when the page first loads.</summary>
            public void Open(string path, bool loadNow)
            {
                logPath = Path.GetFullPath(path);
                if (loadNow)
                    Reload();
            }

            protected override void BeforeNavigate(CoreWebView2 core)
            {
                if (logPath == null)
                    return;
                try
                {
                    core.ClearVirtualHostNameToFolderMapping(LogsHost);
                }
                catch (ArgumentException)
                {
                    // not mapped yet
                }

                // Allow: the viewer, another origin, may read it (as if it sent Access-Control-Allow-Origin: *)
                core.SetVirtualHostNameToFolderMapping(LogsHost, Path.GetDirectoryName(logPath),
                    CoreWebView2HostResourceAccessKind.Allow);
            }
        }

        /// <summary>Opens the log viewer, or brings it forward if it is open.</summary>
        public static void ShowWindow()
        {
            if (_open == null || _open.IsDisposed)
            {
                _open = new LogViewerWindow();
                _open.Show();
                return;
            }

            if (_open.WindowState == FormWindowState.Minimized)
                _open.WindowState = FormWindowState.Normal;
            _open.Activate();
        }

        /// <summary>
        /// Opens the log viewer on a log file (.bin, .tlog), or shows that log in the viewer that is open (the viewer
        /// holds one log: the page loads again).
        /// </summary>
        public static void ShowLog(string path)
        {
            if (_open == null || _open.IsDisposed)
            {
                _open = new LogViewerWindow();
                // the page loads, with the log, once the window is shown (Shown)
                _open._page.Open(path, loadNow: false);
                _open.Text = LogTitle(path);
                _open.Show();
                return;
            }

            _open._page.Open(path, loadNow: true);
            _open.Text = LogTitle(path);
            ShowWindow();
        }

        private static string LogTitle(string path) => "Log Viewer \u2014 " + Path.GetFileName(path);

        private LogViewerWindow()
        {
            Text = "Log Viewer";
            Icon = MainV2.instance?.Icon;
            ShowInTaskbar = true;
            MinimumSize = new Size(640, 400);
            StartPosition = FormStartPosition.Manual;

            var screen = MainV2.instance != null ? Screen.FromControl(MainV2.instance) : Screen.PrimaryScreen;
            var area = screen.WorkingArea;
            var size = new Size((int) (screen.Bounds.Width * ScreenShare), (int) (screen.Bounds.Height * ScreenShare));
            size = new Size(Math.Min(size.Width, area.Width), Math.Min(size.Height, area.Height));
            Bounds = new Rectangle(area.Left + (area.Width - size.Width) / 2, area.Top + (area.Height - size.Height) / 2,
                size.Width, size.Height);

            _page = new Page {Dock = DockStyle.Fill};
            Controls.Add(_page);
            ThemeManager.ApplyThemeTo(this);

            // the site loads once the window is up
            Shown += (s, e) => _page.Activate();
            FormClosed += (s, e) => _open = null;
        }
    }
}
