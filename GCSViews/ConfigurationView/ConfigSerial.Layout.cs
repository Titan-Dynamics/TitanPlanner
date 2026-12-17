using System;
using System.Collections.Generic;
using System.Linq;
using MissionPlanner.Controls;
using MissionPlanner.Utilities;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    // the page: a table of the ports, and under it what there is to know of them
    public partial class ConfigSerial
    {
        private readonly SettingsTable _table = new SettingsTable {EmptyText = "This vehicle has no serial ports to set up."};
        private readonly CardWarning _crowded = new CardWarning {Mild = true};
        private MyButton _rebootNow;
        private ActionCard _reboot;

        private void BuildPage()
        {
            Name = "ConfigSerial";
            _table.AddColumn("Port", 150).AddColumn("Speed", 90, 12).AddColumn("Protocol", 150, 32).AddColumn("RTS/CTS", 90, 10)
                .AddColumn("Options", 130, 46);

            _rebootNow = ActionCard.Button<MyButton>("Reboot", Reboot);
            _reboot = new ActionCard("Reboot to use the changes", "The flight controller only sets up its ports as it starts.", 0, _rebootNow)
                {Visible = false};

            var page = new CardPage("Serial Ports", "What is connected to each of the flight controller's ports, and how they talk to it.");
            page.Add(new CardFrame(_table, 0, ""), 20);
            page.Add(_crowded);
            page.Add(_reboot);
            Controls.Add(page);
        }

        private TableRow AddRow(int port, Cell baud, Cell protocol, Cell rtscts, Cell options)
        {
            var name = new[]
            {
                new ValueCell(() => "SERIAL " + port) {Strong = true, Width = 76},
                new ValueCell(() => _uartNames.TryGetValue(port, out var uart) ? uart : "")
                    {Dim = true, Live = true, ToolTip = "The flight controller's own name for the port, as its documentation has it"}
            };
            if (protocol is ChoiceCell main)
                main.Strong = true;
            if (rtscts is ChoiceCell flow)
                flow.FaintWhen = () => ValueOf("BRD_SER" + port + "_RTSCTS") == 0;
            return _table.AddRow(name, baud, protocol, rtscts, options);
        }

        /// <summary>One of a parameter's options, or null where the vehicle doesn't have it.</summary>
        /// <param name="unlisted">The text of a value that isn't one of them.</param>
        /// <param name="then">Done once another is picked.</param>
        private Cell Choice(string param_name, Func<int, string> unlisted, Action<int> then = null)
        {
            if (!MainV2.comPort.MAV.param.ContainsKey(param_name))
                return null;

            var firmware = MainV2.comPort.MAV.cs.firmware.ToString();
            var items = ParameterMetaDataRepository.GetParameterOptionsInt(param_name, firmware)
                .Select(a => new DropItem(a.Value, a.Key)).ToList();
            int now = ValueOf(param_name);
            if (items.All(a => (int) a.Value != now))
                items.Add(new DropItem(unlisted(now), now));
            return new ChoiceCell(() => items, () => ValueOf(param_name), a =>
            {
                if ((int) a == ValueOf(param_name))
                    return;
                setParam(param_name, a.ToString());
                then?.Invoke((int) a);
            }) {ToolTip = Cell.Description(param_name, firmware)};
        }

        private Cell Options(string param_name)
        {
            var firmware = MainV2.comPort.MAV.cs.firmware.ToString();
            var bits = ParameterMetaDataRepository.GetParameterBitMaskInt(param_name, firmware);
            return bits.Count == 0 || !MainV2.comPort.MAV.param.ContainsKey(param_name) ? null
                : new BitsCell(bits, () => ValueOf(param_name), a => setParam(param_name, a.ToString()))
                    {ToolTip = Cell.Description(param_name, firmware)};
        }

        // what came with the protocol picked, beside the reboot that uses it
        private void ShowRule(string portName, List<string> changes, string comment)
        {
            var text = changes.Count == 0 ? "" : $"{string.Join(" and ", changes)} changed to suit the protocol. ";
            text += comment;
            _reboot.SetResult(text.Length == 0 ? "" : portName.Insert(6, " ") + ": " + text);
        }

        private void ShowWritten(bool ok)
        {
            if (ok)
                _reboot.Visible = true;
            // not while some are still on their way to it
            _rebootNow.Enabled = _writing.Count == 0;
            // one it didn't take is as it was
            CountMavlinkPorts();
            _table.Invalidate();
        }

        private void Reboot()
        {
            if (MainV2.comPort.MAV.cs.armed)
            {
                CustomMessageBox.Show("Disarm the vehicle to reboot it.", "Serial Ports");
                return;
            }

            try
            {
                _reboot.Visible = !MainV2.comPort.doReboot(false, true);
                _reboot.SetResult("");
            }
            catch
            {
                CustomMessageBox.Show(Strings.CommandFailed, Strings.ERROR);
            }
        }
    }
}
