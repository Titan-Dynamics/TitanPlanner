using MissionPlanner.Utilities;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// A MAVLink field's graph in a window of its own, popped out of the MAVLink Inspector. It has no owner, so it stays
    /// up when the inspector (or the screen holding it) is hidden, minimized or closed, and as many can be open as
    /// there are fields to watch. Its title names the field, the message, and the system and component sending it.
    /// </summary>
    public class MAVLinkGraphWindow : Form
    {
        private readonly MAVLinkFieldGraph _graph;

        public MAVLinkGraphWindow(MAVLinkInterface mav, MAVLinkFieldKey key, IEnumerable<MAVLinkFieldGraph.Sample> seed)
        {
            Text = key.Title;
            ClientSize = new Size(720, 400);
            MinimumSize = new Size(320, 220);
            StartPosition = FormStartPosition.WindowsDefaultLocation;
            ShowInTaskbar = true;
            Icon = MainV2.instance?.Icon;

            // its own Points box, as the window's title names the field
            _graph = new MAVLinkFieldGraph(true) {Dock = DockStyle.Fill};
            Controls.Add(_graph);

            ThemeManager.ApplyThemeTo(this);
            _graph.Follow(mav, key, seed);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _graph.Stop();
            base.OnFormClosed(e);
        }
    }
}
