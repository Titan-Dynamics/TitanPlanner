using System;
using System.Collections.Generic;
using System.Linq;
using System.Resources;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using MissionPlanner.Controls;
using MissionPlanner.Utilities;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    /// <summary>
    /// A battery on the Battery Monitor page: its readings, what measures it, the settings that one uses, and its calibration.
    /// They are its parameters (BATT_, BATT2_ and so on) as the vehicle has them, written in the background. Upstream has a page
    /// for each of two batteries with the same logic (ConfigBatteryMonitoring and ConfigBatteryMonitoring2).
    /// </summary>
    internal sealed class BatteryCard
    {
        // the monitors that read the autopilot's analog pins, and others with something of their own here, by ArduPilot's numbers
        private const int VoltageOnly = 3, VoltageAndCurrent = 4, DroneCan = 8, FuelLevel = 24, SyntheticCurrent = 25, CurrentOnly = 31;

        // a number is written once it has been left alone for this long, as while its arrow is held
        private const int EditDelayMs = 300;
        private const int ChoiceWidth = 230, NumberWidth = 120;

        // the voltage divider and the amps per volt of each power module, in the order of their names (CMB_batmonsensortype)
        private static readonly (double Divider, double Amps)[] Modules =
        {
            (0, 0), (4.127115, 13.6612), (15.70105, 27.3224), (15.70105, 54.64481), (10.10101, 18.0018), (12.02, 17), (12.02, 24),
            (12.02, 39.877), (18, 24), (18.182, 36.364)
        };

        // the pins of each autopilot's first power port, in the order of their names (CMB_HWVersion)
        private static readonly (int Voltage, int Current)[] Autopilots =
        {
            (0, 1), (1, 2), (13, 12), (100, 101), (2, 3), (10, 11), (10, -1), (6, 7), (14, 15), (16, 17), (8, 4)
        };

        // what an autopilot only takes as it starts (the monitor, and where a digital one is: pins are taken at once), with what
        // each was when it was first seen here: another now waits for a reboot
        private static readonly ConditionalWeakTable<MAVState, Dictionary<string, double>> Started =
            new ConditionalWeakTable<MAVState, Dictionary<string, double>>();

        private static readonly ResourceManager Texts = new ResourceManager(typeof(ConfigBatteryMonitoring));

        private readonly ConfigBatteryMonitoring _page;
        private readonly string _firmware = MainV2.comPort.MAV.cs.firmware.ToString();

        // by the names this vehicle has for them, or null where it has none: older firmware has others, and one monitor's
        // settings are only there while it is the one the autopilot started with
        private readonly string _monitor, _voltagePin, _currentPin, _divider, _amps, _multiplier, _capacity;
        private readonly Dictionary<string, double> _started;

        // what is on its way to the vehicle: it shows at once
        private readonly Dictionary<string, (double Value, int Writes)> _writing = new Dictionary<string, (double, int)>();

        private SettingsRow _kind, _reboot;
        private bool _noCurrent;

        public BatteryCard(int number, ConfigBatteryMonitoring page)
        {
            Number = number;
            _page = page;
            _monitor = MonitorOf(number);
            _voltagePin = NameOf("VOLT_PIN");
            _currentPin = NameOf("CURR_PIN");
            // the oldest first, as it is the one that is written
            _divider = number == 1 && Params.ContainsKey("VOLT_DIVIDER") ? "VOLT_DIVIDER" : NameOf("VOLT_MULT");
            _amps = number == 1 && Params.ContainsKey("AMP_PER_VOLT") ? "AMP_PER_VOLT" : NameOf("AMP_PERVOLT", "AMP_PERVOL", "AMP_PERVLT");
            _multiplier = NameOf("CURR_MULT");
            _capacity = NameOf("CAPACITY");

            _started = Started.GetOrCreateValue(MainV2.comPort.MAV);
            foreach (var name in new[] {_monitor, NameOf("I2C_BUS"), NameOf("I2C_ADDR")})
            {
                if (name != null && !_started.ContainsKey(name))
                    _started[name] = Params[name].Value;
            }

            Card = new SettingsCard("Battery " + number);
            AddReadings();
            AddMonitor();
            AddSensor();
            AddCalibration();
        }

        public int Number { get; }

        public SettingsCard Card { get; }

        /// <summary>Whether something set here is still on its way to the vehicle.</summary>
        public bool Writing => _writing.Count > 0;

        #region Its parameters

        private static MAVLink.MAVLinkParamList Params => MainV2.comPort.MAV.param;

        private static string Prefix(int number)
        {
            return number == 1 ? "BATT_" : "BATT" + number + "_";
        }

        private static string MonitorOf(int number)
        {
            return Prefix(number) + "MONITOR";
        }

        /// <summary>Whether the vehicle can have this many batteries.</summary>
        public static bool IsThere(int number)
        {
            return Params.ContainsKey(MonitorOf(number));
        }

        /// <summary>Whether something measures that battery.</summary>
        public static bool IsOn(int number)
        {
            return IsThere(number) && Params[MonitorOf(number)].Value != 0;
        }

        /// <summary>The autopilot has started again: what it has is what it started with.</summary>
        public static void HasStarted(MAVState vehicle)
        {
            Started.Remove(vehicle);
        }

        private string NameOf(params string[] settings)
        {
            return settings.Select(a => Prefix(Number) + a).FirstOrDefault(Params.ContainsKey);
        }

        private double Value(string name)
        {
            return _writing.TryGetValue(name, out var to) ? to.Value : Params[name]?.Value ?? 0;
        }

        private int Whole(string name)
        {
            return (int) Math.Round(Value(name));
        }

        private void Write(string name, double value, Action<bool> done = null, int delayMs = 0)
        {
            _writing.TryGetValue(name, out var was);
            _writing[name] = (value, was.Writes + 1);
            ParamWriteQueue.Write(name, value, ok =>
            {
                var now = _writing[name];
                if (now.Writes > 1)
                    _writing[name] = (now.Value, now.Writes - 1);
                else
                    _writing.Remove(name);
                if (!Card.IsDisposed)
                    done?.Invoke(ok);
                // not if that has made the page anew
                if (!Card.IsDisposed)
                    Card.LayOut();
            }, delayMs);
        }

        private string About(string name)
        {
            return Cell.Description(name, _firmware);
        }

        #endregion

        #region Its monitor

        private int Monitor => Whole(_monitor);

        /// <summary>Whether something measures it.</summary>
        public bool On => Monitor != 0;

        private bool ReadsVoltage => Monitor == VoltageOnly || Monitor == VoltageAndCurrent || Monitor == SyntheticCurrent;

        private bool ReadsCurrent => Monitor == VoltageAndCurrent || Monitor == CurrentOnly;

        private bool IsAsStarted(string name)
        {
            return !_started.TryGetValue(name, out var was) || Value(name) == was;
        }

        // the settings of a monitor come as the autopilot starts with it
        private bool Misses => On && (ReadsVoltage && _voltagePin == null || ReadsCurrent && _currentPin == null || _capacity == null);

        private bool NeedsReboot => On && (Misses ||
                                           _started.Keys.Any(a => a.StartsWith(Prefix(Number), StringComparison.Ordinal) && !IsAsStarted(a)));

        private void SetMonitor(int monitor)
        {
            // battery 1 lets go of its pins as it is turned off
            if (monitor == 0 && Number == 1)
            {
                if (_voltagePin != null)
                    Write(_voltagePin, -1);
                if (_currentPin != null)
                    Write(_currentPin, -1);
            }

            Write(_monitor, monitor, ok =>
            {
                // the one it had, where it didn't take this
                ShowKind();
                _page.ShowBatteries();
            });
            ShowKind();
        }

        private void ShowKind()
        {
            _kind.Hint = !On ? "What measures the battery. Most power modules are Analog Voltage and Current."
                : ReadsVoltage || ReadsCurrent || Monitor == FuelLevel ? null
                : "It sends what it measures: if the voltage is off, calibrate the monitor itself";
            _reboot.Hint = Misses ? "Its other settings show then" : null;
        }

        #endregion

        #region Its rows

        // a text of the page's, in the app's language: the older ones are numbered, or end in a colon
        internal static string Text(string name)
        {
            return Regex.Replace(Texts.GetString(name + ".Text") ?? "", @"^\s*\d+\.\s*|\s*[:：]?\s*$", "");
        }

        private static List<DropItem> Names(string list, int count)
        {
            return Enumerable.Range(0, count).Select(i => new DropItem(
                Regex.Replace(Texts.GetString(list + ".Items" + (i == 0 ? "" : i.ToString())) ?? "", @"^\s*\d+\s*[:：]\s*", ""), i)).ToList();
        }

        private ChoiceCell Choice(List<DropItem> items, Func<int> get, Action<int> set, string toolTip = null)
        {
            return new ChoiceCell(() => items, () => get(), a => set((int) a)) {Width = ChoiceWidth, ToolTip = toolTip, Live = true};
        }

        private NumberCell Amount(string name, string units, double least, double most, double step, int decimals = 0)
        {
            return new NumberCell(() => Value(name), a => Write(name, a, delayMs: EditDelayMs), () => least, () => most, step, decimals)
                {Width = NumberWidth, Units = units, ToolTip = About(name), Live = true, Trimmed = true};
        }

        private double Read(string name)
        {
            return StatusValues.Read(MainV2.comPort.MAV.cs, name + (Number == 1 ? "" : Number.ToString())) ?? 0;
        }

        private double Voltage => Read("battery_voltage");

        // or NaN from a monitor that doesn't measure it: MAVLink has a hundredth under none for that, and battery 1 none by turns
        private double Current()
        {
            double current = Read("current");
            if (Math.Abs(current + 0.01) < 1e-6)
                _noCurrent = true;
            else if (current != 0)
                _noCurrent = false;
            return _noCurrent ? double.NaN : current;
        }

        private string CurrentText()
        {
            double current = Current();
            return double.IsNaN(current) ? "–" : current.ToString(Math.Abs(current) < 10 ? "0.00" : "0.0") + " A";
        }

        private string Remaining()
        {
            double left = Read("battery_remaining");
            // none is also what there is where the vehicle can't tell
            return left > 0 || left == 0 && Read("battery_usedmah") > 0 ? left.ToString("0") + "%" : "–";
        }

        private void AddReadings()
        {
            var row = Card.AddAcross(
                new ReadingCell(Text("label33"), () => Voltage.ToString("0.00") + " V"),
                new ReadingCell(Text("label4"), CurrentText),
                new ReadingCell("Remaining", Remaining));
            row.VisibleWhen = () => On;
        }

        private void AddMonitor()
        {
            var kinds = ParameterMetaDataRepository.GetParameterOptionsInt(_monitor, _firmware).Select(a => new DropItem(a.Value, a.Key)).ToList();
            var choice = Choice(kinds, () => Monitor, SetMonitor, About(_monitor));
            choice.FaintWhen = () => !On;
            _kind = Card.Add(Text("label30"), choice);

            bool Armed() => MainV2.comPort.MAV.cs.armed;
            _reboot = Card.Add("Reboot the autopilot to use this", new ButtonCell(() => _page.Rebooting ? "Rebooting" : "Reboot", _page.Reboot)
            {
                Width = 90, Tone = ButtonTone.Main, Live = true, EnabledWhen = () => _page.CanReboot && !Armed(),
                ToolTipWhen = () => Armed() ? "Disarm the vehicle first" : null
            });
            _reboot.VisibleWhen = () => NeedsReboot;
            ShowKind();
        }

        // what the monitor measures with, only as far as it uses it
        private void AddSensor()
        {
            if (_divider != null && _amps != null)
            {
                Card.Add(Text("label47"), Choice(Names("CMB_batmonsensortype", Modules.Length), Module, a =>
                {
                    // Other is what the scales are now
                    if (a == 0)
                        return;
                    Write(_amps, Modules[a].Amps);
                    Write(_divider, Modules[a].Divider);
                })).WithHint("If yours isn't listed, calibrate it below").VisibleWhen = () => Monitor == VoltageAndCurrent;
            }

            if (_voltagePin != null && _currentPin != null)
            {
                // the pins of the boards listed are their first port's
                if (Number == 1)
                {
                    var boards = Names("CMB_HWVersion", Autopilots.Length);
                    boards.Insert(0, new DropItem(Names("CMB_batmonsensortype", 1)[0].Text, -1));
                    Card.Add(Text("label1"), Choice(boards, Autopilot, a =>
                    {
                        if (a < 0)
                            return;
                        Write(_voltagePin, Autopilots[a].Voltage);
                        Write(_currentPin, Autopilots[a].Current);
                    })).WithHint("Sets the pins of its power port. If yours isn't listed, its guide has them.").VisibleWhen =
                        () => ReadsVoltage || ReadsCurrent;
                }

                AddPin("Voltage pin", _voltagePin, () => ReadsVoltage);
                AddPin("Current pin", _currentPin, () => ReadsCurrent);
            }

            AddDigital("I2C bus", NameOf("I2C_BUS"), null, 3, 1);
            AddDigital("I2C address", NameOf("I2C_ADDR"), null, 127, 1);
            AddDigital("Highest current it measures", NameOf("MAX_AMPS"), "A", 1000, 1, 1);
            AddDigital("Shunt resistor", NameOf("SHUNT"), "Ω", 1, 0.0001, 6);

            if (_capacity != null)
                Card.Add(Text("label29"), Amount(_capacity, "mAh", 0, 10000000, 50)).WithHint("What it holds when full, to tell how much is left")
                    .VisibleWhen = () => On;
        }

        // a digital monitor's, which the vehicle only has while it is the one it started with
        private void AddDigital(string name, string parameter, string units, double most, double step, int decimals = 0)
        {
            if (parameter != null)
                Card.Add(name, Amount(parameter, units, 0, most, step, decimals)).VisibleWhen =
                    () => On && !ReadsVoltage && !ReadsCurrent && IsAsStarted(_monitor);
        }

        private void AddPin(string name, string parameter, Func<bool> when)
        {
            // by their numbers, as a board's guide has them, with the boards ArduPilot knows them of
            var pins = ParameterMetaDataRepository.GetParameterOptionsInt(parameter, _firmware)
                .Select(a => a.Key < 0 ? new DropItem(a.Value, a.Key) : new DropItem(a.Key.ToString(), a.Key) {Detail = a.Value}).ToList();
            var cell = Choice(pins, () => Whole(parameter), a => Write(parameter, a), About(parameter));
            cell.Width = NumberWidth;
            cell.Typed = a =>
            {
                if (int.TryParse(a.Trim(), out var pin) && pin >= -1 && pin <= 127)
                    Write(parameter, pin);
            };
            var row = Card.Add(name, cell);
            row.Indented = Number == 1;
            row.VisibleWhen = when;
        }

        private int Module()
        {
            bool Same(double a, double b) => Math.Abs(a - b) < 1e-4;
            return Math.Max(0, Array.FindIndex(Modules, 1, a => Same(a.Divider, Value(_divider)) && Same(a.Amps, Value(_amps))));
        }

        private int Autopilot()
        {
            return Array.FindIndex(Autopilots, a => a.Voltage == Whole(_voltagePin) && (a.Current == Whole(_currentPin) || !ReadsCurrent));
        }

        #endregion

        #region Calibration

        private void AddCalibration()
        {
            const string unplugged = "Plug the battery in first";
            if (_divider != null)
            {
                AddMeasured(Text("label32"), "Measure the battery's voltage with a multimeter and enter it", "V", () => Voltage, _divider, unplugged,
                    Text("btnCalcVoltage"), () => ReadsVoltage);
                AddFactor(Text("label34"), _divider, null, () => ReadsVoltage);
            }

            const string how = "Measure the current with a clamp meter while the battery is under load, and enter it", none = "No current is flowing";
            if (_amps != null)
            {
                bool Scaled() => ReadsCurrent || Monitor == SyntheticCurrent;
                AddMeasured(Text("label3"), how, "A", Current, _amps, none, Text("btnCalcCurrent"), Scaled);
                AddFactor(Text("label35"), _amps, "A/V", Scaled);
            }

            // one on DroneCAN sends amps, which newer firmware can scale
            if (_multiplier != null)
            {
                AddMeasured(Text("label3"), how, "A", Current, _multiplier, none, Text("btnCalcCurrent"), () => Monitor == DroneCan);
                AddFactor("Current multiplier", _multiplier, null, () => Monitor == DroneCan);
            }
        }

        private void AddFactor(string name, string parameter, string units, Func<bool> when)
        {
            var row = Card.Add(name, Amount(parameter, units, -10000, 10000, 0.1, 6));
            row.Indented = true;
            row.VisibleWhen = when;
        }

        // the factor goes up or down by as much as the reading is off
        private void AddMeasured(string name, string how, string units, Func<double> reading, string factor, string none, string button, Func<bool> when)
        {
            // and the reading last gone by: it is by the factor there was, so not twice by the same one
            double measured = double.NaN, used = double.NaN;
            SettingsRow row = null;

            void Calibrate()
            {
                if (!(measured > 0))
                {
                    row.Hint = how + " first";
                    return;
                }

                used = reading();
                Write(factor, Value(factor) * measured / used, ok =>
                {
                    row.Hint = ok ? "Calibrated: the reading above follows in a moment" : how;
                    if (!ok)
                        used = double.NaN;
                });
            }

            bool Reads() => Math.Abs(reading()) > 0;
            row = Card.Add(name,
                new NumberCell(() => measured, a => measured = a, () => 0, () => 10000, 0.1, 2) {Width = 100, Units = units},
                new ButtonCell(() => button, Calibrate)
                {
                    Live = true, EnabledWhen = () => Reads() && reading() != used, ToolTipWhen = () => Reads() ? null : none
                }).WithHint(how);
            row.VisibleWhen = when;
        }

        #endregion
    }
}
