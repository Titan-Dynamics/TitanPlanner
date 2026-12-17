using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using MissionPlanner.ArduPilot;
using MissionPlanner.Controls;
using MissionPlanner.Properties;
using MissionPlanner.Utilities;

namespace MissionPlanner.GCSViews
{
    // the screen as a pane of cards (Start, the vehicle to start, home, the options and swarms) beside a map to put home on: the
    // designer's controls hold the values, off the screen. While a simulator runs, what it prints is in the map's place and the
    // pane is off but for its Stop, which stops them all
    public partial class SITL
    {
        // the most lines kept of what the simulators print
        private const int MostLines = 3000;

        private static readonly Font TerminalFont = new Font("Consolas", 9F);

        // what each simulator running prints, a swarm's by its vehicles' numbers
        private readonly List<Output> _outputs = new List<Output>();
        private readonly Timer _print = new Timer {Interval = 100};
        private Control _map, _printing;
        private FlatTabs _outputTabs;
        private RichTextBox _terminal;
        private Output _shown;
        private bool _tabPicked;
        private PictureTile[] _vehicles;
        private Control[] _settings;
        private ButtonCell _go;
        private CellRow _goRow;
        private NumericUpDown _count, _spacing;
        private SettingsCard _swarm;
        private bool _oneLink;
        private CheckBox _logging;
        private NumericUpDown _windSpeed, _windDirection, _turbulence;
        private int _vehicle;
        private bool _running;
        // when they started, and whether a vehicle has been heard on a link to them since
        private DateTime _since;
        private bool _linked;

        // the tiles, in their order
        private const int Copter = 0, Plane = 1, Rover = 2, Heli = 3;

        // whether the vehicle picked can be a swarm: not a helicopter
        private bool Swarms => _vehicle != Heli;

        // whether Start starts a swarm
        private bool Swarm => Swarms && _count != null && _count.Value > 1;

        // whether what runs is a swarm: its vehicles have numbers
        private bool RunningSwarm => _outputs.Any(a => a.Vehicle > 0);

        // a swarm all on one link, which a rover's can't be
        private bool OneLink => _oneLink && _vehicle != Rover;

        /// <summary>How many vehicles a swarm has: the Swarm card's.</summary>
        private int SwarmCount => (int) _count.Value;

        /// <summary>How far apart a swarm's vehicles start along the home heading, in meters: the Swarm card's.</summary>
        private double Spacing => (double) _spacing.Value;

        private void BuildPage()
        {
            _vehicles = new[]
            {
                new PictureTile(label4.Text, null, Resources.FW_icons_2013_logos_04, 72),
                new PictureTile(label6.Text, null, Resources.APM_airframes_001, 72),
                new PictureTile(label5.Text, null, Resources.rover_11, 72),
                new PictureTile(label3.Text, null, Resources.APM_airframes_08, 72)
            };
            // one at a time, kept for the next time
            for (int i = 0; i < _vehicles.Length; i++)
            {
                int vehicle = i;
                _vehicles[i].Click += (s, e) =>
                {
                    Pick(vehicle);
                    Settings.Instance["SITL_Vehicle"] = vehicle.ToString(CultureInfo.InvariantCulture);
                    // what the swarm can be is the vehicle's, and Start says whether it starts one
                    _swarm.RefreshLive();
                    _goRow.RefreshLive();
                };
            }

            Pick(Math.Max(0, Math.Min(_vehicles.Length - 1, Settings.Instance.GetInt32("SITL_Vehicle"))));

            _go = new ButtonCell(() => _running ? RunningSwarm ? "Stop Swarm" : "Stop" : Swarm ? "Start Swarm" : "Start", StartOrStop)
                {Tone = ButtonTone.Go, Font = Look.Title, Live = true};
            _goRow = new CellRow(_go) {Fills = true, Tall = true};

            // two by two in the pane's width
            var vehicles = new CardGrid(150, _vehicles) {Tight = true};
            var home = HomeCard();
            var options = OptionsCard();
            var swarm = SwarmCard();
            _settings = new Control[] {vehicles, home, options, swarm};

            var page = new CardPage {Tight = true};
            page.Add(_goRow, 0);
            page.Add(vehicles, 8);
            page.Add(home, 8);
            page.Add(options, 8);
            page.Add(swarm, 8);

            _terminal = new Terminal();
            var text = new Panel
                {BackColor = _terminal.BackColor, Padding = new Padding(10, 8, 0, 0), Tag = "IgnoreTheme", Dock = DockStyle.Fill};
            text.Controls.Add(_terminal);
            // a swarm's vehicles a tab each, over the terminal
            _outputTabs = new FlatTabs {Dock = DockStyle.Top, Visible = false};
            _outputTabs.Height = _outputTabs.RowHeight;
            _outputTabs.PreferredHeightChanged += (s, e) => _outputTabs.Height = _outputTabs.PreferredHeight;
            _outputTabs.SelectedChanged += (s, e) =>
            {
                if (_outputTabs.Selected < 0 || _outputTabs.Selected >= _outputs.Count)
                    return;
                _tabPicked = true;
                Show(_outputs[_outputTabs.Selected]);
            };
            _printing = new Panel {BackColor = _terminal.BackColor, Tag = "IgnoreTheme"};
            _printing.Controls.Add(text);
            _printing.Controls.Add(_outputTabs);
            _map = WindowMap.LayOutLeft(this, myGMAP1, page, _printing);

            _print.Tick += (s, e) =>
            {
                Print();
                WatchLinks();
            };
            Disposed += (s, e) => _print.Dispose();
            // with no window of their own, none may go on without the app
            Application.ApplicationExit += (s, e) => KillSimulators();
            AppDomain.CurrentDomain.ProcessExit += (s, e) => KillSimulators();
        }

