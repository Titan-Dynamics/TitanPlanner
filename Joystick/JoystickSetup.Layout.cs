using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using MissionPlanner.ArduPilot;
using MissionPlanner.Controls;
using MissionPlanner.Controls.Logs;
using MissionPlanner.Utilities;

namespace MissionPlanner.Joystick
{
    // the page: which joystick and which settings of it, the channels with the axis each takes beside what the joystick reads,
    // and its buttons under them. The designer's controls hold the joystick chosen and the options, off the page. The rest is
    // read from the configuration as it is drawn, so another one shows by itself.
    public partial class JoystickSetup
    {
        private const int Channels = 16;

        // as many as a configuration has, of which those that are set show, and a free one after them: at least this many
        private const int ButtonSlots = 128, LeastButtonRows = 8;

        private const int ButtonWidth = 76, DetectWidth = 104;

        // manual control sends only the first channels, each as one of these
        private static readonly string[] ManualSticks = {"Forward, pitch", "Sideways, roll", "Up, throttle", "Turn, yaw"};

        // where a hat is pushed, by eighths of a turn from up
        private static readonly string[] HatDirections = {"Up", "Up right", "Right", "Down right", "Down", "Down left", "Left", "Up left"};

        private readonly SettingsCard _head = new SettingsCard(), _inputs = new SettingsCard("What it reads");
        private readonly SettingsTable _channels = new SettingsTable {RowHeight = Look.RowHeight};
        private readonly SettingsTable _buttons = new SettingsTable
            {RowHeight = Look.RowHeight, EmptyText = "Its buttons show here once the joystick is found."};
        private SettingsRow _joystickRow, _configRow;
        private string _enableText;

        // what to choose a channel's axis from, as the joystick has them
        private DropItem[] _axisItems = new DropItem[0];

        // what each channel does on the vehicle, looked up now and then
        private readonly string[] _functions = new string[Channels];
        private int _functionsAt;

        // how many of the buttons' rows show
        private int _buttonRows;

        private void BuildPage()
        {
            CMB_joysticks.DropDownStyle = ComboBoxStyle.DropDownList;

            _enableText = BUT_enable.Text;
            var enable = ButtonOf(BUT_enable);
            enable.Tone = ButtonTone.Main;
            _joystickRow = _head.Add(label5, Cell.Of(CMB_joysticks, 320), enable);
            _joystickRow.Titled = true;

            var vehicle = Cell.Choice(VehicleItems, () => MainV2.joystick?.ConfigType ?? "", a => ChooseVehicle((string) a));
            vehicle.Width = 320 - (ButtonWidth + 8) * 2;
            vehicle.EnabledWhen = () => MainV2.joystick != null && !MainV2.joystick.enabled && JoystickBase.VehicleConfigType(MainV2.comPort) == null;
            vehicle.ToolTip = "The connected vehicle's type. With none connected, choose any to see and change its settings.\n" +
                              "While the joystick is enabled it stays on those it was enabled with.";
            var save = ButtonOf(BUT_save, "Keeps these as this joystick's for this type of vehicle");
            save.On = () => dirty;
            _configRow = _head.Add(label14, vehicle,
                ButtonOf(but_import, "Takes the settings of every joystick from a file that was exported"),
                ButtonOf(but_export, "Puts the settings of every joystick in one file, to keep or to use on another computer"), save);
            _head.Add("Sending", ElevonsCell(), ManualCell(), RateCell());

            _channels.AddColumn("Channel", 126, 5).AddColumn(label8.Text, 236, 60).AddColumn(label7.Text, 124, 35, kept: true)
                .AddColumn(label6.Text, 78, 0, TextFormatFlags.Right, kept: true)
                .AddColumn(label9.Text, 74, 0, TextFormatFlags.HorizontalCenter, kept: true);
            for (int i = 1; i <= Channels; i++)
                AddChannel(i);

            _buttons.AddColumn("Button", 206).AddColumn("What it does", 220, 40, kept: true).AddColumn("Set to", 260, 60, kept: true);
            for (int i = 0; i < ButtonSlots; i++)
                AddButton(i);

            for (int i = 0; i < Enum.GetValues(typeof(joystickaxis)).Length; i++)
                AddInput(i);
            _inputs.Add(() => buttonCount + " buttons").VisibleWhen = () => buttonCount > 0;
            _inputs.AddAcross(new LampsCell(() => Enumerable.Range(0, buttonCount).Select(IsDown).ToArray())).VisibleWhen = () => buttonCount > 0;

            _page = new CardPage("Joystick", "Fly with a joystick or gamepad");
            _page.Add(_head, 20);
            _page.Add(new CardGrid(430, _channels, _inputs) {Shares = new[] {72, 28}});
            _page.Add(_buttons);
            Controls.Clear();
            Controls.Add(_page);
        }

