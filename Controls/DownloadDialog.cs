using MissionPlanner.Utilities;
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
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
    public class DownloadDialog : Form
    {
        private const int Pad = 18;
        private const int Wide = 470;
        private const int High = 140;
        // the speed over the last few seconds, not since the start
        private const double SpeedWindowSeconds = 3;

        private static readonly Color Bad = Color.FromArgb(0xF0, 0x34, 0x4E);

        private readonly IDownloadProgress _download;
        // the title for each stage
        private readonly string _checking, _downloading, _done, _upToDate, _failed;
        private readonly CancellationTokenSource _cancel = new CancellationTokenSource();
        private readonly System.Windows.Forms.Timer _timer;
        private readonly Font _titleFont = new Font("Segoe UI", 12F, FontStyle.Bold);
        private readonly Font _bodyFont = new Font("Segoe UI", 9F);
        private readonly Font _smallFont = new Font("Segoe UI", 8.25F);
        private readonly Font _valueFont = new Font("Segoe UI Semibold", 10F);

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

            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint, true);
            AutoScaleMode = AutoScaleMode.None;
            Font = _bodyFont;
            Text = "Download";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            ControlBox = true;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowIcon = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(Wide, High);
            KeyPreview = true;

            _timer = new System.Windows.Forms.Timer { Interval = 50 };
            _timer.Tick += (s, e) => Tick();

            ThemeManager.ApplyThemeTo(this);
        }

        private static Color Accent => ThemeManager.ButBG.A == 0 ? Color.FromArgb(0xFF, 0x91, 0x1B) : ThemeManager.ButBG;

        private Color Dim => Blend(BackColor, ForeColor, 0.62);

        private Color Faint => Blend(BackColor, ForeColor, 0.14);

        private static Color Blend(Color from, Color to, double amount)
        {
            return Color.FromArgb(
                (int)(from.R + (to.R - from.R) * amount),
                (int)(from.G + (to.G - from.G) * amount),
                (int)(from.B + (to.B - from.B) * amount));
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
            Draw(g, title, _titleFont, ForeColor, new Rectangle(Pad, 14, width - 70, 26));
            if (percent >= 0 && state != FileSetDownload.Stage.Checking)
                Draw(g, percent + "%", _titleFont, failed ? Bad : Accent, new Rectangle(Pad + width - 70, 14, 70, 26),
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
            Draw(g, line, _bodyFont, failed ? Bad : Dim, new Rectangle(Pad, 42, width, 18));

            Bar(g, new Rectangle(Pad, 68, width, 6), state == FileSetDownload.Stage.Checking ? -1 : percent,
                failed ? Bad : Accent);

            // the numbers
            var checking = state == FileSetDownload.Stage.Checking;
            Stat(g, 0, "Files", checking ? "—" : string.Format("{0} / {1}", _download.FilesDone, _download.FilesToGet),
                ForeColor);
            Stat(g, 1, "Downloaded",
                checking ? "—" : FileSetDownload.FormatSize(_download.Done) + " / " + FileSetDownload.FormatSize(_download.Total),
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

        private void Stat(Graphics g, int column, string label, string value, Color color)
        {
            int width = (ClientSize.Width - Pad * 2) / 4;
            int x = Pad + column * width;
            Draw(g, label, _smallFont, Dim, new Rectangle(x, 88, width - 8, 15));
            Draw(g, value, _valueFont, color, new Rectangle(x, 104, width - 8, 20));
        }

        private static void Draw(Graphics g, string text, Font font, Color color, Rectangle bounds,
            TextFormatFlags flags = TextFormatFlags.Left)
        {
            flags |= TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis |
                     TextFormatFlags.SingleLine;
            TextRenderer.DrawText(g, text ?? "", font, bounds, color, flags);
        }

        /// <summary>The bar: filled to <paramref name="percent"/>, or with a piece sweeping across while it is -1.</summary>
        private void Bar(Graphics g, Rectangle bounds, int percent, Color fill)
        {
            var state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var track = Pill(bounds))
            using (var faint = new SolidBrush(Faint))
            using (var brush = new SolidBrush(fill))
            {
                g.FillPath(faint, track);
                if (percent >= 0)
                {
                    int width = (int)Math.Round(bounds.Width * Math.Min(100, percent) / 100.0);
                    if (width > 0)
                        using (var part = Pill(new Rectangle(bounds.X, bounds.Y, Math.Max(width, bounds.Height),
                                   bounds.Height)))
                            g.FillPath(brush, part);
                }
                else
                {
                    // eased, so it slows at the ends as it turns round
                    double t = (Environment.TickCount & int.MaxValue) % 1600 / 1600.0;
                    t = t < 0.5 ? 2 * t * t : 1 - 2 * (1 - t) * (1 - t);
                    int piece = bounds.Width / 4;
                    int x = bounds.X - piece + (int)((bounds.Width + piece) * t);
                    g.SetClip(track, CombineMode.Intersect);
                    using (var part = Pill(new Rectangle(x, bounds.Y, piece, bounds.Height)))
                        g.FillPath(brush, part);
                }
            }

            g.Restore(state);
        }

        private static GraphicsPath Pill(Rectangle r)
        {
            var path = new GraphicsPath();
            int d = r.Height;
            if (r.Width <= d)
            {
                path.AddEllipse(r);
                return path;
            }

            path.AddArc(r.X, r.Y, d, d, 90, 180);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 180);
            path.CloseFigure();
            return path;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _timer.Dispose();
                _cancel.Dispose();
                _titleFont.Dispose();
                _smallFont.Dispose();
                _valueFont.Dispose();
            }

            base.Dispose(disposing);

            // the window's own font, so after the window
            if (disposing)
                _bodyFont.Dispose();
        }
    }
}