        private void Pick(int vehicle)
        {
            _vehicle = vehicle;
            for (int i = 0; i < _vehicles.Length; i++)
                _vehicles[i].Picked = i == vehicle;
        }

        private SettingsCard HomeCard()
        {
            var card = new SettingsCard(groupBox3.Text) {Tight = true};
            card.Add(label_location, Cell.Of(cmb_location, 204));
            var heading = (NumberCell) Cell.Of(NUM_heading);
            heading.Units = "°";
            card.Add(label1, heading);
            var find = (ButtonCell) Cell.Of(findLoc, 0, "Goes to a place or an address");
            var add = (ButtonCell) Cell.Of(addCustomLoc, 0, "Adds home as it is now to the locations, under a name you give");
            find.Tone = add.Tone = ButtonTone.Main;
            card.AddAcross(find, add, Cell.Of(removeCustomLoc, 0, "Takes the location shown off the list"));
            return card;
        }

        private SettingsCard OptionsCard()
        {
            var card = new SettingsCard(groupBox4.Text) {Tight = true};
            cmb_version.DropDownStyle = ComboBoxStyle.DropDownList;
            card.Add(label9, Cell.Of(cmb_version, 168));
            // one that isn't listed can be typed
            var model = (ChoiceCell) Cell.Of(cmb_model, 168, "The frame or simulator behind it, by ArduPilot's name for it");
            model.TextOf = a => a as string == "" ? "Default" : null;
            cmb_model.SelectedIndex = 0;
            card.Add(label7, model);
            var speed = (NumberCell) Cell.Of(num_simspeed, 0, "How many times as fast as it would be");
            speed.Units = "x";
            card.Add(label2, speed);
            card.Add(chk_wipe, Cell.Of(chk_wipe));
            // kept for the next time
            _logging = new CheckBox {Text = "Logging", Checked = Settings.Instance.GetBoolean("SITL_Logging", true)};
            _logging.CheckedChanged += (s, e) => Settings.Instance["SITL_Logging"] = _logging.Checked.ToString();
            card.Add(_logging, Cell.Of(_logging));
            // SIM_WIND_*: the direction it blows from, and turbulence on top of it
            _windSpeed = Number("SITL_WindSpeed", 0, 0, 40);
            _windDirection = Number("SITL_WindDirection", 0, 0, 359);
            _turbulence = Number("SITL_WindTurbulence", 0, 0, 20);
            card.Add("Wind speed", Units(_windSpeed, "m/s"));
            card.Add("Wind direction", Units(_windDirection, "°"));
            card.Add("Turbulence", Units(_turbulence, "m/s"));
            card.Add(label8, Cell.Of(txt_cmdline, 168));
            return card;
        }

