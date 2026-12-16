using log4net;
using MissionPlanner.Utilities;
using System;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// The window over anything slow that has no window of its own (a log scan, loading a log, a graph): one at a time,
    /// its text changed as the work goes on, until <see cref="Close"/>. Call it from any thread. The X or Escape cancels
    /// work that can be (<see cref="ShowProgress"/>), and closes it: the same work doesn't bring it back.
    /// </summary>
    public sealed class Loading : ProgressWindow
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        // closed by the user, it stays away until the work says it's done, or this long for work that never does
        private const int StayAwayMs = 60000;

        // these on the main window's thread alone
        private static Loading Instance;
        private static int? _closedAt;
        private static Action _canceled;

        private readonly Timer _timer = new Timer {Interval = 50};
        private string _title = "Loading";
        private string _detail;
        private int _done;
        private int _total;
        private string _counted;
        private Action _cancel;
        private int _started = Environment.TickCount;
        private int _painted;
        private bool _finished;

        private Loading()
        {
            Text = "Loading";
            ClientSize = new Size(Wide, ShortHeight);
            // the bar's sweep and the time
            _timer.Tick += (s, e) => Invalidate();
            _timer.Start();
        }

        /// <summary>Says what is going on: the first line as the title if it fits, the rest under it.</summary>
        public static void ShowLoading(string Text, IWin32Window owner = null)
        {
            log.Info(Text);
            OnMainThread(() => Present(owner, a => a.Say(Text ?? "")));
        }

        /// <summary>
        /// Says what is going on and how far it has got: a title, what it is at, and how many are done of how many (no
        /// total while that isn't known).
        /// </summary>
        /// <param name="counted">What is counted ("Logs"), to show the count and the time left; null for neither.</param>
        /// <param name="cancel">
        /// Stops the work, run on the main window's thread as the user closes the window; the same one each time for the
        /// same work, as what still comes with it after that isn't shown.
        /// </param>
        public static void ShowProgress(string title, string detail, int done = 0, int total = 0, string counted = null,
            IWin32Window owner = null, Action cancel = null)
        {
            log.Info(title + " " + (total > 0 ? done + "/" + total + " " : "") + detail);
            OnMainThread(() =>
            {
                if (cancel == null || cancel != _canceled)
                    Present(owner, a => a.Set(title, detail, done, total, counted, cancel));
            });
        }

        /// <summary>The work is done: the window goes, and comes for the next.</summary>
        public new static void Close()
        {
            log.Info("Loading.Close()");
            // after whatever was to be shown before it, so a window still to come goes too
            OnMainThread(() =>
            {
                _closedAt = null;
                var window = Instance;
                Instance = null;
                if (window == null || window.IsDisposed)
                    return;

                window._finished = true;
                ((Form) window).Close();
            });
        }

        private static void OnMainThread(Action action)
        {
            var main = MainV2.instance;
            if (main != null && !main.IsDisposed)
                main.BeginInvokeIfRequired(action);
        }

        private static void Present(IWin32Window owner, Action<Loading> set)
        {
            if (_closedAt != null && unchecked(Environment.TickCount - _closedAt.Value) < StayAwayMs)
                return;
            _closedAt = null;

            // what it was over has gone
            if (owner is Control control && control.IsDisposed)
                return;

            var window = Instance;
            if (window != null && !window.IsDisposed)
            {
                set(window);
                // work on this thread keeps the window from drawing by itself
                if (unchecked(Environment.TickCount - window._painted) > 50)
                    window.Refresh();
                return;
            }

            window = Instance = new Loading();
            set(window);
            ThemeManager.ApplyThemeTo(window);
            window.TopMost = owner == null;
            window.ShowInTaskbar = false;
            window.Place(owner as Control);
            window.Show(owner);
            window.Focus();
            window.Refresh();
        }

        // over the middle of its owner, or the main window
        private void Place(Control owner)
        {
            var over = owner?.FindForm() ?? (Form) MainV2.instance;
            bool shown = over.Visible && over.WindowState != FormWindowState.Minimized;
            var area = shown ? over.Bounds : Screen.PrimaryScreen.WorkingArea;
            var screen = Screen.FromRectangle(area).WorkingArea;
            StartPosition = FormStartPosition.Manual;
            Location = new Point(
                Math.Max(screen.Left, Math.Min(screen.Right - Width, area.Left + (area.Width - Width) / 2)),
                Math.Max(screen.Top, Math.Min(screen.Bottom - Height, area.Top + (area.Height - Height) / 2)));
        }

        private void Say(string text)
        {
            var lines = text.Split(new[] {'\r', '\n'}, StringSplitOptions.RemoveEmptyEntries).Select(a => a.Trim()).ToList();
            var first = lines.FirstOrDefault() ?? "Loading";
            if (TextRenderer.MeasureText(first, TitleFont).Width <= Wide - Pad * 2)
                Set(first, string.Join(" ", lines.Skip(1)), 0, 0, null, null);
            else
                Set("Loading", string.Join(" ", lines), 0, 0, null, null);
        }

        private void Set(string title, string detail, int done, int total, string counted, Action cancel)
        {
            if (title != _title)
                _started = Environment.TickCount;
            _title = title;
            _detail = detail;
            _done = done;
            _total = total;
            _counted = counted;
            _cancel = cancel;

            // taller for the numbers, about the same middle
            int height = counted != null ? TallHeight : ShortHeight;
            if (ClientSize.Height != height)
            {
                int by = height - ClientSize.Height;
                ClientSize = new Size(Wide, height);
                if (Visible)
                    Top -= by / 2;
            }

            Invalidate();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                ((Form) this).Close();
                return true;
            }

            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // by the user: its owner closing, or the planner, isn't
            if (!_finished && e.CloseReason == CloseReason.UserClosing)
            {
                _finished = true;
                // canceled work is known by its cancel, and needs no waiting for
                _canceled = _cancel;
                _closedAt = _cancel == null ? Environment.TickCount : (int?) null;
                log.Info("Loading closed by the user" + (_cancel != null ? ", canceling" : ""));
                _cancel?.Invoke();
            }

            base.OnFormClosing(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            _painted = Environment.TickCount;
            var g = e.Graphics;
            using (var back = new SolidBrush(BackColor))
                g.FillRectangle(back, ClientRectangle);

            int width = ClientSize.Width - Pad * 2;
            int percent = _total > 0 ? (int) Math.Min(100, 100L * _done / _total) : -1;
            Draw(g, _title, TitleFont, ForeColor, new Rectangle(Pad, 14, width - (percent >= 0 ? 70 : 0), 26));
            if (percent >= 0)
                Draw(g, percent + "%", TitleFont, Accent, new Rectangle(Pad + width - 70, 14, 70, 26),
                    TextFormatFlags.Right);

            if (_counted == null)
            {
                Draw(g, _detail, BodyFont, Dim, new Rectangle(Pad, 44, width, 36), TextFormatFlags.WordBreak);
                Bar(g, new Rectangle(Pad, 88, width, 6), percent, Accent);
                return;
            }

            Draw(g, _detail, BodyFont, Dim, new Rectangle(Pad, 42, width, 18));
            Bar(g, new Rectangle(Pad, 68, width, 6), percent, Accent);

            double seconds = unchecked(Environment.TickCount - _started) / 1000.0;
            // by the share done, once there is enough of it to tell by
            bool known = _done >= 3 && seconds >= 2;
            Stat(g, 0, _counted, _total > 0 ? string.Format("{0:N0} / {1:N0}", _done, _total) : "\u2014", ForeColor);
            Stat(g, 1, "Time", LogDownloadText.Duration(seconds), ForeColor);
            Stat(g, 2, "Time left", known ? LogDownloadText.Duration(seconds * (_total - _done) / _done) : "\u2014",
                ForeColor);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _timer.Dispose();
            base.Dispose(disposing);
        }
    }
}
