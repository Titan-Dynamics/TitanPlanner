using System;
using System.Drawing;
using System.Windows.Forms;
using MissionPlanner.GCSViews.ConfigurationView;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// View Log (the FLY screen's Logs tab): the UAV Log Viewer website in a window of its own, in a WebView2 as the
    /// AM32 configurator is (<see cref="ConfigWebPage"/>, which says so with a Retry when the site can't be reached).
    /// The window is 85% of the screen's width and height, the screen's shape, in the middle of the screen the planner
    /// is on. One at a time.
    /// </summary>
    public class LogViewerWindow : Form
    {
        private const string ViewerUrl = "https://mohammadadib.github.io/UAVLogViewer/";

        // of the screen's width and height
        private const double ScreenShare = 0.85;

        private static LogViewerWindow _open;

        private readonly Page _page;

        private sealed class Page : ConfigWebPage
        {
            protected override string Url => ViewerUrl;

            protected override string UnreachableMessage =>
                "The log viewer is a website: it needs an internet connection.";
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
