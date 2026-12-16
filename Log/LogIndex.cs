using log4net;
using MissionPlanner.Controls;
using MissionPlanner.Controls.Logs;
using MissionPlanner.Utilities;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MissionPlanner.Log
{
    /// <summary>
    /// The logs of a folder and those in it (the Logs tab's Tools, or Ctrl+F): each one's flight on the map, when it was,
    /// how long and how far it went, and a way to view it. They are read when a folder is chosen; a folder read again adds
    /// only its new ones.
    /// </summary>
    public partial class LogIndex : Form
    {
        private static readonly ILog log =
            LogManager.GetLogger(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        private readonly Font _font = new Font("Segoe UI", 9F);
        private static LogIndex _open;

        private readonly MyButton _defaultFolder, _chooseFolder;
        private readonly SecondaryButton _delete;
        private readonly Label _summary;
        private readonly LogIndexList _list;

        /// <summary>Opens the Log Index, or brings it forward if it is open.</summary>
        public static void ShowWindow()
        {
            if (_open == null || _open.IsDisposed)
            {
                _open = new LogIndex();
                _open.Show();
                return;
            }

            if (_open.WindowState == FormWindowState.Minimized)
                _open.WindowState = FormWindowState.Normal;
            _open.Activate();
        }

        public LogIndex()
        {
            Text = "Log Index";
            AutoScaleMode = AutoScaleMode.None;
            Font = _font;
            var screen = Screen.FromPoint(MousePosition).WorkingArea;
            ClientSize = new Size(Math.Min(1500, screen.Width - 60), Math.Min(860, screen.Height - 80));
            MinimumSize = new Size(720, 360);
            StartPosition = FormStartPosition.CenterScreen;

            _defaultFolder = LogStyle.Button<MyButton>("Default Folder", _font);
            _chooseFolder = LogStyle.Button<MyButton>("Choose Folder...", _font);
            _delete = LogStyle.Button<SecondaryButton>("Delete Selected", _font);
            _delete.Danger = true;
            _defaultFolder.Margin = _chooseFolder.Margin = new Padding(0, 0, 8, 0);
            _delete.Margin = new Padding(0);
            _delete.Enabled = false;
            _defaultFolder.Click += (s, e) => Scan(Settings.Instance.LogDir);
            _chooseFolder.Click += (s, e) => ChooseFolder();
            _delete.Click += (s, e) => DeleteSelected();
            _summary = new Label {AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(8, 0, 0, 0)};

            _list = new LogIndexList
            {
                Dock = DockStyle.Fill,
                EmptyText = "Choose a folder to list the logs in it and in the folders under it."
            };
            _list.SelectionChanged += (s, e) => ShowSummary();
            _list.ViewPressed += View;
            _list.DeletePressed += (s, e) => DeleteSelected();

            var tools = LogStyle.Row(new Control[] {_defaultFolder, _chooseFolder, _summary}, new Control[] {_delete});
            tools.Dock = DockStyle.Top;
            tools.Padding = new Padding(12, 10, 12, 10);

            // the list first, as the last one docked has its side of the window first
            Controls.Add(_list);
            Controls.Add(tools);
            ThemeManager.ApplyThemeTo(this);
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            // the window's own font, so after the window
            if (disposing)
                _font.Dispose();
        }

        // a folder being read: how many of its logs are, and what stops it. Each has its own, as the readers of one that
        // was stopped can still be ending while the next one is on
        private sealed class ScanRun
        {
            public string Folder;
            public int Total;
            public int Done;
            public Action Cancel;
            public readonly CancellationTokenSource Stop = new CancellationTokenSource();
        }

        // the last one
        private ScanRun _scan;

        private void Scan(string directory)
        {
            if (!Directory.Exists(directory))
            {
                CustomMessageBox.Show("There is no folder " + directory, Strings.ERROR);
                return;
            }

            var scan = _scan = new ScanRun {Folder = directory};
            scan.Cancel = () => CancelScan(scan);
            _chooseFolder.Enabled = _defaultFolder.Enabled = false;
            Loading.ShowProgress("Looking for logs", directory, owner: this, cancel: scan.Cancel);
            ThreadPool.QueueUserWorkItem(o => Run(scan));
        }

        // the loading window closed: those read so far are listed, and another scan reads the rest
        private void CancelScan(ScanRun scan)
        {
            scan.Stop.Cancel();
            // once the window has gone
            BeginInvoke((Action)(() => Ended(scan)));
        }

        // without waiting for the readers of one that was canceled, which stop by themselves
        private void Ended(ScanRun scan)
        {
            if (IsDisposed || scan != _scan)
                return;

            ShowRead();
            _chooseFolder.Enabled = _defaultFolder.Enabled = true;
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            _scan?.Stop.Cancel();
        }

        private void Run(ScanRun scan)
        {
            try
            {
                var files = NewLogs(scan);
                scan.Total = files.Count;
                // no more at a time than there are processors, which while waiting for map tiles it would go over
                Parallel.ForEach(files, new ParallelOptions {MaxDegreeOfParallelism = Environment.ProcessorCount},
                    file => ProcessFile(scan, file));
            }
            catch (Exception ex)
            {
                // what was read, if anything; not the planner's end
                log.Error("Can't look through " + scan.Folder, ex);
            }

            // the window over a canceled one has gone, and can be back for the next
            if (!scan.Stop.IsCancellationRequested)
            {
                LogStyle.Post(this, () => Ended(scan));
                Loading.Close();
            }
        }

        // the folder's logs but those read by an earlier scan, which are in the list already
        private List<string> NewLogs(ScanRun scan)
        {
            HashSet<string> read;
            lock (logs)
                read = new HashSet<string>(logs.Select(l => l.fullname), StringComparer.OrdinalIgnoreCase);
            return new[] {"*.tlog", "*.bin", "*.log"}.SelectMany(a => GetFiles(scan, scan.Folder, a))
                .Where(f => !read.Contains(f)).ToList();
        }

        private static List<string> GetFiles(ScanRun scan, string path, string pattern)
        {
            var files = new List<string>();
            var directories = new string[] { };

            try
            {
                files.AddRange(Directory.GetFiles(path, pattern, SearchOption.TopDirectoryOnly));
                directories = Directory.GetDirectories(path);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException) { }

            foreach (var directory in directories)
            {
                if (scan.Stop.IsCancellationRequested)
                    break;

                files.AddRange(GetFiles(scan, directory, pattern));
            }

            return files;
        }

        // the logs read that aren't in the list yet
        private void ShowRead()
        {
            if (IsDisposed)
                return;

            List<loginfo> toshow;
            lock (logs)
                toshow = logs.Where(l => !shown.Contains(l)).ToList();
            shown.UnionWith(toshow);
            _list.Add(toshow);
            if (_list.Logs.Count == 0)
                _list.EmptyText = "There are no logs in " + _scan.Folder;
        }

        private void ProcessFile(ScanRun scan, string file)
        {
            if (scan.Stop.IsCancellationRequested || !File.Exists(file))
                return;

            var name = file.StartsWith(scan.Folder, StringComparison.OrdinalIgnoreCase)
                ? file.Substring(scan.Folder.Length).TrimStart('\\', '/')
                : file;
            Loading.ShowProgress("Reading logs", name, scan.Done, scan.Total, "Logs", this, scan.Cancel);

            loginfo info = null;
            try
            {
                info = Read(file, scan.Stop.Token);
            }
            catch (Exception ex)
            {
                // a damaged log is listed as one, and doesn't end the scan (and the planner with it)
                log.Error("Can't read " + file, ex);
                info = new loginfo {fullname = file, Size = SizeOf(file), Damaged = true};
            }

            lock (logs)
            {
                // one part read isn't listed, so that another scan reads it
                if (info != null && !scan.Stop.IsCancellationRequested)
                    logs.Add(info);
            }

            Interlocked.Increment(ref scan.Done);
        }

        private readonly List<loginfo> logs = new List<loginfo>();
        // the logs already in the list: a second scan adds only the new ones
        private readonly HashSet<loginfo> shown = new HashSet<loginfo>();

        // null for one not to be listed: stopped before its end, or too small to have a flight in it
        private static loginfo Read(string file, CancellationToken stop)
        {
            // its picture, where it has none yet
            LogMap.ProcessFile(file, stop);
            if (stop.IsCancellationRequested)
                return null;

            var info = new loginfo {fullname = file, Size = SizeOf(file)};
            if (File.Exists(file + ".jpg"))
                info.imgfile = file + ".jpg";

            LogSummary summary;
            if (file.EndsWith(".tlog", StringComparison.OrdinalIgnoreCase))
            {
                if (info.Size < 1024 * 4)
                    return null;

                using (var stream = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    summary = LogSummary.ReadTelemetry(stream, stop);
            }
            else
            {
                using (var buffer = new DFLogBuffer(file))
                    summary = LogSummary.ReadDataflash(buffer, stop);
            }

            if (summary == null)
            {
                info.Damaged = true;
                return stop.IsCancellationRequested ? null : info;
            }

            info.Date = summary.Date;
            info.Duration = summary.Duration;
            info.Aircraft = summary.SystemId;
            info.Frame = summary.VehicleType;
            info.CamMSG = summary.Photos;
            info.TimeInAir = summary.Totals.AirTime;
            info.DistTraveled = summary.Totals.Distance;
            info.MostAway = summary.Totals.MostAway;
            if (summary.Home != null)
                info.Home = new PointLatLngAlt(summary.Home.Value.Lat, summary.Home.Value.Lng);
            return info;
        }

        private static long SizeOf(string file)
        {
            try
            {
                return new FileInfo(file).Length;
            }
            catch (IOException)
            {
                // deleted since it was found
                return 0;
            }
        }

        public class loginfo
        {
            public string fullname { get; set; }

            public string Name
            {
                get { return Path.GetFileName(fullname); }
            }

            public string Directory
            {
                get { return Path.GetDirectoryName(fullname); }
            }

            internal string imgfile { get; set; }

            /// <summary>The log can't be read: there is only its name and size.</summary>
            public bool Damaged { get; set; }

            /// <summary>Seconds from its start to its end.</summary>
            public double Duration { get; set; }

            public DateTime Date { get; set; }
            public uint Aircraft { get; set; }
            public long Size { get; set; }
            public PointLatLngAlt Home { get; set; }

            /// <summary>The vehicle's type; null for a dataflash log, which isn't read for it.</summary>
            public string Frame { get; set; }

            /// <summary>Seconds; null for a log that doesn't say, as for the two after it.</summary>
            public double? TimeInAir { get; set; }

            /// <summary>Meters.</summary>
            public double? DistTraveled { get; set; }

            /// <summary>Meters from where it was armed, at the most.</summary>
            public double? MostAway { get; set; }

            public int CamMSG { get; set; }
        }

        private void ChooseFolder()
        {
            using (var dialog = new FolderBrowserDialog {SelectedPath = _scan?.Folder ?? Settings.Instance.LogDir})
            {
                if (dialog.ShowDialog(this) == DialogResult.OK)
                    Scan(dialog.SelectedPath);
            }
        }

        // as the Logs tab's View Log does
        private void View(loginfo info)
        {
            var file = info.fullname;
            if (!File.Exists(file))
            {
                CustomMessageBox.Show(file + " isn't there any more", Strings.ERROR);
                return;
            }

            // the viewer doesn't read text logs: those go to the log browser
            if (file.EndsWith(".log", StringComparison.OrdinalIgnoreCase))
            {
                var browser = new LogBrowse {logfilename = file};
                ThemeManager.ApplyThemeTo(browser);
                browser.Show();
                return;
            }

            LogViewerWindow.ShowLog(file);
        }

        private void DeleteSelected()
        {
            var selected = _list.SelectedLogs;
            if (selected.Count == 0 ||
                CustomMessageBox.Show("Do you really want to delete " + LogDownloadText.Count(selected.Count, "log") + "?",
                    MessageBoxButtons: CustomMessageBox.MessageBoxButtons.YesNo) != CustomMessageBox.DialogResult.Yes)
                return;

            var gone = new List<loginfo>();
            var problems = new List<string>();
            foreach (var info in selected)
            {
                try
                {
                    // with its picture and whatever else was made of it
                    if (Directory.Exists(info.Directory))
                    {
                        var files = Directory.GetFiles(info.Directory, info.Name + ".*").ToList();
                        files.Add(info.fullname);
                        if (Path.GetExtension(info.fullname).Equals(".TLOG", StringComparison.OrdinalIgnoreCase))
                            files.Add(Path.ChangeExtension(info.fullname, "rlog"));
                        foreach (var file in files.Distinct())
                            File.Delete(file);
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    log.Error("Can't delete " + info.fullname, ex);
                    problems.Add(info.Name + ": " + ex.Message);
                }

                if (!File.Exists(info.fullname))
                    gone.Add(info);
            }

            lock (logs)
                logs.RemoveAll(gone.Contains);
            shown.ExceptWith(gone);
            _list.Remove(gone);

            if (problems.Count > 0)
                CustomMessageBox.Show("Not everything could be deleted:\n" + string.Join("\n", problems.Take(10)) +
                                      (problems.Count > 10 ? "\nand " + (problems.Count - 10) + " more" : ""), Strings.ERROR);
        }

        // the logs selected, or all of them while none is, added up
        private void ShowSummary()
        {
            var selected = _list.SelectedLogs;
            _delete.Enabled = selected.Count > 0;

            var counted = selected.Count > 0 ? selected : _list.Logs;
            _summary.Text = counted.Count == 0
                ? ""
                : LogDownloadText.Count(counted.Count, "log") + (selected.Count > 0 ? " selected" : "") + "  \u00b7  " +
                  LogIndexText.Duration(counted.Sum(a => a.TimeInAir ?? 0)) + " in the air  \u00b7  " +
                  LogIndexText.Distance(counted.Sum(a => a.DistTraveled ?? 0));
        }
    }
}