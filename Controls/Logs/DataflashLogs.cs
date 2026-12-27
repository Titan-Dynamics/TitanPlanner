using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using log4net;
using MissionPlanner.Log;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls.Logs
{
    /// <summary>
    /// The Logs tab's Dataflash Logs page. Along the top, the logs on this computer: the ways to view one (its owner's,
    /// <see cref="SetActions"/>), the log folder, and the log tools on a menu. Under them, the vehicle's logs, listed when
    /// Refresh is pressed, to tick and download over MAVLink into the log folder (under the vehicle's type and system ID,
    /// named by the GPS time each starts at), with a bar and a line of status under the list, and the downloads (Cancel
    /// while one runs) and Erase All Logs along the bottom.
    /// </summary>
    public sealed class DataflashLogs : UserControl
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        private const string NoDate = "No date";

        private readonly Label _title;
        private readonly SecondaryButton _refresh;
        private readonly LogGrid _list;
        private readonly ProgressPill _bar;
        private readonly StatusLine _status;
        private readonly MyButton _downloadSelected;
        private readonly SecondaryButton _downloadAll;
        private readonly SecondaryButton _stop;
        private readonly SecondaryButton _erase;
        private readonly FlowLayoutPanel _viewRow;
        private readonly MenuButton _tools;
        private readonly ToolTip _tips = new ToolTip {AutomaticDelay = 400, ShowAlways = true};
        private readonly Font _font = new Font("Segoe UI", 9F);
        private readonly Font _titleFont = new Font("Segoe UI Semibold", 9.75F);

        private List<MAVLink.mavlink_log_entry_t> _entries = new List<MAVLink.mavlink_log_entry_t>();
        // the vehicle the list is from, which the logs download from; null until a list is asked for
        private MAVState _vehicle;
        private bool _listing, _downloading;
        private CancellationTokenSource _cancel;
        // the last log downloaded, which Open Log Folder picks out
        private string _lastFile;

        // the download's progress in bytes, written on its thread and shown on the window's
        private uint _total, _finished, _current, _currentSize;
        private ushort _currentLog;
        private int _currentIndex, _currentCount;
        private DateTime _started;

        public DataflashLogs()
        {
            AutoScaleMode = AutoScaleMode.None;
            Font = _font;
            Padding = new Padding(10, 8, 10, 4);

            // the logs on this computer, along the top: the ways to view one (the owner's, put first), the folder they
            // download to, and the tools
            var openFolder = LogStyle.Button<SecondaryButton>("Open Log Folder", _font);
            openFolder.Click += (s, e) => LogStyle.ShowInFolder(_lastFile);
            _tips.SetToolTip(openFolder, Translations.Of("Open the folder the logs download to"));
            _tools = LogStyle.Button<MenuButton>("Tools", _font, MenuButton.ArrowRoom);
            _tips.SetToolTip(_tools, Translations.Of("The log browser, and converting, analyzing and geotagging with logs"));
            _viewRow = LogStyle.Flow();
            _viewRow.Controls.AddRange(new Control[] {openFolder, _tools});

            _title = LogStyle.Title("Logs on the vehicle", _titleFont);
            _refresh = LogStyle.Button<SecondaryButton>("Refresh", _font);
            _refresh.Margin = new Padding(6, 0, 0, 0);
            _refresh.Click += (s, e) => LoadLogList();
            _tips.SetToolTip(_refresh, Translations.Of("Get the list of logs on the vehicle"));
            var header = LogStyle.Row(new Control[] {_title}, new Control[] {_refresh});
            header.Margin = new Padding(0, 0, 0, 6);

            _list = new LogGrid(true, new LogGrid.Column("Log", 52), new LogGrid.Column("Date", fill: true),
                new LogGrid.Column("Size", 80, right: true))
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0)
            };
            _list.DimTexts.Add(NoDate);
            _list.TickedChanged += (s, e) =>
            {
                UpdateButtons();
                ShowSelection();
            };

            _bar = new ProgressPill {Dock = DockStyle.Fill, Margin = new Padding(0)};
            _status = new StatusLine {Dock = DockStyle.Fill, Margin = new Padding(0)};

            // the vehicle's, along the bottom: the downloads (Cancel in their place while one runs), and erasing them all
            _downloadSelected = LogStyle.Button<MyButton>("Download Selected", _font);
            _downloadSelected.Click += (s, e) =>
                StartDownload(_list.TickedItems.Select(a => (MAVLink.mavlink_log_entry_t) a.Tag).ToArray());
            _tips.SetToolTip(_downloadSelected, Translations.Of("Download the logs ticked in the list"));
            _downloadAll = LogStyle.Button<SecondaryButton>("Download All", _font);
            _downloadAll.Click += (s, e) => StartDownload(_entries.ToArray());
            _tips.SetToolTip(_downloadAll, Translations.Of("Download every log on the vehicle"));
            _stop = LogStyle.Button<SecondaryButton>("Cancel", _font);
            _stop.Visible = false;
            _stop.Click += (s, e) => StopDownload();
            _tips.SetToolTip(_stop, Translations.Of("Stop the download"));
            _erase = LogStyle.Button<SecondaryButton>("Erase All Logs", _font);
            _erase.Danger = true;
            _erase.Click += (s, e) => EraseAll();
            _tips.SetToolTip(_erase, Translations.Of("Erase every log on the vehicle. This can't be undone."));
            var bottomRow = LogStyle.Flow();
            bottomRow.Margin = new Padding(0, 4, 0, 0);
            bottomRow.Controls.AddRange(new Control[] {_downloadSelected, _downloadAll, _stop, _erase});

            FirstPersonKml = new LogAction("First Person KML",
                "Make a KML that follows a flight from the vehicle, from text (.log) logs", MakeFirstPersonKml);

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 6,
                Margin = new Padding(0)
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 14F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 20F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.Controls.Add(_viewRow, 0, 0);
            root.Controls.Add(header, 0, 1);
            root.Controls.Add(_list, 0, 2);
            root.Controls.Add(_bar, 0, 3);
            root.Controls.Add(_status, 0, 4);
            root.Controls.Add(bottomRow, 0, 5);
            Controls.Add(root);

            UpdateButtons();
        }

        /// <summary>First Person KML, which the page makes itself: a KML seen from the vehicle, of text logs.</summary>
        public LogAction FirstPersonKml { get; }

        /// <summary>The ways to view a log, as buttons at the start of the top row, and the log tools, on the Tools menu.</summary>
        public void SetActions(IEnumerable<LogAction> views, IEnumerable<LogAction> tools)
        {
            int index = 0;
            foreach (var action in views ?? Enumerable.Empty<LogAction>())
            {
                var button = action.Primary
                    ? LogStyle.Button<MyButton>(action.Text, _font)
                    : LogStyle.Button<SecondaryButton>(action.Text, _font);
                button.Click += (s, e) => Run(action);
                if (!string.IsNullOrEmpty(action.ToolTip))
                    _tips.SetToolTip(button, Translations.Of(action.ToolTip));
                _viewRow.Controls.Add(button);
                _viewRow.Controls.SetChildIndex(button, index++);
            }

            _tools.Choices.Clear();
            foreach (var action in tools ?? Enumerable.Empty<LogAction>())
                AddTool(action);
        }

        /// <summary>Adds one at the end of the Tools menu.</summary>
        public void AddTool(LogAction action)
        {
            _tools.Choices.Add(new DropItem(action.Text, (Action) (() => Run(action)))
                {Apart = action.SeparatorBefore, ToolTip = action.ToolTip});
        }

        /// <summary>The page shows: until a list is asked for, how to get one.</summary>
        public void Activate()
        {
            if (_vehicle == null && !_listing && !_downloading)
                SetStatus(Connected
                    ? "Press Refresh to list the logs on the vehicle."
                    : "Connect to the vehicle, then press Refresh to list its logs.", StatusTone.Info);
        }

        /// <summary>The page hides; a download carries on.</summary>
        public void Deactivate()
        {
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _cancel?.Cancel();
                _tips.Dispose();
                _titleFont.Dispose();
            }

            base.Dispose(disposing);
        }

        private static bool Connected => MainV2.comPort?.BaseStream?.IsOpen == true;

        private void LoadLogList()
        {
            if (_listing || _downloading)
                return;

            if (!Connected)
            {
                SetStatus("Connect to the vehicle to download its logs.", StatusTone.Warning);
                UpdateButtons();
                return;
            }

            // ArduPilot answers nothing about its logs while armed: asking would only wait out the retries
            if (MainV2.comPort.MAV.cs.armed)
            {
                SetStatus("Disarm the vehicle to list its logs.", StatusTone.Warning);
                return;
            }

            _entries = new List<MAVLink.mavlink_log_entry_t>();
            _list.SetItems(null);
            UpdateTitle();

            _vehicle = MainV2.comPort.MAV;
            _listing = true;
            _bar.Value = -1;
            SetStatus("Getting the list of logs...", StatusTone.Info);
            UpdateButtons();

            System.Threading.Tasks.Task.Run(() =>
            {
                List<MAVLink.mavlink_log_entry_t> entries = null;
                Exception error = null;
                try
                {
                    using (VehicleParamLoader.Instance.Suspend())
                        entries = MainV2.comPort.GetLogList();
                }
                catch (Exception ex)
                {
                    error = ex;
                }

                LogStyle.Post(this, () => ListLoaded(entries, error));
            });
        }

        private void ListLoaded(List<MAVLink.mavlink_log_entry_t> entries, Exception error)
        {
            _listing = false;
            _bar.Value = null;

            if (error != null)
                log.Error(error);
            _entries = entries ?? new List<MAVLink.mavlink_log_entry_t>();
            _list.SetItems(_entries.Select(entry => LogGrid.Item.Log(entry, null, entry.id.ToString(), DateOf(entry),
                FileSetDownload.FormatSize(entry.size))));

            // ArduPilot answers nothing about its logs while armed
            if (_vehicle?.cs.armed == true)
                SetStatus("Disarm the vehicle to download its logs.", StatusTone.Warning);
            else if (error != null)
                SetStatus("Couldn't get the list of logs: " + error.Message, StatusTone.Error);
            else if (_entries.Count == 0)
                SetStatus("There are no logs on the vehicle.", StatusTone.Info);
            else
                ShowSelection();

            UpdateTitle();
            UpdateButtons();
        }

        private static string DateOf(MAVLink.mavlink_log_entry_t entry)
        {
            var date = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(entry.time_utc);
            return date.Year < 1990 ? NoDate : date.ToLocalTime().ToString("yyyy-MM-dd  HH:mm");
        }

        private void UpdateTitle()
        {
            _title.Text = _entries.Count == 0 ? "Logs on the vehicle" : "Logs on the vehicle (" + _entries.Count + ")";
        }

        // with nothing else to say: what is selected, or how to select
        private void ShowSelection()
        {
            if (_listing || _downloading || _entries.Count == 0)
                return;

            var ticked = _list.TickedItems;
            if (ticked.Count == 0)
                SetStatus("Tick the logs to download, or download them all.", StatusTone.Info);
            else
                SetStatus(LogDownloadText.Count(ticked.Count, "log") + " selected, " + FileSetDownload.FormatSize(
                    ticked.Sum(a => (long) ((MAVLink.mavlink_log_entry_t) a.Tag).size)), StatusTone.Info);
        }

        // what can be done now: nothing with the vehicle while its list loads or logs download. Without a vehicle
        // connected, a click says so
        private void UpdateButtons()
        {
            bool idle = !_listing && !_downloading;
            _refresh.Enabled = idle;
            _erase.Enabled = idle;
            _downloadSelected.Visible = !_downloading;
            _downloadAll.Visible = !_downloading;
            _downloadSelected.Enabled = idle && _list.TickedCount > 0;
            _downloadAll.Enabled = idle && _entries.Count > 0;
            _stop.Visible = _downloading;
            _stop.Enabled = _cancel != null && !_cancel.IsCancellationRequested;
            _list.Locked = !idle;
        }

        private void StartDownload(MAVLink.mavlink_log_entry_t[] entries)
        {
            if (_listing || _downloading || entries.Length == 0 || _vehicle == null)
                return;

            if (!Connected)
            {
                SetStatus("Connect to the vehicle to download its logs.", StatusTone.Warning);
                return;
            }

            // a reconnect, or another vehicle picked, makes the list another vehicle's
            if (MainV2.comPort.MAV != _vehicle)
            {
                SetStatus("The list is from another connection or vehicle: press Refresh first.", StatusTone.Warning);
                return;
            }

            if (_vehicle.cs.armed)
            {
                SetStatus("Disarm the vehicle to download its logs.", StatusTone.Warning);
                return;
            }

            try
            {
                Directory.CreateDirectory(Settings.Instance.LogDir);
            }
            catch (Exception ex)
            {
                SetStatus("Couldn't make the log folder " + Settings.Instance.LogDir + ": " + ex.Message,
                    StatusTone.Error);
                return;
            }

            var vehicle = _vehicle;
            _cancel = new CancellationTokenSource();
            var cancel = _cancel.Token;

            _downloading = true;
            _total = (uint) entries.Sum(a => (long) a.size);
            _finished = 0;
            _current = 0;
            _currentIndex = 0;
            _currentCount = entries.Length;
            _started = DateTime.Now;
            _bar.Value = 0;
            UpdateButtons();

            new Thread(() => Download(entries, vehicle, cancel)) {Name = "Log download", IsBackground = true}.Start();
        }

        private void StopDownload()
        {
            if (_cancel == null || _cancel.IsCancellationRequested)
                return;

            _cancel.Cancel();
            _stop.Enabled = false;
            SetStatus("Stopping the download...", StatusTone.Info);
        }

        // the logs one after another, on the download's thread
        private void Download(MAVLink.mavlink_log_entry_t[] entries, MAVState vehicle, CancellationToken cancel)
        {
            int done = 0;
            string failure = null, failedBy = null;
            bool canceled = false;
            try
            {
                // the link to the logs alone: no parameters downloading for the link's other vehicles meanwhile
                using (VehicleParamLoader.Instance.Suspend())
                {
                    foreach (var entry in entries)
                    {
                        cancel.ThrowIfCancellationRequested();

                        _currentLog = entry.id;
                        _currentSize = entry.size;
                        _current = 0;
                        _currentIndex++;
                        LogStyle.Post(this, ShowProgress);

                        _lastFile = DownloadLog(entry, vehicle, cancel);

                        _finished += entry.size;
                        _current = 0;
                        done++;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                canceled = true;
            }
            catch (Exception ex)
            {
                log.Error(ex);
                failure = ex is TimeoutException ? "the vehicle stopped sending it" : ex.Message;
                failedBy = ex is TimeoutException ? "timeout" : "error";
            }

            UsageStats.LogDownload(entries.Length, done, _finished + Math.Min(_current, _currentSize),
                DateTime.Now - _started, canceled ? "canceled" : failure != null ? "failed" : "done", failedBy);
            LogStyle.Post(this, () => Downloaded(done, entries.Length, failure, canceled));
        }

        /// <summary>
        /// One log into the log folder, under the vehicle's type and system ID: named by its number and date, then by
        /// the GPS time it starts at when it has one. A log downloaded again replaces its copy.
        /// </summary>
        private string DownloadLog(MAVLink.mavlink_log_entry_t entry, MAVState vehicle, CancellationToken cancel)
        {
            log.Info("GetLog " + entry.id);

            string temp;
            MainV2.comPort.Progress += ComPort_Progress;
            try
            {
                temp = MainV2.comPort.GetLog(vehicle.sysid, vehicle.compid, entry.id, cancel).GetAwaiter()
                    .GetResult();
            }
            finally
            {
                MainV2.comPort.Progress -= ComPort_Progress;
            }

            GC.Collect();

            var folder = Path.Combine(Settings.Instance.LogDir, vehicle.aptype.ToString(), vehicle.sysid.ToString());
            Directory.CreateDirectory(folder);

            var logfile = Path.Combine(folder, entry.id + " " + MakeValidFileName(CaptionOf(entry)) + ".bin");
            log.Info("about to move " + temp + " to: " + logfile);
            Replace(temp, logfile);

            log.Info("about to GetFirstGpsTime: " + logfile);
            var dflb = new DFLogBuffer(logfile);
            DateTime logtime = dflb.dflog.gpsstarttime;
            dflb.Clear();
            GC.Collect();

            // a GPS time after 1990, as some GPS give an invalid time in an epoch of their own
            if (logtime.Year >= 1990)
            {
                var named = Path.Combine(folder, logtime.ToString("yyyy-MM-dd HH-mm-ss") + ".bin");
                try
                {
                    Replace(logfile, named);
                    logfile = named;
                }
                catch (Exception ex)
                {
                    log.Warn("Couldn't rename " + logfile + " to " + named, ex);
                }
            }

            return logfile;
        }

        private static void Replace(string from, string to)
        {
            if (File.Exists(to))
                File.Delete(to);
            File.Move(from, to);
        }

        // the date a downloaded log's file is named by until its GPS time names it, as it always was
        private static string CaptionOf(MAVLink.mavlink_log_entry_t entry)
        {
            return new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(entry.time_utc).ToLocalTime()
                .ToString();
        }

        private static string MakeValidFileName(string fileName)
        {
            return fileName.Replace('/', '-').Replace('\\', '-').Replace(':', '-').Replace('?', ' ').Replace('"', '\'')
                .Replace('<', '[').Replace('>', ']').Replace('|', ' ');
        }

        private void ComPort_Progress(int progress, string status)
        {
            _current = (uint) Math.Max(0, progress);
            LogStyle.Post(this, ShowProgress);
        }

        // the bar, and in the status line which log, how far, how fast and how long is left
        private void ShowProgress()
        {
            if (!_downloading || _cancel == null || _cancel.IsCancellationRequested)
                return;

            uint done = _finished + Math.Min(_current, _currentSize);
            _bar.Value = _total == 0 ? 0 : Math.Min(1.0, done / (double) _total);
            SetStatus(LogDownloadText.Progress(_currentLog, _currentIndex, _currentCount, done, _total,
                (DateTime.Now - _started).TotalSeconds), StatusTone.Info);
        }

        private void Downloaded(int done, int count, string failure, bool canceled)
        {
            _downloading = false;
            _cancel?.Dispose();
            _cancel = null;
            _bar.Value = null;

            if (failure != null)
                SetStatus("Couldn't download log " + _currentLog + ": " + failure +
                          (done > 0 ? " (" + done + " of " + count + " downloaded)" : ""), StatusTone.Error);
            else if (canceled)
                SetStatus(done > 0 ? "Stopped after " + done + " of " + count + " logs." : "Download stopped.",
                    StatusTone.Info);
            else
                SetStatus("Downloaded " + LogDownloadText.Count(done, "log") + " to " + Path.GetDirectoryName(_lastFile),
                    StatusTone.Done);

            UpdateButtons();
        }

        private void EraseAll()
        {
            if (!Connected)
            {
                SetStatus("Connect to the vehicle to erase its logs.", StatusTone.Warning);
                return;
            }

            if (MainV2.comPort.MAV.cs.armed)
            {
                SetStatus("Disarm the vehicle to erase its logs.", StatusTone.Warning);
                return;
            }

            if (CustomMessageBox.Show("Erase every log on the vehicle? This can't be undone.", "Erase All Logs",
                    MessageBoxButtons.YesNo) != (int) DialogResult.Yes)
                return;

            try
            {
                MainV2.comPort.EraseLog();
            }
            catch (Exception ex)
            {
                SetStatus("Couldn't erase the logs: " + ex.Message, StatusTone.Error);
                return;
            }

            _entries = new List<MAVLink.mavlink_log_entry_t>();
            _list.SetItems(null);
            UpdateTitle();
            UpdateButtons();
            SetStatus("The vehicle is erasing its logs, which takes 30 to 90 seconds.", StatusTone.Info);
        }

        // an owner's action, any failure in the status line
        private void Run(LogAction action)
        {
            try
            {
                action.Run?.Invoke();
            }
            catch (Exception ex)
            {
                log.Error(ex);
                SetStatus(action.Text + ": " + ex.Message, StatusTone.Error);
            }
        }

        private void MakeFirstPersonKml()
        {
            foreach (var file in PickTextLogs())
                MakeKml(file, file + "-fp.kml", lo => lo.writeKMLFirstPerson(file + "-fp.kml"));
        }

        // text logs (.log), picked from the log folder
        private static string[] PickTextLogs()
        {
            using (var dialog = new OpenFileDialog
                       {Filter = "Text log (*.log)|*.log", Multiselect = true, RestoreDirectory = true})
            {
                try
                {
                    Directory.CreateDirectory(Settings.Instance.LogDir);
                    dialog.InitialDirectory = Settings.Instance.LogDir + Path.DirectorySeparatorChar;
                }
                catch
                {
                    // the folder can't be made: the dialog's own
                }

                return dialog.ShowDialog() == DialogResult.OK ? dialog.FileNames : new string[0];
            }
        }

        // a text log read through and written out as KML, saying how it went in the status line
        private void MakeKml(string file, string output, Action<LogOutput> write)
        {
            SetStatus("Reading " + Path.GetFileName(file) + "...", StatusTone.Info);
            _status.Update();
            try
            {
                var lo = new LogOutput();
                using (TextReader reader = new StreamReader(file))
                {
                    while (reader.Peek() != -1)
                        lo.processLine(reader.ReadLine());
                }

                write(lo);
                SetStatus("Made " + Path.GetFileName(output), StatusTone.Done);
            }
            catch (Exception ex)
            {
                log.Error(ex);
                SetStatus("Couldn't make a KML of " + Path.GetFileName(file) + ": " + ex.Message, StatusTone.Error);
            }
        }

        private void SetStatus(string text, StatusTone tone)
        {
            if (InvokeRequired)
            {
                LogStyle.Post(this, () => SetStatus(text, tone));
                return;
            }

            if (IsDisposed)
                return;
            _status.Set(text, tone);
            _tips.SetToolTip(_status, Translations.Of(text));
        }
    }
}