        private CardPage _page;

        // in a window of its own, which has the title
        private void HideTitle()
        {
            _page.ShowsTitle = false;
        }

        // wide enough for its text in any language
        private static ButtonCell ButtonOf(MyButton button, string toolTip = null)
        {
            return (ButtonCell) Cell.Of(button, Math.Max(ButtonWidth, Look.ButtonWidth(button.Text)), toolTip);
        }

        // for a plane whose autopilot passes the sticks on as they are
        private Cell ElevonsCell()
        {
            var cell = (TickCell) Cell.Of(CHK_elevons, toolTip: "For a flying wing whose autopilot doesn't mix its elevons: channels 1 and 2 are each\n" +
                                                                "sent as the two axes put together");
            cell.Text = CHK_elevons.Text;
            cell.VisibleWhen = () => CHK_elevons.Checked || !new[] {Firmwares.ArduCopter2, Firmwares.ArduRover}.Contains(FirmwareOfConfig());
            return cell;
        }

        private Cell ManualCell()
        {
            var cell = (TickCell) Cell.Of(chk_manualcontrol, toolTip: "Sends channels 1 to 4 as how far each stick is, which is how ArduSub is driven,\n" +
                                                                      "in place of the transmitter's channels");
            cell.Text = chk_manualcontrol.Text;
            return cell;
        }

        private Cell RateCell()
        {
            return Cell.Number(() => JoystickBase.RateHz, a =>
            {
                JoystickBase.RateHz = (int) a;
                timer1.Interval = RefreshInterval;
            }, JoystickBase.MinRateHz, JoystickBase.MaxRateHz, 5, 0, "Hz");
        }

        private static DropItem[] VehicleItems()
        {
            var device = MainV2.joystick?.ConfigDevice;
            return JoystickBase.ConfigTypes.Select(a => new DropItem(JoystickBase.ConfigTypeName(a), a)
            {
                Detail = JoystickBase.ConfigSaved(a, device) || JoystickBase.ConfigSaved(a, "") ? null : "None saved yet"
            }).ToArray();
        }

        #region Rows

        private void AddChannel(int channel)
        {
            bool Used() => ChannelOf(channel).axis != joystickaxis.None;
            bool Sent() => Used() && (!chk_manualcontrol.Checked || channel <= ManualSticks.Length);
            double Least() => chk_manualcontrol.Checked ? -1000 : 800;
            double Most() => chk_manualcontrol.Checked ? 1000 : 2200;
            bool Known() => Sent() && (reader != null || MainV2.joystick?.enabled == true) && outputs[channel - 1] >= Least();

            var axis = Cell.Choice(() => _axisItems, () => ChannelOf(channel).axis, a => Change(joy => joy.setAxis(channel, (joystickaxis) a)));
            axis.FaintWhen = () => !Used();
            // what there is to set of one that has an axis
            var output = new BarCell(() => Known() ? outputs[channel - 1] : Least(), Least, Most)
                {Live = true, VisibleWhen = Sent, Text = () => Known() ? outputs[channel - 1].ToString() : ""};
            var expo = Cell.Number(() => ChannelOf(channel).expo, a => Change(joy => joy.setExpo(channel, (int) a)), -100, 100, 5, 0, "%");
            expo.ToolTip = "Softens the channel around its middle. Below 0 it is the other way: quick there, and softer at the ends.";
            expo.VisibleWhen = Used;
            var reverse = Cell.Tick(() => ChannelOf(channel).reverse, a => Change(joy => joy.setReverse(channel, a)));
            reverse.VisibleWhen = Used;

            _channels.AddRow(
                new[]
                {
                    new ValueCell(() => channel.ToString()) {Width = 30},
                    new ValueCell(() => FunctionOf(channel)) {Dim = true, Live = true}
                },
                new Cell[] {axis, DetectCell(true, channel, () => DetectAxis(channel))}, output, expo, reverse);
        }

