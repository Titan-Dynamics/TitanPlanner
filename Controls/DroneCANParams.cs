using log4net;
using MissionPlanner.Utilities;
using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Timers;
using System.Windows.Forms;
using DroneCAN;
using MissionPlanner.GCSViews.ConfigurationView;
using static DroneCAN.DroneCAN;

namespace MissionPlanner.Controls
{
    [KeyboardShortcutScope("Parameter pages", 3)]
    public partial class DroneCANParams : MyUserControl, IActivate, IDeactivate
    {
        // ?
        internal bool startup = true;

        // from http://stackoverflow.com/questions/2512781/winforms-big-paragraph-tooltip/2512895#2512895
        private const int maximumSingleLineTooltipLength = 50;

        private static readonly ILog log =
            LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        private static Hashtable tooltips = new Hashtable();
        // Changes made to the params between writing to the copter
        private readonly Hashtable _changes = new Hashtable();
        private DroneCAN.DroneCAN _can;
        private byte _node;
        private List<DroneCAN.DroneCAN.uavcan_protocol_param_GetSet_res> _paramlist;
        private readonly System.Timers.Timer _filterTimer = new System.Timers.Timer();

        public DroneCANParams(DroneCAN.DroneCAN can, byte node, List<DroneCAN.DroneCAN.uavcan_protocol_param_GetSet_res> paramlist)
        {
            _can = can;
            _paramlist = paramlist;
            _node = node;

            InitializeComponent();
            InitLayout();

            this.Text = "Parameters of node " + node + ", " + can.GetNodeName(node);

            Params.CellValidating += CellValidatingEvtHdlr;
        }

        public void Activate()
        {
            startup = true;

            ThemeManager.ApplyThemeTo(this);

            _changes.Clear();

            BUT_writePIDS.Enabled = true;
            BUT_rerequestparams.Enabled = true;
            BUT_commitToFlash.Visible = true;

            ShowGroups(!Settings.Instance.GetBoolean(GroupsSetting));
            foreach (DataGridViewColumn col in Params.Columns)
            {
                if (col.AutoSizeMode != DataGridViewAutoSizeColumnMode.Fill)
                    col.Width = Math.Max(30, Settings.Instance.GetInt32(WidthKey(col), col.Width));
            }

            Params.Enabled = false;

            processToScreen();

            Params.Enabled = true;

            startup = false;

            txt_search.Focus();
        }

        public void Deactivate()
        {
            foreach (DataGridViewColumn col in Params.Columns)
            {
                if (col.AutoSizeMode != DataGridViewAutoSizeColumnMode.Fill)
                    Settings.Instance[WidthKey(col)] = col.Width.ToString();
            }
        }

        private string NameOf(DataGridViewRow row)
        {
            return row.Cells[Command.Index].Value?.ToString() ?? "";
        }

        private uavcan_protocol_param_GetSet_res ParamOf(string name)
        {
            return _paramlist.FirstOrDefault(a => ASCIIEncoding.ASCII.GetString(a.name, 0, a.name_len) == name);
        }

        // whether its value is text, such as the node's name, and not a number
        private bool IsText(string name)
        {
            return ParamOf(name)?.value.uavcan_protocol_param_Value_type == uavcan_protocol_param_Value.uavcan_protocol_param_Value_type_t
                .UAVCAN_PROTOCOL_PARAM_VALUE_TYPE_STRING_VALUE;
        }

        // a value or a limit, as the table has it; nothing for one that isn't given
        private static string TextOf(object value)
        {
            return value == null || value.Equals("Empty") ? "" : Convert.ToString(value, CultureInfo.InvariantCulture);
        }

        private static bool TryNumber(string text, out double number)
        {
            return double.TryParse((text ?? "").Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out number);
        }

        // the node's own limits, or (documented) those ArduPilot's documentation gives
        private bool RangeOf(string name, bool documented, out double min, out double max)
        {
            min = max = 0;
            var param = ParamOf(name);
            if (param != null && TryNumber(TextOf(param.min_value.GetValue()), out min) &&
                TryNumber(TextOf(param.max_value.GetValue()), out max) && min < max)
                return true;
            return documented && ParameterMetaDataRepository.GetParameterRange(name, ref min, ref max, Documented);
        }

