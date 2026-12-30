using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using MissionPlanner.GCSViews.ConfigurationView;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// A website in a window of its own, in a WebView2 as the AM32 configurator is (<see cref="ConfigWebPage"/>, which says
    /// so with a Retry when the site can't be reached): 85% of the screen's width and height, the screen's shape, in the
    /// middle of the screen the planner is on. The log viewer is one (<see cref="LogViewerWindow"/>), and <see cref="Open"/>
    /// shows any other site, such as a guide, one window for each, brought forward when it is asked for again. WebView2 is
    /// only for Windows: elsewhere they open in the browser.
    /// </summary>
    public class WebWindow : Form
    {
        // of the screen's width and height
        private const double ScreenShare = 0.85;

        // by their sites
        private static readonly Dictionary<string, WebWindow> Sites = new Dictionary<string, WebWindow>();

        protected WebWindow(string title, ConfigWebPage page)
        {
            Text = title;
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

            page.Dock = DockStyle.Fill;
            Controls.Add(page);
            ThemeManager.ApplyThemeTo(this);

            // the site loads once the window is up
            Shown += (s, e) => page.Activate();
        }

        /// <summary>Brings it forward, out of the taskbar if it was minimized.</summary>
        public void Raise()
        {
            if (WindowState == FormWindowState.Minimized)
                WindowState = FormWindowState.Normal;
            Activate();
        }

        /// <summary>Opens a website in a window of its own, or brings forward the one open on it.</summary>
        /// <param name="unreachable">What to say when the site doesn't answer, such as that it needs the internet.</param>
        public static void Open(string title, string url, string unreachable)
        {
            // the title in the usage statistics, which is the app's own words, not the site's
            Tracking.AddFeature("web_window", new Dictionary<string, object> {{"title", title}});

            if (!NativeLook.IsWindows)
            {
                OpenInBrowser(url);
                return;
            }

            if (Sites.TryGetValue(url, out var open) && !open.IsDisposed)
            {
                open.Raise();
                return;
            }

            var window = new WebWindow(title, new Site(url, unreachable));
            Sites[url] = window;
            window.FormClosed += (s, e) => Sites.Remove(url);
            window.Show();
        }

        /// <summary>Opens a website in the user's browser.</summary>
        public static void OpenInBrowser(string url)
        {
            try
            {
                Process.Start(new ProcessStartInfo(url) {UseShellExecute = true});
            }
            catch
            {
                // no browser to give it to
            }
        }

        private sealed class Site : ConfigWebPage
        {
            private readonly string _url, _unreachable;
            private bool _hooked;

            public Site(string url, string unreachable)
            {
                _url = url;
                _unreachable = unreachable;
            }

            protected override string Url => _url;

            protected override string UnreachableMessage => _unreachable;

            protected override void BeforeNavigate(CoreWebView2 core)
            {
                if (_hooked)
                    return;
                _hooked = true;

                // a link that opens a window of its own goes to the browser, as WebView2's would be a bare window
                core.NewWindowRequested += (s, e) =>
                {
                    e.Handled = true;
                    if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out var link) ||
                        link.Scheme != Uri.UriSchemeHttps && link.Scheme != Uri.UriSchemeHttp)
                        return;
                    WebWindow.OpenInBrowser(link.AbsoluteUri);
                };
            }
        }
    }
}
