using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Net;
using System.Text;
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

        private readonly ConcurrentQueue<string> _printed = new ConcurrentQueue<string>();
        private readonly Timer _print = new Timer {Interval = 100};
        private Control _map, _printing;
        private RichTextBox _terminal;
        private PictureTile[] _vehicles;
        private Control[] _settings;
        private ButtonCell _go;
        private CellRow _goRow;
        private NumericUpDown _count, _spacing;
        private int _vehicle;
        private bool _running;

        /// <summary>How many vehicles a swarm has: the Swarm card's.</summary>
        private int SwarmCount => (int) _count.Value;

        /// <summary>How far apart a swarm's vehicles start along the home heading, in meters: the Swarm card's.</summary>
        private double Spacing => (double) _spacing.Value;

        private void BuildPage()
        {
            _vehicles = new[]
            {
                new PictureTile(label4.Text, "Quad, hexa, octa", Resources.FW_icons_2013_logos_04, 72),
                new PictureTile(label6.Text, "Fixed wing", Resources.APM_airframes_001, 72),
                new PictureTile(label5.Text, "Car", Resources.rover_11, 72),
                new PictureTile(label3.Text, "Traditional", Resources.APM_airframes_08, 72)
            };
            // one at a time, kept for the next time
            for (int i = 0; i < _vehicles.Length; i++)
            {
                int vehicle = i;
                _vehicles[i].Click += (s, e) =>
                {
                    Pick(vehicle);
                    Settings.Instance["SITL_Vehicle"] = vehicle.ToString(CultureInfo.InvariantCulture);
                };
            }

            Pick(Math.Max(0, Math.Min(_vehicles.Length - 1, Settings.Instance.GetInt32("SITL_Vehicle"))));

            _go = new ButtonCell(() => _running ? "Stop" : "Start", StartOrStop) {Tone = ButtonTone.Go, Font = Look.Title};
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
            _printing = new Panel {BackColor = _terminal.BackColor, Padding = new Padding(10, 8, 0, 0), Tag = "IgnoreTheme"};
            _printing.Controls.Add(_terminal);
            _map = WindowMap.LayOutLeft(this, myGMAP1, page, _printing);

            _print.Tick += (s, e) => Print();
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
            card.Add(label8, Cell.Of(txt_cmdline, 168));
            return card;
        }

        // how many and how far apart, then by what there is several of, each on one link for all of them or a link each
        private SettingsCard SwarmCard()
        {
            var card = new SettingsCard("Swarm") {Tight = true};

            _count = Number("SITL_SwarmCount", 10, 1, 50);
            _spacing = Number("SITL_SwarmSpacing", 10, 1, 1000);
            card.Add("Vehicles", Cell.Of(_count));
            var spacing = (NumberCell) Cell.Of(_spacing);
            spacing.Units = "m";
            card.Add("Spacing", spacing);

            Cell Start(string links, string toolTip, Action start)
            {
                return new ButtonCell(() => links, start) {Width = 92, ToolTip = toolTip};
            }

            Cell One(Firmwares vehicle, string toolTip) => Start("One link", toolTip, () => StartSwarmChain(vehicle));
            Cell Each(Firmwares vehicle, string toolTip) => Start("A link each", toolTip, () => _ = StartSwarmSeperate(vehicle));

            card.Add("Copters", One(Firmwares.ArduCopter2, KeyboardShortcuts.Label("Starts copters on one link", typeof(SITL), nameof(ShortcutSwarmChain))),
                Each(Firmwares.ArduCopter2, KeyboardShortcuts.Label("Starts copters with a link each", typeof(SITL), nameof(ShortcutSwarmSeparate))));
            card.Add("Planes", One(Firmwares.ArduPlane, null), Each(Firmwares.ArduPlane, null));
            card.Add("Rovers", Each(Firmwares.ArduRover, null));
            return card;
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

        // Start runs the vehicle picked, through what a click on its picture did; Stop stops whatever runs
        private void StartOrStop()
        {
            if (_running)
            {
                StopAll();
                return;
            }

            var start = new EventHandler[] {pictureBoxquad_Click, pictureBoxplane_Click, pictureBoxrover_Click, pictureBoxheli_Click};
            start[_vehicle](this, EventArgs.Empty);
        }

        /// <summary>Starts a simulator with what it prints shown under the map, in place of a window of its own.</summary>
        /// <param name="name">What its lines start with, where there are several.</param>
        private Process Launch(ProcessStartInfo start, string name = "")
        {
            start.UseShellExecute = false;
            start.CreateNoWindow = true;
            start.RedirectStandardOutput = true;
            start.RedirectStandardError = true;
            var process = new Process {StartInfo = start, EnableRaisingEvents = true};
            process.OutputDataReceived += (s, e) => Printed(name, e.Data);
            process.ErrorDataReceived += (s, e) => Printed(name, e.Data);
            process.Exited += (s, e) => Printed(name, "Exited" + ExitCode(process));
            process.Start();
            simulator.Add(process);
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            this.InvokeIfRequired(() => ShowRunning(true));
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
        private void Printed(string name, string line)
        {
            if (line != null)
                _printed.Enqueue(name + line);
        }

        // what was printed since: the last lines kept, followed to the end unless the text has the keyboard
        private void Print()
        {
            if (_printed.IsEmpty)
                return;

            var text = new StringBuilder();
            while (_printed.TryDequeue(out var line))
                text.Append(line).Append('\n');
            _terminal.AppendText(text.ToString());

            int lines = _terminal.GetLineFromCharIndex(_terminal.TextLength);
            if (lines > MostLines)
            {
                _terminal.Select(0, _terminal.GetFirstCharIndexFromLine(lines - MostLines));
                _terminal.SelectedText = "";
            }

            if (!_terminal.Focused)
            {
                _terminal.Select(_terminal.TextLength, 0);
                _terminal.ScrollToCaret();
            }
        }

        // the terminal in the map's place and the pane off, or the map and the pane on
        private void ShowRunning(bool running)
        {
            if (_running == running)
                return;

            _running = running;
            _go.Tone = running ? ButtonTone.Stop : ButtonTone.Go;
            foreach (var part in _settings)
                part.Enabled = !running;
            _terminal.Clear();
            _printing.Visible = running;
            _map.Visible = !running;
            if (running)
            {
                _print.Start();
            }
            else
            {
                _print.Stop();
                while (_printed.TryDequeue(out _))
                {
                }
            }

            _goRow.RefreshLive();
            _goRow.Invalidate();
        }

        // every simulator stopped, and the link to them closed
        private void StopAll()
        {
            if (MainV2.comPort?.BaseStream is Comms.TcpSerial tcp && tcp.IsOpen && IsLocal(tcp))
            {
                try
                {
                    MainV2.instance.doDisconnect(MainV2.comPort);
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

        private static bool IsLocal(Comms.TcpSerial tcp)
        {
            try
            {
                return tcp.client?.Client?.RemoteEndPoint is IPEndPoint end && IPAddress.IsLoopback(end.Address);
            }
            catch
            {
                return false;
            }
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
