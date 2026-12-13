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

        /// <param name="derivative">Whether it starts graphing the rate of change, as the graph it came from was.</param>
        public MAVLinkGraphWindow(MAVLinkInterface mav, MAVLinkFieldKey key, IEnumerable<MAVLinkFieldGraph.Sample> seed,
            bool derivative = false)
        {
            Text = key.Title;
            ClientSize = new Size(720, 400);
            MinimumSize = new Size(320, 220);
            StartPosition = FormStartPosition.WindowsDefaultLocation;
            ShowInTaskbar = true;
            Icon = MainV2.instance?.Icon;

            // its own tools, and nothing to pop out to; Smooth, Best fit and Points are as last set
            _graph = new MAVLinkFieldGraph(false) {Dock = DockStyle.Fill, Derivative = derivative};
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