        private void AddButton(int slot)
        {
            bool Used() => ButtonOf(slot).buttonno >= 0;

            // none, or one of the joystick's (and the one it has, should the joystick have fewer)
            var number = Cell.Choice(
                () => Enumerable.Range(-1, Math.Max(buttonCount, ButtonOf(slot).buttonno + 1) + 1)
                    .Select(a => new DropItem(a < 0 ? "None" : a.ToString(), a)),
                () => ButtonOf(slot).buttonno, a => ChooseButton(slot, (int) a));
            number.FaintWhen = () => !Used();
            var function = Cell.Choice(() => ButtonFunctions.Items, () => ButtonOf(slot).function, a => Change(joy =>
            {
                var button = joy.getButton(slot);
                button.function = (buttonfunction) a;
                joy.setButton(slot, button);
            }));
            function.VisibleWhen = Used;
            var settings = Cell.Button("Settings", () => ShowButtonSettings(slot));
            settings.VisibleWhen = () => Used() && ButtonFunctions.HasSettings(ButtonOf(slot).function);

            var row = _buttons.AddRow(new Cell[] {number, DetectCell(false, slot, () => DetectButton(slot))}, function,
                new Cell[] {new ValueCell(() => ButtonFunctions.Describe(ButtonOf(slot))) {Dim = true, VisibleWhen = Used}, settings});
            row.VisibleWhen = () => slot < _buttonRows;
            // lit while it is pressed
            row.Mark = () => IsDown(ButtonOf(slot).buttonno) ? Look.Accent : (Color?) null;
        }

        private Cell DetectCell(bool forAxis, int row, Action detect)
        {
            return new ButtonCell(() => IsDetecting(forAxis, row) ? detection.Says : "Detect", detect)
            {
                Width = DetectWidth, On = () => IsDetecting(forAxis, row) && detection.Step != null, EnabledWhen = () => reader != null,
                ToolTip = forAxis
                    ? "Press it, then move the stick for this channel all the way, back and forth"
                    : "Press it, then the joystick's button for this"
            };
        }

        // an input of the joystick, by its place among them: a bar of where it is, or which way a hat is pushed
        private void AddInput(int place)
        {
            bool Has() => place < axes.Count;
            bool Hat() => Has() && IsHat(axes[place].Key);
            int Reading() => Has() && values.TryGetValue(axes[place].Key, out int value) ? value : 0;

            var bar = Cell.Bar(() => Math.Round(Reading() / 655.35), 0, 100, () => Math.Round(Reading() / 655.35) + "%");
            bar.VisibleWhen = () => !Hat();
            var hat = new ValueCell(() => Reading() < 0 ? "Centered" : HatDirections[(int) Math.Round(Reading() / 4500.0) % HatDirections.Length])
                {Live = true, Width = 100, VisibleWhen = Hat};
            _inputs.Add(() => Has() ? NameOf(axes[place].Key) : "", bar, hat).VisibleWhen = Has;
        }

        #endregion

        #region What it is called

        private static bool IsHat(joystickaxis axis)
        {
            return axis == joystickaxis.Hatud1 || axis == joystickaxis.Hatlr2;
        }

        // an axis as the joystick names it, and by its place in the settings too where another has the same name
        private string NameOf(joystickaxis axis)
        {
            var name = axes.FirstOrDefault(a => a.Key == axis).Value;
            if (string.IsNullOrEmpty(name))
                return axis.ToString();
            return axes.Count(a => a.Value == name) > 1 ? name + " (" + axis + ")" : name;
        }

        // the joystick's own first, and those it doesn't have last: settings can be for another
        private DropItem[] AxisItems()
        {
            DropItem Item(string name, joystickaxis axis, string detail = null) => new DropItem(name, axis) {Detail = detail};
            DropItem Heading(string text) => new DropItem(text) {Heading = true};

            var items = new List<DropItem> {Item("None", joystickaxis.None, "Left to the transmitter")};
            if (reader != null)
            {
                items.Add(Heading("This joystick's"));
                foreach (var axis in axes.Where(a => !IsHat(a.Key)))
                    items.Add(Item(NameOf(axis.Key), axis.Key));
                // pushed and held, it moves the channel a step at a time
                foreach (var hat in axes.Where(a => IsHat(a.Key)).Take(1))
                {
                    items.Add(Item(hat.Value + ", up/down", joystickaxis.Hatud1));
                    items.Add(Item(hat.Value + ", left/right", joystickaxis.Hatlr2));
                }
            }

            items.Add(Heading("Not moved by a stick"));
            items.Add(Item("Trim", joystickaxis.Pass, "The channel's trim, always"));
            items.Add(Item("Custom 1", joystickaxis.Custom1, "Set by a button"));
            items.Add(Item("Custom 2", joystickaxis.Custom2, "Set by a button"));
            items.Add(Item("Ignored", joystickaxis.UINT16_MAX, "65535 is sent"));

            var rest = Enum.GetValues(typeof(joystickaxis)).Cast<joystickaxis>().Where(a => items.All(b => !Equals(b.Value, a))).ToList();
            if (rest.Count > 0)
                items.Add(Heading(reader != null ? "Other joysticks'" : "Joysticks'"));
            items.AddRange(rest.Select(a => Item(a == joystickaxis.Hatud1 ? "Hat, up/down" : a == joystickaxis.Hatlr2 ? "Hat, left/right" : a.ToString(), a)));
            return items.ToArray();
        }

