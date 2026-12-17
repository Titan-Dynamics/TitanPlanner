using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using MissionPlanner.Controls;
using MissionPlanner.Controls.Logs;

namespace MissionPlanner.Radio
{
    // the page: what to do at the top, a table of the settings with a column for each radio, and under it what is done now and
    // then. The designer's controls hold the settings, off the page, and the table has a row for each one that a radio has.
    public partial class Sikradio
    {
        private const string Same = "Same on both radios", NotLoaded = "Nothing is loaded yet.";

        // the settings a radio can have, by its names for them, in the order people use them, and what each one does
        private static readonly (string Section, (string Name, string What)[] Settings)[] Sections =
        {
            (Same, new[]
            {
                ("NETID", "Radios only hear others with the same one"),
                ("AIR_SPEED", "A lower one reaches farther"),
                ("MIN_FREQ", "It hops from here to the highest one"),
                ("MAX_FREQ", "Keep to the band your country allows"),
                ("NUM_CHANNELS", "How many frequencies it hops between"),
                ("ECC", "Repairs errors, for half the data rate"),
                ("MAVLINK", "Low latency is for flying with a joystick"),
                ("MAX_WINDOW", "The longest one sends before it is the other's turn"),
                ("ENCRYPTION_LEVEL", "So that nobody else can listen in"),
                ("AESKEY", "In hex digits: 0 to 9 and A to F")
            }),
            ("Each radio's own", new[]
            {
                ("SERIAL_SPEED", "That of what the radio is plugged into"),
                ("TXPOWER", "Turn it down for tests up close"),
                ("DUTY_CYCLE", "The most of the time it may send"),
                ("LBT_RSSI", "Waits while others are sending"),
                ("OPPRESEND", "Sends packets twice when there is time for it"),
                ("RTSCTS", "Needs the RTS and CTS wires"),
                ("ANT_MODE", "The antennas it sends and listens with"),
                ("RATE_FREQBAND", "Sets the frequencies and speeds allowed there"),
                ("FORMAT", "The version of the radio's list of settings")
            }),
            ("R/C and pins", new[]
            {
                ("GPI1_1R_CIN", "Takes in PPM, for the other radio to give out"),
                ("GPO1_1R_COUT", "Gives out the PPM the other radio takes in"),
                ("GPO1_3SBUSIN", "Takes in SBUS, for the other radio to give out"),
                ("GPO1_1SBUSIN", "Takes in SBUS, for the other radio to give out"),
                ("GPO1_3SBUSOUT", "Gives out the SBUS the other radio takes in"),
                ("GPO1_1SBUSOUT", "Gives out the SBUS the other radio takes in"),
                ("FSFRAMELOSS", "Lost in a row, before the R/C output is in failsafe"),
                ("GPIO1_1FUNC", ""),
                ("GPO1_3STATLED", "An LED on the pin shows the link as the radio's own does"),
                ("GPO1_0TXEN485", "Is on while it sends to an RS-485 bus"),
                ("GPI1_2AUXIN", "Receives for a second serial port"),
                ("GPO1_3AUXOUT", "Sends for a second serial port"),
                ("AUXSER_SPEED", "Of the second serial port")
            }),
            ("Networks of several radios", new[]
            {
                ("NODEID", "Each radio's own number. 0 is the base"),
                ("NODEDESTINATION", "The radio it sends to"),
                ("DESTID", "The radio it sends to"),
                ("NODECOUNT", "How many radios there are"),
                ("NETCOUNT", "How many networks there are"),
                ("SYNCANY", "Keeps time with any radio, not only the base"),
                ("MASTERBACKUP", "Takes over when the base is gone"),
                ("TX_ENCAP_METHOD", ""), ("RX_ENCAP_METHOD", ""), ("MAX_DATA", ""), ("MAX_RETRIES", ""), ("GLOBAL_RETRIES", ""),
                ("SER_BRK_DETMS", ""), ("SERBREAKMS10", ""), ("RXFRAME", "")
            })
        };

        // a serial port's speeds, which a radio has in thousands
        private static readonly int[] Speeds =
            {1200, 2400, 4800, 9600, 19200, 38400, 57600, 111100, 115200, 230400, 250000, 460800, 500000, 921600, 1000000, 1500000};

        private readonly SettingsTable _table = new SettingsTable
            {RowHeight = Look.RowHeight, EmptyText = "The settings are here once they are loaded."};

