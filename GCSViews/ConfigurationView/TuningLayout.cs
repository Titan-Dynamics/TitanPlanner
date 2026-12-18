using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using log4net;
using MissionPlanner.Controls;
using MissionPlanner.Utilities;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    /// <summary>
    /// Makes cards of a tuning page (ConfigArduplane, ConfigArducopter, ConfigArdurover), which the designer builds as group
    /// boxes at fixed places: a card for each, its rows the names and the inputs beside them, paired by where the designer
    /// put them, and cards for the inputs outside any group. The inputs go on holding the values, off the page. What is
    /// changed is marked and waits in the page's list of changes until its Write Params is pressed, which is in a bar that
    /// stays at the foot. <see cref="ShowPresent"/> has it show the parameters the vehicle has.
    /// </summary>
    internal sealed class TuningLayout
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        // two cards side by side in a narrow pane, and at most four, as the designer has them: roll, pitch and yaw in a row
        private const int LeastCard = 216, MostCard = 270, MostCards = 4;
        private const int LeastField = 104, ListField = 120, MostField = 220;

        /// <summary>Inputs outside the designer's groups, put on a card of their own: each row a name and its input.</summary>
        public class Extra
        {
            public readonly string Title;
            public readonly (string Name, Control Input)[] Rows;

            public Extra(string title, params (string Name, Control Input)[] rows)
            {
                Title = title;
                Rows = rows;
            }
        }

        // an input, and what its parameter's description has it shown as: a list of its options or bits, or as it is
        private sealed class Row
        {
            public Control Input;
            public Cell Cell;
            public SettingsCard Card;
            public string Units;
            public bool Present;
            public readonly List<KeyValuePair<int, string>> Options = new List<KeyValuePair<int, string>>();
            public readonly List<KeyValuePair<int, string>> Bits = new List<KeyValuePair<int, string>>();

            /// <summary>Its parameter's name, or null for one that isn't a parameter's.</summary>
            public string Param => Input is MavlinkNumericUpDown number ? number.ParamName : (Input as MavlinkComboBox)?.ParamName;
        }

        private readonly UserControl _page;
        private readonly Hashtable _changes;
        private readonly EventHandler _changed;
        private readonly List<Row> _rows = new List<Row>();
        private readonly List<SettingsCard> _cards = new List<SettingsCard>();
        private readonly HashSet<string> _failed = new HashSet<string>();

        private readonly CardPage _body = new CardPage
            {Tight = true, MostWidth = MostCards * MostCard + (MostCards - 1) * 8};

        private readonly CardText _none = new CardText("", 9.5F) {Visible = false};
        private CardGrid _grid;
        // the actions: along the foot of FLY's pane, where the cards scroll under them, or right under the cards on a page of
        // their own; and what is going on beside them
        private CellBar _bar;
        private CellRow _row;
        private Cell[] _actions;
        private string _status;
        private bool _statusWrong, _used;
        private Control _note;
        private int _writing;
        private bool _reading, _written;

        private TuningLayout(UserControl page, Hashtable changes, EventHandler changed)
        {
            _page = page;
            _changes = changes;
            _changed = changed;
        }

        /// <summary>Called as an input is come to, as its Enter is.</summary>
        public EventHandler Entered { get; set; }

        /// <param name="changes">The page's list of what is to be written, by the parameters' names.</param>
        /// <param name="changed">The page's handler that puts a changed input in it.</param>
        /// <param name="actions">The page's buttons, Write Params first.</param>
        /// <param name="options">What is in the bar beside them: a check box, and a label for a note, while it shows.</param>
        public static TuningLayout Apply(UserControl page, Hashtable changes, EventHandler changed, MyButton[] actions,
            Control[] options, params Extra[] extras)
        {
            var layout = new TuningLayout(page, changes, changed);
            layout.Build(actions, options ?? new Control[0], extras);
            return layout;
        }

        /// <summary>The write button in red, as the parameter list has it: it changes the vehicle.</summary>
        public static void StyleWrite(MyButton button)
        {
            button.IgnoreTheme = true;
            button.BGGradTop = Color.FromArgb(170, 45, 45);
            button.BGGradBot = Color.FromArgb(220, 90, 90);
            button.Outline = Color.FromArgb(140, 30, 30);
            button.ForeColor = Color.White;
            button.TextColor = Color.White;
            button.TextColorNotEnabled = Color.FromArgb(180, 180, 180);
        }

        #region Laying it out

        /// <summary>
        /// Pairs controls into rows from where the designer put them: those whose middles are within a few pixels of
        /// each other are a line, read left to right, each name with the input after it. A line may hold several pairs.
        /// </summary>
        private static List<(string Name, Control Input)> Pair(IEnumerable<Control> controls)
        {
            int Middle(Control c) => c.Top + c.Height / 2;

            var lines = new List<List<Control>>();
            foreach (var control in controls.OrderBy(Middle).ThenBy(c => c.Left))
            {
                if (lines.Count == 0 || Math.Abs(Middle(control) - Middle(lines[lines.Count - 1][0])) > 10)
                    lines.Add(new List<Control>());
                lines[lines.Count - 1].Add(control);
            }

            var rows = new List<(string, Control)>();
            foreach (var line in lines)
            {
                string name = null;
                foreach (var control in line.OrderBy(c => c.Left))
                {
                    if (control is Label)
                    {
                        if (name != null)
                            rows.Add((name, null));
                        name = control.Text.Trim().TrimEnd(':');
                    }
                    else
                    {
                        rows.Add((name ?? (control is CheckBox ? control.Text : control.Name), control));
                        name = null;
                    }
                }

                if (name != null)
                    rows.Add((name, null));
            }

            return rows;
        }

        private void Build(MyButton[] actions, Control[] options, Extra[] extras)
        {
            var all = _page.Controls.Cast<Control>().ToList();
            var planned = new List<(Point At, string Title, List<(string Name, Control Input)> Rows)>();
            foreach (var box in all.OfType<GroupBox>())
                planned.Add((box.Location, box.Text, Pair(box.Controls.Cast<Control>())));

            // outside the groups: those the page groups by name, without the names beside them, and the rest under Other
            var claimed = new HashSet<Control>(extras.SelectMany(x => x.Rows.Select(r => r.Input)));
            var other = Pair(all.Where(c => !(c is GroupBox) && !actions.Contains(c) && !options.Contains(c)))
                .Where(r => r.Input == null || !claimed.Contains(r.Input)).ToList();
            Point First(IEnumerable<Control> inputs) => inputs.Where(a => a != null).Select(a => a.Location).DefaultIfEmpty()
                .OrderBy(p => p.Y).ThenBy(p => p.X).First();
            foreach (var extra in extras)
                planned.Add((First(extra.Rows.Select(r => r.Input)), extra.Title, extra.Rows.ToList()));
            if (other.Any(r => r.Input != null))
                planned.Add((First(other.Select(r => r.Input)), "Other", other));

            // in the designer's reading order: along its rows, then down
            foreach (var plan in planned.OrderBy(p => p.At.Y).ThenBy(p => p.At.X))
            {
                // none until the vehicle's parameters are known
                var card = new SettingsCard(plan.Title) {Tight = true, Visible = false};
                foreach (var (name, input) in plan.Rows)
                    AddRow(card, name, input);
                _cards.Add(card);
            }

            foreach (var action in actions)
                action.Font = Look.Text;
            _note = options.OfType<Label>().FirstOrDefault();
            if (_note != null)
            {
                _note.Parent = null;
                _note.TextChanged += (s, e) => ShowState();
                _note.VisibleChanged += (s, e) => ShowState();
            }

            _page.SuspendLayout();
            _page.AutoScroll = false;
            _grid = new CardGrid(LeastCard, _cards.ToArray<Control>()) {Tight = true, Packed = true};
            _body.Add(_none, 4);
            _body.Add(_grid, 0);
            var cells = options.OfType<CheckBox>().Concat<Control>(actions.Reverse()).Select(a => Cell.Of(a)).ToArray();
            foreach (var tick in cells.OfType<TickCell>())
                tick.Text = tick.Control.Text;
            cells.First(a => a.Control == actions[0]).ToolTip = KeyboardShortcuts.Label("Send the changes to the vehicle",
                _page.GetType(), "ShortcutWrite");
            _actions = cells;
            _page.Controls.Clear();
            _page.Controls.Add(_body);
            _page.ParentChanged += (s, e) => PlaceActions();
            _page.VisibleChanged += (s, e) => PlaceActions();
            _page.HandleCreated += (s, e) => PlaceActions();
            _page.ResumeLayout(false);
            _page.Disposed += (s, e) => all.ForEach(a => a.Dispose());
        }

        private void AddRow(SettingsCard card, string name, Control input)
        {
            if (input == null)
            {
                card.Add(name);
                return;
            }

            // units in its name go in its field
            var units = Regex.Match(name, @"\s*\(([^()\s]{1,7})\)$");
            var row = new Row {Input = input, Card = card, Units = units.Groups[1].Value};
            if (units.Success)
                name = name.Substring(0, units.Index);
            _rows.Add(row);

            // what is changed waits for Write Params, whether the designer has it or not
            if (input is MavlinkNumericUpDown number)
            {
                number.ValueUpdated -= _changed;
                number.ValueUpdated += Changed;
            }
            else if (input is MavlinkComboBox choice)
            {
                choice.ValueUpdated -= _changed;
                choice.ValueUpdated += Changed;
            }

            row.Cell = Cell.Of(input);
            var cells = new List<Cell> {row.Cell};
            row.Cell.VisibleWhen = () => row.Present && row.Options.Count == 0 && row.Bits.Count == 0;
            if (input is MavlinkNumericUpDown || input is MavlinkComboBox)
            {
                cells.Add(new ChoiceCell(() => row.Options.Select(a => new DropItem(a.Value, a.Key)), () => (int) ValueOf(row),
                    a => Set(row, (int) a)) {Width = ListField}.GoBy(input));
                cells.Add(new BitsCell(row.Bits, () => ValueOf(row), a => Set(row, a)) {Width = ListField}.GoBy(input));
                cells[1].VisibleWhen = () => row.Present && row.Options.Count > 0;
                cells[2].VisibleWhen = () => row.Present && row.Bits.Count > 0;
            }

            foreach (var cell in cells)
            {
                cell.ToolTipWhen = () => row.Param == null ? null : Cell.Description(row.Param, MainV2.comPort.MAV.cs.firmware.ToString());
                cell.Entered = () => Entered?.Invoke(input, EventArgs.Empty);
            }

            card.Add(name, cells.ToArray());
        }

        #endregion

        #region What the vehicle has

        /// <summary>
        /// Shows the rows whose parameter the vehicle has, and the cards with any, with nothing changed. Call after the page's
        /// setup, which picks each input's parameter from the names it may have, and gives it its value.
        /// </summary>
        public void ShowPresent(MAVLink.MAVLinkParamList param)
        {
            var firmware = MainV2.comPort.MAV.cs.firmware.ToString();
            _failed.Clear();
            _body.SuspendLayout();
            _grid.SuspendLayout();
            foreach (var row in _rows)
            {
                row.Present = !(row.Input is MavlinkNumericUpDown || row.Input is MavlinkComboBox) ||
                              row.Param != null && param.ContainsKey(row.Param);
                row.Input.ResetBackColor();
                if (row.Present && row.Param != null)
                    Describe(row, param[row.Param], firmware);
            }

            foreach (var card in _cards)
            {
                var rows = _rows.Where(a => a.Card == card && a.Present).ToList();
                // a card's numbers are of one width, so they line up, and no list is narrower
                int wide = rows.Select(a => a.Cell).OfType<NumberCell>().Select(a => 66 + Look.WidthOf(a.Units, Look.Small))
                    .Concat(new[] {LeastField}).Max();
                foreach (var row in rows)
                    row.Cell.Width = row.Cell is NumberCell ? wide : Math.Max(wide, row.Cell.Width);
                card.Visible = rows.Count > 0;
                card.LayOut();
            }

            Use(true);
            _grid.ResumeLayout(false);
            _body.ResumeLayout(false);
            CardPage.LayOutAround(_cards[0]);
        }

        /// <summary>Says why there is nothing to tune, in place of the cards: no vehicle, or one the page isn't for.</summary>
        public void ShowNone(string why)
        {
            _none.Text = why;
            Use(false);
        }

        private void Use(bool used)
        {
            _used = used;
            _none.Visible = !used;
            _grid.Visible = used;
            if (_bar != null)
                _bar.Visible = used;
            if (_row != null)
                _row.Visible = used;
            ShowState();
        }

        // once the page is in a window, where it is says where its actions go
        private void PlaceActions()
        {
            if (_bar != null || _row != null || _page.FindForm() == null)
                return;

            bool pane = false;
            for (var on = _page.Parent; on != null && !pane; on = on.Parent)
                pane = on is FlightData;
            if (pane)
            {
                // over the cards in the FLY screen's tab, where they are read first and the height is short
                _bar = new CellBar(_body, InOrder()) {Height = Look.FieldHeight + 8, Visible = _used, AtTop = true};
                _page.Controls.Add(_bar);
            }
            else
            {
                var said = new ValueCell(() => _status ?? "") {Live = true, Ink = () => _statusWrong ? Look.Error : Look.Dim(Look.Page)};
                _row = new CellRow(InOrder().Concat(new Cell[] {said}).ToArray()) {Visible = _used};
                _body.Add(_row, 12);
            }

            ShowState();
        }

        // from the left Refresh, then Write Params, then the options
        private Cell[] InOrder()
        {
            return _actions.Where(a => !(a is TickCell)).Concat(_actions.OfType<TickCell>()).ToArray();
        }

        private void Say(string text, bool wrong)
        {
            _status = text;
            _statusWrong = wrong;
            if (_bar != null)
            {
                _bar.Wrong = wrong;
                _bar.Text = text;
            }

            _row?.RefreshLive();
        }

        // as its parameter's description has it, where the input itself doesn't: a number that is one of a few, or a set of bits
        private static void Describe(Row row, MAVLink.MAVLinkParam param, string firmware)
        {
            row.Options.Clear();
            row.Bits.Clear();
            if (row.Input is MavlinkComboBox choice)
            {
                if (choice.Items.Count == 0)
                    row.Bits.AddRange(ParameterMetaDataRepository.GetParameterBitMaskInt(row.Param, firmware));
                var longest = choice.Items.Cast<object>().Select(choice.GetItemText).OrderByDescending(a => a.Length).FirstOrDefault();
                row.Cell.Width = Math.Min(MostField, Look.WidthOf(longest, Look.Text) + Look.CellPad + Look.ArrowRoom + 4);
                return;
            }

            if (param.TypeAP != MAVLink.MAV_PARAM_TYPE.REAL32)
            {
                row.Bits.AddRange(ParameterMetaDataRepository.GetParameterBitMaskInt(row.Param, firmware));
                var options = ParameterMetaDataRepository.GetParameterOptionsInt(row.Param, firmware);
                double least = 0, most = 0;
                // all it can be, not a few names in a range
                ParameterMetaDataRepository.GetParameterRange(row.Param, ref least, ref most, firmware);
                if (row.Bits.Count == 0 && options.Count > most - least)
                    row.Options.AddRange(options);
            }

            var units = ParameterMetaDataRepository.GetParameterMetaData(row.Param, ParameterMetaDataConstants.Units, firmware);
            // a gain's say nothing to the one who tunes it
            ((NumberCell) row.Cell).Units = units.Length == 0 ? row.Units : units.Contains("rad") || units == "d%" ? null
                : units == "gravities" ? "g" : units;
        }

        #endregion

        #region Changing and writing

        private void Changed(object sender, EventArgs e)
        {
            var input = (Control) sender;
            _failed.Remove(input.Name);
            _changed(sender, e);
            // back at what the vehicle has, it is no change
            if (_writing == 0 && _changes[input.Name] is float now && now == (float?) MainV2.comPort.MAV.param[input.Name]?.Value)
            {
                _changes.Remove(input.Name);
                input.ResetBackColor();
            }

            ShowState();
        }

        private long ValueOf(Row row)
        {
            return (long) Math.Round((float?) _changes[row.Param] ?? MainV2.comPort.MAV.param[row.Param]?.Value ?? 0);
        }

        // gives its parameter a value, as choosing it in its input does
        private void Set(Row row, double value)
        {
            if (row.Input is MavlinkNumericUpDown number)
            {
                var to = (decimal) ((float) value / number.ParamScale);
                number.Minimum = Math.Min(number.Minimum, to);
                number.Maximum = Math.Max(number.Maximum, to);
                number.Value = to;
            }
            else if (row.Input is MavlinkComboBox choice && choice.Items.Count > 0)
            {
                choice.SelectedValue = (int) value;
            }
            else
            {
                Changed(row.Input, new MAVLinkParamChanged(row.Param, (float) value));
            }
        }

        /// <summary>The input of a parameter, as Controls.Find finds it on a page: one, or none.</summary>
        public Control[] Find(string param)
        {
            return _rows.Select(a => a.Input).Where(a => a.Name == param).ToArray();
        }

        /// <summary>Gives a parameter's input another's value, as the two are locked together.</summary>
        public void Follow(string param, Control from)
        {
            var row = _rows.FirstOrDefault(a => a.Param == param);
            if (row == null || !(row.Input is MavlinkNumericUpDown to) || !(from is MavlinkNumericUpDown number))
                return;
            to.DecimalPlaces = Math.Max(to.DecimalPlaces, number.DecimalPlaces);
            Set(row, (float) number.Value * number.ParamScale);
        }

        /// <summary>Whether a parameter is an amount, of which there can be too much, and not one of a few options.</summary>
        public bool IsAmount(string param)
        {
            return !_rows.Any(a => a.Param == param && (a.Input is ComboBox || a.Options.Count > 0 || a.Bits.Count > 0));
        }

        /// <summary>Puts back what a parameter's input had, which isn't to be changed after all.</summary>
        public void Undo(string param)
        {
            var row = _rows.FirstOrDefault(a => a.Param == param);
            if (row != null)
            {
                Set(row, MainV2.comPort.MAV.param[param].Value);
                row.Input.ResetBackColor();
            }

            _changes.Remove(param);
            ShowState();
        }

        /// <summary>Takes what is being typed, for a key that writes it.</summary>
        public void EndTyping()
        {
            foreach (var card in _cards.Where(a => a.ContainsFocus))
                card.Focus();
        }

        /// <summary>
        /// Writes a change while the page goes on. It is marked until the vehicle has it, and in red where it doesn't take it.
        /// </summary>
        public void Write(string param, float value)
        {
            _writing++;
            _failed.Remove(param);
            ShowState();
            ParamWriteQueue.Write(param, value, ok =>
            {
                _writing--;
                if (_page.IsDisposed)
                    return;

                if (!_changes.ContainsKey(param))
                {
                    // filled in again meanwhile, with what it was before
                    if (ok)
                        FillAgain();
                }
                else if (!ok)
                {
                    _failed.Add(param);
                    foreach (var input in Find(param))
                        input.BackColor = Color.Red;
                }
                else if ((float) _changes[param] == value)
                {
                    _written = true;
                    _changes.Remove(param);
                    foreach (var input in Find(param))
                        input.ResetBackColor();
                    if (param.EndsWith("_ENABLE") && value != 0)
                        ReadBehind(param);
                }

                ShowState();
            });
        }

        // fills the page in, with what is still to be written as it was
        private void FillAgain()
        {
            var left = _changes.Cast<DictionaryEntry>().ToList();
            ((IActivate) _page).Activate();
            foreach (var change in left)
            {
                var row = _rows.FirstOrDefault(a => a.Present && a.Param == (string) change.Key);
                if (row != null)
                    Set(row, (float) change.Value);
            }
        }

        // the parameters an enable brings aren't in the vehicle's list until they are asked for
        private async void ReadBehind(string enable)
        {
            var group = enable.Substring(0, enable.Length - "ENABLE".Length);
            var names = _rows.Where(a => !a.Present && a.Param != null && a.Param.StartsWith(group)).Select(a => a.Param).ToList();
            if (names.Count == 0)
                return;
            await Read(names);
            if (!_page.IsDisposed)
                FillAgain();
        }

        /// <summary>Reads the page's parameters again from the vehicle, and forgets what was changed.</summary>
        public async void Refresh(Control button)
        {
            if (_reading)
                return;

            button.Enabled = false;
            _written = false;
            _changes.Clear();
            FillAgain();
            int missing = await Read(_rows.Where(a => a.Present && a.Param != null).Select(a => a.Param).ToList());
            button.Enabled = true;
            if (_page.IsDisposed)
                return;
            FillAgain();
            if (missing == 0)
                return;
            Say(Count(missing, "parameter") + " did not come from the vehicle. Try again.", true);
        }

        // how many didn't come
        private async Task<int> Read(List<string> names)
        {
            var port = MainV2.comPort;
            var (sysid, compid) = (port.sysidcurrent, (byte) port.compidcurrent);
            _reading = true;
            ShowState();
            try
            {
                var read = await Task.Run(() => ParamWriteByName.ReadBatch(port, sysid, compid, names, () => _page.IsDisposed));
                return names.Count - read.Written.Count;
            }
            catch (Exception ex)
            {
                // the link closed
                log.Error(ex);
                return names.Count;
            }
            finally
            {
                _reading = false;
            }
        }

        private static string Count(int count, string of)
        {
            return count + " " + of + (count == 1 ? "" : "s");
        }

        private void ShowState()
        {
            _written &= _changes.Count == 0;
            var state = _reading ? "Reading from the vehicle…"
                : _writing > 0 ? "Writing " + Count(_writing, "parameter") + "…"
                : _failed.Count > 0 ? Count(_failed.Count, "parameter") + " not written. Try again."
                : _changes.Count > 0 ? Count(_changes.Count, "change") + " to write"
                : _written ? "Written to the vehicle" : "";
            Say(_note != null && _note.Visible ? (state.Length > 0 ? state.TrimEnd('.') + ". " : "") + _note.Text : state,
                _failed.Count > 0 && _writing == 0);
        }

        #endregion
    }
}
