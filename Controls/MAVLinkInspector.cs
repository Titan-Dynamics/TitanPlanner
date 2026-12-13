using MissionPlanner.Utilities;
using System.Drawing;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// The MAVLink Inspector in a window of its own (Config, Advanced): a <see cref="MAVLinkInspectorControl"/> on a
    /// link. Graphs popped out of it are windows of their own and stay when it closes.
    /// </summary>
    public class MAVLinkInspector : Form
    {
        private readonly MAVLinkInspectorControl _inspector;

        public MAVLinkInspector(MAVLinkInterface mav)
        {
            Text = "MAVLink Inspector";
            ClientSize = new Size(960, 600);
            MinimumSize = new Size(480, 320);
            StartPosition = FormStartPosition.CenterScreen;
            Icon = MainV2.instance?.Icon;

            _inspector = new MAVLinkInspectorControl {Dock = DockStyle.Fill};
            Controls.Add(_inspector);

            ThemeManager.ApplyThemeTo(this);
            _inspector.Activate(mav);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _inspector.Deactivate();
            base.OnFormClosed(e);
        }
    }
}
