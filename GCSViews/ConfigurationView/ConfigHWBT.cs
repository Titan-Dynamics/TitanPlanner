using log4net;
using MissionPlanner.Comms;
using MissionPlanner.Controls;
using MissionPlanner.Controls.Logs;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    public partial class ConfigHWBT : MyUserControl, IActivate, IDeactivate
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        private static readonly Dictionary<int, int> baudmap = new Dictionary<int, int>
        {
            {57600, 7},
            {38400, 6},
            {9600, 4},
            {19200, 5},
            {115200, 8},
            {1200, 1},
            {2400, 2},
            {4800, 3}
        };

        private bool _busy;

        public ConfigHWBT()
        {
            InitializeComponent();
            BuildPage();
        }

        public void Activate()
        {
            _timer.Start();
            ShowPort();
        }

        public void Deactivate()
        {
            _timer.Stop();
        }

        private async void BUT_btsettings_Click(object sender, EventArgs e)
        {
            string[] commands =
            {
                "AT",
                "AT+VERSION",
                string.Format("AT+ROLE={0}\r\n", 0),
                string.Format("AT+NAME={0}\r\n", txt_name.Text),
                string.Format("AT+NAME{0}", txt_name.Text),
                string.Format("AT+BAUD={0}\r\n", cmb_baud.Text),
                string.Format("AT+BAUD{0}", baudmap[int.Parse(cmb_baud.Text)]),
                string.Format("AT+PSWD={0}\r\n", txt_pin.Text),
                string.Format("AT+PIN{0}", txt_pin.Text),
                "AT+RESET"
            };

            var port = _tried = Port;
            _busy = true;
            ShowPort();
            try
            {
                // it takes a while, and says how far it is
                var progress = new Progress<string>(a => Say(a, StatusTone.Info));
                if (await Task.Run(() => Configure(port, commands, progress)))
                    Say(Strings.ProgrammedOK, StatusTone.Done);
                else
                    Say("No module has answered. Check its wires, and that nothing is connected to it over Bluetooth.", StatusTone.Error);
            }
            catch (Exception ex)
            {
                log.Error(ex);
                Say(Strings.SelectComport + " " + ex.Message, StatusTone.Error);
            }

            _busy = false;
            if (!IsDisposed)
                ShowPort();
        }

        /// <summary>Looks for the module at each speed it can have, and sends it the commands at the one it answers at.</summary>
        private static bool Configure(string portName, string[] commands, IProgress<string> progress)
        {
            foreach (var baud in baudmap)
            {
                log.Info("Try baud " + baud);
                progress.Report($"Looking for it at {baud.Key} baud…");
                using (var port = new SerialPort(portName, baud.Key))
                {
                    port.Open();

                    port.Write("AT");

                    Thread.Sleep(1100);

                    port.Write("\r\n");

                    Thread.Sleep(200);

                    var isok = port.ReadExisting();

                    if (isok.Contains("OK"))
                    {
                        log.Info("Valid Answer");
                        progress.Report($"Found it at {baud.Key} baud. Saving…");

                        foreach (var cmd in commands)
                        {
                            log.Info("Sending " + cmd);
                            port.Write(cmd);
                            Thread.Sleep(1000);
                            log.Info("Resp " + port.ReadExisting());
                        }

                        return true;
                    }

                    log.Info("No Answer");
                    Thread.Sleep(1100);
                }
            }

            return false;
        }
    }
}
