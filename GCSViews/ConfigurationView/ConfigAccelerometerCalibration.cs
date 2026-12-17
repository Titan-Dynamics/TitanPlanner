using log4net;
using MissionPlanner.Controls;
using MissionPlanner.Controls.Logs;
using System;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    public partial class ConfigAccelerometerCalibration : MyUserControl, IActivate, IDeactivate
    {
        private static readonly ILog Log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        // it asks for a position every second, after calibrating its gyros for up to half a minute; longer than that
        // without a word and it is gone
        private const int GoneSeconds = 40;

        // a position asked for again this soon after it was confirmed was on its way already
        private const double ConfirmSeconds = 1.5;

        bool _incalibrate = false;
        private MAVLink.ACCELCAL_VEHICLE_POS pos;
        private MAVLinkInterface _port;
        private int sub1;
        private int sub2;
        private int sub3;
        private readonly Timer _watch = new Timer {Interval = 1000};
        private DateTime _heard, _confirmed;
        private bool _keyboard;

        public ConfigAccelerometerCalibration()
        {
            InitializeComponent();
            BuildPage();
        }

        public void Activate()
        {
            foreach (var card in new[] {_full, _level, _simple})
                card.SetResult(null);
        }

        public void Deactivate()
        {
            MainV2.comPort.giveComport = false;
            // the vehicle stays where it got to, and goes on from there when it is started again
            if (_incalibrate)
                End(null);
        }

        private void BUT_calib_accell_Click(object sender, EventArgs e)
        {
            // which it loses while it is off
            _keyboard = BUT_calib_accell.Focused;
            if (_incalibrate)
            {
                try
                {
                    _port.sendPacket(new MAVLink.mavlink_command_long_t { param1 = (float)pos, command = (ushort)MAVLink.MAV_CMD.ACCELCAL_VEHICLE_POS },
                        _port.sysidcurrent, _port.compidcurrent);
                }
                catch
                {
                    CustomMessageBox.Show(Strings.CommandFailed, Strings.ERROR);
                    return;
                }

                // it takes its reading, and asks for the next
                _confirmed = DateTime.UtcNow;
                BUT_calib_accell.Enabled = false;
                if (Positions.ContainsKey(pos))
                    ShowPosition(pos, "Hold it still…");
                return;
            }

            try
            {
                Log.Info("Sending accel command (mavlink 1.0)");

                _port = MainV2.comPort;
                pos = 0;
                _heard = DateTime.UtcNow;
                sub1 = _port.SubscribeToPacketType(MAVLink.MAVLINK_MSG_ID.STATUSTEXT, receivedPacket, _port.sysidcurrent, (byte)_port.compidcurrent);
                sub2 = _port.SubscribeToPacketType(MAVLink.MAVLINK_MSG_ID.COMMAND_LONG, receivedPacket, _port.sysidcurrent, (byte)_port.compidcurrent);
                sub3 = _port.SubscribeToPacketType(MAVLink.MAVLINK_MSG_ID.COMMAND_ACK, receivedPacket, _port.sysidcurrent, (byte)_port.compidcurrent);
                _incalibrate = true;

                _full.SetResult(null);
                ShowRunning(_full);
                BUT_calib_accell.Text = Strings.Click_when_Done;
                ShowStep("Keep the vehicle still");
                _watch.Start();

                if (!_port.doCommand(_port.sysidcurrent, (byte)_port.compidcurrent, MAVLink.MAV_CMD.PREFLIGHT_CALIBRATION, 0, 0, 0, 0, 1, 0, 0))
                    End(Strings.CommandFailed, StatusTone.Error);
            }
            catch (Exception ex)
            {
                Log.Error("Exception on accelerometer calibration", ex);
                End(Strings.CommandFailed, StatusTone.Error);
            }
        }

        /// <summary>The calibration is over, or isn't followed any more.</summary>
        private void End(string how, StatusTone tone = StatusTone.Done)
        {
            _incalibrate = false;
            _watch.Stop();
            _port.UnSubscribeToPacketType(sub1);
            _port.UnSubscribeToPacketType(sub2);
            _port.UnSubscribeToPacketType(sub3);
            BUT_calib_accell.Text = _start;
            ShowStep(null);
            _full.SetResult(how, tone);
            ShowRunning(null);
        }

        // on the link's thread, which mustn't wait for the window's: that may be waiting for the link
        private bool receivedPacket(MAVLink.MAVLinkMessage arg)
        {
            if (arg.msgid == (uint)MAVLink.MAVLINK_MSG_ID.STATUSTEXT)
            {
                var message = Encoding.ASCII.GetString(arg.ToStructure<MAVLink.mavlink_statustext_t>().text).TrimEnd('\0');
                OnWindow(() => UpdateUserMessage(message));
            }

            if (arg.msgid == (uint)MAVLink.MAVLINK_MSG_ID.COMMAND_LONG)
            {
                var message = arg.ToStructure<MAVLink.mavlink_command_long_t>();
                if (message.command == (ushort)MAVLink.MAV_CMD.ACCELCAL_VEHICLE_POS)
                    OnWindow(() => AskedFor((MAVLink.ACCELCAL_VEHICLE_POS)message.param1));
            }

            if (arg.msgid == (uint)MAVLink.MAVLINK_MSG_ID.COMMAND_ACK)
            {
                var ack = arg.ToStructure<MAVLink.mavlink_command_ack_t>();
                if (ack.command == (ushort)MAVLink.MAV_CMD.PREFLIGHT_CALIBRATION &&
                    ack.result != (byte)MAVLink.MAV_RESULT.ACCEPTED && ack.result != (byte)MAVLink.MAV_RESULT.IN_PROGRESS)
                    OnWindow(() => End("The vehicle didn't start the calibration. It has to be disarmed, and kept still as it starts.", StatusTone.Error));
            }

            return true;
        }

        private void OnWindow(Action action)
        {
            LogStyle.Post(this, () =>
            {
                // not one that was on its way as it ended
                if (_incalibrate)
                    action();
            });
        }

        /// <summary>The vehicle asks for a position every second, until it is confirmed.</summary>
        private void AskedFor(MAVLink.ACCELCAL_VEHICLE_POS position)
        {
            _heard = DateTime.UtcNow;
            if (position == MAVLink.ACCELCAL_VEHICLE_POS.SUCCESS || position == MAVLink.ACCELCAL_VEHICLE_POS.FAILED)
            {
                // it goes on saying how the last calibration ended until this one is under way
                if (pos != 0)
                    EndWith(position == MAVLink.ACCELCAL_VEHICLE_POS.SUCCESS);
                return;
            }

            if (!Positions.ContainsKey(position) ||
                position == pos && (BUT_calib_accell.Enabled || (DateTime.UtcNow - _confirmed).TotalSeconds < ConfirmSeconds))
                return;

            pos = position;
            ShowPosition(pos, "Hold it still, then press \"" + BUT_calib_accell.Text + "\".");
            BUT_calib_accell.Enabled = true;
            // for Enter or Space to confirm this one too
            if (_keyboard)
                BUT_calib_accell.Focus();
        }

        private void EndWith(bool success)
        {
            if (success)
                End("Calibrated. Reboot the vehicle before arming.");
            else
                End("Calibration failed. Hold the vehicle still in each position.", StatusTone.Error);
        }

        /// <summary>What the vehicle says while it is calibrated.</summary>
        public void UpdateUserMessage(string message)
        {
            var said = message.ToLower();
            if (said.Contains("calibration successful") || said.Contains("calibration failed"))
                EndWith(said.Contains("successful"));
            else if (said.Contains("calibration cancelled"))
                End("Calibration canceled.", StatusTone.Error);
            // in its own words, where it doesn't ask for the positions by number
            else if (pos == 0 && (said.Contains("place vehicle") || said.Contains("calibration")))
            {
                ShowStep(message);
                BUT_calib_accell.Enabled = true;
            }
        }

        private void Watch()
        {
            if ((DateTime.UtcNow - _heard).TotalSeconds > GoneSeconds)
                End("No answer from the vehicle.", StatusTone.Error);
        }

        private void BUT_level_Click(object sender, EventArgs e)
        {
            Calibrate(_level, 2, "Level set.", "Failed. Disarm the vehicle and hold it still and level.");
        }

        private void BUT_simpleAccelCal_Click(object sender, EventArgs e)
        {
            Calibrate(_simple, 4, "Calibrated.", "Failed. Disarm the vehicle and hold it still and level.");
        }

        /// <summary>One of those done in one go, which take the vehicle a few seconds.</summary>
        private async void Calibrate(ActionCard card, float which, string done, string refused)
        {
            ShowRunning(card);
            card.SetResult("Keep the vehicle still…", StatusTone.Info);
            var (text, tone) = (done, StatusTone.Done);
            try
            {
                Log.Info("Sending accelerometer calibration command " + which);
                var port = MainV2.comPort;
                var (sysid, compid) = (port.sysidcurrent, (byte)port.compidcurrent);
                // answered when it is done, so not waited for on the window's thread
                if (!await Task.Run(() => port.doCommand(sysid, compid, MAVLink.MAV_CMD.PREFLIGHT_CALIBRATION, 0, 0, 0, 0, which, 0, 0)))
                    (text, tone) = (refused, StatusTone.Error);
            }
            catch (Exception ex)
            {
                Log.Error("Exception on accelerometer calibration", ex);
                (text, tone) = ("No answer from the vehicle.", StatusTone.Error);
            }

            if (IsDisposed)
                return;
            card.SetResult(text, tone);
            ShowRunning(null);
        }
    }
}