        // how many, how far apart and how they are linked, for Start to start the vehicle picked as a swarm of more than one
        private SettingsCard SwarmCard()
        {
            var card = new SettingsCard("Swarm") {Tight = true};
            _swarm = card;

            // one each time, not kept: a swarm is picked on purpose
            _count = new NumericUpDown {Minimum = 1, Maximum = 50, DecimalPlaces = 0, Value = 1};
            _spacing = Number("SITL_SwarmSpacing", 10, 1, 1000);
            _oneLink = Settings.Instance.GetBoolean("SITL_SwarmOneLink", true);
            var count = Cell.Of(_count);
            count.EnabledWhen = () => Swarms;
            card.Add("Count", count);
            // the rest only for more than one
            var spacing = Units(_spacing, "m");
            spacing.EnabledWhen = () => Swarm;
            card.Add("Spacing", spacing);

            // one link for all of them, or a link each: a choice of the two
            Cell Link(string text, bool one)
            {
                return new ButtonCell(() => text, () =>
                {
                    _oneLink = one;
                    Settings.Instance["SITL_SwarmOneLink"] = one.ToString();
                    card.RefreshLive();
                }) {Width = 92, On = () => OneLink == one, EnabledWhen = () => Swarm && (!one || _vehicle != Rover)};
            }

            card.Add("Links", Link("One link", true), Link("Separate", false));
            _count.ValueChanged += (s, e) =>
            {
                card.RefreshLive();
                _goRow.RefreshLive();
            };
            return card;
        }

        private static NumberCell Units(NumericUpDown number, string units)
        {
            var cell = (NumberCell) Cell.Of(number);
            cell.Units = units;
            return cell;
        }

        // the wind the Options card has
        private (string Name, double Value)[] Wind()
        {
            return new[]
            {
                ("SIM_WIND_SPD", (double) _windSpeed.Value), ("SIM_WIND_DIR", (double) _windDirection.Value),
                ("SIM_WIND_TURB", (double) _turbulence.Value)
            };
        }

        // the defaults files: the vehicle's, the wind, and one that has it write no logs where Logging is off
        private string Defaults(string config)
        {
            var files = new List<string> {config, Write("wind.parm", string.Concat(Wind().Select(a =>
                a.Name + " " + a.Value.ToString(CultureInfo.InvariantCulture) + "\n")))};
            if (!_logging.Checked)
                files.Add(Write("nolog.parm", "LOG_BACKEND_TYPE 0\n"));
            return string.Join(",", files.Where(a => !string.IsNullOrEmpty(a)));
        }

        // a file in the simulators' folder, or null where it can't be written
        private string Write(string name, string text)
        {
            var file = sitldirectory + name;
            try
            {
                File.WriteAllText(file, text);
                return file;
            }
            catch (Exception ex)
            {
                log.Error(ex);
                return null;
            }
        }

        // the wind on the vehicle connected once its parameters are in, whatever it saved: defaults give way to those
        private void SetWind(MAVLinkInterface port)
        {
            var wind = Wind();
            Task.Run(async () =>
            {
                for (int i = 0; i < 120 && port.BaseStream?.IsOpen == true && !port.MAV.param.ContainsKey("SIM_WIND_SPD"); i++)
                    await Task.Delay(500);
                foreach (var (name, value) in wind)
                {
                    try
                    {
                        port.setParam(name, value);
                    }
                    catch (Exception ex)
                    {
                        log.Error(ex);
                    }
                }
            });
        }

        // a whole number kept in the settings
        private static NumericUpDown Number(string setting, int first, int least, int most)
        {
            var number = new NumericUpDown {Minimum = least, Maximum = most, DecimalPlaces = 0};
            number.Value = Math.Max(least, Math.Min(most, Settings.Instance.GetInt32(setting, first)));
            number.ValueChanged += (s, e) => Settings.Instance[setting] = ((int) number.Value).ToString(CultureInfo.InvariantCulture);
            return number;
        }

        #region Running

