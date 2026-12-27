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
        // whole phrases, as they are translated: the plan going, gone, and not gone
        private readonly string _doing, _finished, _failed, _items;
        private readonly MAVState _vehicle;

        private volatile int _done = -1, _total = -1;
        private volatile string _method = "—";

        public MissionTransferDialog(MAVLink.MAV_MISSION_TYPE type, bool write, MAVState vehicle) : base(true)
        {
            bool fence = type == MAVLink.MAV_MISSION_TYPE.FENCE, rally = type == MAVLink.MAV_MISSION_TYPE.RALLY;
            _doing = write
                ? fence ? "Writing the fence" : rally ? "Writing the rally points" : "Writing the mission"
                : fence ? "Reading the fence" : rally ? "Reading the rally points" : "Reading the mission";
            _finished = write
                ? fence ? "Fence written" : rally ? "Rally points written" : "Mission written"
                : fence ? "Fence read" : rally ? "Rally points read" : "Mission read";
            _failed = write
                ? fence ? "Fence not written" : rally ? "Rally points not written" : "Mission not written"
                : fence ? "Fence not read" : rally ? "Rally points not read" : "Mission not read";
            _items = fence ? "Fence points" : rally ? "Rally points" : "Waypoints";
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
            int done = _done, total = _total;
            // what is left to do once the items have gone
            bool after = total > 0 && done == total && !Finished && !string.IsNullOrEmpty(text);
            Head(g, Error != null ? _failed : Finished ? _finished : _doing, Finished ? 100 : percent,
                after ? text : Identity(_vehicle, _vehicle.sysid, _vehicle.compid));
            Stat(g, 0, _items, total >= 0 ? string.Format("{0:N0} / {1:N0}", done, total) : "—", ForeColor);
            Stat(g, 1, "Method", _method, ForeColor);
            LinkAndTime(g, _vehicle);
        }
    }
}
