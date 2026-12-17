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
    // the page as cards: what lets the parachute go, and when it does
    public partial class ConfigHWParachute
    {
        private const int Servo = 10;

        private PageParams _params;
        private SettingsCard _release, _when;
        private CardText _none;

        private static MAVLink.MAVLinkParamList Param => MainV2.comPort.MAV.param;

        private static bool IsOn()
        {
            return PageParams.Whole("CHUTE_ENABLED") > 0;
        }

        private static bool ByServo => PageParams.Whole("CHUTE_TYPE") == Servo;

        // the relay was the type itself before each of them had a function
        private static bool RelaysHaveFunctions => Param.ContainsKey("RELAY1_FUNCTION");

        private void BuildPage()
        {
            Name = "ConfigHWParachute";
            var texts = new ComponentResourceManager(typeof(ConfigHWParachute));
            string Text(string name) => texts.GetString(name + ".Text");
            _params = new PageParams(this, ShowOn);

            _release = new SettingsCard("Release");
            _release.Add(Text("mavlinkCheckBoxEnable"), _params.Add("CHUTE_ENABLED", Cell.ParamTick(1, 0, "CHUTE_ENABLED"), turns: true));
            _release.Add(Text("label2"), _params.Add("CHUTE_TYPE", Kind(), IsOn, true)).VisibleWhen = IsOn;
            Func<bool> servo = () => IsOn() && ByServo, relay = () => IsOn() && !ByServo && RelaysHaveFunctions;
            _release.Add(Text("label3"), Which("SERVO|RC", "Output", ServoFunction)).VisibleWhen = servo;
            _release.Add(Text("label4"), PageParams.In("µs", _params.Cells(IsOn, "CHUTE_SERVO_OFF"))).VisibleWhen = servo;
            _release.Add(Text("label5"), PageParams.In("µs", _params.Cells(IsOn, "CHUTE_SERVO_ON"))).VisibleWhen = servo;
            _release.Add("Relay", Which("RELAY", "Relay", RelayFunction)).VisibleWhen = relay;
            // of the relay picked
            _release.Add("Relay's pin", Functions("RELAY").Select(a =>
            {
                var pin = "RELAY" + NumberOf(a) + "_PIN";
                Func<bool> picked = () => relay() && PageParams.Whole(a) == RelayFunction;
                var cell = _params.Add(pin, Cell.ParamPin(pin), picked);
                cell.VisibleWhen = picked;
                return cell;
            }).ToArray());

            bool copter = MainV2.comPort.MAV.cs.firmware == Firmwares.ArduCopter2;
            _when = new SettingsCard("When it is released",
                "By a switch on the radio (Parachute Release, on Flight Modes), by Parachute Release on the Actions tab, or by the vehicle itself when it " +
                (copter ? "has lost control." : "falls too fast."));
            _when.Add(Text("label6"), _params.Cells(IsOn, "CHUTE_ALT_MIN")).WithHint("Above home. 0 for any height.");
            _when.Add("When it falls faster than", _params.Cells(IsOn, "CHUTE_CRT_SINK")).WithHint("0 for never.");
            _when.Add("Wait after the motors stop", _params.Cells(IsOn, "CHUTE_DELAY_MS"));
            _when.Add("Options", _params.Cells(IsOn, "CHUTE_OPTIONS"));

            _none = new CardText("This vehicle's firmware can't release a parachute.", 9.5F);

            var page = new CardPage(Text("label1"), "Stops the motors and lets a parachute go with a servo or a relay.");
            page.Add(_release, 20);
            page.Add(_when);
            page.Add(_none, 20);
            Controls.Add(page);
        }

        private Cell Kind()
        {
            const string name = "CHUTE_TYPE";
            if (RelaysHaveFunctions)
                return Cell.Param(name);

            var options = new List<KeyValuePair<int, string>>
            {
                new KeyValuePair<int, string>(0, "First Relay"), new KeyValuePair<int, string>(1, "Second Relay"),
                new KeyValuePair<int, string>(2, "Third Relay"), new KeyValuePair<int, string>(3, "Fourth Relay"),
                new KeyValuePair<int, string>(Servo, "Servo")
            };
            var kind = new MavlinkComboBox();
            var cell = Cell.Of(kind, toolTip: Cell.Description(name, MainV2.comPort.MAV.cs.firmware.ToString()));
            cell.Read = () => kind.setup(options, name, Param);
            return cell;
        }

        // the output or relay whose function is the parachute's. The list says what the others do, so none is taken by mistake.
        private Cell Which(string kind, string what, int function)
        {
            const string none = "";
            string Now() => Functions(kind).FirstOrDefault(a => PageParams.Whole(a) == function) ?? none;
            string Does(string name)
            {
                int now = PageParams.Whole(name);
                return now == function ? null : ParameterMetaDataRepository.GetParameterOptionsInt(name, MainV2.comPort.MAV.cs.firmware.ToString())
                    .Where(a => a.Key == now).Select(a => a.Value).FirstOrDefault() ?? now.ToString();
            }

            var items = new[] {new DropItem("None", none)};
            return new ChoiceCell(() => items.Concat(Functions(kind).Select(a => new DropItem(what + " " + NumberOf(a), a) {Detail = Does(a)})), Now, a =>
            {
                var name = (string) a;
                if (name == Now())
                    return;
                if (name == none)
                {
                    ensureDisabled(kind, function);
                    return;
                }

                // one at 0 is free, and a relay at 1 is one that commands switch
                if (PageParams.Whole(name) != 0 && (kind != "RELAY" || PageParams.Whole(name) != 1) && CustomMessageBox.Show(
                        $"{what} {NumberOf(name)} is set to {Does(name)}. Use it for the parachute instead?", "Parachute",
                        MessageBoxButtons.YesNo) != (int) DialogResult.Yes)
                    return;
                Assign(kind, name, function);
            })
            {
                Live = true, FaintWhen = () => Now() == none, ToolTip = "The one whose function (" + kind.Split('|')[0] + "n_FUNCTION) is Parachute"
            };
        }

        // what goes with what is on
        private void ShowOn()
        {
            bool has = Param.ContainsKey("CHUTE_ENABLED");
            _release.Visible = has;
            _none.Visible = !has;
            _when.Visible = IsOn();
        }
    }
}
