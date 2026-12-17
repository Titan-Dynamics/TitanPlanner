using System;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using MissionPlanner.Controls;
using MissionPlanner.Utilities;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    // the page: the mode switch and its modes, and the RC options beside them, or under them where it is narrow. The designer's
    // controls hold the modes' values, off the page.
    public partial class ConfigFlightModes
    {
        // a channel's least and most: what isn't between them the vehicle takes for no signal
        private const int Least = 800, Most = 2200;

        private readonly SettingsCard _switch = new SettingsCard(), _simple = new SettingsCard(), _optionsHead = new SettingsCard();
        private readonly SettingsTable _modes = new SettingsTable {EmptyText = "This vehicle has no mode switch."};
        private readonly SettingsTable _options = new SettingsTable {EmptyText = "This vehicle has none of the parameters listed."};

        // the modes' column and the options', and what they are in, from the inside out
        private Control[] _parts;

        // the one the switch is in, from 0, or -1 with no signal
        private int _position = -1;

        private CheckBox[] Simple => new[] {CB_simple1, CB_simple2, CB_simple3, CB_simple4, CB_simple5, CB_simple6};

        private CheckBox[] SuperSimple => new[] {chk_ss1, chk_ss2, chk_ss3, chk_ss4, chk_ss5, chk_ss6};

        private void BuildPage()
        {
            // the cells take its controls off it one by one, and it isn't to lay out the rest each time
            tableLayoutPanel1.SuspendLayout();

            var signal = Signal(() => ModeChannel, a => a.ToString());
            signal.Width = 140;
            signal.VisibleWhen = () => ModeChannel > 0;
            var channel = Cell.Of(CMB_modeChannel, 120);
            channel.ToolTipWhen = () => About(ModeChannelParam);
            var head = _switch.Add(labelModeCh, signal, channel).WithHint("Flip it: its mode lights up");
            head.Titled = true;
            head.VisibleWhen = () => ModeChannelParam != null;

            _modes.AddColumn("#", 36, 0, TextFormatFlags.HorizontalCenter).AddColumn("PWM", 96, 20).AddColumn("Mode", 130, 80)
                .AddColumn(CB_simple1.Text, 84, 0, TextFormatFlags.HorizontalCenter)
                .AddColumn(chk_ss1.Text, 112, 0, TextFormatFlags.HorizontalCenter);
            var modes = new[] {CMB_fmode1, CMB_fmode2, CMB_fmode3, CMB_fmode4, CMB_fmode5, CMB_fmode6};
            var ranges = new[] {"Up to 1230", "1231 - 1360", "1361 - 1490", "1491 - 1620", "1621 - 1749", "1750 and up"};
            for (int i = 0; i < modes.Length; i++)
            {
                int position = i;
                var mode = (ChoiceCell) Cell.Of(modes[i]);
                mode.Strong = true;
                mode.ToolTipWhen = () => About(ModeParam((position + 1).ToString()));
                Cell simply = Cell.Of(Simple[i]), superSimply = Cell.Of(SuperSimple[i]);
                simply.ToolTipWhen = () => About("SIMPLE");
                superSimply.ToolTipWhen = () => About("SUPER_SIMPLE");
                var row = _modes.AddRow(new ValueCell(() => (position + 1).ToString()) {Dim = true, Middle = true}, ranges[i], mode,
                    simply, superSimply);
                row.Mark = () => position == _position ? ThemeManager.CurrentPPMBackground : (Color?) null;
                row.VisibleWhen = () => modes[position].Items.Count > 0;
            }

            var simple = _simple.Add(linkLabel1_ss, Cell.Button("Read more", () => linkLabel1_ss_LinkClicked(linkLabel1_ss, null))).WithHint(
                "In Simple the sticks go by the way the copter faced as it was armed, however it has turned since. In Super Simple they go " +
                "by home: pulling back brings it closer.");
            simple.Titled = true;
            simple.VisibleWhen = () => linkLabel1_ss.Visible;

            _optionsHead.Add("RC options", Cell.Button("Edit list", EditUserParams)).WithHint("What the transmitter's other channels do")
                .Titled = true;
            _options.AddColumn("Channel", 134).AddColumn("Position", 110, 35).AddColumn("Function", 160, 65);

            var page = new CardPage("Flight Modes", "The mode each position of the transmitter's mode switch selects, and what its other channels do.");
            CardGrid left = CardGrid.Column(_switch, _modes, _simple), right = CardGrid.Column(_optionsHead, _options),
                both = new CardGrid(470, left, right);
            page.Add(both, 20);
            Controls.Clear();
            Controls.Add(page);
            _parts = new Control[] {left, right, both, page};
        }

        private static string About(string param)
        {
            return param == null ? null : Cell.Description(param, MainV2.comPort.MAV.cs.firmware.ToString());
        }

        /// <summary>A channel's value as it is now.</summary>
        private static BarCell Signal(Func<int> channel, Func<int, string> text)
        {
            int Now()
            {
                int pwm = channel() > 0 ? ReadChannel(channel()) : 0;
                return pwm > Least && pwm < Most ? pwm : 0;
            }

            return Cell.Bar(() => Now(), Least, Most, () => Now() == 0 ? "No signal" : text(Now()));
        }

        // what ArduPilot takes a switch to be at, which is the other way round on a reversed channel if RC_OPTIONS lets it be
        private static string PlaceOf(int channel, int pwm)
        {
            if (pwm >= 1200 && pwm <= 1800)
                return "middle";

            int Param(string name) => (int) (MainV2.comPort.MAV.param[name]?.Value ?? 0);
            bool reversed = Param($"RC{channel}_REVERSED") == 1 && (Param("RC_OPTIONS") & 128) != 0;
            return pwm > 1800 != reversed ? "high" : "low";
        }

        private void AddOption(string name)
        {
            var value = Cell.Param(name);
            var rc = Regex.Match(name, @"^RC(\d+)_OPTION$");
            if (!rc.Success)
            {
                _options.AddRow(name, null, value);
                return;
            }

            int channel = int.Parse(rc.Groups[1].Value);
            if (value is ChoiceCell function)
            {
                function.Strong = true;
                function.FaintWhen = () => Equals(((ComboBox) function.Control).SelectedValue, 0);
            }

            var signal = Signal(() => channel, a => a + " " + PlaceOf(channel, a));
            signal.ToolTip = "A switch is low under 1200, high over 1800 and in the middle between them";
            _options.AddRow(new[]
            {
                new ValueCell(() => channel.ToString()) {Width = 28},
                new ValueCell(() => channel == ModeChannel ? "Mode switch" : "") {Dim = true, Live = true}
            }, signal, value);
        }

        // what comes and goes as the page is filled is laid out once, after
        private void HoldLayout()
        {
            foreach (var part in _parts)
                part.SuspendLayout();
        }

        private void ShowPresent()
        {
            foreach (var surface in new CellSurface[] {_switch, _modes, _simple})
                surface.LayOut();
            foreach (var part in _parts)
                part.ResumeLayout(true);
        }

        private void ShowLive()
        {
            int pwm = ModeChannel > 0 ? ReadChannel(ModeChannel) : 0;
            int position = pwm > Least && pwm < Most ? readSwitch(pwm) : -1;
            if (position != _position)
            {
                _position = position;
                _modes.Invalidate();
            }

            _switch.RefreshLive();
            _options.RefreshLive();
        }
    }
}
