using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Resources;
using System.Windows.Forms;
using MissionPlanner.ArduPilot;
using MissionPlanner.Controls;
using MissionPlanner.Controls.Logs;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    // the page as cards: the calibration with the sticks beside it, the channels under them, and what only some use last
    public partial class ConfigRadioInput
    {
        // while nothing comes from the transmitter
        private const string WhatToCheck = "Check that the transmitter is on, and the receiver is bound and connected.";

        // the page's texts that are translated
        private static readonly ResourceManager Texts = new ResourceManager(typeof(ConfigRadioInput));

        /// <summary>A channel: what it does, and the range the vehicle has for it.</summary>
        private sealed class RcChannel
        {
            public int Number;
            public string Function = "";
            public double Min, Trim, Max;
            public Cell Reverse;

            public bool Reversed => ((CheckBox) Reverse.Control).Checked;
        }

        private readonly List<RcChannel> _channels = new List<RcChannel>();
        private readonly SettingsTable _table = new SettingsTable {RowHeight = Look.RowHeight};
        private readonly RCStickControl stickLeft = new RCStickControl();
        private readonly RCStickControl stickRight = new RCStickControl();
        private MyButton BUT_Calibrateradio;
        private SecondaryButton _cancel;
        private ActionCard _calibrate, _bind;
        private SettingsCard _elevons;
        private bool _hadSignal;

        private static bool IsCopter => MainV2.comPort.MAV.cs.firmware == Firmwares.ArduCopter2;

        private static string TextOf(string control)
        {
            return Texts.GetString(control + ".Text");
        }

        // a card's button, wide enough for its text in any language
        private static T ButtonOf<T>(string control, EventHandler click) where T : MyButton, new()
        {
            var button = ActionCard.Button<T>(TextOf(control), () => click(null, EventArgs.Empty));
            button.Width = Math.Max(button.Width, Look.ButtonWidth(button.Text));
            return button;
        }

        private void BuildPage()
        {
            Name = "ConfigRadioInput";
            Size = new Size(1076, 800);

            BUT_Calibrateradio = ButtonOf<MyButton>("BUT_Calibrateradio", BUT_Calibrateradio_Click);
            _cancel = ActionCard.Button<SecondaryButton>(Strings.Cancel, () => EndCalibration());
            _calibrate = new ActionCard("", "", 0, _cancel, BUT_Calibrateradio) {ButtonsInCorner = true};

            var middle = TextFormatFlags.HorizontalCenter;
            _table.AddColumn("#", 44, 0, middle).AddColumn("Function", 150, 25).AddColumn("Position", 200, 75)
                .AddColumn("Min", 64, 0, middle).AddColumn("Trim", 64, 0, middle).AddColumn("Max", 64, 0, middle)
                .AddColumn(TextOf("CHK_revch1"), 84, 0, middle);
            for (int i = 1; i <= Channels; i++)
                AddChannel(i);

            _bind = new ActionCard(TextOf("groupBox1"),
                "For a Spektrum satellite receiver on the flight controller's own port. Pick what the transmitter sends: DSMX8 is " +
                "DSMX with 8 or more channels.", 0,
                ButtonOf<SecondaryButton>("BUT_BindDSM2", BUT_Bindradiodsm2_Click),
                ButtonOf<SecondaryButton>("BUT_BindDSMX", BUT_BindradiodsmX_Click),
                ButtonOf<SecondaryButton>("BUT_BindDSM8", BUT_Bindradiodsm8_Click));

            var page = new CardPage("Radio Calibration", "How far each stick and switch of your transmitter goes, and which way.");
            page.Add(new CardGrid(380, _calibrate, new CardGrid(180, stickLeft, stickRight)), 20);
            page.Add(new CardText("Each dot should go the way its stick does. " + (IsCopter
                ? "If one doesn't, reverse its channel in the transmitter."
                : "Tick " + TextOf("CHK_revch1") + " for one that doesn't."), 9.5F, dim: true), 16);
            page.Add(_table, 10);
            page.Add(_bind);

            // only old versions of ArduPlane mix elevons from these
            if (Param.ContainsKey("ELEVON_MIXING"))
            {
                _elevons = new SettingsCard(TextOf("groupBoxElevons"));
                _elevons.Add(TextOf("CHK_mixmode"), Cell.ParamTick(1, 0, "ELEVON_MIXING"));
                _elevons.Add(TextOf("CHK_elevonrev"), Cell.ParamTick(1, 0, "ELEVON_REVERSE"));
                _elevons.Add(TextOf("CHK_elevonch1rev"), Cell.ParamTick(1, 0, "ELEVON_CH1_REV"));
                _elevons.Add(TextOf("CHK_elevonch2rev"), Cell.ParamTick(1, 0, "ELEVON_CH2_REV"));
                page.Add(_elevons);
            }

            Controls.Add(page);
        }

        private void AddChannel(int number)
        {
            var channel = new RcChannel {Number = number, Reverse = ReverseTick(number)};
            _channels.Add(channel);

            Color Faint() => Look.Off(Look.Page);
            bool Received() => IsReceived(GetChannelValue(number));
            // what is being found stands out, and what isn't received fades
            ValueCell Reading(Func<double> get) => new ValueCell(() => get() > 0 ? get().ToString("0") : "")
                {Live = true, Middle = true, Ink = () => !Received() ? Faint() : IsFound(number) ? Look.AccentOn(Look.Page) : Look.Ink};
            _table.AddRow(
                new ValueCell(() => number.ToString()) {Dim = true, Middle = true},
                new ValueCell(() => channel.Function.Length > 0 ? channel.Function : "None")
                    {Strong = true, Ink = () => channel.Function.Length > 0 ? Look.Ink : Faint()},
                // where it is, beside its bar: on it, the mark of its trim would go through it
                new Cell[]
                {
                    new ValueCell(() => Received() ? GetChannelValue(number).ToString() : "") {Live = true, Width = 44},
                    new BarCell(() => GetChannelValue(number), () => LeastPulse, () => MostPulse)
                    {
                        Live = true,
                        Text = () => Received() ? "" : "No signal",
                        Marks = () => Received() ? new[] {RangeOf(channel).Min, RangeOf(channel).Trim, RangeOf(channel).Max} : new double[0],
                        Reversed = () => channel.Reversed
                    }
                },
                Reading(() => RangeOf(channel).Min), Reading(() => RangeOf(channel).Trim), Reading(() => RangeOf(channel).Max),
                channel.Reverse);
        }

        // in older versions of ArduPilot a reversed channel is -1 and one that isn't is 1
        private Cell ReverseTick(int channel)
        {
            var name = "RC" + channel;
            var tick = Param.ContainsKey(name + "_REV")
                ? Cell.ParamTick(-1, 1, name + "_REV")
                : Cell.ParamTick(1, 0, name + "_REVERSED");
            // none for a copter's sticks: reversing one here would make it uncontrollable
            if (tick.VisibleWhen == null)
                tick.VisibleWhen = () => !(IsCopter && IsStick(channel));
            return tick;
        }

        private bool IsFound(int channel)
        {
            return _step != Step.None && IsReceived(rcmin[channel - 1]);
        }

        /// <summary>A channel's range: as far as it has gone while it is calibrated, or the vehicle's.</summary>
        private (double Min, double Trim, double Max) RangeOf(RcChannel channel)
        {
            int a = channel.Number - 1;
            if (!IsFound(channel.Number))
                return (channel.Min, channel.Trim, channel.Max);
            // its trim is where it rests, once it is to
            return (rcmin[a], _step == Step.Move ? 0 : _step == Step.Rest ? Constrain(GetChannelValue(a + 1), a) : rctrim[a], rcmax[a]);
        }

        private StickAxis AxisOf(int number)
        {
            if (number < 1 || number > Channels)
                return new StickAxis();

            var channel = _channels[number - 1];
            var range = RangeOf(channel);
            return new StickAxis
            {
                Name = channel.Function, Value = GetChannelValue(number), Least = range.Min, Most = range.Max,
                // ArduPilot has pitch the other way round: pulled back is more
                Falls = channel.Reversed != (number == chpitch)
            };
        }

        /// <summary>What there is to do now, on the calibration's card.</summary>
        private void ShowStep()
        {
            switch (_step)
            {
                case Step.Move:
                    BUT_Calibrateradio.Text = Strings.Done;
                    _calibrate.Say("Move everything to its limits",
                        "Move both sticks all the way around, and every switch, dial and slider from one end to the other. The marks on " +
                        "the bars go with them, to about 1100 and 1900 on most transmitters.", 1, _cancel, BUT_Calibrateradio);
                    break;
                case Step.Rest:
                    BUT_Calibrateradio.Text = "Save";
                    _calibrate.Say("Let go of the sticks",
                        (MainV2.comPort.MAV.cs.firmware == Firmwares.ArduRover
                            ? "Leave the sticks in the middle, the throttle too. "
                            : "Leave the sticks in the middle, and the throttle all the way down. ") +
                        "Where each one rests is saved as its trim.", 2, _cancel, BUT_Calibrateradio);
                    break;
                case Step.Save:
                    BUT_Calibrateradio.Text = Strings.Saving;
                    _calibrate.Say(Strings.Saving, "The range of each channel is written to the vehicle.", 2, BUT_Calibrateradio);
                    break;
                default:
                    BUT_Calibrateradio.Text = TextOf("BUT_Calibrateradio");
                    _calibrate.Say(TextOf("BUT_Calibrateradio"),
                        "Teaches the vehicle how far each stick and switch goes. Do it before the first flight, and again after changing " +
                        "the transmitter or its settings.\n\n" +
                        "Take the props off first, or unplug the motors' power: the sticks can arm the vehicle. Then turn the " +
                        "transmitter on, with the receiver connected.", 0, BUT_Calibrateradio);
                    break;
            }

            ShowLive();
            _table.Invalidate();
        }

        /// <summary>Where the sticks and the channels are, and how the calibration stands. For the timer.</summary>
        private void ShowLive()
        {
            var (text, tone) = State();
            _calibrate.SetResult(text, tone);
            BUT_Calibrateradio.Enabled = _step != Step.Save && !MainV2.comPort.MAV.cs.armed && (_step != Step.Rest || HasSignal);

            stickLeft.Set(AxisOf(chyaw), AxisOf(chthro));
            stickRight.Set(AxisOf(chroll), AxisOf(chpitch));
            _table.RefreshLive();
            // the values fade with it, though they are the same
            if (_hadSignal != HasSignal)
                _table.Invalidate();
            _hadSignal = HasSignal;
        }

        private (string Text, StatusTone Tone) State()
        {
            if (_step == Step.Save)
                return ("Channel " + _saving, StatusTone.Done);
            if (MainV2.comPort.MAV.cs.armed)
                return ("The vehicle is armed. Disarm it to calibrate.", StatusTone.Error);
            if (_step == Step.None && _result != null)
                return _result.Value;
            if (!HasSignal)
                return ("No signal. " + WhatToCheck, StatusTone.Warning);

            var received = Enumerable.Range(1, Channels).Where(a => IsReceived(GetChannelValue(a))).ToList();
            List<int> left;
            switch (_step)
            {
                case Step.Move:
                    left = received.Where(a => !WentAllTheWay(a)).ToList();
                    return left.Count > 0
                        ? ("Not at both ends yet: " + NamesOf(left) + ".", StatusTone.Warning)
                        : ("Everything has gone from end to end.", StatusTone.Done);
                case Step.Rest:
                    left = received.Where(a => IsStick(a) && !IsAtRest(a)).ToList();
                    return left.Count > 0
                        ? ("Not at rest yet: " + NamesOf(left) + ".", StatusTone.Warning)
                        : ("The sticks are at rest.", StatusTone.Done);
                default:
                    // as ArduPilot has them to begin with
                    return _channels.Where(a => IsStick(a.Number)).All(a => a.Min == 1100 && a.Max == 1900)
                        ? ("Not calibrated yet.", StatusTone.Warning)
                        : ("Calibrated.", StatusTone.Done);
            }
        }

        // in the middle, but for the throttle all the way down; a rover's goes back as well
        private bool IsAtRest(int channel)
        {
            float least = rcmin[channel - 1], most = rcmax[channel - 1], rest = (least + most) / 2;
            if (channel == chthro && MainV2.comPort.MAV.cs.firmware != Firmwares.ArduRover)
                rest = _channels[channel - 1].Reversed ? most : least;
            return Math.Abs(GetChannelValue(channel) - rest) < 100;
        }

        /// <summary>How a calibration went, of the channels that were saved and that the vehicle didn't take.</summary>
        private string ReportOf(List<int> saved, List<int> failed, out StatusTone tone)
        {
            tone = StatusTone.Error;
            if (failed.Count > 0)
                return "The vehicle didn't take all of it: " + NamesOf(failed) + ". Calibrate it again.";

            tone = StatusTone.Warning;
            if (saved.Count == 0)
                return "Nothing moved, so nothing was saved.";
            var done = saved.Count == 1 ? "1 channel calibrated" : saved.Count + " channels calibrated";
            var part = Enumerable.Range(1, Channels).Where(a => IsStick(a) && !WentAllTheWay(a)).ToList();
            if (part.Count > 0)
                return done + ", but not all the way: " + NamesOf(part) + ". Calibrate again, with the sticks at their limits.";

            tone = StatusTone.Done;
            var still = Enumerable.Range(1, Channels).Where(a => IsReceived(GetChannelValue(a))).Except(saved).ToList();
            return done + "." + (still.Count == 0 ? "" : " Not moved, so left as before: " + NamesOf(still) + ".");
        }

        // the sticks by their names, and the rest by their numbers
        private string NamesOf(List<int> channels)
        {
            var names = channels.Where(IsStick).Select(a => _channels[a - 1].Function).ToList();
            var others = channels.Where(a => !IsStick(a)).ToList();
            if (others.Count > 0)
                names.Add((others.Count == 1 ? "channel " : "channels ") + string.Join(", ", others));
            return string.Join(", ", names);
        }
    }
}
