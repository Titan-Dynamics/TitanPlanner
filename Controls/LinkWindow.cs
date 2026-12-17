using System;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using MissionPlanner.Comms;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// A <see cref="CardWindow"/> for what sends or takes something on a link of its own: cells for its lists of ports, baud
    /// rates and how often, which hold what the code behind goes by, and its Connect button.
    /// </summary>
    public class LinkWindow : CardWindow
    {
        private static bool IsSerial(string port)
        {
            return !port.StartsWith("TCP") && !port.StartsWith("UDP") && port != "WS";
        }

        /// <summary>The serial ports, with one plugged in since, and the network's links by what they do.</summary>
        protected static Cell PortCell(ComboBox ports)
        {
            // at the end, so the others stay where they are
            ports.DropDown += (s, e) =>
                ports.Items.AddRange(SerialPort.GetPortNames().Where(a => !ports.Items.Contains(a)).Cast<object>().ToArray());
            var cell = (ChoiceCell) Cell.Of(ports);
            cell.Placeholder = "No serial port found";
            cell.TextOf = a =>
            {
                switch (a.ToString())
                {
                    case "TCP Host - 14551":
                        return "TCP server on port 14551";
                    case "TCP Client":
                    case "TCP":
                        return "TCP to a server";
                    case "UDP Host - 14551":
                        return "UDP on port 14551";
                    case "UDP":
                        return "UDP on a port of this computer";
                    case "UDP Client":
                    case "UDPCl":
                        return "UDP to an address";
                    case "WS":
                        return "WebSocket to a server";
                    default:
                        return a.ToString();
                }
            };
            return cell;
        }

        /// <summary>A port in the middle of a sentence.</summary>
        protected static string NameOf(string port)
        {
            return port.EndsWith("14551") ? port.Substring(0, 3) + " port 14551" : IsSerial(port) ? port
                : port == "WS" ? "a WebSocket" : port.Substring(0, 3);
        }

        /// <summary>The baud rates, for a serial port only.</summary>
        protected static Cell BaudCell(ComboBox rates, ComboBox ports)
        {
            var cell = Cell.Of(rates);
            cell.VisibleWhen = () => IsSerial(ports.Text);
            return cell;
        }

        /// <summary>How often, of items such as "0.5hz".</summary>
        protected static Cell RateCell(ComboBox rates)
        {
            var cell = (ChoiceCell) Cell.Of(rates);
            cell.TextOf = a =>
            {
                double hz = HzOf(a.ToString());
                return hz > 2 ? hz + " times a second" : hz == 2 ? "Twice a second" : hz == 1 ? "Once a second" : "Every " + 1 / hz + " seconds";
            };
            return cell;
        }

        protected static float HzOf(string rate)
        {
            return float.Parse(rate.Replace("hz", ""), CultureInfo.InvariantCulture);
        }

        /// <summary>Has a list on what was picked in it last, or on a first choice, and keeps what is picked.</summary>
        protected static void Remember(ComboBox list, string setting, string first = "")
        {
            int index = list.FindStringExact(Settings.Instance[setting] ?? first);
            if (index >= 0 || list.SelectedIndex < 0 && list.Items.Count > 0)
                list.SelectedIndex = Math.Max(0, index);
            list.SelectionChangeCommitted += (s, e) => Settings.Instance[setting] = list.SelectedItem?.ToString();
        }

        /// <summary>The button that connects, the window's main one, and stops it again, when it stands out less.</summary>
        protected static Cell ConnectCell(Button button)
        {
            var cell = (ButtonCell) Cell.Of(button, 110);
            void Show() => cell.Tone = button.Text == Strings.Stop ? ButtonTone.Quiet : ButtonTone.Main;
            button.TextChanged += (s, e) => Show();
            Show();
            return cell;
        }
    }
}
