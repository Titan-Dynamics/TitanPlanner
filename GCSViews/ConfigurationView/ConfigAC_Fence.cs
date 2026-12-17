using MissionPlanner.Controls;
using System.Windows.Forms;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    public partial class ConfigAC_Fence : MyUserControl, IActivate, IDeactivate
    {
        // the bits of FENCE_TYPE, which turn its kinds on
        private const int MaxAltitude = 1, Circle = 2, Polygons = 4, MinAltitude = 8;

        private int _kinds;

        public ConfigAC_Fence()
        {
            BuildPage();
        }

        public void Activate()
        {
            _kinds = PageParams.Whole("FENCE_TYPE");
            _params.Open();
        }

        public void Deactivate()
        {
            _params.Close();
        }

        private void TurnKind(int kind, bool on)
        {
            _kinds = on ? _kinds | kind : _kinds & ~kind;
            ParamWriteQueue.Write("FENCE_TYPE", _kinds, ok =>
            {
                if (ok || IsDisposed)
                    return;
                _kinds = PageParams.Whole("FENCE_TYPE");
                _fence.LayOut();
            }, 400);
        }
    }
}
