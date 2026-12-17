using log4net;
using MissionPlanner.ArduPilot;
using MissionPlanner.ArduPilot.Mavlink;
using MissionPlanner.Controls;
using MissionPlanner.Utilities;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    public partial class ConfigSerial : MyUserControl, IActivate, IDeactivate
    {

        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        private bool _gotUARTNames = false;
        private bool _gotOptionRules = false;
        private int serialPorts = 0;
        private Dictionary<int, string> _uartNames = new Dictionary<int, string>();
        private Dictionary<int,SerialOptionRuleItem> _optionRules = new Dictionary<int, SerialOptionRuleItem>();
        //What was set here and the vehicle has yet to answer to
        private readonly Dictionary<string, double> _writing = new Dictionary<string, double>();

        public ConfigSerial()
        {
            BuildPage();
        }

        //This is a long function, but I did not extract methods that are used once only
        //because it is easier to follow the logic this way

        public void Activate()
        {
            //Get OptionRules if not already done
            if (!_gotOptionRules)
            {
                _optionRules.Clear();
                var filename = Path.Combine(Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location), "SerialOptionRules.json");
                //Check if the file exist
                if (File.Exists(filename))
                {
                    try
                    {
                        using (StreamReader r = new StreamReader(filename))
                        {
                            string json = r.ReadToEnd();
                            _optionRules = JsonConvert.DeserializeObject<Dictionary<int, SerialOptionRuleItem>>(json);
                        }
                    }
                    catch(Exception ex)
                    {
                        CustomMessageBox.Show("Error reading SerialOptionRules.json file: " + ex.Message);
                    }
                }
                var baudOptions = ParameterMetaDataRepository.GetParameterOptionsInt("SERIAL1_BAUD", MainV2.comPort.MAV.cs.firmware.ToString());
                //sanitize data, check for baudrates
                foreach (var item in _optionRules)
                {
                    int key = item.Key;
                    int baudrate = item.Value.baudrate;
                    if (baudrate > -1)
                    {
                        if (!baudOptions.Any(pair => pair.Key == baudrate))
                        {
                            _optionRules[key].baudrate = -1;
                        }
                    }
                }
                _gotOptionRules = true;
            }

            //Try to Get UART names from MAVftp, if not already done
            if (!_gotUARTNames)
            {
                _gotUARTNames = true;
                _ = ReadUartNames();
            }

            //find the largest numbered serialx_baud param
            serialPorts = 0;
            foreach (var param in MainV2.comPort.MAV.param.Keys)
            {
                if (param.StartsWith("SERIAL") && param.EndsWith("_BAUD"))
                {
                    int port;
                    Int32.TryParse(param.Substring(6, 1), out port); //if unable to parse, then port = 0
                    if (port > serialPorts)
                    {
                        serialPorts = port;
                    }
                }
            }

            //Populate the table
            _table.ClearRows();
            for (int i = 1; i <= serialPorts; i++)
            {
                string portName = "SERIAL" + i.ToString();

                //In the case if the serial port numbering is not squential, we need to check if the param exists and skip if not
                if (!MainV2.comPort.MAV.param.ContainsKey(portName + "_BAUD"))
                {
                    continue;
                }

                //Baud setting
                var baud = Choice(portName + "_BAUD", SpeedText);

                //Protocol setting
                string protParamName = portName + "_PROTOCOL";
                var protocol = Choice(protParamName, v => "Protocol " + v, v => doApplyRules(portName, v));

                //RTS/CTS setting, on the ports that have those pins
                var rtscts = Choice("BRD_SER" + i.ToString() + "_RTSCTS", v => v.ToString());

                AddRow(i, baud, protocol, rtscts, Options(portName + "_OPTIONS")).FaintWhen = () => ValueOf(protParamName) == -1;
            }

            CountMavlinkPorts();
            _table.LayOut();
        }

        //The setting on the vehicle, or what it is being set to
        private int ValueOf(string param_name)
        {
            return (int) (_writing.TryGetValue(param_name, out var val) ? val : MainV2.comPort.MAV.param[param_name]?.Value ?? 0);
        }

        //A speed that isn't one of the list's, as ArduPilot takes it: in thousands up to 2000, and as it is over that
        private static string SpeedText(int baud)
        {
            return (baud > 2000 ? baud : baud * 1000).ToString();
        }

        //Reads the UART names from the vehicle while the page is used, and puts them in its rows
        private async Task ReadUartNames()
        {
            var mavftp = new MAVFtp(MainV2.comPort, MainV2.comPort.MAV.sysid, MainV2.comPort.MAV.compid);
            var cancel = new CancellationTokenSource();
            Disposed += (s, e) => cancel.Cancel();
            try
            {
                using (var file = await Task.Run(() => mavftp.GetFile("@SYS/uarts.txt", cancel, false)))
                {
                    //none if the vehicle didn't answer: asked for again the next time the page opens
                    _gotUARTNames = file != null;
                    if (file == null || IsDisposed)
                        return;

                    //a line for each port, such as SERIAL1 UART2 TX*= ..., or SERIAL1 TX= ... on a simulated vehicle, which has no UARTs
                    foreach (var line in new StreamReader(file).ReadToEnd().Split('\n'))
                    {
                        var s = line.Split(new[] {' '}, StringSplitOptions.RemoveEmptyEntries);
                        if (s.Length >= 2 && s[0].StartsWith("SERIAL") && int.TryParse(s[0].Substring(6), out var n) && n > 0 &&
                            !s[1].StartsWith("TX"))
                            _uartNames[n] = s[1].Trim();
                    }
                }

                _table.RefreshLive();
            }
            catch (Exception ex)
            {
                //not every vehicle has them
                log.Info("UART names: " + ex.Message);
            }
        }

        //Apply baud rate and options rules based on protocol
        //Rule definition is in SerialOptionRules.json file
        private void doApplyRules(string portName, int v)
        {
            var changes = new List<string>();
            string comment = "";
            //Check if there is a rule for this protocol
            if (_optionRules.ContainsKey(v))
            {
                //Apply the rule, and say what it changed
                var rule = _optionRules[v];
                if (rule.baudrate > -1 && rule.baudrate != ValueOf(portName + "_BAUD"))
                {
                    setParam(portName + "_BAUD", rule.baudrate.ToString());
                    changes.Add("speed");
                }
                if (rule.options > -1 && rule.options != ValueOf(portName + "_OPTIONS"))
                {
                    //set the options
                    setParam(portName + "_OPTIONS", rule.options.ToString());
                    changes.Add("options");
                }
                comment = rule.comment;
            }
            ShowRule(portName, changes, comment);
            CountMavlinkPorts();
        }

        private void CountMavlinkPorts()
        {
            //Check if there are four or more port set to mavlink
            //In Ardupilot GCS_Mavlink.cpp  : #define MAVLINK_COMM_NUM_BUFFERS 5
            //But this includes the USB port, so we can only have 4 ports set to mavlink

            int mavlinkPorts = 0;
            for (int i = 1; i <= serialPorts; i++)
            {
                int val = ValueOf("SERIAL" + i.ToString() + "_PROTOCOL");
                //MAVLink1, MAVLink2 or MAVLink High Latency
                if (val == 1 || val == 2 || val == 43)
                {
                    mavlinkPorts++;
                }
            }
            _crowded.Text = mavlinkPorts < 4 ? "" :
                $"{mavlinkPorts + 1} ports are set to MAVLink, counting USB. Boards with 1 MB of flash can have 5 at most, and larger ones 8 from ArduPilot 4.6 on.";
        }

        /// <summary>
        /// Queue a write off the UI thread; the page shows it as set until the vehicle has answered (or not).
        /// </summary>
        public void setParam(string param_name, string param_value)
        {

            double val = 0;
            val = double.TryParse(param_value, out val) ? val : 0;

            if (MainV2.comPort.MAV.param.ContainsKey(param_name))
            {
                _writing[param_name] = val;
                ParamWriteQueue.Write(param_name, val, ok =>
                {
                    //it can have been set to another since
                    if (_writing.TryGetValue(param_name, out var last) && last == val)
                        _writing.Remove(param_name);
                    if (!IsDisposed)
                        ShowWritten(ok);
                });
            }
            else
            {
                Common.MessageShowAgain("Parameter not found", "Parameter " + param_name + " not found");
            }
        }

        public void Deactivate()
        {
            //This needs to be here even when empty
        }
    }

    //Class to hold the rules for baud rate and options
    //The SerialOptionRules.json file is deserialized into a dictionary of this class where the key is the protocol number
    public class SerialOptionRuleItem
    {
        [JsonPropertyAttribute("PresetBaudRate")]
        // if -1 , then baud rate is not changed
        public int baudrate;

        [JsonPropertyAttribute("PresetOptionsByte")]
        // if -1 , then options byte is not changed
        public int options;

        [JsonPropertyAttribute("Comment")]
        public string comment;
    }

}
