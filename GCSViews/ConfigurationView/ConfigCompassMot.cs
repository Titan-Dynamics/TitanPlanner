using log4net;
using MissionPlanner.Controls;
using MissionPlanner.Controls.Logs;
using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;
using ZedGraph;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    public partial class ConfigCompassMot : MyUserControl, IActivate, IDeactivate
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        // what the vehicle says as it ends
        private const string Succeeded = "Calibration successful", Failed = "Failed";

        private readonly LineItem current = new LineItem("Current");
        private readonly PointPairList currentlist = new PointPairList();
        private readonly LineItem interference = new LineItem("Interference");
        private readonly PointPairList interferencelist = new PointPairList();
        private bool incompassmot;

        // when it was started, and what came of it
        private DateTime _started = DateTime.MaxValue;
        private MAVLink.mavlink_compassmot_status_t? _status;

        public ConfigCompassMot()
        {
            BuildPage();
            setupgraph();
        }

        public void Activate()
        {
            sub = MainV2.comPort.SubscribeToPacketType(MAVLink.MAVLINK_MSG_ID.COMPASSMOT_STATUS, ProcessCompassMotMSG, MainV2.comPort.sysidcurrent, (byte)MainV2.comPort.compidcurrent);
            timer1.Start();
            ShowRunning();
        }

        public void Deactivate()
        {
            // make sure we are stopped
            try
            {
                if (MainV2.comPort.BaseStream.IsOpen)
                    MainV2.comPort.SendAck();

                MainV2.comPort.UnSubscribeToPacketType(sub);

            }
            catch
            {
            }

            incompassmot = false;
            timer1.Stop();
        }

        private async void StartCompassMot()
        {
            _started = DateTime.Now;
            _status = null;
            interferencelist.Clear();
            currentlist.Clear();
            incompassmot = true;
            ShowRunning();

            bool ok = false;
            try
            {
                var port = MainV2.comPort;
                var (sysid, compid) = (port.sysidcurrent, (byte) port.compidcurrent);
                // the vehicle answers as it starts, and goes on until it is told to finish
                ok = await Task.Run(() => port.doCommand(sysid, compid, MAVLink.MAV_CMD.PREFLIGHT_CALIBRATION, 0, 0, 0, 0, 0, 1, 0));
            }
            catch (Exception ex)
            {
                log.Error(ex);
            }

            if (ok || IsDisposed)
                return;
            incompassmot = false;
            ShowRunning("It didn't start: see what the vehicle says.");
        }

        private void FinishCompassMot()
        {
            MainV2.comPort.SendAck();
            incompassmot = false;
            ShowRunning();
        }

        private int sub;

        private bool ProcessCompassMotMSG(MAVLink.MAVLinkMessage arg)
        {
            if (arg.msgid == (uint)MAVLink.MAVLINK_MSG_ID.COMPASSMOT_STATUS)
            {
                var status = (MAVLink.mavlink_compassmot_status_t)arg.data;

                LogStyle.Post(this, () =>
                {
                    _status = status;
                    interferencelist.Add(status.throttle / 10.0, status.interference);
                    currentlist.Add(status.throttle / 10.0, status.current);

                    interferencelist.Sort();
                    currentlist.Sort();

                    interference.Points = interferencelist;
                    current.Points = currentlist;

                    zedGraphControl1.AxisChange();
                    zedGraphControl1.Invalidate();
                });
            }

            return true;
        }

        private void setupgraph()
        {
            var pane = zedGraphControl1.GraphPane;
            pane.Title.IsVisible = false;
            pane.XAxis.Title.Text = "Throttle, %";
            pane.YAxis.Title.Text = "Interference, %";
            pane.Y2Axis.Title.Text = "Current, A";
            pane.Y2Axis.IsVisible = true;

            current.IsY2Axis = true;
            current.YAxisIndex = 0;
            current.Symbol.IsVisible = false;
            interference.Symbol.IsVisible = false;
            current.Line.Width = interference.Line.Width = 2;

            pane.CurveList.Add(interference);
            pane.CurveList.Add(current);

            pane.XAxis.Scale.Min = 0;
            pane.XAxis.Scale.Max = 100;
            pane.XAxis.Scale.MinorStep = 5;
            pane.XAxis.Scale.MajorStep = 10;

            pane.YAxis.Scale.Min = 0;
            pane.YAxis.Scale.Max = 100;
            pane.YAxis.Scale.MinorStep = 5;
            pane.YAxis.Scale.MajorStep = 10;

            zedGraphControl1.AxisChange();
        }

        private void timer1_Tick(object sender, EventArgs e)
        {
            var messages = MainV2.comPort.MAV.cs.messages.ToArray().Where(a => a.time >= _started).Select(a => a.message).ToList();

            // it ends by itself too, as when the radio is lost
            if (incompassmot && messages.Any(a => a == Succeeded || a == Failed))
            {
                incompassmot = false;
                ShowRunning();
            }

            ShowMessages(messages);
            _now.RefreshLive();
        }
    }
}
