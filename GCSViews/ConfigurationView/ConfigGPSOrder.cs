using MissionPlanner.Controls;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    public partial class ConfigGPSOrder : MyUserControl, IActivate
    {
        // the node set to be each of the two GPSs, 0 for whichever answers first
        private static readonly string[] Override = {"GPS1_CAN_OVRIDE", "GPS2_CAN_OVRIDE"};

        // the node each is now (GPS_CAN_NODEID1/2 on older firmware)
        private static readonly string[][] Detected =
            {new[] {"GPS1_CAN_NODEID", "GPS_CAN_NODEID1"}, new[] {"GPS2_CAN_NODEID", "GPS_CAN_NODEID2"}};

        // what is on its way to the vehicle: it shows at once
        private readonly Dictionary<string, int> _writing = new Dictionary<string, int>();

        public ConfigGPSOrder()
        {
            BuildPage();
        }

        public void Activate()
        {
            ShowOrder();
        }

        private static bool Has(int gps)
        {
            return MainV2.comPort.MAV.param.ContainsKey(Override[gps]);
        }

        private int Set(int gps)
        {
            return _writing.TryGetValue(Override[gps], out int node) ? node : PageParams.Whole(Override[gps]);
        }

        private static int Found(int gps)
        {
            return PageParams.Whole(Detected[gps]);
        }

        /// <summary>The nodes there are to pick from: those set and those that have answered.</summary>
        private IEnumerable<int> Nodes()
        {
            return new[] {Set(0), Set(1), Found(0), Found(1)}.Where(a => a != 0).Distinct().OrderBy(a => a);
        }

        private void Pick(int gps, int node)
        {
            int other = 1 - gps, was = Set(gps);
            if (node == was)
                return;
            // one node can't be both, so they change places
            if (node != 0 && Has(other) && Set(other) == node)
                Write(other, was);
            Write(gps, node);
        }

        private void Write(int gps, int node)
        {
            _writing[Override[gps]] = node;
            ParamWriteQueue.Write(Override[gps], node, ok =>
            {
                _writing.Remove(Override[gps]);
                if (IsDisposed)
                    return;
                if (ok)
                    _reboot.Visible = true;
                ShowOrder();
            });
        }
    }
}
