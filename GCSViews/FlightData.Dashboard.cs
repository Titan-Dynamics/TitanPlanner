using System.Drawing;
using System.Windows.Forms;
using MissionPlanner.Controls;
using MissionPlanner.Utilities;

namespace MissionPlanner.GCSViews
{
    // The Dashboard tab (Controls/Dashboard): its tiles, read ten times a second while the tab or its window shows
    public partial class FlightData
    {
        private readonly DashboardData _dashboardData = new DashboardData();
        private Form _dashboardWindow;

        /// <summary>The dashboard's tiles, which the Warning Manager colors.</summary>
        public DashboardData DashboardData => _dashboardData;

        private void BuildDashboard()
        {
            _dashboardData.Load();
            tabQuick.Controls.Clear();
            tabQuick.Controls.Add(new Dashboard(_dashboardData) {Dock = DockStyle.Fill, Undock = UndockDashboard});
        }

        // the tiles read again where they show
        private void UpdateDashboard()
        {
            bool docked = Visible && IsShowing(tabQuick);
            bool window = _dashboardWindow != null && !_dashboardWindow.IsDisposed;
            if (docked || window)
                _dashboardData.Update(MainV2.comPort.MAV.cs, HasVehicleData(MainV2.comPort));
        }

        // the tiles in a window of their own, over the others, which keeps its place
        private void UndockDashboard()
        {
            if (_dashboardWindow != null && !_dashboardWindow.IsDisposed)
            {
                _dashboardWindow.Activate();
                return;
            }

            var window = new Form
            {
                // without a taskbar button, it is closed rather than minimized
                Text = "Dashboard", FormBorderStyle = FormBorderStyle.Sizable, ShowInTaskbar = false, MinimizeBox = false, TopMost = true,
                Size = new Size(640, 360), Icon = ParentForm?.Icon, StartPosition = FormStartPosition.CenterScreen
            };
            window.Controls.Add(new Dashboard(_dashboardData) {Dock = DockStyle.Fill});
            ThemeManager.ApplyThemeTo(window);
            window.RestoreStartupLocation();
            window.FormClosed += (s, e) =>
            {
                window.SaveStartupLocation();
                _dashboardWindow = null;
            };
            _dashboardWindow = window;
            window.Show();
        }
    }
}