        internal void processToScreen()
        {
            var current = Params.CurrentRow == null ? null : NameOf(Params.CurrentRow);
            Params.Rows.Clear();

            log.Info("processToScreen");

            var rowlist = new List<DataGridViewRow>();
            var fav_params = Settings.Instance.GetList("fav_params");

            // process hashdefines and update display
            foreach (var param in _paramlist)
            {
                var value = ASCIIEncoding.ASCII.GetString(param.name, 0, param.name_len);
                if (value == "")
                    continue;

                var row = new DataGridViewRow() { Height = 36 };
                rowlist.Add(row);
                row.CreateCells(Params);
                row.Cells[Command.Index].Value = value;
                row.Cells[Value.Index].Value = TextOf(param.value.GetValue());
                row.Cells[Min.Index].Value = TextOf(param.min_value.GetValue());
                row.Cells[Max.Index].Value = TextOf(param.max_value.GetValue());
                row.Cells[Default.Index].Value = TextOf(param.default_value.GetValue());
                row.Cells[Fav.Index].Value = fav_params.Contains(value);
            }

            // only what the node gives
            foreach (var column in new DataGridViewColumn[] { Min, Max, Default })
                column.Visible = rowlist.Any(a => (string)a.Cells[column.Index].Value != "");
            _notDefault.Visible = Default.Visible;

            log.Info("about to add all");

            Params.SuspendLayout();
            Params.Visible = false;
            Params.Enabled = false;

            Params.Rows.AddRange(rowlist.ToArray());

            log.Info("about to sort");

            Params.SortCompare -= OnParamsOnSortCompare;
            Params.SortCompare += OnParamsOnSortCompare;

            Params.Sort(Params.Columns[Command.Index], ListSortDirection.Ascending);

            // on the parameter it was on, or the first
            var first = Params.Rows.Cast<DataGridViewRow>().FirstOrDefault(a => current == null || NameOf(a) == current);
            if (first != null)
                Params.CurrentCell = first.Cells[Value.Index];

            Params.Enabled = true;
            Params.Visible = true;
            Params.ResumeLayout();

            var names = rowlist.Select(NameOf).ToList();
            ConfigRawParams.BuildTree(_groups, names);
            txt_search.SetAutoCompleteSource(names);
            filterList(txt_search.Text);
            Document();

            log.Info("Done");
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

        /// <summary>
        /// Returns whether the given cell validating event args are for the value column.
        /// </summary>
        /// <param name="e"></param>
        /// <returns></returns>
        private bool GetIsValue(DataGridViewCellValidatingEventArgs e)
        {
            return e.ColumnIndex == Value.Index;
        }
        
        /// <summary>
        /// Checks that a value edit is a number, where the parameter is one, and within the limits.
        /// </summary>
        /// <param name="sender">ignored</param>
        /// <param name="e"></param>
        private void CellValidatingEvtHdlr(object sender, DataGridViewCellValidatingEventArgs e)
        {
            var editor = Params.EditingControl;
            if (!GetIsValue(e) || editor == null)
                return;

            var before = Params[e.ColumnIndex, e.RowIndex].Value?.ToString() ?? "";
            var name = NameOf(Params.Rows[e.RowIndex]);
            if (editor.Text == before || IsText(name))
                return;

            if (!TryNumber(editor.Text, out var number))
            {
                CustomMessageBox.Show("\"" + editor.Text + "\" isn't a number.", name);
                editor.Text = before;
            }
            else if (RangeOf(name, false, out var min, out var max) && (number < min || number > max))
            {
                CustomMessageBox.Show("It has to be from " + ParamFileLoad.Format(min) + " to " + ParamFileLoad.Format(max) + ".", name);
                editor.Text = before;
            }
            else if (RangeOf(name, true, out min, out max) && (number < min || number > max) &&
                     CustomMessageBox.Show("It should be from " + ParamFileLoad.Format(min) + " to " + ParamFileLoad.Format(max) +
                                           ". Set it to " + ParamFileLoad.Format(number) + " anyway?", name,
                         MessageBoxButtons.YesNo) == (int)DialogResult.No)
            {
                editor.Text = before;
            }
            else
            {
                // as it is written: 77 for 077, and 1.5 for 1,5
                editor.Text = ParamFileLoad.Format(number);
            }
        }

        private void BUT_commitToFlash_Click(object sender, EventArgs e)
        {
            var saved = false;
            Work("Commit Params", dialogue => saved = _can.SaveConfig(_node));
            if (saved)
                CustomMessageBox.Show("The node keeps its parameters as they are now.", "Commit Params");
            else
                CustomMessageBox.Show("The node didn't say that it keeps its parameters.", "Commit Params");
        }

        // has the node do something, behind a window that says what. Whether it wasn't canceled
        private bool Work(string what, Action<IProgressReporterDialogue> work)
        {
            using (var prd = new PlainWorkDialog(what))
            {
                prd.UpdateProgressAndStatus(-1, "Waiting for node " + _node);
                prd.DoWork += dialogue =>
                {
                    work(dialogue);
                    dialogue.doWorkArgs.CancelAcknowledged = dialogue.doWorkArgs.CancelRequested;
                };
                prd.RunBackgroundOperationAsync();
                return !prd.doWorkArgs.CancelRequested;
            }
        }

        private void RestartNode()
        {
            var restarted = false;
            if (Work("Restart Node", dialogue => restarted = _can.RestartNode(_node)) && !restarted)
                CustomMessageBox.Show("Node " + _node + " didn't restart.", "Restart Node");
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

                    Form paramCompareForm = new ParamCompare(Params, Numbers(), param2);

                    ThemeManager.ApplyThemeTo(paramCompareForm);
                    paramCompareForm.ShowDialog();
                }
            }
        }