        private readonly Dictionary<Control, Cell> _cellOf = new Dictionary<Control, Cell>();
        private readonly Dictionary<Control, Label> _labelOf = new Dictionary<Control, Label>();
        private SecondaryButton _load, _copy, _save, _mavlink, _lowLatency, _upload, _reset;
        private Cell _random, _failsafe, _remoteFailsafe;
        private Cell[] _files, _remoteFiles;

        // the card at the top, and the one that says how what was started last goes
        private ActionCard _radios, _says;
        private bool _busy;

        partial void BuildPage()
        {
            // the others are named after their controls
            var labels = new Dictionary<Control, Label>
            {
                {FORMAT, label2}, {RFORMAT, label31}, {SERIAL_SPEED, label1}, {RSERIAL_SPEED, label32}, {AIR_SPEED, label3},
                {RAIR_SPEED, label30}, {AESKEY, label35}, {RAESKEY, label38}, {RATE_FREQBAND, label45}, {RRATE_FREQBAND, label46},
                {FSFRAMELOSS, label54}, {GPO1_3SBUSIN, lblSBUSIN}, {RGPO1_3SBUSIN, lblRSBUSIN}, {GPO1_3SBUSOUT, lblSBUSOUT},
                {RGPO1_3SBUSOUT, lblRSBUSOUT}
            };
            foreach (var box in _controlsOf)
            {
                foreach (var control in box.Value)
                {
                    if (!labels.TryGetValue(control, out var label))
                        label = box.Value.OfType<Label>().FirstOrDefault(a => a.Name == "lbl" + control.Name);
                    if (label == null)
                        continue;
                    _labelOf[control] = label;
                    _cellOf[control] = CellOf(control);
                }

                box.Key.EnabledChanged += (s, e) => ShowButtons();
            }

            _random = ButtonIn(groupBoxLocal, btnRandom, "Makes up a key, for both radios");
            _failsafe = ButtonIn(groupBoxLocal, BUT_SetPPMFailSafe);
            _remoteFailsafe = ButtonIn(groupBoxRemote, BUT_SetPPMFailSafeRemote);
            _files = new[] {ButtonIn(groupBoxLocal, btnLoadFromFile), ButtonIn(groupBoxLocal, btnSaveToFile)};
            _remoteFiles = new[] {ButtonIn(groupBoxRemote, btnRemoteLoadFromFile), ButtonIn(groupBoxRemote, btnRemoteSaveToFile)};

            _table.AddColumn("Setting", 170, 2).AddColumn(groupBoxLocal.Text, 200, 2).AddColumn(groupBoxRemote.Text, 200, 2)
                .AddColumn("What it does", 270, 5, spare: true);

            _load = ButtonOf(BUT_getcurrent, Loaded);
            _save = ButtonOf(BUT_savesettings, () => ("Saved. " + (HasRemote ? "The radios restart, and find each other again" :
                "The radio restarts, and is back") + " in a few seconds.", StatusTone.Done));
            _copy = ActionCard.Button<SecondaryButton>(BUT_Syncoptions.Text, () =>
            {
                BUT_Syncoptions.PerformClick();
                _radios.SetResult("Copied what has to be the same. Save it to both radios.");
            });
            _says = _radios = new ActionCard("Load, change and save",
                "Pick the radio's port and speed at the top right, but don't connect. Turn the vehicle on, to have its radio here too. " +
                "Then change the settings in the table, and save them to both radios.", 0, _load, _copy, _save);
            _radios.SetResult(NotLoaded, StatusTone.Info);

            _mavlink = ActionCard.Button<SecondaryButton>(linkLabel_mavlink.Text, () => linkLabel_mavlink_LinkClicked(null, null));
            _lowLatency = ActionCard.Button<SecondaryButton>(linkLabel_lowlatency.Text, () => linkLabel_lowlatency_LinkClicked(null, null));
            var kinds = new ActionCard("What the link is for",
                "Standard MAVLink is best for telemetry. Low latency is for flying the vehicle with a joystick. Either one is set in the " +
                "table for both radios, to be saved.", 0, _mavlink, _lowLatency);

            var leds = new ActionCard(linkLabel1.Text, toolTip1.GetToolTip(linkLabel1));

            _upload = ButtonOf(BUT_loadcustom, () => ("The firmware is written. Load the settings to see that the radio works.", StatusTone.Done));
            var firmware = new ActionCard("Firmware",
                "Writes a firmware file to the local radio. For the remote one, plug that one into this computer.", 0, _upload);

            _reset = ButtonOf(BUT_resettodefault, () => (HasRemote ? "Both radios are as they came. Load them to see how."
                : "The local radio is as it came. Load it to see how.", StatusTone.Done));
            _reset.Danger = true;
            var reset = new ActionCard("Factory settings", "Puts both radios back to how they came, and loses the settings they have.", 0, _reset);

            var page = new CardPage("Sik Radio",
                "The settings of a pair of SiK telemetry radios: the local one, plugged into this computer, and the remote one, on the vehicle.");
            page.Add(_radios, 20);
            page.Add(_table);
            page.Add(new CardGrid(400, kinds, leds, firmware, reset));

            var off = Controls.Cast<Control>().Concat(_controlsOf.Values.SelectMany(a => a)).ToList();
            Controls.Clear();
            MinimumSize = Size.Empty;
            Controls.Add(page);
            Disposed += (s, e) => off.ForEach(a => a.Dispose());
            lbl_status.TextChanged += (s, e) => ShowStatus();
            ShowButtons();
        }

