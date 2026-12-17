using MissionPlanner.Controls;
using System;
using System.Windows.Forms;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    public partial class ConfigHWRangeFinder : MyUserControl, IActivate, IDeactivate
    {
        // its type was just picked, and its range isn't set yet
        private bool _newTeraRanger;

        public ConfigHWRangeFinder()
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

        private void CMB_sonartype_SelectedIndexChanged(object sender, EventArgs e)
        {
            _newTeraRanger = Equals(((MavlinkComboBox) sender).SelectedValue, TeraRanger);
        }

        // what a TeraRanger One measures: from 20 cm to 10 m
        private void SetTeraRangerRange()
        {
            if (!_newTeraRanger || Type != TeraRanger)
                return;

            foreach (var (name, meters) in new[] {("MIN", 0.2), ("MAX", 10.0)})
            {
                if (Param.ContainsKey(_prefix + name))
                    ParamWriteQueue.Write(_prefix + name, meters, ok => _sensor.ReadParams());
                else if (Param.ContainsKey(_prefix + name + "_CM"))
                    ParamWriteQueue.Write(_prefix + name + "_CM", meters * 100, ok => _sensor.ReadParams());
                else
                    // not here yet
                    return;
            }

            _newTeraRanger = false;
        }
    }
}
