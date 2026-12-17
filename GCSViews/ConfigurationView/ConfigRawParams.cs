using log4net;
using MissionPlanner.Controls;
using MissionPlanner.Utilities;
using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Timers;
using System.Windows.Forms;
using org.mariuszgromada.math.mxparser;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    [KeyboardShortcutScope("Parameter pages", 3)]
    public partial class ConfigRawParams : MyUserControl, IActivate, IDeactivate
    {
        // from http://stackoverflow.com/questions/2512781/winforms-big-paragraph-tooltip/2512895#2512895
        private const int maximumSingleLineTooltipLength = 50;

        private static readonly ILog log =
            LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        private static Hashtable tooltips = new Hashtable();
        // Changes made to the params between writing to the copter
        private readonly Hashtable _changes = new Hashtable();
        // ?
        internal static bool startup = true;
        internal static List<DataGridViewRow> rowlist = new List<DataGridViewRow>();

        // Used by Param Tree to filter by prefix
        private string filterPrefix = "";

        private NaturalStringComparer naturalsorter = new NaturalStringComparer();

        // Allow override of initial tree collapsed state (used by MainV2 instances)
        public bool? InitialTreeCollapsed { get; set; } = null;

        // Track which params have already had their metadata cells populated.
        // Static to match rowlist's lifetime — cleared when rowlist is rebuilt.
        private static readonly HashSet<string> _metadataLoaded = new HashSet<string>(StringComparer.Ordinal);

        // how many rows get their metadata at a time, how many show it, and whether a search was made before all of them did
        private const int MetadataBatch = 120;
        private int _metadataShown;
        private bool _searchedEarly;

        // Debounce: collapses rapid scroll/sort/filter into one load pass.
        private readonly System.Timers.Timer _metadataLoadTimer =
            new System.Timers.Timer { Interval = 50, AutoReset = false };

        // the link whose new parameter lists reload this page (subscribed on Activate)
        private MAVLinkInterface _paramsPort;

        // the loaded file's parameters the vehicle doesn't list, which Write Params sends by name after the rest
        private readonly Dictionary<string, double> _missingToWrite = new Dictionary<string, double>(StringComparer.Ordinal);

        // set while Load puts the out-of-range values it was told to load in the table, so the cell doesn't ask
        private bool _acceptOutOfRange;

        // set while the rows are put in the table, where one after another is the current one
        private bool _filling;

        public ConfigRawParams()
        {
            InitializeComponent();
            SplitterBar.Apply(splitContainer1);
            _metadataLoadTimer.Elapsed += MetadataLoadTimerOnElapsed;
            Params.Sorted += (s, e) =>
            {
                ScheduleVisibleMetadataLoad();
                // the current row is somewhere else
                optionsControlUpateBounds();
            };
            InitLayout();

            Disposed += (s, e) =>
            {
                if (_paramsPort != null)
                    _paramsPort.ParamListChanged -= ParamsPort_ParamListChanged;
            };
        }

        /// <summary>
        /// A complete parameter list (after connecting, a refresh, a background load) reloads the page while it shows.
        /// Pages already showing, such as the panel docked under the DATA map, otherwise keep the few params that had
        /// arrived when they were first filled.
        /// </summary>
        private void ParamsPort_ParamListChanged(object sender, EventArgs e)
        {
            if (IsDisposed || !IsHandleCreated)
                return;

            BeginInvoke((Action)(() =>
            {
                if (!IsDisposed && Visible)
                    ReloadFromParams();
            }));
        }

        /// <summary>Rebuilds the table and tree from the vehicle's current parameter list.</summary>
        private void ReloadFromParams()
        {
            startup = true;

            processToScreen();

            FilterTimerOnElapsed(null, null);

            startup = false;
        }

        public void Activate()
        {
            if (_paramsPort != MainV2.comPort)
            {
                if (_paramsPort != null)
                    _paramsPort.ParamListChanged -= ParamsPort_ParamListChanged;
                _paramsPort = MainV2.comPort;
                _paramsPort.ParamListChanged += ParamsPort_ParamListChanged;
            }

            if ((rowlist.Count == 0) || (!Settings.Instance.GetBoolean("SlowMachine", false))) startup = true;
            //If we connected to another vehicle the do a full refresh
            if (rowlist.Count != MainV2.comPort.MAV.param.Count()) startup = true;

            _changes.Clear();
            _missingToWrite.Clear();

            BUT_writePIDS.Enabled = MainV2.comPort.BaseStream.IsOpen;
            BUT_rerequestparams.Enabled = MainV2.comPort.BaseStream.IsOpen;
            BUT_reset_params.Enabled = MainV2.comPort.BaseStream.IsOpen;
            BUT_commitToFlash.Visible = MainV2.DisplayConfiguration.displayParamCommitButton;
            BUT_refreshTable.Visible = Settings.Instance.GetBoolean("SlowMachine", false);

            // Apply theming to ensure controls are themed when dynamically added
            ThemeManager.ApplyThemeTo(this);
            txt_search.ApplyTheme();
            txt_search.PlaceholderColor = Look.Blend(Look.Surface, Look.Ink, 0.45);

            Params.Enabled = false;

            foreach (DataGridViewColumn col in Params.Columns)
            {
                // Don't need to size a fill column
                if (col.AutoSizeMode == DataGridViewAutoSizeColumnMode.Fill) continue;

                // Don't need to size a column that can't be resized
                if (col.Resizable == DataGridViewTriState.False) continue;

                col.Width = WidthLeft(col) ?? col.Width;
            }
            splitContainer1.SplitterDistance = Settings.Instance.GetInt32("rawparam_splitterdistance", 180);
            // Use InitialTreeCollapsed if set, otherwise use saved setting (default false)
            splitContainer1.Panel1Collapsed = InitialTreeCollapsed ?? Settings.Instance.GetBoolean("rawparam_panel1collapsed", false);
            but_collapse.Arrow = splitContainer1.Panel1Collapsed ? ButtonArrow.Right : ButtonArrow.Left;

            processToScreen();

            Params.Enabled = true;

            startup = false;

            // Reset search box and filter when activating
            txt_search.Text = "";
            // once it shows: a page is built out of sight (BackstageView), where nothing takes the focus
            BeginInvoke((Action) (() => Params.Focus()));
        }

        public void Deactivate()
        {
            foreach (DataGridViewColumn col in Params.Columns)
            {
                // Don't need to save the width of a fill column
                if (col.AutoSizeMode == DataGridViewAutoSizeColumnMode.Fill) continue;

                // Don't need to save the width of a column that can't be resized
                if (col.Resizable == DataGridViewTriState.False) continue;

                SaveWidth(col);
            }

            Settings.Instance["rawparam_splitterdistance"] = splitContainer1.SplitterDistance.ToString();
            Settings.Instance["rawparam_panel1collapsed"] = splitContainer1.Panel1Collapsed.ToString();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            // the shortcuts are the [KeyboardShortcut] methods below
            return KeyboardShortcuts.Handle(this, ref msg, keyData);
        }

        [KeyboardShortcut(Keys.Control | Keys.S, "Write the changed parameters")]
        private void ShortcutWrite()
        {
            BUT_writePIDS_Click(null, null);
        }

        private void BUT_load_Click(object sender, EventArgs e)
        {
            using (var ofd = new OpenFileDialog
            {
                AddExtension = true,
                DefaultExt = ".param",
                RestoreDirectory = true,
                Filter = ParamFile.FileMask
            })
            {
                var dr = ofd.ShowDialog();

                if (dr == DialogResult.OK)
                {
                    loadparamsfromfile(ofd.FileName, !MainV2.comPort.BaseStream.IsOpen);

                    if (!MainV2.comPort.BaseStream.IsOpen)
                        Activate();
                }
            }
        }

        /// <summary>
        /// Puts a parameter file's values in the table for Write Params to send. The read-only, out-of-range and missing
        /// ones are reported together once, with whether to load the out-of-range values and to write the missing ones
        /// by name.
        /// </summary>
        private void loadparamsfromfile(string fn, bool offline = false)
        {
            var param2 = ParamFile.loadParamFile(fn);

            var rows = new Dictionary<string, DataGridViewRow>(StringComparer.Ordinal);
            foreach (DataGridViewRow row in Params.Rows)
            {
                var name = row.Cells[Command.Index].Value?.ToString();
                if (name != null && !rows.ContainsKey(name))
                    rows[name] = row;
            }

            var firmware = MainV2.comPort.MAV.cs.firmware.ToString();
            var sorted = ParamFileLoad.Sort(param2,
                name => rows.TryGetValue(name, out var row) ? row.Cells[Value.Index].Value?.ToString() ?? "" : null,
                name => IsReadOnly(name, firmware),
                (string name, out double min, out double max) =>
                {
                    min = 0;
                    max = 0;
                    return ParameterMetaDataRepository.GetParameterRange(name, ref min, ref max, firmware);
                });

            // through the cell's own checks (Params_CellValueChanged), which these pass
            foreach (var item in sorted.Load)
                rows[item.Key].Cells[Value.Index].Value = item.Value.ToString();

            if (offline)
            {
                // with no vehicle, the file's other parameters join the list
                foreach (var item in param2.Where(a => !rows.ContainsKey(a.Key)))
                    MainV2.comPort.MAV.param.Add(new MAVLink.MAVLinkParam(item.Key, item.Value,
                        MAVLink.MAV_PARAM_TYPE.REAL32));
                sorted.Missing.Clear();
                sorted.Own.RemoveAll(a => sorted.OwnMissing.Contains(a.Key));
                sorted.OwnMissing.Clear();
            }

            // shown whenever the file would change the vehicle's calibration (read-only values are left as they are)
            if (!sorted.HasIssues)
                return;

            // ArduPilot takes a write to any parameter it has, listed or not (ParamWriteByName)
            var byName = !offline && MainV2.comPort.MAV.apname == MAVLink.MAV_AUTOPILOT.ARDUPILOTMEGA;

            var sections = ParamFileLoad.Sections(sorted);
            var calibration = sections[0];
            var outOfRange = sections[1];
            var missing = sections[2];

            calibration.Choice = "Skip, keep the vehicle's calibration";
            calibration.Chosen = true;
            outOfRange.Choice = "Load anyway";
            outOfRange.Chosen = true;
            if (byName)
            {
                // including those behind any _ENABLE in the file (ParamWriteByName)
                missing.Choice = "Write them by name";
                missing.Chosen = true;
            }
            else
            {
                missing.Note = "Not loaded.";
            }

            var answer = ParamReportDialog.ShowReport(this, "Load",
                sorted.Load.Count + " changes from " + Path.GetFileName(fn) + " are ready to write.", sections);
            // closed without a button: only the changes above
            if (answer == DialogResult.Cancel)
                return;

            if (!calibration.Chosen)
            {
                // as they are, in range or not; those the vehicle doesn't list go by name
                _acceptOutOfRange = true;
                try
                {
                    foreach (var item in sorted.Own.Where(a => !sorted.OwnMissing.Contains(a.Key)))
                        rows[item.Key].Cells[Value.Index].Value = item.Value.ToString();
                }
                finally
                {
                    _acceptOutOfRange = false;
                }

                if (byName)
                {
                    foreach (var item in sorted.Own.Where(a => sorted.OwnMissing.Contains(a.Key)))
                        _missingToWrite[item.Key] = item.Value;
                }
            }

            if (outOfRange.Chosen)
            {
                _acceptOutOfRange = true;
                try
                {
                    foreach (var item in sorted.OutOfRange)
                        rows[item.Name].Cells[Value.Index].Value = item.Value.ToString();
                }
                finally
                {
                    _acceptOutOfRange = false;
                }
            }

            if (byName && missing.Chosen)
            {
                foreach (var item in sorted.Missing)
                    _missingToWrite[item.Key] = item.Value;
            }
        }

        private static bool IsReadOnly(string name, string firmware)
        {
            var text = ParameterMetaDataRepository.GetParameterMetaData(name, ParameterMetaDataConstants.ReadOnly,
                firmware);
            return bool.TryParse(text, out var value) && value;
        }

        private void BUT_save_Click(object sender, EventArgs e)
        {
            using (var sfd = new SaveFileDialog
            {
                AddExtension = true,
                DefaultExt = ".param",
                RestoreDirectory = true,
                Filter = "Param List|*.param;*.parm"
            })
            {
                var dr = sfd.ShowDialog();
                if (dr == DialogResult.OK)
                {
                    var data = new Hashtable();
                    foreach (DataGridViewRow row in Params.Rows)
                    {
                        try
                        {
                            var value = double.Parse(row.Cells[Value.Index].Value.ToString());

                            data[row.Cells[Command.Index].Value.ToString()] = value;
                        }
                        catch (Exception)
                        {
                            CustomMessageBox.Show(Strings.InvalidNumberEntered + " " + row.Cells[Command.Index].Value);
                        }
                    }

                    ParamFile.SaveParamFile(sfd.FileName, data);
                }
            }
        }

        private void BUT_writePIDS_Click(object sender, EventArgs e)
        {
            // sort with enable first - this ensures a function is enabled before the params it brings in are set
            var temp = _changes.Keys.Cast<string>().ToList();

            temp.SortENABLE();

            // the system ID last, after the parameters written by name too: the vehicle takes a new one straight away,
            // and no longer answers writes sent to the old one
            var systemIds = temp.Where(ParamFileLoad.IsSystemId).ToList();
            temp.RemoveAll(ParamFileLoad.IsSystemId);
            temp.AddRange(systemIds);

            var failed = new List<string>();
            bool reboot = false;
            ParamWriteByName.Outcome byName = null;

            // Disable button and show writing status
            string originalText = BUT_writePIDS.Text;
            BUT_writePIDS.Enabled = false;
            BUT_writePIDS.Text = "Writing...";
            BUT_writePIDS.Refresh();

            try
            {
            foreach (string value in temp)
            {
                if (byName == null && ParamFileLoad.IsSystemId(value))
                    byName = WriteMissingByName(ref reboot);

                try
                {
                    if (MainV2.comPort.BaseStream == null || !MainV2.comPort.BaseStream.IsOpen)
                    {
                        CustomMessageBox.Show("Your are not connected", Strings.ERROR);
                        return;
                    }

                    MainV2.comPort.setParam(value, (double)_changes[value]);
                    //check if reboot required
                    if (ParameterMetaDataRepository.GetParameterRebootRequired(value, MainV2.comPort.MAV.cs.firmware.ToString()))
                    {
                        reboot = true;
                    }
                    try
                    {
                        // set control as well
                        var textControls = Controls.Find(value, true);
                        if (textControls.Length > 0)
                        {
                            ThemeManager.ApplyThemeTo(textControls[0]);
                        }
                    }
                    catch
                    {
                    }

                    try
                    {
                        // set param table as well
                        foreach (DataGridViewRow row in Params.Rows)
                        {
                            if (row.Cells[Command.Index].Value.ToString() == value)
                            {
                                row.Cells[Value.Index].Style.BackColor = ThemeManager.ControlBGColor;
                                _changes.Remove(value);
                                break;
                            }
                        }
                    }
                    catch
                    {
                    }
                }
                catch
                {
                    failed.Add(value);
                    MarkFailed(value);
                }
            }

            if (byName == null)
                byName = WriteMissingByName(ref reboot);

            var armed = MainV2.comPort.MAV.cs.armed;
            var countChanged = MainV2.comPort.MAV.param.TotalReceived != MainV2.comPort.MAV.param.TotalReported;

            // what happened, in one dialog: a table for each set of parameters, a line for the rest
            var message = new List<string>();
            var sections = new List<ParamReportSection>();

            if (failed.Count > 0)
            {
                var notWritten = new ParamReportSection
                {
                    Title = "Not written", Columns = new[] { "Parameter", "Value" }, Note = "No answer from the vehicle."
                };
                foreach (var name in failed)
                    notWritten.Rows.Add(new[] { name, ParamFileLoad.Format((double)_changes[name]) });
                sections.Add(notWritten);
            }

            if (byName != null)
            {
                var stillMissing = WrittenByNameSection("Not on the vehicle", byName.Missing, byName);
                if (byName.Canceled)
                    stillMissing.Note = "Canceled.";
                else
                    stillMissing.Note = "These need a reboot: reboot, then load and write the file again.";

                sections.Add(WrittenByNameSection("Written by name", byName.Written, byName));
                sections.Add(WrittenByNameSection("Refused (read-only)", byName.Denied, byName));
                sections.Add(stillMissing);
            }

            if (reboot)
                message.Add("Reboot to apply some of the changes.");

            if (countChanged)
                message.Add(armed
                    ? "Some parameters won't show until the list is refreshed."
                    : "The parameter list will be refreshed.");

            var offerReboot = !armed && (reboot || (byName != null && byName.Missing.Count > 0));
            var answer = message.Count == 0 && sections.All(a => a.Rows.Count == 0)
                ? DialogResult.OK
                : ParamReportDialog.ShowReport(this, "Write Params", string.Join(" ", message), sections,
                    offerReboot ? "Reboot" : null);

            if (answer == DialogResult.Retry)
            {
                try
                {
                    MainV2.comPort.doReboot(false, true);
                }
                catch
                {
                    CustomMessageBox.Show(Strings.CommandFailed, Strings.ERROR);
                }

                return;
            }

            if (countChanged)
            {
                if (armed)
                {
                    //Hack the number of reported params to keep params list available
                    MainV2.comPort.MAV.param.TotalReported = MainV2.comPort.MAV.param.TotalReceived;
                }
                else
                {
                    //Click on refresh button
                    BUT_rerequestparams_Click(BUT_rerequestparams, null);
                }
            }
            }
            finally
            {
                // Restore button state
                BUT_writePIDS.Text = originalText;
                BUT_writePIDS.Enabled = MainV2.comPort.BaseStream.IsOpen;
            }
        }

        private static ParamReportSection WrittenByNameSection(string title, IEnumerable<string> names,
            ParamWriteByName.Outcome outcome)
        {
            var section = new ParamReportSection { Title = title, Columns = new[] { "Parameter", "Value" } };
            foreach (var name in names)
                section.Rows.Add(new[]
                {
                    name, outcome.Values.TryGetValue(name, out var value) ? ParamFileLoad.Format(value) : ""
                });
            return section;
        }

        /// <summary>
        /// The loaded file's parameters the vehicle doesn't list, by name, once any enable among the table's changes is
        /// written; null when there are none.
        /// </summary>
        private ParamWriteByName.Outcome WriteMissingByName(ref bool reboot)
        {
            if (_missingToWrite.Count == 0 || MainV2.comPort.BaseStream == null || !MainV2.comPort.BaseStream.IsOpen)
                return null;

            var outcome = WriteByName(new Dictionary<string, double>(_missingToWrite, StringComparer.Ordinal));
            _missingToWrite.Clear();

            var firmware = MainV2.comPort.MAV.cs.firmware.ToString();
            if (outcome.Written.Any(a => ParameterMetaDataRepository.GetParameterRebootRequired(a, firmware)))
                reboot = true;

            return outcome;
        }

        /// <summary>
        /// Writes parameters the vehicle doesn't list by name (<see cref="ParamWriteByName"/>), behind a progress
        /// dialog that can cancel it.
        /// </summary>
        private ParamWriteByName.Outcome WriteByName(Dictionary<string, double> values)
        {
            var port = MainV2.comPort;
            var sysid = port.sysidcurrent;
            var compid = (byte)port.compidcurrent;
            ParamWriteByName.Outcome outcome = null;

            using (var progress = new ProgressReporterDialogue
                   {
                       StartPosition = FormStartPosition.CenterScreen,
                       Text = "Write Params"
                   })
            {
                progress.DoWork += dialogue =>
                {
                    Func<bool> canceled = () => dialogue.doWorkArgs.CancelRequested;
                    outcome = ParamWriteByName.Run(values, (batch, pass) =>
                    {
                        dialogue.UpdateProgressAndStatus(-1, "Writing " + batch.Count +
                                                             " parameters the vehicle doesn't list" +
                                                             (pass > 1 ? ", pass " + pass : ""));
                        return ParamWriteByName.WriteBatch(port, sysid, compid, batch, pass, canceled);
                    }, canceled);

                    if (canceled())
                        dialogue.doWorkArgs.CancelAcknowledged = true;
                };

                ThemeManager.ApplyThemeTo(progress);
                progress.RunBackgroundOperationAsync();
            }

            if (outcome == null)
            {
                // it failed before an answer: none of them were written
                outcome = new ParamWriteByName.Outcome();
                outcome.Missing.AddRange(values.Keys.OrderBy(a => a, StringComparer.Ordinal));
                foreach (var item in values)
                    outcome.Values[item.Key] = item.Value;
            }

            return outcome;
        }

        private void BUT_compare_Click(object sender, EventArgs e)
        {
            var param2 = new Dictionary<string, double>();

            using (var ofd = new OpenFileDialog
            {
                AddExtension = true,
                DefaultExt = ".param",
                RestoreDirectory = true,
                Filter = ParamFile.FileMask
            })
            {
                var dr = ofd.ShowDialog();
                if (dr == DialogResult.OK)
                {
                    param2 = ParamFile.loadParamFile(ofd.FileName);

                    Form paramCompareForm = new ParamCompare(Params, MainV2.comPort.MAV.param, param2);

                    ThemeManager.ApplyThemeTo(paramCompareForm);
                    paramCompareForm.ShowDialog();
                }
            }
        }

        private void BUT_rerequestparams_Click(object sender, EventArgs e)
        {
            if (!MainV2.comPort.BaseStream.IsOpen)
                return;

            if (!MainV2.comPort.MAV.cs.armed || DialogResult.OK ==
                Common.MessageShowAgain("Refresh Params", Strings.WarningUpdateParamList, true))
            {
                ((Control)sender).Enabled = false;

                try
                {
                    // raises ParamListChanged when done, which reloads this page (ParamsPort_ParamListChanged)
                    MainV2.comPort.getParamList();
                }
                catch (Exception ex)
                {
                    log.Error("Exception getting param list", ex);
                    CustomMessageBox.Show(Strings.ErrorReceivingParams, Strings.ERROR);
                }


                ((Control)sender).Enabled = true;
            }
        }

        private void Params_CellValueChanged(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex == -1 || e.ColumnIndex == -1 || startup || e.ColumnIndex != Value.Index)
                return;
            try
            {
                if (Params[Command.Index, e.RowIndex].Value.ToString().EndsWith("_REV") &&
                    (Params[Command.Index, e.RowIndex].Value.ToString().StartsWith("RC") ||
                     Params[Command.Index, e.RowIndex].Value.ToString().StartsWith("HS")))
                {
                    if (Params[e.ColumnIndex, e.RowIndex].Value.ToString() == "0")
                        Params[e.ColumnIndex, e.RowIndex].Value = "-1";
                }

                double min = 0;
                double max = 0;

                var value = Params[e.ColumnIndex, e.RowIndex].Value.ToString();
                value = value.Replace(',', '.');

                var newvalue = (double) new Expression(value).calculate();
                if (double.IsNaN(newvalue) || double.IsInfinity(newvalue))
                {
                    throw new Exception();
                }

                var readonly1 = ParameterMetaDataRepository.GetParameterMetaData(
                    Params[Command.Index, e.RowIndex].Value.ToString(),
                    ParameterMetaDataConstants.ReadOnly, MainV2.comPort.MAV.cs.firmware.ToString());
                if (!String.IsNullOrEmpty(readonly1))
                {
                    var readonly2 = bool.Parse(readonly1);
                    if (readonly2)
                    {
                        CustomMessageBox.Show(
                            Params[Command.Index, e.RowIndex].Value +
                            " is marked as ReadOnly, and will not be changed", "ReadOnly",
                            MessageBoxButtons.OK);
                        Params.CellValueChanged -= Params_CellValueChanged;
                        Params[e.ColumnIndex, e.RowIndex].Value = cellEditValue;
                        Params.CellValueChanged += Params_CellValueChanged;
                        return;
                    }
                }

                if (!_acceptOutOfRange &&
                    ParameterMetaDataRepository.GetParameterRange(Params[Command.Index, e.RowIndex].Value.ToString(),
                    ref min, ref max, MainV2.comPort.MAV.cs.firmware.ToString()))
                {
                    if (newvalue > max || newvalue < min)
                    {
                        if (
                            CustomMessageBox.Show(
                                Params[Command.Index, e.RowIndex].Value +
                                " value is out of range. Do you want to continue?", "Out of range",
                                MessageBoxButtons.YesNo) == (int)DialogResult.No)
                        {
                            Params.CellValueChanged -= Params_CellValueChanged;
                            Params[e.ColumnIndex, e.RowIndex].Value = cellEditValue;
                            Params.CellValueChanged += Params_CellValueChanged;
                            return;
                        }
                    }
                }

                Params[e.ColumnIndex, e.RowIndex].Style.BackColor = Color.Green;
                log.InfoFormat("Queue change {0} = {1} ({2})", Params[Command.Index, e.RowIndex].Value, Params[e.ColumnIndex, e.RowIndex].Value, newvalue);
                _changes[Params[Command.Index, e.RowIndex].Value] = newvalue;

                Params.CellValueChanged -= Params_CellValueChanged;
                Params[e.ColumnIndex, e.RowIndex].Value = newvalue.ToString();
                Params.CellValueChanged += Params_CellValueChanged;
            }
            catch (Exception)
            {
                Params[e.ColumnIndex, e.RowIndex].Style.BackColor = Color.Red;
            }


            if (!_fromOptions)
                FollowValue(e);
            // not out of a number being stepped, nor away from what is pressed once one is typed
            else if (optionsControl?.Controls[0] is NumericUpDown)
                return;

            Params.Focus();
        }

        // one the vehicle didn't take, which stays changed, to be written again
        private void MarkFailed(string name)
        {
            foreach (DataGridViewRow row in Params.Rows)
            {
                if (row.Cells[Command.Index].Value?.ToString() == name)
                    row.Cells[Value.Index].Style.BackColor = Color.Red;
            }
        }

        private static string AddNewLinesForTooltip(string text)
        {
            if (text.Length < maximumSingleLineTooltipLength)
                return text;
            var lineLength = (int)Math.Sqrt(text.Length) * 2;
            var sb = new StringBuilder();
            var currentLinePosition = 0;
            for (var textIndex = 0; textIndex < text.Length; textIndex++)
            {
                // If we have reached the target line length and the next
                // character is whitespace then begin a new line.
                if (currentLinePosition >= lineLength &&
                    char.IsWhiteSpace(text[textIndex]))
                {
                    sb.Append(Environment.NewLine);
                    currentLinePosition = 0;
                }
                // If we have just started a new line, skip all the whitespace.
                if (currentLinePosition == 0)
                    while (textIndex < text.Length && char.IsWhiteSpace(text[textIndex]))
                        textIndex++;
                // Append the next character.
                if (textIndex < text.Length) sb.Append(text[textIndex]);
                currentLinePosition++;
            }
            return sb.ToString();
        }

        internal void processToScreen()
        {
            toolTip1.RemoveAll();
            var current = Params.CurrentRow?.Cells[Command.Index].Value as string;
            Params.Rows.Clear();
            log.Info("processToScreen");

            var list = new List<string>();

            // process hashdefines and update display
            // But only if startup is true, otherwise we assume that rowlist is valid and just put it back
            // to the gridview

            if (startup)
            {
                foreach (string item in MainV2.comPort.MAV.param.Keys)
                    list.Add(item);

                rowlist.Clear();
                _metadataLoaded.Clear();
                _metadataShown = 0;

                bool has_defaults = false;
                var fav_params = Settings.Instance.GetList("fav_params");

                // Create rows with minimal data first (fast)
                foreach (var value in list)
                {
                    if (string.IsNullOrEmpty(value))
                        continue;

                    // Skip if parameter doesn't exist in the param dictionary
                    if (MainV2.comPort?.MAV?.param == null || !MainV2.comPort.MAV.param.ContainsKey(value))
                        continue;

                    var row = new DataGridViewRow() { Height = 36 };
                    row.CreateCells(Params);
                    row.Cells[Command.Index].Value = value;
                    row.Cells[Value.Index].Value = MainV2.comPort.MAV.param[value].ToString();
                    row.Cells[Fav.Index].Value = fav_params.Contains(value);

                    if (MainV2.comPort.MAV.param[value].default_value.HasValue)
                    {
                        has_defaults = true;
                        row.Cells[Default_value.Index].Value = MainV2.comPort.MAV.param[value].default_value_to_string();
                    }
                    else
                    {
                        row.Cells[Default_value.Index].Value = "NaN";
                    }

                    rowlist.Add(row);
                }

                Default_value.Visible = has_defaults;
                chk_none_default.Visible = has_defaults;
            }
            //update values in rowlist
            if (!startup)
            {
                foreach (DataGridViewRow r in rowlist)
                {
                    r.Cells[Value.Index].Value = MainV2.comPort.MAV.param[r.Cells[Command.Index].Value.ToString()].ToString();
                }
            }


            log.Info("about to add all");

            // Set up autocomplete for search box with parameter names
            if (startup)
                txt_search.SetAutoCompleteSource(list);

            Params.SuspendLayout();
            Params.Visible = false;

            _filling = true;
            try
            {
                Params.Rows.AddRange(rowlist.ToArray());

                log.Info("about to sort");

                Params.SortCompare -= OnParamsOnSortCompare;
                Params.SortCompare += OnParamsOnSortCompare;

                Params.Sort(Params.Columns[Command.Index], ListSortDirection.Ascending);

                // on the parameter it was on, or the first
                var row = Params.Rows.Cast<DataGridViewRow>()
                    .FirstOrDefault(a => current == null || a.Cells[Command.Index].Value as string == current);
                if (row != null)
                    Params.CurrentCell = row.Cells[Command.Index];
            }
            finally
            {
                _filling = false;
            }

            Params.Visible = true;
            Params.ResumeLayout();

            if (splitContainer1.Panel1Collapsed == false)
            {
                BuildTree();
            }

            ScheduleVisibleMetadataLoad();

            log.Info("Done");
        }

        // Debounced kick: collapses rapid scroll/sort/filter into one pass.
        private void ScheduleVisibleMetadataLoad()
        {
            try
            {
                _metadataLoadTimer.Stop();
                _metadataLoadTimer.Start();
            }
            catch { }
        }

        private void MetadataLoadTimerOnElapsed(object sender, ElapsedEventArgs e)
        {
            try
            {
                if (Params == null || Params.IsDisposed || !Params.IsHandleCreated)
                    return;
                Params.BeginInvoke((Action)LoadVisibleMetadataNow);
            }
            catch { }
        }

        // Runs on UI thread. Picks visible rows (+ buffer) whose metadata hasn't been
        // loaded, marks them loaded, and hands off the actual XML lookup + cell update
        // to a background task.
        private void LoadVisibleMetadataNow()
        {
            if (Params == null || Params.IsDisposed || Params.Rows.Count == 0)
                return;

            string firmware;
            try { firmware = MainV2.comPort.MAV.cs.firmware.ToString(); }
            catch { return; }

            int firstVisible = Params.FirstDisplayedScrollingRowIndex;
            if (firstVisible < 0) firstVisible = 0;
            int displayedCount = Math.Max(1, Params.DisplayedRowCount(true));
            const int buffer = 30;
            int total = Params.Rows.Count;
            int start = Math.Max(0, firstVisible - buffer);
            int end = Math.Min(total, firstVisible + displayedCount + buffer);

            var rowsToLoad = new List<KeyValuePair<DataGridViewRow, string>>();
            for (int i = start; i < end; i++)
            {
                var row = Params.Rows[i];
                if (!row.Visible) continue;
                var name = row.Cells[Command.Index].Value?.ToString();
                if (string.IsNullOrEmpty(name)) continue;
                if (_metadataLoaded.Contains(name)) continue;
                _metadataLoaded.Add(name);
                rowsToLoad.Add(new KeyValuePair<DataGridViewRow, string>(row, name));
            }

            // once those are in, the rest a few at a time: the search looks in the descriptions of those out of sight too
            if (rowsToLoad.Count == 0)
            {
                for (int i = 0; i < total && rowsToLoad.Count < MetadataBatch; i++)
                {
                    var name = Params.Rows[i].Cells[Command.Index].Value?.ToString();
                    if (!string.IsNullOrEmpty(name) && _metadataLoaded.Add(name))
                        rowsToLoad.Add(new KeyValuePair<DataGridViewRow, string>(Params.Rows[i], name));
                }
            }

            if (rowsToLoad.Count == 0)
            {
                if (_searchedEarly && _metadataShown >= total)
                {
                    _searchedEarly = false;
                    FilterTimerOnElapsed(null, null);
                }

                return;
            }

            Task.Run(() => LoadMetadataAndUpdateCells(rowsToLoad, firmware));
        }

        private void LoadMetadataAndUpdateCells(
            List<KeyValuePair<DataGridViewRow, string>> rowsToLoad, string firmware)
        {
            // Build the cell-update closures off the UI thread, then apply in one batch.
            var updates = new List<Action>(rowsToLoad.Count);
            foreach (var kvp in rowsToLoad)
            {
                var row = kvp.Key;
                var name = kvp.Value;
                try
                {
                    var desc = ParameterMetaDataRepository.GetParameterMetaData(name,
                        ParameterMetaDataConstants.Description, firmware);
                    if (string.IsNullOrEmpty(desc)) continue;
                    var range = ParameterMetaDataRepository.GetParameterMetaData(name,
                        ParameterMetaDataConstants.Range, firmware);
                    var options = ParameterMetaDataRepository.GetParameterMetaData(name,
                        ParameterMetaDataConstants.Values, firmware);
                    var units = ParameterMetaDataRepository.GetParameterMetaData(name,
                        ParameterMetaDataConstants.Units, firmware);
                    var bits = ParameterMetaDataRepository.GetParameterMetaData(name,
                        ParameterMetaDataConstants.Bitmask, firmware);
                    var choices = ParamChoices.Parse(bits, true) ?? ParamChoices.Parse(options, false);
                    // listed as options are
                    if (options.Length == 0)
                        options = bits.Replace(", ", ",");

                    var capturedRow = row;
                    var capturedDesc = desc;
                    var tip = AddNewLinesForTooltip(desc);
                    var capturedRange = range;
                    var capturedOptions = options;
                    var capturedUnits = units;
                    updates.Add(() =>
                    {
                        try
                        {
                            if (capturedRow.Index < 0) return;
                            capturedRow.Cells[Command.Index].ToolTipText = tip;
                            capturedRow.Cells[Value.Index].ToolTipText = tip;
                            capturedRow.Cells[Units.Index].Value = capturedUnits;
                            capturedRow.Cells[Options.Index].Value =
                                (capturedRange + "\n" + capturedOptions.Replace(",", "\n")).Trim();
                            if (capturedOptions.Length > 0)
                                capturedRow.Cells[Options.Index].ToolTipText = capturedOptions.Replace(',', '\n');
                            capturedRow.Cells[Options.Index].Tag = choices;
                            capturedRow.Cells[Desc.Index].Value = capturedDesc;
                            capturedRow.Cells[Desc.Index].ToolTipText = tip;
                        }
                        catch { }
                    });
                }
                catch (Exception ex)
                {
                    log.Error(ex);
                }
            }

            try
            {
                if (Params.IsHandleCreated && !Params.IsDisposed)
                {
                    Params.BeginInvoke((Action)(() =>
                    {
                        foreach (var u in updates) u();
                        // on to those left, unless it is for rows that were replaced meanwhile
                        if (rowsToLoad[0].Key.Index < 0)
                            return;
                        _metadataShown += rowsToLoad.Count;
                        ScheduleVisibleMetadataLoad();
                    }));
                }
            }
            catch { }
        }

        private void BuildTree()
        {
            // Get command names from the gridview
            BuildTree(treeView1, Params.Rows.Cast<DataGridViewRow>().Select(a => a.Cells[Command.Index].Value.ToString()));
        }

        /// <summary>Fills a tree with parameters in groups, by what their names start with.</summary>
        internal static void BuildTree(TreeView treeView1, IEnumerable<string> names)
        {
            treeView1.Nodes.Clear();
            // put in the tree once it is whole, which is quicker
            var all = new TreeNode("All");
            var currentNode = all;
            string currentPrefix = "";

            List<string> commands = names.Distinct().ToList();

            // Sort them again (because of the favorites, they may be out of order)
            commands.Sort(new NaturalStringComparer());

            for (int i = 0; i < commands.Count; i++)
            {
                string param = commands[i];

                // While param does not start with currentPrefix, step up a layer in the tree
                while (!param.StartsWith(currentPrefix))
                {
                    currentPrefix = currentPrefix.RemoveFromEnd(currentNode.Text.Split('_').Last() + "_");
                    currentNode = currentNode.Parent;
                }

                // If this is the last parameter, add it
                if (i == commands.Count - 1)
                {
                    currentNode.Nodes.Add(param);
                    break;
                }

                string next_param = commands[i + 1];
                // While the next parameter has a common prefix with this, add branch nodes
                string nodeToAdd = param.Substring(currentPrefix.Length).Split('_')[0] + "_";
                while (nodeToAdd.Length > 1 // While the currentPrefix is smaller than param
                    && param.StartsWith(currentPrefix + nodeToAdd) // And while this parameter starts with currentPrefix+nodeToAdd (needed for edge case where next_param starts with the full name of this param; see Q_PLT_Y_RATE and Q_PLT_Y_RATE_TC)
                    && next_param.StartsWith(currentPrefix + nodeToAdd)) // And the next parameter also starts with currentPrefix
                {
                    currentPrefix += nodeToAdd;
                    currentNode = currentNode.Nodes.Add(currentPrefix.Substring(0, currentPrefix.Length - 1));
                    nodeToAdd = param.Substring(currentPrefix.Length).Split('_')[0] + "_";
                }
                currentNode.Nodes.Add(param);
            }
            all.Expand();
            treeView1.Nodes.Add(all);
        }


        // Based on https://gist.github.com/Nazardo/e42de483a03ec2e1ef9348e23bec4f95
        // (c) 2019 M. Levra

        public sealed class NaturalStringComparer : IComparer<string>
        {
            #region IComparer<string> Members

            public int Compare(string x, string y)
            {
                return NaturalCompare(x, y);
            }

            #endregion

            public int NaturalCompare(string x, string y)
            {
                int indexX = 0;
                int indexY = 0;
                while (true)
                {
                    // Handle the case when one string has ended.
                    if (indexX == x.Length)
                    {
                        return indexY == y.Length ? 0 : -1;
                    }
                    if (indexY == y.Length)
                    {
                        return 1;
                    }

                    char charX = x[indexX];
                    char charY = y[indexY];
                    if (char.IsDigit(charX) && char.IsDigit(charY))
                    {
                        // Skip leading zeroes in numbers.
                        while (indexX < x.Length && x[indexX] == '0')
                        {
                            indexX++;
                        }
                        while (indexY < y.Length && y[indexY] == '0')
                        {
                            indexY++;
                        }

                        // Find the end of numbers
                        int endNumberX = indexX;
                        int endNumberY = indexY;
                        while (endNumberX < x.Length && char.IsDigit(x[endNumberX]))
                        {
                            endNumberX++;
                        }
                        while (endNumberY < y.Length && char.IsDigit(y[endNumberY]))
                        {
                            endNumberY++;
                        }

                        int digitsLengthX = endNumberX - indexX;
                        int digitsLengthY = endNumberY - indexY;

                        // If the lengths are different, then the longer number is bigger
                        if (digitsLengthX != digitsLengthY)
                        {
                            return digitsLengthX - digitsLengthY;
                        }
                        // Compare numbers digit by digit
                        while (indexX < endNumberX)
                        {
                            if (x[indexX] != y[indexY])
                                return x[indexX] - y[indexY];
                            indexX++;
                            indexY++;
                        }
                    }
                    else
                    {
                        // Plain characters comparison
                        int compareResult = char.ToUpperInvariant(charX).CompareTo(char.ToUpperInvariant(charY));
                        if (compareResult != 0)
                        {
                            return compareResult;
                        }
                        indexX++;
                        indexY++;
                    }
                }
            }
        }



        private void OnParamsOnSortCompare(object sender, DataGridViewSortCompareEventArgs args)
        {
            var fav1obj = Params[Fav.Index, args.RowIndex1].Value;
            var fav2obj = Params[Fav.Index, args.RowIndex2].Value;

            var fav1 = fav1obj == null ? false : (bool)fav1obj;

            var fav2 = fav2obj == null ? false : (bool)fav2obj;

            if (args.CellValue1 == null)
                return;

            if (args.CellValue2 == null)
                return;

            args.SortResult = naturalsorter.NaturalCompare(args.CellValue1.ToString(), args.CellValue2.ToString());
            args.Handled = true;

            if (fav1 && fav2)
            {
                return;
            }

            if (fav1 || fav2)
                args.SortResult = fav1.CompareTo(fav2) * (Params.SortOrder == SortOrder.Ascending ? -1 : 1);
        }

        void filterList(string searchfor)
        {
            DateTime start = DateTime.Now;
            var focused = Params.ContainsFocus;
            Params.Visible = false;
            _searchedEarly = searchfor.Length >= 2 && _metadataShown < Params.RowCount;
            if (searchfor.Length >= 2 || searchfor.Length == 0)
            {
                Regex filter = new Regex(searchfor.Replace("*", ".*").Replace("..*", ".*"), RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.Singleline);

                foreach (DataGridViewRow row in Params.Rows)
                {
                    string name = row.Cells[Command.Index].Value.ToString();
                    if (name != filterPrefix.TrimEnd('_') && !name.StartsWith(filterPrefix))
                    {
                        row.Visible = false;
                        continue;
                    }
                    foreach (DataGridViewCell cell in row.Cells)
                    {
                        if (cell.Value != null && filter.IsMatch(cell.Value.ToString()))
                        {
                            row.Visible = true;
                            break;
                        }
                        row.Visible = false;
                    }
                }
            }

            if (chk_modified.Checked)
            {
                foreach (DataGridViewRow row in Params.Rows)
                {
                    // is it modified? - always show
                    if (_changes.ContainsKey(row.Cells[Command.Index].Value))
                    {
                        row.Visible = true;
                    }
                    else
                    {
                        row.Visible = false;
                    }
                }
            }

            if (chk_none_default.Checked)
            {
                foreach (DataGridViewRow row in Params.Rows)
                {
                    row.Visible = row.Cells[Default_value.Index].Value.ToString() != row.Cells[Value.Index].Value.ToString();
                }
            }

            Params.Visible = true;
            if (focused)
                Params.Focus();

            // what is found from its start, and among all of them the current one
            var current = searchfor.Length == 0 && Params.CurrentRow?.Visible == true ? Params.CurrentRow.Index : -1;
            var first = Math.Max(current, Params.Rows.GetFirstRow(DataGridViewElementStates.Visible));
            if (first >= 0 && Params.DisplayedRowCount(false) > 0 && (current < 0 || !Params.Rows[current].Displayed))
                Params.FirstDisplayedScrollingRowIndex = first;

            log.InfoFormat("Filter: {0}ms", (DateTime.Now - start).TotalMilliseconds);
        }

        private void BUT_reset_params_Click(object sender, EventArgs e)
        {
            if (
                CustomMessageBox.Show("This will reset all params to their default value\nAre you sure?", "Reset",
                    MessageBoxButtons.YesNo) == (int)DialogResult.Yes)
            {
                try
                {
                    MainV2.comPort.setParam(new[] { "FORMAT_VERSION", "SYSID_SW_MREV" }, 0);
                    Thread.Sleep(1000);
                    MainV2.comPort.doReboot(false, true);
                    MainV2.comPort.BaseStream.Close();


                    CustomMessageBox.Show(
                        "Your board is now rebooting, You will be required to reconnect to the autopilot.");
                }
                catch (Exception ex)
                {
                    log.Error(ex);
                    CustomMessageBox.Show(Strings.ErrorCommunicating + "\n" + ex, Strings.ERROR);
                }
            }
        }

        private readonly System.Timers.Timer _filterTimer = new System.Timers.Timer();
        private string cellEditValue;

        private void txt_search_TextChanged(object sender, EventArgs e)
        {
            _filterTimer.Elapsed -= FilterTimerOnElapsed;
            _filterTimer.Stop();
            _filterTimer.Interval = 500;
            _filterTimer.Elapsed += FilterTimerOnElapsed;
            _filterTimer.Start();
        }

        public void FilterTimerOnElapsed(object sender, ElapsedEventArgs elapsedEventArgs)
        {
            _filterTimer.Stop();
            Invoke((Action)delegate
           {
               filterList(txt_search.Text);
               optionsControlUpateBounds();
               ScheduleVisibleMetadataLoad();
           });
        }

        private void Params_CellContentClick(object sender, DataGridViewCellEventArgs e)
        {
            // Only process the Description column
            if (e.RowIndex == -1 || startup)
                return;

            if (e.ColumnIndex == Desc.Index)
            {
                try
                {
                    string descStr = Params[e.ColumnIndex, e.RowIndex].Value.ToString();
                    CheckForUrlAndLaunchInBrowser(descStr);
                }
                catch
                {
                }
            }

            if (e.ColumnIndex == Fav.Index)
            {
                var check = Params[e.ColumnIndex, e.RowIndex].EditedFormattedValue;
                var name = Params[Command.Index, e.RowIndex].Value.ToString();

                if (check != null && (bool)check)
                {
                    // add entry
                    Settings.Instance.AppendList("fav_params", name);
                }
                else
                {
                    // remove entry
                    var list = Settings.Instance.GetList("fav_params");
                    Settings.Instance.SetList("fav_params", list.Where(s => s != name));
                }

                Params.Sort(Command, ListSortDirection.Ascending);
            }
        }

        public static void CheckForUrlAndLaunchInBrowser(string stringWithPossibleUrl)
        {
            if (stringWithPossibleUrl == null)
                return;

            foreach (string url in stringWithPossibleUrl.Split(' '))
            {
                Uri uriResult;
                if (Uri.TryCreate(url, UriKind.Absolute, out uriResult) &&
                    (uriResult.Scheme == Uri.UriSchemeHttp || uriResult.Scheme == Uri.UriSchemeHttps))
                {
                    try
                    {
                        // launch the URL in your default browser
                        System.Diagnostics.Process process = new System.Diagnostics.Process();
                        process.StartInfo.UseShellExecute = true;
                        process.StartInfo.FileName = url;
                        process.Start();
                    }
                    catch { }

                    // only handle the first valid URL
                    return;
                }
            }
        }

        private void BUT_commitToFlash_Click(object sender, EventArgs e)
        {
            try
            {
                MainV2.comPort.doCommand(MainV2.comPort.sysidcurrent, (byte)MainV2.comPort.compidcurrent, MAVLink.MAV_CMD.PREFLIGHT_STORAGE, 1.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f);
            }
            catch
            {
                CustomMessageBox.Show("Invalid command");
                return;
            }

            CustomMessageBox.Show("Parameters committed to non-volatile memory");
            return;
        }

        private void chk_filter_CheckedChanged(object sender, EventArgs e)
        {
            FilterTimerOnElapsed(null, null);
        }

        private void Params_CellBeginEdit(object sender, DataGridViewCellCancelEventArgs e)
        {
            cellEditValue = Params[e.ColumnIndex, e.RowIndex].Value.ToString();
        }

        private void BUT_refreshTable_Click(object sender, EventArgs e)
        {
            startup = true;
            processToScreen();
            startup = false;
        }

        private void treeView1_AfterSelect(object sender, TreeViewEventArgs e)
        {
            // the first one, which the tree picks itself as it is given the keyboard
            if (e.Action == TreeViewAction.Unknown)
                return;

            string txt = treeView1.SelectedNode.Text + "_";
            if (txt == "All_") txt = "";
            filterPrefix = txt;
            FilterTimerOnElapsed(null, null);
        }

        private void but_collapse_Click(object sender, EventArgs e)
        {
            if (splitContainer1.Panel1Collapsed)
            {
                but_collapse.Arrow = ButtonArrow.Left;
                splitContainer1.Panel1Collapsed = false;
                BuildTree();
            }
            else
            {
                but_collapse.Arrow = ButtonArrow.Right;
                splitContainer1.Panel1Collapsed = true;
                filterPrefix = "";
                FilterTimerOnElapsed(null, null);
            }
        }

        private void BUT_reboot_Click(object sender, EventArgs e)
        {
            if (CustomMessageBox.Show("Are you sure you want to reboot the autopilot?", "Reboot", MessageBoxButtons.YesNo) == (int)DialogResult.Yes)
            {
                try
                {
                    MainV2.comPort.doReboot(false, true);
                }
                catch
                {
                    CustomMessageBox.Show(Strings.CommandFailed, Strings.ERROR);
                }
            }
        }

        Control optionsControl;
        // Create and place the relevant control in the options column when a row is entered
        private void Params_RowEnter(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0 || _filling)
                return;

            RemoveOptions();

            // the row itself, wherever sorting puts it
            var row = Params.Rows[e.RowIndex];
            string param_name = row.Cells[Command.Index].Value.ToString();
            string vehicle = MainV2.comPort.MAV.cs.firmware.ToString();
            var options = ParameterMetaDataRepository.GetParameterOptionsInt(param_name, vehicle);
            var bitmask = ParameterMetaDataRepository.GetParameterBitMaskInt(param_name, vehicle);
            // If this is a bitmask, a list of its bits to tick
            if (bitmask.Count > 0)
            {
                Func<double> number = () => ParamChoices.Number(row.Cells[Value.Index].Value?.ToString());
                ShowOptions(new BitsBox(ParamChoices.Of(param_name, vehicle), number, bit =>
                {
                    // Try and get type so the correct bitmask to value convertion is done
                    var type = MAVLink.MAV_PARAM_TYPE.INT32;
                    if (MainV2.comPort.MAV.param.ContainsKey(param_name))
                    {
                        type = MainV2.comPort.MAV.param[param_name].TypeAP;
                    }

                    SetFromOptions(row, ParamChoices.Toggle(number(), bit, type).ToString(CultureInfo.InvariantCulture));
                }), e.RowIndex);
            }
            // If there are options, create a combo box and populate it with the options
            else if (options.Count > 0)
            {
                // with a binding of its own the options are in it at once, shown or not, for the value to choose one
                ComboBox cmb = new ComboBox() { BindingContext = new BindingContext() };
                ComboLook.SetHeight(cmb, Look.FieldHeight);
                cmb.DropDownStyle = ComboBoxStyle.DropDownList;
                cmb.DataSource = options;
                cmb.DisplayMember = "Value";
                cmb.ValueMember = "Key";

                // Widen the dropdown menu if the text is too long
                // https://www.codeproject.com/Articles/5801/Adjust-combo-box-drop-down-list-width-to-longest-s
                cmb.DropDown += (s, ev) =>
                {
                    ComboBox senderComboBox = (ComboBox)s;
                    int width = senderComboBox.DropDownWidth;
                    Graphics g = senderComboBox.CreateGraphics();
                    Font font = senderComboBox.Font;
                    int vertScrollBarWidth =
                        (senderComboBox.Items.Count > senderComboBox.MaxDropDownItems)
                        ? SystemInformation.VerticalScrollBarWidth : 0;

                    int newWidth;
                    foreach (KeyValuePair<int, string> item in ((ComboBox)s).Items)
                    {
                        newWidth = (int)g.MeasureString(item.Value, font).Width
                            + vertScrollBarWidth;
                        if (width < newWidth)
                        {
                            width = newWidth;
                        }
                    }
                    senderComboBox.DropDownWidth = width;
                };

                ShowOptions(cmb, e.RowIndex);

                // Populate the current selection from the cell value, if it's valid
                int val = -1;
                if(int.TryParse(Params[Value.Index, e.RowIndex].Value.ToString(), out val))
                {
                    cmb.SelectedValue = val;
                }
                else
                {
                    cmb.SelectedIndex = -1;
                }

                // When the combo box selection changes, update the cell value
                cmb.SelectedIndexChanged += (s, a) =>
                {
                    SetFromOptions(row, cmb.SelectedValue.ToString());
                };
            }

            // Otherwise, this is a simple numeric parameter
            else
            {
                double min = -32768.0;
                double max = 32768.0;
                if (ParameterMetaDataRepository.GetParameterRange(param_name, ref min, ref max, vehicle))
                {
                    // Default increment is the range divided by 1000, rounded to the nearest power of 10
                    double inc = Math.Pow(10, Math.Floor(Math.Log10((max - min) / 1000)));

                    ParameterMetaDataRepository.GetParameterIncrement(param_name, ref inc, vehicle);

                    NumericUpDown num = new NumericUpDown();

                    // Set the number of decimal places based on the increment, or the minimum value if it's smaller (but not zero)
                    int decimalPlaces = (int)Math.Round(Math.Max(0, -Math.Log10(Math.Abs(inc))));
                    if (Math.Abs(min) < inc && Math.Abs(min) >= 1e-9)
                    {
                        decimalPlaces = (int)Math.Round(Math.Max(0, -Math.Log10(Math.Abs(min))));
                    }
                    num.DecimalPlaces = decimalPlaces;
                    num.Minimum = Math.Round((decimal)min, num.DecimalPlaces);
                    num.Maximum = Math.Round((decimal)max, num.DecimalPlaces);
                    num.Increment = Math.Round((decimal)inc, num.DecimalPlaces);

                    // Parse the cell. Clamp the value to the bounds.
                    decimal val = num.Minimum;
                    decimal.TryParse(Params[Value.Index, e.RowIndex].Value?.ToString(), out val);
                    val = Math.Min(val, num.Maximum);
                    val = Math.Max(val, num.Minimum);
                    num.Value = Math.Round(val, num.DecimalPlaces);

                    // Update the cell as the number in the box is stepped, or typed and left: each digit of it would be
                    // a value of its own, out of range more often than not
                    num.ValueChanged += (s, a) =>
                    {
                        SetFromOptions(row, num.Value.ToString("F" + num.DecimalPlaces, CultureInfo.InvariantCulture));
                    };

                    ShowOptions(num, e.RowIndex, NumberWidth);
                }

            }

        }

        private void RemoveOptions()
        {
            // taking it out can have the table enter a row, for the focus it leaves behind, and come here again
            var was = optionsControl;
            optionsControl = null;
            if (was == null)
                return;

            try
            {
                Params.Controls.Remove(was);
                was.Dispose();
            }
            catch (Exception ex)
            {
                log.Error(ex);
            }
        }

        // Upate the size and location of our options control whenever a scroll or resize happens
        private void optionsControlUpateBounds()
        {
            if (optionsControl != null)
            {
                if (Params.CurrentRow == null)
                {
                    RemoveOptions();
                    return;
                }
                PlaceOptions(Params.CurrentRow.Index);
            }
        }

        private void Params_Scroll(object sender, ScrollEventArgs e)
        {
            optionsControlUpateBounds();
            ScheduleVisibleMetadataLoad();
        }

        private void Params_RowHeightChanged(object sender, DataGridViewRowEventArgs e)
        {
            if(e.Row == Params.CurrentRow || e.Row.Index + 1 == Params.CurrentRow?.Index)
            {
                optionsControlUpateBounds();
            }
        }

        private void Params_ColumnWidthChanged(object sender, DataGridViewColumnEventArgs e)
        {
            if (e.Column.Index == Options.Index || e.Column.Index + 1 == Options.Index)
            {
                optionsControlUpateBounds();
            }
        }
    }

}