        private bool HasRemote => RTI.Text.Trim().Length > 0;

        private GroupBox BoxOf(Control control)
        {
            return _controlsOf[groupBoxRemote].Contains(control) ? groupBoxRemote : groupBoxLocal;
        }

        #region The settings

        private Cell CellOf(Control control)
        {
            var cell = Cell.Of(control);
            Dress(cell, control);
            if (cell is TickCell tick)
                tick.Text = "On";
            // a table's field has no box until it is pointed at
            if (cell is TextCell key && (control == AESKEY || control == RAESKEY))
                key.Placeholder = "No key";
            if (cell is ChoiceCell choice)
            {
                var combo = (ComboBox) control;
                choice.TextOf = a => Written(combo, combo.GetItemText(a));
                combo.SelectedIndexChanged += (s, e) => _table.Invalidate();
            }

            return cell;
        }

        private Cell ButtonIn(GroupBox box, Button button, string tip = null)
        {
            var cell = Cell.Of(button, 0, tip ?? Cell.Wrap(toolTip1.GetToolTip(button), 80));
            cell.EnabledWhen = () => box.Enabled;
            return cell;
        }

        private void Dress(Cell cell, Control control)
        {
            var box = BoxOf(control);
            cell.EnabledWhen = () => box.Enabled;
            cell.ToolTipWhen = () => TipOf(control);
        }

        // the radio's own name for the setting, as its documentation has it, and what it does
        private string TipOf(Control control)
        {
            _settingOf.TryGetValue(control, out var name);
            var text = toolTip1.GetToolTip(control);
            return string.Join("\n", new[] {name, string.IsNullOrEmpty(text) ? null : Cell.Wrap(text, 80)}.Where(a => a != null).Distinct());
        }

        // a value as people say it: the radio has thousands of bits a second, kHz, and 0 and 1 for off and on
        private string Written(ComboBox combo, string value)
        {
            if (!int.TryParse(value, out int number))
                return value == "RawData" ? "Raw data" : value == "Mavlink" ? "MAVLink" : value == "LowLatency" ? "Low latency"
                    : Regex.Replace(value, @"^(\d+)b$", "$1 bits");

            _settingOf.TryGetValue(combo, out var setting);
            switch (setting)
            {
                case "SERIAL_SPEED":
                case "AUXSER_SPEED":
                    return number >= 1000 ? value : Speeds.Where(a => a / 1000 == number).DefaultIfEmpty(number * 1000).First().ToString();
                case "AIR_SPEED":
                    return value + " kbps";
                case "MIN_FREQ":
                case "MAX_FREQ":
                    return (number / 1000.0).ToString("0.###") + " MHz";
                case "TXPOWER":
                    return value + " dBm";
                case "DUTY_CYCLE":
                    return value + "%";
                case "MAX_WINDOW":
                    return value + " ms";
                case "FSFRAMELOSS":
                    return value + " frames";
                case "NODEDESTINATION":
                    return number == ushort.MaxValue ? "All of them" : value;
                case "LBT_RSSI":
                    return number == 0 ? "Off" : combo.Items.Count == 2 ? "On" : value;
                default:
                    return combo.Items.Count != 2 || number > 1 ? value : number == 0 ? "Off" : "On";
            }
        }

        // typed as a number where it is any of a long run, as a net ID; null where it is picked
        private Cell NumberOf(ComboBox combo)
        {
            int count = combo.Items.Count;
            if (count < 400 || !(combo.Items[0] is int first) || (int) combo.Items[count - 1] - first != count - 1)
                return null;

            var cell = new NumberCell(() => first + combo.SelectedIndex, a => combo.SelectedIndex = (int) a - first, () => first,
                () => first + count - 1, 1) {Left = true};
            Dress(cell, combo);
            return cell;
        }

