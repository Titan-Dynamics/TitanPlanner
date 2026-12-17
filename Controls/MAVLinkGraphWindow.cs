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
        private readonly Action _stop;

        /// <param name="derivative">Whether it starts graphing the rate of change, as the graph it came from was.</param>
        public MAVLinkGraphWindow(MAVLinkInterface mav, MAVLinkFieldKey key, IEnumerable<MAVLinkFieldGraph.Sample> seed,
            bool derivative = false) : this(key.Title, derivative)
        {
            _graph.Follow(mav, key, seed);
        }

        /// <summary>
        /// A graph of what is given to it, such as a DroneCAN field (<see cref="MAVLinkFieldGraph.Add"/>): <paramref name="follow"/>
        /// starts it following, and gives what stops that as the window closes.
        /// </summary>
        public MAVLinkGraphWindow(string title, bool derivative, Func<MAVLinkFieldGraph, Action> follow) : this(title, derivative)
        {
            _stop = follow(_graph);
        }

        private MAVLinkGraphWindow(string title, bool derivative)
        {
            Text = title;
            ClientSize = new Size(720, 400);
            MinimumSize = new Size(320, 220);
            StartPosition = FormStartPosition.WindowsDefaultLocation;
            ShowInTaskbar = true;
            Icon = MainV2.instance?.Icon;

            // its own tools, and nothing to pop out to; Smooth, Best fit and Points are as last set
            _graph = new MAVLinkFieldGraph(false) {Dock = DockStyle.Fill, Derivative = derivative};
            Controls.Add(_graph);

            ThemeManager.ApplyThemeTo(this);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _stop?.Invoke();
            _graph.Stop();
            base.OnFormClosed(e);
        }
    }
}
