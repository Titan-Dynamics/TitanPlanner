using System;
using System.Threading;
using System.Windows.Forms;
using MissionPlanner.Comms;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls
{
    public partial class ConnectionOptions : LinkWindow
    {
        // Thread signal. 
        public static ManualResetEvent tcpClientConnected = new ManualResetEvent(false);

        public ConnectionOptions()
        {
            InitializeComponent();
            BuildWindow();

            CMB_serialport.Items.AddRange(SerialPort.GetPortNames());
            CMB_serialport.Items.Add("TCP");
            CMB_serialport.Items.Add("UDP");
            CMB_serialport.Items.Add("UDPCl");
            CMB_serialport.Items.Add("WS");
            Remember(CMB_serialport, "ConnectionOptions_port");
            Remember(CMB_baudrate, "ConnectionOptions_baud", "57600");

            MissionPlanner.Utilities.Tracking.AddPage(this.GetType().ToString(), this.Text);
        }

        private void BuildWindow()
        {
            var card = new SettingsCard(null, "Connects to one more vehicle on a link of its own, beside those already connected. The one you " +
                                              "control is picked beside the Connect button.");
            card.Add("Link", PortCell(CMB_serialport));
            card.Add("Baud rate", BaudCell(CMB_baudrate, CMB_serialport));
            Page.Add(card, 0);
            SetUp(440, ConnectCell(BUT_connect));
        }

        private void BUT_connect_Click(object sender, EventArgs e)
        {
            var mav = new MAVLinkInterface();
            Say("Connecting");

            try
            {
                // Connect, but don't try to get params yet, the serial reader thread doesn't try to
                // read from this port until we add it to Comports, and it cannot be added to Comports
                // until the BaseStream is open.
                MainV2.instance.doConnect(mav, CMB_serialport.Text, CMB_baudrate.Text, getparams:false);

                // it has said why
                if (!mav.BaseStream.IsOpen)
                {
                    Say("Not connected", true);
                    return;
                }

                MainV2.Comports.Add(mav);

                // It is now safe to fetch params
                mav.getParamList();

                // and the link's other vehicles, in the background
                VehicleParamLoader.Instance.PortReady(mav);

                MainV2._connectionControl.UpdateSysIDS();
                Say("Connected over " + NameOf(CMB_serialport.Text));
            }
            catch (Exception ex)
            {
                Say(ex.Message, true);
            }
        }
    }
}