        private Cell[] CellsOf(Control control)
        {
            if (control == null)
                return new Cell[0];
            var cell = (control is ComboBox combo ? NumberOf(combo) : null) ?? _cellOf[control];
            return control == AESKEY ? new[] {cell, _random} : new[] {cell};
        }

        partial void ShowSettings()
        {
            Dictionary<string, Control> HeldBy(GroupBox box) => _controlsOf[box].Where(a => _settingOf.ContainsKey(a) && _cellOf.ContainsKey(a))
                .GroupBy(a => _settingOf[a]).ToDictionary(a => a.Key, a => a.First());

            Dictionary<string, Control> local = HeldBy(groupBoxLocal), remote = HeldBy(groupBoxRemote);
            // the keys aren't among the settings a radio lists
            if (local.Count > 0 && AESKEY.Enabled)
                local["AESKEY"] = AESKEY;
            if (remote.Count > 0 && RAESKEY.Enabled)
                remote["AESKEY"] = RAESKEY;

            void Add(string name, string what, bool same)
            {
                local.TryGetValue(name, out var here);
                remote.TryGetValue(name, out var there);
                if (here != null || there != null)
                    AddSetting(what, here, there, same);
            }

            _table.ClearRows();
            if (local.Count > 0)
                AddReadings();
            foreach (var (section, settings) in Sections)
            {
                _table.AddHeading(section);
                foreach (var (name, what) in settings)
                    Add(name, what, section == Same);
                if (local.ContainsKey("GPO1_1R_COUT") && settings.Any(a => a.Name == "GPO1_1R_COUT"))
                    _table.AddRow("PPM failsafe", _failsafe, remote.ContainsKey("GPO1_1R_COUT") ? _remoteFailsafe : null,
                        What("Keeps the sticks as they are now, for a lost link"));
            }

            _table.AddHeading("Other settings");
            foreach (var name in local.Keys.Concat(remote.Keys).Distinct().Except(Sections.SelectMany(a => a.Settings).Select(a => a.Name)).ToList())
                Add(name, "", false);

            if (local.Count > 0)
            {
                _table.AddHeading("Files");
                _table.AddRow("Settings file", _files, remote.Count > 0 ? _remoteFiles : null, What("To keep them, or to give them to another pair"));
            }

            _table.LayOut();
            ShowButtons();
        }

        private static Cell What(string text)
        {
            return new ValueCell(() => text) {Dim = true};
        }

        private void AddSetting(string what, Control local, Control remote, bool same)
        {
            // a key only matters once there is encryption
            bool Differ() => same && local != null && remote != null && ValueOf(local) != ValueOf(remote) &&
                             (local != AESKEY || GetIsEncryptionEnabled(ENCRYPTION_LEVEL) || GetIsEncryptionEnabled(RENCRYPTION_LEVEL));

            var control = local ?? remote;
            _table.AddRow(new ValueCell(() => _labelOf[control].Text.Trim().TrimEnd(':')) {ToolTipWhen = () => TipOf(control)},
                CellsOf(local), CellsOf(remote),
                new ValueCell(() => Differ() ? "The radios lose each other while this differs" : what)
                {
                    Ink = () => Differ() ? Look.Ink : Look.Dim(Look.Page), ToolTipWhen = () => TipOf(control)
                }).Mark = () => Differ() ? Look.Warning : (Color?) null;
        }

        private string ValueOf(Control control)
        {
            return control is CheckBox box ? box.Checked.ToString() : control is ComboBox combo ? GetCBValue(combo) : control.Text.Trim();
        }

