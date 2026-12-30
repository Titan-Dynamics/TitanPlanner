using System;
using System.IO;
using Microsoft.Web.WebView2.Core;
using MissionPlanner.GCSViews.ConfigurationView;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// View Log (the FLY screen's Logs tab) asks for a log and opens it here (<see cref="ShowLog"/>): the UAV Log Viewer
    /// website in a window of its own (<see cref="WebWindow"/>). One at a time.
    /// <para>
    /// <see cref="ShowLog"/> opens it on a log already chosen here: the log's folder is served to the page at
    /// https://<see cref="LogsHost"/>/ (a WebView2 virtual host, readable by the viewer although it is another site),
    /// and the viewer opens <c>?file=https://LogsHost/name.bin</c>, as it opens any log at a URL. Nothing is uploaded.
    /// </para>
    /// </summary>
    public class LogViewerWindow : WebWindow
    {
        private const string ViewerUrl = "https://titan-dynamics.github.io/UAVLogViewer/";

        // a name no real site has (.example is reserved), for the folder of the log shown
        private const string LogsHost = "logs.titanplanner.example";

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
            Tracking.AddFeature("log_viewer");
            if (!NativeLook.IsWindows)
            {
                OpenInBrowser(ViewerUrl);
                return;
            }

            if (_open == null || _open.IsDisposed)
            {
                _open = new LogViewerWindow();
                _open.Show();
                return;
            }

            _open.Raise();
        }

        /// <summary>
        /// Opens the log viewer on a log file (.bin, .tlog), or shows that log in the viewer that is open (the viewer
        /// holds one log: the page loads again). In the browser, where it isn't Windows, the log is picked there.
        /// </summary>
        public static void ShowLog(string path)
        {
            Tracking.AddFeature("log_viewer");
            if (!NativeLook.IsWindows)
            {
                OpenInBrowser(ViewerUrl);
                return;
            }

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

        private LogViewerWindow() : this(new Page())
        {
        }

        private LogViewerWindow(Page page) : base("Log Viewer", page)
        {
            _page = page;
            FormClosed += (s, e) => _open = null;
        }
    }
}