        // Start runs the vehicle picked, as a swarm where the Swarm card has more than one, else through what a click on its picture
        // did; Stop stops whatever runs
        private void StartOrStop()
        {
            if (_running)
            {
                StopAll();
                return;
            }

            if (Swarm)
            {
                var firmware = new[] {Firmwares.ArduCopter2, Firmwares.ArduPlane, Firmwares.ArduRover}[_vehicle];
                if (OneLink)
                    StartSwarmChain(firmware);
                else
                    _ = StartSwarmSeperate(firmware);
                return;
            }

            var start = new EventHandler[] {pictureBoxquad_Click, pictureBoxplane_Click, pictureBoxrover_Click, pictureBoxheli_Click};
            start[_vehicle](this, EventArgs.Empty);
        }

        /// <summary>Starts a simulator with what it prints shown in the map's place, in place of a window of its own.</summary>
        /// <param name="vehicle">Which of a swarm's it is, from 1, for a tab of its own; 0 for one alone.</param>
        private Process Launch(ProcessStartInfo start, int vehicle = 0)
        {
            start.UseShellExecute = false;
            start.CreateNoWindow = true;
            start.RedirectStandardOutput = true;
            start.RedirectStandardError = true;
            var output = new Output {Vehicle = vehicle};
            var process = new Process {StartInfo = start, EnableRaisingEvents = true};
            process.OutputDataReceived += (s, e) => Printed(output, e.Data);
            process.ErrorDataReceived += (s, e) => Printed(output, e.Data);
            process.Exited += (s, e) => Printed(output, "Exited" + ExitCode(process));
            process.Start();
            simulator.Add(process);
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            this.InvokeIfRequired(() =>
            {
                ShowRunning(true);
                // in the order of their numbers, one started again in place of the one before
                _outputs.RemoveAll(a => a.Vehicle == vehicle);
                int at = _outputs.FindIndex(a => a.Vehicle > vehicle);
                _outputs.Insert(at < 0 ? _outputs.Count : at, output);
                ShowTabs();
                // Stop says whether it stops a swarm
                _goRow.RefreshLive();
            });
            return process;
        }

        private static string ExitCode(Process process)
        {
            try
            {
                return ", code " + process.ExitCode;
            }
            catch
            {
                return "";
            }
        }

        // on the process's threads
        private static void Printed(Output output, string line)
        {
            if (line != null)
                output.Coming.Enqueue(line);
        }

        // what each printed since, its last lines kept; the one shown followed to the end unless the text has the keyboard
        private void Print()
        {
            foreach (var output in _outputs)
            {
                if (output.Coming.IsEmpty)
                    continue;

                var text = new StringBuilder();
                while (output.Coming.TryDequeue(out var line))
                {
                    output.Lines.Add(line);
                    text.Append(line).Append('\n');
                }

                if (output.Lines.Count > MostLines)
                    output.Lines.RemoveRange(0, output.Lines.Count - MostLines);
                if (output == _shown)
                    Append(text.ToString());
            }
        }

        private void Append(string text)
        {
            _terminal.AppendText(text);
            int lines = _terminal.GetLineFromCharIndex(_terminal.TextLength);
            if (lines > MostLines)
            {
                _terminal.Select(0, _terminal.GetFirstCharIndexFromLine(lines - MostLines));
                _terminal.SelectedText = "";
            }

            if (!_terminal.Focused)
                ToEnd();
        }

        private void ToEnd()
        {
            _terminal.Select(_terminal.TextLength, 0);
            _terminal.ScrollToCaret();
        }

        // one simulator's lines in the terminal
        private void Show(Output output)
        {
            if (output == _shown)
                return;

            _shown = output;
            _terminal.Clear();
            if (output != null && output.Lines.Count > 0)
                _terminal.AppendText(string.Join("\n", output.Lines) + "\n");
            ToEnd();
        }

        // a tab for each of a swarm's vehicles; the first shown until another is picked
        private void ShowTabs()
        {
            if (!_tabPicked || !_outputs.Contains(_shown))
                Show(_outputs.FirstOrDefault());
            _outputTabs.SetTabs(_outputs.Select(a => new FlatTabs.Tab {Text = "Vehicle " + a.Vehicle}).ToList(), _outputs.IndexOf(_shown));
            _outputTabs.Visible = _outputs.Count > 1;
        }