        // what the radios are, and how well they hear each other
        private void AddReadings()
        {
            void Add(string name, string local, string remote, string what = "", string tip = null)
            {
                if (local.Length + remote.Length > 0)
                    _table.AddRow(name, new ValueCell(() => local) {ToolTip = local}, HasRemote ? new ValueCell(() => remote) {ToolTip = remote} : null,
                        new ValueCell(() => what) {Dim = true, ToolTip = tip});
            }

            // such as DEVICE_ID_HM_TRP and FREQ_915
            string Board(string id) => id.Replace("DEVICE_ID_", "").Replace('_', '-');
            string Country(string code) => code == "--" ? "" : code;

            _table.AddHeading("The radios");
            Add(label11.Text, ATI.Text.Trim(), RTI.Text.Trim());
            Add("Board", Board(ATI2.Text) + (ATI3.Text.StartsWith("FREQ_") ? ", " + ATI3.Text.Substring(5) + " MHz" : ""), Board(RTI2.Text));
            Add(label49.Text, Country(txtCountry.Text), Country(txtRCountry.Text), "The radio only does what this country allows");
            var signal = Regex.Match(RSSI.Text, @"RSSI:\s*(\d+)/(\d+)\s*L/R noise:\s*(\d+)/(\d+)\s*(.*)", RegexOptions.Singleline);
            if (signal.Success)
                Add(label12.Text, signal.Groups[1] + ", noise " + signal.Groups[3], signal.Groups[2] + ", noise " + signal.Groups[4],
                    Regex.Replace(signal.Groups[5].Value, @"\s+", " "), toolTip1.GetToolTip(RSSI));
            else
                Add(label12.Text, RSSI.Text.Trim(), "", "", toolTip1.GetToolTip(RSSI));
        }

        #endregion

        #region What is done

        /// <summary>A card's button for one of the designer's, which says on its card how that goes.</summary>
        /// <param name="done">What to say once it is done.</param>
        private SecondaryButton ButtonOf(Button button, Func<(string Text, StatusTone Tone)> done)
        {
            SecondaryButton shown = null;
            shown = ActionCard.Button<SecondaryButton>(button.Text, () =>
            {
                // the window only goes on while firmware is written
                if (_busy)
                    return;

                _busy = true;
                _says = (ActionCard) shown.Parent;
                Cursor.Current = Cursors.WaitCursor;
                lbl_status.Text = "";
                try
                {
                    button.PerformClick();
                }
                catch (Exception ex)
                {
                    // such as a radio that was unplugged
                    log.Error(ex);
                    lbl_status.Text = "Fail";
                    EnableConfigControls(true, false);
                    EnableProgrammingControls(true);
                }
                finally
                {
                    _busy = false;
                }

                ShowButtons();
                if (lbl_status.Text.StartsWith("Done"))
                {
                    var (text, tone) = done();
                    _says.SetResult(text, tone);
                }
                else if (!HasFailed)
                {
                    // it wasn't started after all
                    _says.SetResult(_says == _radios && _settingOf.Count == 0 ? NotLoaded : "", StatusTone.Info);
                }

                _says = _radios;
            });
            shown.Width = Math.Max(shown.Width, Look.ButtonWidth(shown.Text));
            button.EnabledChanged += (s, e) => ShowButtons();
            return shown;
        }

        private (string, StatusTone) Loaded()
        {
            if (!HasRemote)
                return ("Only the local radio answered. Turn the vehicle on, and check that both have the same net ID.", StatusTone.Warning);
            return lbl_status.Text == "Done" ? ("Both radios are loaded.", StatusTone.Done)
                : ("Both radios are loaded, but some of their settings aren't ones they should have.", StatusTone.Warning);
        }

        private bool HasFailed => lbl_status.Text == "Fail" || lbl_status.Text == "Error" || lbl_status.Text.StartsWith("The firmware wasn't");

        private void ShowStatus()
        {
            var text = lbl_status.Text;
            if (text.Length == 0)
                return;
            _says.SetResult(text == "Fail" || text == "Error" ? "The radio didn't answer as it should."
                : text.EndsWith(".") ? text : text + (text == "Done" ? "." : "..."), HasFailed ? StatusTone.Error : StatusTone.Info);
            // at once: the window waits for the radio
            _says.Update();
        }

        partial void ShowProgress()
        {
            _says.SetResult(lbl_status.Text + ": " + Progressbar.Value + "%", StatusTone.Info);
            _says.Update();
        }

        private void ShowButtons()
        {
            // one that has the keyboard would lose it to the table
            if (_busy)
                return;

            bool loaded = groupBoxLocal.Enabled && _settingOf.Count > 0;
            _load.Enabled = BUT_getcurrent.Enabled;
            _copy.Enabled = BUT_Syncoptions.Enabled && loaded && HasRemote;
            _save.Enabled = BUT_savesettings.Enabled;
            _mavlink.Enabled = _lowLatency.Enabled = loaded;
            _upload.Enabled = BUT_loadcustom.Enabled;
            _reset.Enabled = BUT_resettodefault.Enabled;
            // the one to press next stands out
            _load.On = !_save.Enabled;
            _save.On = _save.Enabled;
            _table.Invalidate();
        }

        #endregion
    }
}
