using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows.Forms;
using MissionPlanner.ArduPilot;
using MissionPlanner.Controls;
using MissionPlanner.Utilities;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    // the page as a card for each thing that can fail, read as a sentence: when, and what to do then. Its fields hold the
    // values, off the page, and what it has none for is a cell of the parameter.
    public partial class ConfigFailSafe
    {
        // the radio channels and outputs shown, and the range of their bars: a failsafe's throttle is under 1000
        private const int Channels = 8, LeastPulse = 800, MostPulse = 2200;

        private readonly MavlinkNumericUpDown mavlinkNumericUpDownlow_voltage = new MavlinkNumericUpDown();
        private readonly MavlinkNumericUpDown mavlinkNumericUpDownFS_BATT_MAH = new MavlinkNumericUpDown();
        private readonly MavlinkNumericUpDown mavlinkNumericUpDownBATT_LOW_TIMER = new MavlinkNumericUpDown();
        private readonly MavlinkNumericUpDown _criticalVoltage = new MavlinkNumericUpDown();
        private readonly MavlinkNumericUpDown _criticalCapacity = new MavlinkNumericUpDown();
        private readonly MavlinkNumericUpDown mavlinkNumericUpDownfs_thr_value = new MavlinkNumericUpDown();
        private readonly MavlinkComboBox mavlinkComboBoxfs_batt_enable = new MavlinkComboBox();
        private readonly MavlinkComboBox mavlinkComboBox_fs_thr_enable = new MavlinkComboBox();

        private readonly SettingsTable _live = new SettingsTable {RowHeight = Look.RowHeight};
        private SettingsCard[] _cards;
        private Dictionary<int, string> _functions = new Dictionary<int, string>();

        private static MAVLink.MAVLinkParamList Param => MainV2.comPort.MAV.param;

        private static string Firmware => MainV2.comPort.MAV.cs.firmware.ToString();

        private static bool Has(params string[] names)
        {
            return names.Any(Param.ContainsKey);
        }

        // the whole number of the first of them the vehicle has, rounded as it is kept as a float, or another without any
        private static int Whole(int without, params string[] names)
        {
            var name = names.FirstOrDefault(Param.ContainsKey);
            return name == null ? without : (int) Math.Round(Param[name].Value);
        }

        // a field's cell, there where the vehicle has its parameter, which names the field once it is set up
        private static Cell Field(Control field, string units = null)
        {
            var cell = Cell.Of(field);
            cell.VisibleWhen = () => Has(field.Name);
            cell.ToolTipWhen = () => Cell.Description(field.Name, Firmware);
            if (cell is NumberCell number)
                number.Units = units;
            return cell;
        }

        private void BuildPage()
        {
            var texts = new ComponentResourceManager(typeof(ConfigFailSafe));
            string Text(string name) => texts.GetString(name + ".Text");
            const string then = "What to do then", act = "Act when it is lost";
            bool rover = MainV2.comPort.MAV.cs.firmware == Firmwares.ArduRover;

            var battery = new SettingsCard(Text("groupBox4"),
                "First low, in time to come home, then critical, before it is empty. A limit of 0 is off.");
            battery.Add(Text("label4"), Field(mavlinkNumericUpDownlow_voltage, "V"));
            battery.Add(Text("label6"), Field(mavlinkNumericUpDownBATT_LOW_TIMER, "s")).Indented = true;
            battery.Add(Text("label5"), Field(mavlinkNumericUpDownFS_BATT_MAH, "mAh")).Indented = true;
            battery.Add(then, Field(mavlinkComboBoxfs_batt_enable)).Indented = true;
            battery.Add("When it falls further, under", Field(_criticalVoltage, "V"));
            battery.Add("or less than this is left", Field(_criticalCapacity, "mAh")).Indented = true;
            battery.Add(then, Cell.Param("BATT_FS_CRT_ACT")).Indented = true;
            battery.Add("There is no battery monitor. Set one up on Battery Monitor first.").VisibleWhen =
                () => !Has("BATT_LOW_VOLT", "FS_BATT_VOLTAGE", "LOW_VOLT");

            // a plane and a rover have whether to act on each, and one thing to do for both
            string[] both = {"FS_ACTION", "FS_LONG_ACTN"};
            Cell enable = Field(mavlinkComboBox_fs_thr_enable), action = Cell.Param(both), after = Cell.Param("FS_LONG_TIMEOUT");
            var radio = new SettingsCard(Text("groupBox2"),
                "Lost when the receiver says so, or when the throttle it sends falls under the one below.");
            if (Has(both))
                radio.Add(act, enable);
            radio.Add(Text("label3"), Field(mavlinkNumericUpDownfs_thr_value, "µs"))
                .WithHint("Lower than your throttle goes, and higher than the receiver sends with the radio off");
            if (Has("FS_LONG_ACTN"))
            {
                // the first comes at once, or after a time of its own
                radio.Add("for at least", Cell.Param("FS_SHORT_TIMEOUT")).Indented = true;
                radio.Add(Has("FS_SHORT_TIMEOUT") ? then : "What to do at once", Cell.Param("FS_SHORT_ACTN")).Indented = true;
                radio.Add("When it is still lost after", after);
            }

            radio.Add("for at least", Cell.Param("FS_TIMEOUT")).Indented = true;
            radio.Add(then, Has(both) ? action : enable).Indented = true;
            radio.Add(Text("mavlinkCheckBoxthr_fs_action"), Cell.ParamTick(1, 0, "THR_FS_ACTION"));
            radio.Add("This vehicle has no failsafe for the radio.").VisibleWhen = () => !Has("FS_THR_ENABLE", "THR_FAILSAFE");

            string[] heard = {"FS_GCS_ENABLE", "FS_GCS_ENABL"};
            var groundEnable = Cell.Param(heard);
            var asRadio = Cell.Value(() => Whole(0, heard) == 0 ? "Nothing"
                : (after.Visible ? "After " + after.Shows + " s, as for the radio: " : "As for the radio: ") + action.Shows);
            asRadio.VisibleWhen = () => Has(heard);
            var ground = new SettingsCard(Text("groupBox3"),
                "Lost when nothing is heard from this computer. It is for flying without a radio.");
            if (Has(both))
                ground.Add(act, groundEnable);
            ground.Add("When nothing is heard for", Cell.Param("FS_GCS_TIMEOUT"));
            ground.Add(then, Has(both) ? asRadio : groundEnable).Indented = Has("FS_GCS_TIMEOUT");
            ground.Add("This vehicle has no failsafe for the ground station.").VisibleWhen = () => !Has(heard);

            _live.AddColumn("#", 40, 0, TextFormatFlags.HorizontalCenter).AddColumn("Channel", 120)
                .AddColumn(Text("label1"), 180, 1).AddColumn("Output", 150).AddColumn(Text("label2"), 180, 1);
            foreach (int i in Enumerable.Range(1, Channels))
            {
                var radioIn = Cell.Bar(() => Pulse(i, "in"), LeastPulse, MostPulse);
                radioIn.Marks = () => i == ThrottleChannel ? new[] {(double) mavlinkNumericUpDownfs_thr_value.Value} : new double[0];
                _live.AddRow(new ValueCell(() => i.ToString()) {Dim = true, Middle = true}, new ValueCell(() => ChannelName(i)),
                    radioIn, new ValueCell(() => OutputName(i)), Cell.Bar(() => Pulse(i, "out"), LeastPulse, MostPulse));
            }

            var wiki = ActionCard.Button<SecondaryButton>(Text("LNK_wiki"), OpenWiki);
            wiki.Width = 72;
            _cards = new[] {battery, radio, ground};
            var page = new CardPage("Failsafe",
                "What the vehicle does on its own when the battery runs low, or it loses the radio or the ground station.", wiki);
            page.Add(new CardWarning
            {
                Text = "Take the props off" + (rover ? ", or the wheels off the ground," : "") +
                       " before you test a failsafe: the motors can start on their own."
            }, 16);
            page.Add(new CardGrid(400, battery, new CardGrid(600, radio, ground)));
            page.AddHeading("Radio and servos now");
            page.Add(new CardText("The mark on the throttle is where the radio counts as lost.", 9.5F, dim: true), 4);
            page.Add(_live);
            Controls.Add(page);
        }

        private static double Pulse(int channel, string way)
        {
            return StatusValues.Read(MainV2.comPort.MAV.cs, "ch" + channel + way) ?? 0;
        }

        private static int ThrottleChannel => Whole(3, "RCMAP_THROTTLE");

        private static string ChannelName(int channel)
        {
            bool rover = MainV2.comPort.MAV.cs.firmware == Firmwares.ArduRover;
            return channel == ThrottleChannel ? "Throttle"
                : channel == Whole(1, "RCMAP_ROLL") ? rover ? "Steering" : "Roll"
                : !rover && channel == Whole(2, "RCMAP_PITCH") ? "Pitch"
                : !rover && channel == Whole(4, "RCMAP_YAW") ? "Yaw"
                : channel == Whole(0, "FLTMODE_CH", "MODE_CH") ? "Flight mode" : "";
        }

        private string OutputName(int output)
        {
            int function = Whole(0, "SERVO" + output + "_FUNCTION");
            return function != 0 && _functions.TryGetValue(function, out var text) ? text : "";
        }

        // as the page opens: they can have changed elsewhere
        private void ReadPage()
        {
            _functions = ParameterMetaDataRepository.GetParameterOptionsInt("SERVO1_FUNCTION", Firmware)
                .GroupBy(a => a.Key).ToDictionary(a => a.Key, a => a.First().Value);
            foreach (var card in _cards)
                card.ReadParams();
            _live.LayOut();
        }
    }
}