        // once every link to them has closed, a vehicle having been heard on one, they are stopped as Stop stops them. A connect
        // that fails leaves them running, with what they printed
        private void WatchLinks()
        {
            if (!_running)
                return;
            var links = Links();
            if (links == null)
                return;
            if (links.Any(Heard))
                _linked = true;
            else if (_linked && links.Length == 0)
                StopAll();
        }

        // the links open to the simulators started here, at their ports on this computer (5760, then 10 on for each); null
        // while the list of links is changing
        private static MAVLinkInterface[] Links()
        {
            try
            {
                return MainV2.Comports.ToArray().Concat(new[] {MainV2.comPort}).Distinct().Where(ToSimulator).ToArray();
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static bool ToSimulator(MAVLinkInterface link)
        {
            try
            {
                if (!(link?.BaseStream is Comms.TcpSerial tcp) || !tcp.IsOpen ||
                    !(tcp.client?.Client?.RemoteEndPoint is IPEndPoint end) || !IPAddress.IsLoopback(end.Address))
                    return false;
                int step = end.Port - 5760;
                return step >= 0 && step % 10 == 0 && step / 10 < Math.Max(1, simulator.Count);
            }
            catch (Exception)
            {
                // closed as it is looked at
                return false;
            }
        }

        // a vehicle heard on it since they started, not one in its list from a link before
        private bool Heard(MAVLinkInterface link)
        {
            try
            {
                return link.MAVlist.Any(mav => mav.lastvalidpacket > _since);
            }
            catch (Exception)
            {
                // the list changing as it is read
                return false;
            }
        }

        // the terminal in the map's place and the pane off, or the map and the pane on
        private void ShowRunning(bool running)
        {
            if (_running == running)
                return;

            _running = running;
            _since = DateTime.UtcNow;
            _linked = false;
            _go.Tone = running ? ButtonTone.Stop : ButtonTone.Go;
            foreach (var part in _settings)
                part.Enabled = !running;
            _outputs.Clear();
            _shown = null;
            _tabPicked = false;
            _terminal.Clear();
            _outputTabs.Visible = false;
            _printing.Visible = running;
            _map.Visible = !running;
            if (running)
                _print.Start();
            else
                _print.Stop();

            _goRow.RefreshLive();
            _goRow.Invalidate();
        }

        // every simulator stopped, and the links to them closed: the vehicle picked's as Disconnect closes it
        private void StopAll()
        {
            foreach (var link in Links() ?? new[] {MainV2.comPort}.Where(ToSimulator).ToArray())
            {
                try
                {
                    if (link == MainV2.comPort)
                        MainV2.instance.doDisconnect(link);
                    else
                        link.Close();
                }
                catch (Exception ex)
                {
                    log.Error(ex);
                }
            }

            KillSimulators();
            ShowRunning(false);
        }

        private static void KillSimulators()
        {
            foreach (var process in simulator.ToArray())
            {
                try
                {
                    if (!process.HasExited)
                        process.Kill();
                }
                catch
                {
                    // gone already
                }
            }

            simulator.Clear();
        }

        // what one simulator prints: which of a swarm's vehicles it is (0 for one alone), and its lines
        private sealed class Output
        {
            public int Vehicle;
            public readonly ConcurrentQueue<string> Coming = new ConcurrentQueue<string>();
            public readonly List<string> Lines = new List<string>();
        }

        /// <summary>What the simulators print: read only, in a fixed width font, in the cards' colors rather than the theme's.</summary>
        private sealed class Terminal : RichTextBox
        {
            public Terminal()
            {
                ReadOnly = true;
                BorderStyle = BorderStyle.None;
                WordWrap = false;
                DetectUrls = false;
                HideSelection = false;
                ScrollBars = RichTextBoxScrollBars.Both;
                Dock = DockStyle.Fill;
                Font = TerminalFont;
                BackColor = Look.Surface;
                ForeColor = Look.Blend(Look.Surface, Look.Ink, 0.85);
                Tag = "custom";
            }
        }

        #endregion
    }
}
