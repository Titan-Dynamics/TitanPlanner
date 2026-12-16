using System;
using System.Drawing;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// The window over reading a mission, a fence or rally points from the vehicle, or writing them to it, as the parameter
    /// download's is: which vehicle, how far it has got, and four numbers: the items in of how many, how they go, the link's
    /// quality and the time taken.
    /// </summary>
    public sealed class MissionTransferDialog : WorkDialog
    {
        private readonly string _plan, _items;
        private readonly bool _write;
        private readonly MAVState _vehicle;

        private volatile int _done = -1, _total = -1;
        private volatile string _method = "—";

        public MissionTransferDialog(MAVLink.MAV_MISSION_TYPE type, bool write, MAVState vehicle) : base(true)
        {
            bool fence = type == MAVLink.MAV_MISSION_TYPE.FENCE, rally = type == MAVLink.MAV_MISSION_TYPE.RALLY;
            _plan = fence ? "fence" : rally ? "rally points" : "mission";
            _items = fence ? "Fence points" : rally ? "Rally points" : "Waypoints";
            _write = write;
            _vehicle = vehicle;
            Text = write ? "Write" : "Read";
        }

        /// <summary>How the items go, in a word. From any thread.</summary>
        public string Method
        {
            set { _method = value; }
        }

        /// <summary>How many of the items have gone, of how many. From any thread.</summary>
        public void SetItems(int done, int total)
        {
            _total = total;
            _done = done;
        }

        protected override int LingerMs => 300;

        // what a read or a write throws says what went wrong, on one line here
        protected override string Describe(Exception exception)
        {
            return (exception?.GetBaseException().Message ?? "").Replace("\r", "").Replace("\n", " ").Replace("  ", " ");
        }

        // everything had gone by the time it was asked
        protected override bool IsDoneAnyway => true;

        protected override void PaintNumbers(Graphics g, int percent, string text)
        {
            string name = char.ToUpper(_plan[0]) + _plan.Substring(1), past = _write ? " written" : " read";
            int done = _done, total = _total;
            // what is left to do once the items have gone
            bool after = total > 0 && done == total && !Finished && !string.IsNullOrEmpty(text);
            Head(g, Error != null ? name + " not" + past : Finished ? name + past : (_write ? "Writing the " : "Reading the ") + _plan,
                Finished ? 100 : percent, after ? text : Identity(_vehicle, _vehicle.sysid, _vehicle.compid));
            Stat(g, 0, _items, total >= 0 ? string.Format("{0:N0} / {1:N0}", done, total) : "—", ForeColor);
            Stat(g, 1, "Method", _method, ForeColor);
            LinkAndTime(g, _vehicle);
        }
    }
}