        // those in the table whose values are numbers, which is what a parameter file has
        private Dictionary<string, double> Numbers()
        {
            var numbers = new Dictionary<string, double>();
            foreach (DataGridViewRow row in Params.Rows)
            {
                if (!IsText(NameOf(row)) && TryNumber(row.Cells[Value.Index].Value?.ToString(), out var number))
                    numbers[NameOf(row)] = number;
            }

            return numbers;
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
                    loadparamsfromfile(ofd.FileName);
                }
            }
        }

        private void BUT_rerequestparams_Click(object sender, EventArgs e)
        {
            if (_changes.Count > 0 && (int)DialogResult.OK !=
                CustomMessageBox.Show(Strings.WarningUpdateParamList, "Refresh", MessageBoxButtons.OKCancel))
                return;

            List<uavcan_protocol_param_GetSet_res> list = null;
            if (!Work(Strings.GettingParams, dialogue => list = _can.GetParameters(_node)) || list == null)
                return;

            if (list.Count == 0)
            {
                CustomMessageBox.Show(Strings.ErrorReceivingParams, Strings.ERROR);
                return;
            }

            _paramlist = list;
            _changes.Clear();

            startup = true;

            processToScreen();

            startup = false;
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
                    var data = new Hashtable(Numbers());

                    ParamFile.SaveParamFile(sfd.FileName, data);
                }
            }
        }

        private void BUT_writePIDS_Click(object sender, EventArgs e)
        {
            if (_changes.Count == 0)
                return;

            // sort with enable at the bottom - this ensures params are set before the function is disabled
            var temp = new List<string>();
            foreach (var item in _changes.Keys)
            {
                temp.Add((string) item);
            }

            temp.SortENABLE();

            // what the node says each is as it is set, which can be another value than it was given
            var now = new System.Collections.Concurrent.ConcurrentDictionary<string, string>();
            DroneCAN.DroneCAN.MessageRecievedDel hear = (frame, msg, id) =>
            {
                if (frame.SourceNode == _node && msg is uavcan_protocol_param_GetSet_res answer)
                    now[ASCIIEncoding.ASCII.GetString(answer.name, 0, answer.name_len)] = TextOf(answer.value.GetValue());
            };

            var done = 0;
            var saved = false;
            var failed = new List<string>();
            _can.MessageReceived += hear;
            try
            {
                Work("Write Params", dialogue =>
                {
                    foreach (string value in temp)
                    {
                        if (dialogue.doWorkArgs.CancelRequested)
                            break;

                        dialogue.UpdateProgressAndStatus(100 * done / temp.Count, value);
                        try
                        {
                            if (!_can.SetParameter(_node, value, _changes[value]))
                                failed.Add(value);
                        }
                        catch (Exception ex)
                        {
                            log.Error(ex);
                            failed.Add(value);
                        }

                        done++;
                    }

                    if (done > failed.Count)
                        saved = _can.SaveConfig(_node);
                });
            }
            finally
            {
                _can.MessageReceived -= hear;
            }

            var notWritten = new ParamReportSection
                {Title = "Not written", Columns = new[] { "Parameter", "Value" }, Note = "No answer from the node."};
            var changed = new ParamReportSection
                {Title = "Set to another value by the node", Columns = new[] { "Parameter", "Value", "Node" }};
            var restart = false;
            startup = true;
            foreach (DataGridViewRow row in Params.Rows)
            {
                var name = NameOf(row);
                if (temp.IndexOf(name) < 0 || temp.IndexOf(name) >= done)
                    continue;

                var cell = row.Cells[Value.Index];
                var asked = TextOf(_changes[name]);
                if (failed.Contains(name))
                {
                    cell.Style.BackColor = Color.Red;
                    notWritten.Rows.Add(new[] { name, asked });
                    continue;
                }

                if (now.TryGetValue(name, out var taken) && !IsSame(taken, asked))
                {
                    cell.Value = taken;
                    changed.Rows.Add(new[] { name, asked, taken });
                }

                cell.Style.BackColor = ThemeManager.ControlBGColor;
                _changes.Remove(name);
                restart |= ParameterMetaDataRepository.GetParameterRebootRequired(name, Documented);
            }

            startup = false;
            // those still changed, where only they show
            if (chk_modified.Checked)
                filterList(txt_search.Text);

            var message = new List<string>();
            if (done > failed.Count && !saved)
                message.Add("The node didn't say that it keeps the changes, so they can be lost as it restarts.");
            if (restart)
                message.Add("Restart the node to apply some of the changes.");
            if (message.Count + notWritten.Rows.Count + changed.Rows.Count > 0 &&
                ParamReportDialog.ShowReport(this, "Write Params", string.Join(" ", message), new[] { notWritten, changed },
                    restart ? "Restart Node" : null) == DialogResult.Retry)
                RestartNode();
        }

        // a number comes back as the node has it, in fewer digits
        private static bool IsSame(string taken, string asked)
        {
            return taken == asked || TryNumber(taken, out var a) && TryNumber(asked, out var b) && ((float)a == (float)b || (long)a == (long)b && a == (long)a);
        }

        private void chk_modified_CheckedChanged(object sender, EventArgs e)
        {
            FilterTimerOnElapsed(null, null);
        }

        private bool IsNotDefault(DataGridViewRow row)
        {
            var usual = row.Cells[Default.Index].Value?.ToString() ?? "";
            return usual.Length > 0 && !IsSame(row.Cells[Value.Index].Value?.ToString(), usual);
        }

        void filterList(string searchfor)
        {
            DateTime start = DateTime.Now;
            // one letter would find nearly all of them
            var text = searchfor.Length == 1 ? "" : searchfor.Replace("*", ".*").Replace("..*", ".*");
            Regex filter;
            try
            {
                filter = new Regex(text, RegexOptions.IgnoreCase | RegexOptions.Singleline);
            }
            catch (ArgumentException)
            {
                // as it is, such as a bracket on its own
                filter = new Regex(Regex.Escape(searchfor), RegexOptions.IgnoreCase | RegexOptions.Singleline);
            }

            Params.Visible = false;
            foreach (DataGridViewRow row in Params.Rows)
            {
                var name = NameOf(row);
                row.Visible = (_group.Length == 0 || name == _group || name.StartsWith(_group + "_")) &&
                              (!chk_modified.Checked || _changes.ContainsKey(name)) &&
                              (!_notDefault.Checked || IsNotDefault(row)) &&
                              row.Cells.Cast<DataGridViewCell>().Any(a => filter.IsMatch(a.Value?.ToString() ?? ""));
            }

            Params.Visible = true;
            // from the first one found
            var first = Params.Rows.GetFirstRow(DataGridViewElementStates.Visible);
            if (first >= 0 && Params.DisplayedRowCount(false) > 0)
                Params.FirstDisplayedScrollingRowIndex = first;

            log.InfoFormat("Filter: {0}ms", (DateTime.Now - start).TotalMilliseconds);
        }

        private void FilterTimerOnElapsed(object sender, ElapsedEventArgs elapsedEventArgs)
        {
            _filterTimer.Stop();
            Invoke((Action)delegate
           {
               filterList(txt_search.Text);
           });
        }

        private void loadparamsfromfile(string fn)
        {
            var param2 = ParamFile.loadParamFile(fn);

            var rows = Params.Rows.Cast<DataGridViewRow>().ToDictionary(NameOf);
            var sorted = ParamFileLoad.Sort(param2,
                name => rows.TryGetValue(name, out var row) ? row.Cells[Value.Index].Value?.ToString() ?? "" : null,
                name => false, (string name, out double min, out double max) => RangeOf(name, true, out min, out max));

            void Put(string name, double value) => rows[name].Cells[Value.Index].Value = ParamFileLoad.Format(value);

            foreach (var item in sorted.Load)
                Put(item.Key, item.Value);
            if (!sorted.HasIssues)
                return;

            var sections = ParamFileLoad.Sections(sorted);
            foreach (var section in sections)
                section.Columns = section.Columns.Select(a => a == "Vehicle" ? "Node" : a).ToArray();
            sections[0].Choice = "Skip, keep the node's calibration";
            sections[1].Choice = "Load anyway";
            sections[2].Title = "Not on the node";
            sections[2].Note = "Not loaded.";
            sections[0].Chosen = sections[1].Chosen = true;
            if (ParamReportDialog.ShowReport(this, "Load",
                    sorted.Load.Count + " changes from " + System.IO.Path.GetFileName(fn) + " are ready to write.", sections) == DialogResult.Cancel)
                return;

            if (!sections[0].Chosen)
            {
                foreach (var item in sorted.Own.Where(a => !sorted.OwnMissing.Contains(a.Key)))
                    Put(item.Key, item.Value);
            }

            if (sections[1].Chosen)
            {
                foreach (var item in sorted.OutOfRange)
                    Put(item.Name, item.Value);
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

            args.SortResult = args.CellValue1.ToString().CompareTo(args.CellValue2.ToString());
            args.Handled = true;

            if (fav1 && fav2)
            {
                return;
            }

            if (fav1 || fav2)
                args.SortResult = fav1.CompareTo(fav2) * (Params.SortOrder == SortOrder.Ascending ? -1 : 1);
        }

        private void Params_CellContentClick(object sender, DataGridViewCellEventArgs e)
        {
            // Only process the Description column
            if (e.RowIndex == -1 || startup)
                return;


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

        private void Params_CellValueChanged(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex == -1 || e.ColumnIndex == -1 || startup || e.ColumnIndex != 1)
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

                var value = Params[e.ColumnIndex, e.RowIndex].Value?.ToString() ?? "";
                var name = Params[Command.Index, e.RowIndex].Value.ToString();

                double asdouble = 0;
                if (IsText(name))
                    _changes[name] = value;
                else if (TryNumber(value, out asdouble))
                    _changes[name] = asdouble;
                else
                    // the node would be given 0 for it
                    throw new FormatException();
                Params[e.ColumnIndex, e.RowIndex].Style.BackColor = Color.Green;
            }
            catch (Exception)
            {
                Params[e.ColumnIndex, e.RowIndex].Style.BackColor = Color.Red;
            }


            Params.Focus();
        }
        private void txt_search_TextChanged(object sender, EventArgs e)
        {
            _filterTimer.Elapsed -= FilterTimerOnElapsed;
            _filterTimer.Stop();
            _filterTimer.Interval = 500;
            _filterTimer.Elapsed += FilterTimerOnElapsed;
            _filterTimer.Start();
        }
    }
}