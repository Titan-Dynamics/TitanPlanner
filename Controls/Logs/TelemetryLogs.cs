using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using log4net;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls.Logs
{
    /// <summary>
    /// The Logs tab's Telemetry Logs page: the tlogs in the log folder, grouped as the planner sorts them, a group for
    /// each vehicle type (<see cref="TelemetryLogIndex"/>), newest first. A double-click or Enter plays one
    /// (<see cref="OpenLog"/>), and the owner's load action plays one from anywhere. Under the list, the log open and
    /// the screen's playback controls, which the owner hands over (<see cref="Playback"/>) and goes on driving. All of it
    /// is off while a connected vehicle is armed (<see cref="PlaybackLocked"/>).
    /// </summary>
    public sealed class TelemetryLogs : UserControl
    {
        /// <summary>The screen's playback controls, laid out on the page.</summary>
        public sealed class Playback
        {
            public MyButton Play;
            public TrackBar Track;
            public Label Position;
            public Label SpeedLabel;
            public ComboBox Speed;
        }

        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        private const string NoLength = "—";

        private readonly Label _title;
        private readonly SecondaryButton _refresh;
        private readonly FlowLayoutPanel _headerButtons;
        private readonly LogGrid _list;
        private readonly StatusLine _open;
        private readonly FlowLayoutPanel _tools;
        private readonly TableLayoutPanel _root;
        // the page's lock looked at while it shows
        private readonly System.Windows.Forms.Timer _lockWatch = new System.Windows.Forms.Timer {Interval = 500};
        private readonly ToolTip _tips = new ToolTip {AutomaticDelay = 400, ShowAlways = true};
        private readonly Font _font = new Font("Segoe UI", 9F);
        private readonly Font _titleFont = new Font("Segoe UI Semibold", 9.75F);
        // the groups seen: one set aside is folded the first time only
        private readonly HashSet<string> _seenGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // each log in the list by its path, with its group
        private Dictionary<string, Tuple<TelemetryLogIndex.Group, TelemetryLogIndex.Log>> _byPath =
            new Dictionary<string, Tuple<TelemetryLogIndex.Group, TelemetryLogIndex.Log>>(
                StringComparer.OrdinalIgnoreCase);

        private string _loaded;
        private int _count;
        private bool _scanned, _scanning, _rescan, _locked;

        public TelemetryLogs(Playback playback)
        {
            AutoScaleMode = AutoScaleMode.None;
            Font = _font;
            Padding = new Padding(10, 8, 10, 4);

            _title = LogStyle.Title("Telemetry logs", _titleFont);
            _refresh = LogStyle.Button<SecondaryButton>("Refresh", _font);
            _refresh.Margin = new Padding(6, 0, 0, 0);
            _refresh.Click += (s, e) => Rescan();
            _tips.SetToolTip(_refresh, Translations.Of("Look through the log folder again"));
            _headerButtons = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = false,
                Anchor = AnchorStyles.Right,
                Margin = new Padding(0),
                Padding = new Padding(0)
            };
            _headerButtons.Controls.Add(_refresh);
            var header = LogStyle.Row(new Control[] {_title}, new Control[] {_headerButtons});
            header.Margin = new Padding(0, 0, 0, 6);

            _list = new LogGrid(false, new LogGrid.Column("Started", fill: true), new LogGrid.Column("System", 74),
                new LogGrid.Column("Length", 66, right: true), new LogGrid.Column("Size", 76, right: true))
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0)
            };
            _list.DimTexts.Add(NoLength);
            _list.ItemActivated += item =>
            {
                if (item.Tag is string file)
                    OpenLog?.Invoke(file);
            };

            _open = new StatusLine {Dock = DockStyle.Fill, Margin = new Padding(0)};

            var playRow = PlaybackRow(playback);

            _tools = LogStyle.Flow();
            _tools.Margin = new Padding(0, 2, 0, 0);
            var openFolder = LogStyle.Button<SecondaryButton>("Open Log Folder", _font);
            openFolder.Click += (s, e) => LogStyle.ShowInFolder(SelectedFile ?? _loaded);
            _tips.SetToolTip(openFolder, Translations.Of("Open the log folder, the log picked in the list picked out"));
            _tools.Controls.Add(openFolder);

            _root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 5,
                Margin = new Padding(0)
            };
            _root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            _root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            _root.RowStyles.Add(new RowStyle(SizeType.Absolute, 26F));
            _root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _root.Controls.Add(header, 0, 0);
            _root.Controls.Add(_list, 0, 1);
            _root.Controls.Add(_open, 0, 2);
            _root.Controls.Add(playRow, 0, 3);
            _root.Controls.Add(_tools, 0, 4);
            Controls.Add(_root);

            _lockWatch.Tick += (s, e) => UpdateLock();
            ShowOpen();
        }

        /// <summary>A log in the list was double-clicked, or Enter pressed on it: its path, to play.</summary>
        public event Action<string> OpenLog;

        /// <summary>The path of the log picked in the list, or null.</summary>
        public string SelectedFile
        {
            get
            {
                var item = _list.CurrentItem;
                return item != null && !item.IsHeading ? item.Tag as string : null;
            }
        }

        /// <summary>
        /// The owner's: the action that plays a log from anywhere, at the right of the title, and the telemetry log
        /// tools, at the start of the bottom row.
        /// </summary>
        public void SetActions(LogAction load, IEnumerable<LogAction> tools)
        {
            if (load != null)
            {
                var button = LogStyle.Button<SecondaryButton>(load.Text, _font);
                button.Margin = new Padding(6, 0, 0, 0);
                button.Click += (s, e) => Run(load);
                if (!string.IsNullOrEmpty(load.ToolTip))
                    _tips.SetToolTip(button, Translations.Of(load.ToolTip));
                _headerButtons.Controls.Add(button);
                _headerButtons.Controls.SetChildIndex(button, 0);
            }

            int index = 0;
            foreach (var action in tools ?? Enumerable.Empty<LogAction>())
            {
                var button = LogStyle.Button<SecondaryButton>(action.Text, _font);
                button.Click += (s, e) => Run(action);
                if (!string.IsNullOrEmpty(action.ToolTip))
                    _tips.SetToolTip(button, Translations.Of(action.ToolTip));
                _tools.Controls.Add(button);
                _tools.Controls.SetChildIndex(button, index++);
            }
        }

        /// <summary>
        /// The log open for playback, marked in the list and named under it; null for none. Its row becomes the one
        /// picked (none if it isn't in the list), so Play plays and pauses it until another is picked.
        /// </summary>
        public void ShowLoaded(string file)
        {
            _loaded = string.IsNullOrEmpty(file) ? null : FullPath(file);
            _list.Marked = _loaded;
            if (_loaded != null)
            {
                if (_byPath.ContainsKey(_loaded))
                    _list.MakeCurrent(_loaded);
                else
                    _list.ClearCurrent();
            }

            ShowOpen();
        }

        /// <summary>
        /// Whether playback is off: while a connected vehicle is armed, as a log playing is read in place of the link.
        /// Not while a log plays, whose vehicle is then the one armed or not, so it can still be paused.
        /// </summary>
        public static bool PlaybackLocked
        {
            get
            {
                var port = MainV2.comPort;
                return port != null && port.BaseStream?.IsOpen == true && !port.logreadmode &&
                       port.MAV?.cs?.armed == true;
            }
        }

        /// <summary>The page shows: its lock watched, and the log folder looked through again.</summary>
        public void Activate()
        {
            _lockWatch.Start();
            UpdateLock();
            Rescan();
        }

        public void Deactivate()
        {
            _lockWatch.Stop();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _lockWatch.Dispose();
                _tips.Dispose();
                _titleFont.Dispose();
            }

            base.Dispose(disposing);
        }

        // Play, the position along the log, how far as a share, and the speed: the screen's controls in a row
        private TableLayoutPanel PlaybackRow(Playback playback)
        {
            var row = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                ColumnCount = 5,
                RowCount = 1,
                Margin = new Padding(0, 2, 0, 4)
            };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            if (playback.Play != null)
            {
                Adopt(playback.Play, new Padding(0, 0, 8, 0));
                playback.Play.AutoSize = false;
                playback.Play.Font = _font;
                playback.Play.Size = new Size(Math.Max(76, TextRenderer.MeasureText("Pause", _font).Width + 28),
                    LogStyle.ButtonHeight);
                row.Controls.Add(playback.Play, 0, 0);
            }

            if (playback.Track != null)
            {
                Adopt(playback.Track, new Padding(0, 0, 4, 0));
                playback.Track.AutoSize = false;
                playback.Track.TickStyle = TickStyle.None;
                playback.Track.Height = LogStyle.ButtonHeight;
                playback.Track.Anchor = AnchorStyles.Left | AnchorStyles.Right;
                row.Controls.Add(playback.Track, 1, 0);
            }

            if (playback.Position != null)
            {
                Adopt(playback.Position, new Padding(0, 0, 10, 0));
                playback.Position.AutoSize = false;
                playback.Position.Font = _font;
                playback.Position.Size = new Size(60, LogStyle.ButtonHeight);
                playback.Position.TextAlign = ContentAlignment.MiddleRight;
                row.Controls.Add(playback.Position, 2, 0);
            }

            if (playback.SpeedLabel != null)
            {
                Adopt(playback.SpeedLabel, new Padding(0, 0, 4, 0));
                playback.SpeedLabel.AutoSize = true;
                playback.SpeedLabel.Font = _font;
                row.Controls.Add(playback.SpeedLabel, 3, 0);
            }

            if (playback.Speed != null)
            {
                Adopt(playback.Speed, new Padding(0));
                playback.Speed.Font = _font;
                playback.Speed.Width = 64;
                row.Controls.Add(playback.Speed, 4, 0);
            }

            return row;
        }

        // one of the screen's controls taken out of its designer layout, to be laid out here
        private static void Adopt(Control control, Padding margin)
        {
            control.Parent?.Controls.Remove(control);
            control.Dock = DockStyle.None;
            control.Anchor = AnchorStyles.Left;
            control.MinimumSize = Size.Empty;
            control.MaximumSize = Size.Empty;
            control.Margin = margin;
        }

        private static string FullPath(string file)
        {
            try
            {
                return Path.GetFullPath(file);
            }
            catch
            {
                return file;
            }
        }

        private void Run(LogAction action)
        {
            try
            {
                action.Run?.Invoke();
            }
            catch (Exception ex)
            {
                log.Error(ex);
                _open.Set(action.Text + ": " + ex.Message, StatusTone.Error);
            }
        }

        // the page off while playback is (PlaybackLocked), and on again after
        private void UpdateLock()
        {
            bool locked = PlaybackLocked;
            if (locked == _locked)
                return;

            _locked = locked;
            _root.Enabled = !locked;
            ShowOpen();
        }

        // the line under the list: why the page is off, the log open, or how to open one
        private void ShowOpen()
        {
            if (_locked)
            {
                _open.Set("Telemetry logs can't be played while the vehicle is connected and armed.",
                    StatusTone.Warning);
                _tips.SetToolTip(_open, "");
                return;
            }

            string text;
            if (_loaded != null)
                text = "Open: " + Describe(_loaded);
            else if (_scanned && _count == 0)
                text = "There are no telemetry logs in the log folder yet.";
            else
                text = "Double-click a log to play it.";

            _open.Set(text, _loaded != null ? StatusTone.Done : StatusTone.Info);
            _tips.SetToolTip(_open, _loaded ?? "");
        }

        // a log as the list has it: when it started, its vehicle and system; its name if it isn't in the list
        private string Describe(string file)
        {
            if (!_byPath.TryGetValue(file, out var found))
                return Path.GetFileName(file);

            var parts = new List<string> {found.Item2.Start.ToString("yyyy-MM-dd  HH:mm:ss"), found.Item1.Name};
            if (!string.IsNullOrEmpty(found.Item2.System))
                parts.Add("System " + found.Item2.System);
            return string.Join(LogDownloadText.Dot, parts);
        }

        // the log folder looked through on a worker; asked again while it runs, once more after
        private void Rescan()
        {
            if (_scanning)
            {
                _rescan = true;
                return;
            }

            _scanning = true;
            _refresh.Enabled = false;
            var root = Settings.Instance.LogDir;
            // back on this thread when done, by its context, which needs no window of the page's yet
            var ui = SynchronizationContext.Current;
            System.Threading.Tasks.Task.Run(() =>
            {
                List<TelemetryLogIndex.Group> groups = null;
                Exception error = null;
                string full = null;
                try
                {
                    full = FullPath(root);
                    groups = TelemetryLogIndex.Build(Find(full));
                }
                catch (Exception ex)
                {
                    error = ex;
                }

                if (ui == null)
                {
                    LogStyle.Post(this, () => Scanned(full, groups, error));
                    return;
                }

                ui.Post(_ =>
                {
                    if (IsDisposed)
                        return;
                    try
                    {
                        Scanned(full, groups, error);
                    }
                    catch (Exception ex)
                    {
                        log.Error(ex);
                    }
                }, null);
            });
        }

        // every tlog under the folder, skipping folders that can't be read
        private static List<TelemetryLogIndex.Entry> Find(string root)
        {
            var found = new List<TelemetryLogIndex.Entry>();
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
                return found;

            var top = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var folders = new Stack<string>();
            folders.Push(root);
            while (folders.Count > 0)
            {
                var folder = folders.Pop();
                try
                {
                    foreach (var file in Directory.EnumerateFiles(folder, "*.tlog"))
                    {
                        try
                        {
                            var info = new FileInfo(file);
                            found.Add(new TelemetryLogIndex.Entry(file.Substring(top.Length).TrimStart('\\', '/'),
                                info.Length, info.LastWriteTime));
                        }
                        catch (Exception ex)
                        {
                            log.Debug(ex);
                        }
                    }

                    foreach (var sub in Directory.EnumerateDirectories(folder))
                        folders.Push(sub);
                }
                catch (Exception ex)
                {
                    log.Debug(ex);
                }
            }

            return found;
        }

        private void Scanned(string root, List<TelemetryLogIndex.Group> groups, Exception error)
        {
            _scanning = false;
            _refresh.Enabled = true;
            if (_rescan)
            {
                _rescan = false;
                Rescan();
                return;
            }

            if (error != null)
            {
                log.Error(error);
                _open.Set("Couldn't look through the log folder: " + error.Message, StatusTone.Error);
                return;
            }

            var items = new List<LogGrid.Item>();
            var byPath = new Dictionary<string, Tuple<TelemetryLogIndex.Group, TelemetryLogIndex.Log>>(
                StringComparer.OrdinalIgnoreCase);
            int count = 0;
            foreach (var group in groups)
            {
                // the groups set aside (too small, no heartbeat) folded the first time they are seen
                if (_seenGroups.Add(group.Key) && group.Aside)
                    _list.SetFolded(group.Key, true);

                items.Add(LogGrid.Item.Heading(group.Key, group.Name + "  (" + group.Logs.Count + ")"));
                foreach (var tlog in group.Logs)
                {
                    var path = Path.Combine(root, tlog.RelativePath);
                    byPath[path] = Tuple.Create(group, tlog);
                    items.Add(LogGrid.Item.Log(path, group.Key, tlog.Start.ToString("yyyy-MM-dd  HH:mm:ss"),
                        tlog.System,
                        tlog.Duration.HasValue ? LogDownloadText.Duration(tlog.Duration.Value.TotalSeconds) : NoLength,
                        FileSetDownload.FormatSize(tlog.Size)));
                    count++;
                }
            }

            _byPath = byPath;
            _count = count;
            _scanned = true;
            _list.SetItems(items);
            _list.Marked = _loaded;
            _title.Text = count == 0 ? "Telemetry logs" : "Telemetry logs (" + count + ")";
            ShowOpen();
        }
    }
}