        // what a channel does: on the vehicle, or as manual control sends it
        private string FunctionOf(int channel)
        {
            if (chk_manualcontrol.Checked)
                return channel <= ManualSticks.Length ? ManualSticks[channel - 1] : "Not sent";
            return _functions[channel - 1] ?? "";
        }

        private void ReadFunctions()
        {
            _functionsAt = Environment.TickCount;
            for (int i = 0; i < Channels; i++)
                _functions[i] = RcFunction.Of(i + 1, FirmwareOfConfig());
        }

        // the vehicle's, or that of the settings shown while none is connected
        internal static Firmwares FirmwareOfConfig()
        {
            if (JoystickBase.VehicleConfigType(MainV2.comPort) == null && Enum.TryParse(MainV2.joystick?.ConfigType, out Firmwares firmware))
                return firmware;
            return MainV2.comPort.MAV.cs.firmware;
        }

        #endregion

        #region Showing it

        /// <summary>Another joystick, or none, or another configuration: all of the page again.</summary>
        private void ShowAll()
        {
            _axisItems = AxisItems();
            _inputs.About = reader != null ? "Move or press something to see which it is." : "Its axes and buttons, once it is found.";
            CountButtonRows();
            ReadFunctions();
            ShowState();
            foreach (var part in new CellSurface[] {_head, _inputs, _channels, _buttons})
                part.LayOut();
        }

        // those that are set show without the joystick too
        private void CountButtonRows()
        {
            int used = Enumerable.Range(0, ButtonSlots).Where(a => ButtonOf(a).buttonno >= 0).Select(a => a + 1).DefaultIfEmpty().Max();
            _buttonRows = Math.Max(used, Math.Min(buttonCount, Math.Max(LeastButtonRows, used + 1)));
        }

        /// <summary>What has changed by itself since it was last shown. For the timer.</summary>
        private void ShowLive()
        {
            if (unchecked(Environment.TickCount - _functionsAt) > 2000)
                ReadFunctions();
            ShowState();
            _inputs.RefreshLive();
            _channels.RefreshLive();
        }

        private void ShowDetection()
        {
            _channels.Invalidate();
            _buttons.Invalidate();
        }

        /// <summary>Whether it flies the vehicle, under its name, and whether its settings are saved.</summary>
        private void ShowState()
        {
            // an enabled one that is unplugged stops on its own
            bool enabled = MainV2.joystick != null && MainV2.joystick.enabled;
            var text = enabled ? "Disable" : _enableText;
            if (BUT_enable.Text != text)
            {
                BUT_enable.Text = text;
                _head.Invalidate();
            }

            (string Text, StatusTone Tone) state;
            if (enabled)
                state = ((MainV2.comPort.BaseStream?.IsOpen == true ? "Enabled: it flies the vehicle, " : "Enabled: it flies the vehicle once one is connected, ") +
                         JoystickBase.RateHz + " times a second", StatusTone.Done);
            else if (unlisted)
                state = ("The joysticks couldn't be listed. Is DirectX installed?", StatusTone.Error);
            else if (CMB_joysticks.Text.Length == 0)
                state = ("None found. Plug one in and it shows here.", StatusTone.Warning);
            else
                state = reader == null ? ("Not found. Plug it in and it shows here.", StatusTone.Warning) : ("Enable it to fly with it", StatusTone.Info);
            _joystickRow.Hint = state.Text;
            _joystickRow.Tone = state.Tone;

            _configRow.Hint = dirty ? "Changed, and not saved yet" : "Each joystick has its own for each type of vehicle";
            _configRow.Tone = dirty ? StatusTone.Warning : StatusTone.Info;
        }

        #endregion
    }
}
