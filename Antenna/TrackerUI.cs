using System.Windows.Forms;
using MissionPlanner.Controls;
using MissionPlanner.Utilities;

namespace MissionPlanner.Antenna
{
    public partial class TrackerUI : UserControl, IDeactivate, IActivate
    {
        public TrackerGeneric TrackerGeneric { get; }

        public TrackerUI()
        {
            InitializeComponent();
            BuildPage();

            TrackerGeneric = new TrackerGeneric(this, () => MainV2.comPort);
        }

        public void Deactivate()
        {
            _timer.Stop();
            TrackerGeneric.Deactivate();
        }

        public void Activate()
        {
            TrackerGeneric.Activate();
            ShowPorts();
            ShowAxes();
            _timer.Start();

            ThemeManager.ApplyThemeTo(this);
        }
    }
}