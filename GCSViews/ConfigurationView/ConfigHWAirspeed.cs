using MissionPlanner.Controls;
using System.Windows.Forms;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    public partial class ConfigHWAirspeed : MyUserControl, IActivate, IDeactivate
    {
        public ConfigHWAirspeed()
        {
            BuildPage();
        }

        public void Activate()
        {
            if (MainV2.comPort.BaseStream?.IsOpen != true)
            {
                Enabled = false;
                return;
            }

            Enabled = true;
            _params.Open();
            _timer.Start();
        }

        public void Deactivate()
        {
            _timer.Stop();
            _params.Close();
        }
    }
}
