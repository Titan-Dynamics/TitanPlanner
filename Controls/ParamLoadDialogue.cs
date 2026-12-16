using System.Drawing;
using System.Threading;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// The window over a connect and a parameter download (MAVLinkInterface's progress window). While parameters come
    /// it shows the vehicle (firmware, board, frame), how far it has got, and four numbers: parameters in of how many,
    /// how the list is coming (MAVFTP's file or streamed), the link's quality and the time taken. A failure stays on
    /// screen with what went wrong in place of the vehicle. Over a connect it is the same window: what the connect
    /// says and a bar.
    /// </summary>
    public class ParamLoadDialogue : WorkDialog, IParamLoadReporter
    {
        private ParamLoadProgress load;

        /// <param name="parameters">
        /// Opens tall, for a parameter download; a connect opens short, and grows if it goes on to download them.
        /// </param>
        public ParamLoadDialogue(bool parameters) : base(parameters)
        {
        }

        public void Track(ParamLoadProgress progress)
        {
            if (progress != null)
                Interlocked.CompareExchange(ref load, progress, null);
        }

        protected override double Elapsed => load?.Elapsed ?? 0;

        protected override int LingerMs => load != null ? 300 : 100;

        protected override void OnLoad(System.EventArgs e)
        {
            base.OnLoad(e);

            // the body says what and for which vehicle; the given title ("Getting Params 1") carries only the sysid
            if (Tall)
                Text = "Parameters";
        }

        protected override void OnWorkChanged()
        {
            // a connect that goes on to download the parameters
            if (load != null)
                Expand("Parameters");
        }

        protected override void PaintNumbers(Graphics g, int percent, string text)
        {
            var p = load;
            if (p == null)
            {
                PaintShort(g, percent, text);
                return;
            }

            bool done = Error == null && (Finished || p.Stage == ParamLoadStage.Done);
            Head(g, Error != null ? "Parameter download failed" : done ? "Parameters loaded" : "Loading parameters",
                p.Percent(), Identity(p.Vehicle, p.Sysid, p.Compid));
            Stat(g, 0, "Parameters",
                p.Total > 0 ? string.Format("{0:N0} / {1:N0}", p.Received, p.Total) : "—", ForeColor);
            Stat(g, 1, "Method",
                p.Method == ParamLoadMethod.Ftp ? "MAVFTP" : p.Method == ParamLoadMethod.List ? "Streamed" : "—",
                ForeColor);
            LinkAndTime(g, p.Vehicle);
        }
    }
}
