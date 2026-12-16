using MissionPlanner.Utilities;
using System;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// The window over a download (<see cref="FileSetDownload"/>, <see cref="UpdateDownload"/>), drawn as the parameter
    /// download's (ParamLoadDialogue): what it is fetching and how far it has got, the file now coming and its size,
    /// and four numbers: files, megabytes, speed and the time left. It runs the download from when it shows; the X or
    /// Escape cancels it, and the window goes when it is done. A failure stays on screen with what went wrong until
    /// closed.
    /// </summary>
    public class DownloadDialog : ProgressWindow
    {
        // the speed over the last few seconds, not since the start
        private const double SpeedWindowSeconds = 3;

        private readonly IDownloadProgress _download;
        // the title for each stage
        private readonly string _checking, _downloading, _done, _upToDate, _failed;
        private readonly CancellationTokenSource _cancel = new CancellationTokenSource();
        private readonly System.Windows.Forms.Timer _timer;

        private bool _running;
        private bool _mayClose;

        // the speed's samples: bytes at a time
        private long _speedBytes;
        private DateTime _speedTime;
        private double _speed;

        /// <param name="what">What is being fetched, for the title ("SITL").</param>
        public DownloadDialog(string what, IDownloadProgress download)
            : this(download, "Checking " + what, "Downloading " + what, what + " downloaded", what + " is up to date",
                what + " download failed")
        {
        }

        /// <param name="upToDate">The title when it is done with nothing to fetch.</param>
        public DownloadDialog(IDownloadProgress download, string checking, string downloading, string done,
            string upToDate, string failed)
        {
            _download = download;
            _checking = checking;
            _downloading = downloading;
            _done = done;
            _upToDate = upToDate;
            _failed = failed;

            Text = "Download";
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(Wide, TallHeight);

            _timer = new System.Windows.Forms.Timer { Interval = 50 };
            _timer.Tick += (s, e) => Tick();

            ThemeManager.ApplyThemeTo(this);
        }

        protected override async void OnShown(EventArgs e)
        {
            base.OnShown(e);
            _timer.Start();
            _running = true;

            try
            {
                await _download.RunAsync(_cancel.Token);
            }
            finally
            {
                _running = false;
            }

            Invalidate();
            switch (_download.State)
            {
                case FileSetDownload.Stage.Done:
                    // a moment at full, then away
                    await Task.Delay(250);
                    CloseNow();
                    break;
                case FileSetDownload.Stage.Canceled:
                    CloseNow();
                    break;
                // failed: stays, saying why, until closed
            }
        }

        private void CloseNow()
        {
            _mayClose = true;
            if (!IsDisposed)
                Close();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                Close();
                return true;
            }

            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // closing while it runs cancels it, and the window goes once it has stopped
            if (!_mayClose && _running)
            {
                e.Cancel = true;
                _cancel.Cancel();
                Invalidate();
            }

            base.OnFormClosing(e);
        }

        private void Tick()
        {
            if (IsDisposed)
                return;

            // the speed, from the bytes over the last few seconds
            var now = DateTime.UtcNow;
            var done = _download.Done;
            if (_speedTime == DateTime.MinValue || _download.State != FileSetDownload.Stage.Downloading)
            {
                _speedTime = now;
                _speedBytes = done;
            }
            else
            {
                var seconds = (now - _speedTime).TotalSeconds;
                if (seconds >= 0.5)
                {
                    var sample = (done - _speedBytes) / seconds;
                    _speed = _speed <= 0 ? sample : _speed + (sample - _speed) * Math.Min(1, seconds / SpeedWindowSeconds);
                    _speedTime = now;
                    _speedBytes = done;
                }
            }

            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            using (var back = new SolidBrush(BackColor))
                g.FillRectangle(back, ClientRectangle);

            int width = ClientSize.Width - Pad * 2;
            var state = _download.State;
            var failed = state == FileSetDownload.Stage.Failed;
            var canceling = _cancel.IsCancellationRequested;
            var percent = _download.Percent;

            // what this is, and how far it has got
            string title;
            if (failed)
                title = _failed;
            else if (state == FileSetDownload.Stage.Checking)
                title = _checking;
            else if (state == FileSetDownload.Stage.Done)
                title = _download.FilesToGet == 0 ? _upToDate : _done;
            else
                title = _downloading;
            Draw(g, title, TitleFont, ForeColor, new Rectangle(Pad, 14, width - 70, 26));
            if (percent >= 0 && state != FileSetDownload.Stage.Checking)
                Draw(g, percent + "%", TitleFont, failed ? Bad : Accent, new Rectangle(Pad + width - 70, 14, 70, 26),
                    TextFormatFlags.Right);

            // the file coming, or what went wrong
            string line;
            if (failed)
                line = _download.Error;
            else if (canceling)
                line = "Canceling...";
            else if (state == FileSetDownload.Stage.Checking)
                line = _download.CheckingLine;
            else if (_download.Current != null)
                line = _download.Current + "  ·  " + FileSetDownload.FormatSize(_download.CurrentDone) +
                       (_download.CurrentSize > 0 ? " of " + FileSetDownload.FormatSize(_download.CurrentSize) : "");
            else
                line = "";
            Draw(g, line, BodyFont, failed ? Bad : Dim, new Rectangle(Pad, 42, width, 18));

            Bar(g, new Rectangle(Pad, 68, width, 6), state == FileSetDownload.Stage.Checking ? -1 : percent,
                failed ? Bad : Accent);

            // the numbers
            var checking = state == FileSetDownload.Stage.Checking;
            Stat(g, 0, "Files", checking ? "—" : string.Format("{0} / {1}", _download.FilesDone, _download.FilesToGet),
                ForeColor);
            Stat(g, 1, "Downloaded",
                checking ? "—" : FileSetDownload.FormatProgress(_download.Done, _download.Total),
                ForeColor);
            var downloading = state == FileSetDownload.Stage.Downloading && _speed > 0;
            Stat(g, 2, "Speed", downloading ? FileSetDownload.FormatSize((long)_speed) + "/s" : "—", ForeColor);
            Stat(g, 3, "Time left",
                downloading ? Duration((_download.Total - _download.Done) / _speed) : "—", ForeColor);
        }

        /// <summary>Seconds as m:ss, or h:mm:ss past an hour.</summary>
        private static string Duration(double seconds)
        {
            var span = TimeSpan.FromSeconds(Math.Max(0, Math.Ceiling(seconds)));
            return span.TotalHours >= 1
                ? string.Format("{0}:{1:00}:{2:00}", (int)span.TotalHours, span.Minutes, span.Seconds)
                : string.Format("{0}:{1:00}", span.Minutes, span.Seconds);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _timer.Dispose();
                _cancel.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
