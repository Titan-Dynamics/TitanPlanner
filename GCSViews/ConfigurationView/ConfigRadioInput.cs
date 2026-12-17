using log4net;
using MissionPlanner.ArduPilot;
using MissionPlanner.Controls;
using MissionPlanner.Controls.Logs;
using MissionPlanner.Utilities;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    /// <summary>
    /// Setup's Radio Calibration page: the calibration, a step at a time on a card, the two sticks beside it, and every
    /// channel in a table. ConfigRadioInput.Layout.cs has how it is laid out and what it says.
    /// </summary>
    public partial class ConfigRadioInput : MyUserControl, IActivate, IDeactivate
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        private const int Channels = 16;
        // what a channel that is received is between, in microseconds
        private const int LeastPulse = 800, MostPulse = 2200;
        // what went from one end to the other got past both of these: a copter doesn't arm with a stick that didn't
        private const int LowEnd = 1300, HighEnd = 1700;
        // less is only noise
        private const int LeastMove = 50;
        // how many times a second the channels are asked for: for the page, and while they are calibrated
        private const int ShowRate = 2, CalibrateRate = 10;
        // of the receivers the vehicle listens for (RC_PROTOCOLS)
        private const int AnyReceiver = 1 << 0, SpektrumReceiver = 1 << 5;

        /// <summary>Where the calibration is.</summary>
        private enum Step
        {
            None,

            /// <summary>Everything is moved to its limits.</summary>
            Move,

            /// <summary>The sticks are left where they rest.</summary>
            Rest,

            Save
        }

        private readonly float[] rcmax = new float[Channels];
        private readonly float[] rcmin = new float[Channels];
        private readonly float[] rctrim = new float[Channels];
        private readonly Timer _timer = new Timer {Interval = 100};
        private int chpitch = -1;
        private int chroll = -1;
        private int chthro = -1;
        private int chyaw = -1;
        private Step _step;
        private DateTime _stepAt;
        // the vehicle being calibrated, and the rates it goes back to
        private MAVState _vehicle;
        private (int Rc, int Attitude, int Position, int Status) _rates;
        // the channel being saved
        private int _saving;
        // how the last calibration ended, until there is another
        private (string Text, StatusTone Tone)? _result;

        public ConfigRadioInput()
        {
            BuildPage();

            // setup rc update
            _timer.Tick += timer_Tick;
            Disposed += (sender, e) => _timer.Dispose();
        }

        private static MAVLink.MAVLinkParamList Param => MainV2.comPort.MAV.param;

        public void Activate()
        {
            LoadChannelMapping();
            ReadChannels();
            _table.ReadParams();
            _elevons?.ReadParams();
            // unless it only listens for receivers of other kinds
            var kinds = Param["RC_PROTOCOLS"];
            _bind.Visible = kinds == null || ((int) kinds.Value & (AnyReceiver | SpektrumReceiver)) != 0;

            RequestRCDataStream(MainV2.comPort.MAV, ShowRate);
            ShowStep();
            _timer.Start();
        }

        public void Deactivate()
        {
            _timer.Stop();
            _result = null;
            // nothing is written before it is saved; what is being saved goes on, and how it went shows on coming back
            if (_step == Step.Move || _step == Step.Rest)
                EndCalibration();
        }

        private void LoadChannelMapping()
        {
            if (!MainV2.comPort.MAV.param.ContainsKey("RCMAP_ROLL"))
            {
                chroll = 1;
                chpitch = 2;
                chthro = 3;
                chyaw = 4;
            }
            else
            {
                try
                {
                    chroll = (int)(float)MainV2.comPort.MAV.param["RCMAP_ROLL"];
                    chpitch = (int)(float)MainV2.comPort.MAV.param["RCMAP_PITCH"];
                    chthro = (int)(float)MainV2.comPort.MAV.param["RCMAP_THROTTLE"];
                    chyaw = (int)(float)MainV2.comPort.MAV.param["RCMAP_YAW"];
                }
                catch (Exception)
                {
                    CustomMessageBox.Show(Strings.ErrorReceivingParams, Strings.ERROR);
                    this.Enabled = false;
                }
            }
        }

        private bool IsStick(int channel)
        {
            return channel == chroll || channel == chpitch || channel == chthro || channel == chyaw;
        }

        /// <summary>What each channel does, and the range the vehicle has for it.</summary>
        private void ReadChannels()
        {
            foreach (var channel in _channels)
            {
                double Setting(string name) => Param["RC" + channel.Number + "_" + name]?.Value ?? 0;
                channel.Function = FunctionOf(channel.Number);
                channel.Min = Setting("MIN");
                channel.Trim = Setting("TRIM");
                channel.Max = Setting("MAX");
            }
        }

        /// <summary>The stick a channel is, or what else it does; empty for nothing.</summary>
        private string FunctionOf(int channel)
        {
            if (channel == chroll)
                return MainV2.comPort.MAV.cs.firmware == Firmwares.ArduRover ? "Steering" : "Roll";
            if (channel == chpitch)
                return "Pitch";
            if (channel == chthro)
                return "Throttle";
            if (channel == chyaw)
                return "Yaw";

            var mode = Param["FLTMODE_CH"] ?? Param["MODE_CH"];
            if (mode != null && (int) mode.Value == channel)
                return "Flight mode";

            var name = new[] {"RC" + channel + "_OPTION", "CH" + channel + "_OPTION", "CH" + channel + "_OPT"}.FirstOrDefault(Param.ContainsKey);
            int option = name == null ? 0 : (int) Param[name].Value;
            if (option == 0)
                return "";
            var known = ParameterMetaDataRepository.GetParameterOptionsInt(name, MainV2.comPort.MAV.cs.firmware.ToString())
                .FirstOrDefault(a => a.Key == option).Value;
            return string.IsNullOrEmpty(known) ? "Function " + option : known;
        }

        private static void RequestRCDataStream(MAVState vehicle, int rate)
        {
            try
            {
                // force this screen to work
                vehicle.parent.requestDatastream(MAVLink.MAV_DATA_STREAM.RC_CHANNELS, rate, vehicle.sysid, vehicle.compid);
            }
            catch
            {
            }
        }

        private void timer_Tick(object sender, EventArgs e)
        {
            // update all linked controls - 10hz, and more while calibrating
            try
            {
                MainV2.comPort.MAV.cs.UpdateCurrentSettings(null);

                if (_step == Step.Move)
                    UpdateChannelMinMax();
                ShowLive();
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex.ToString());
            }
        }

        private static int GetChannelValue(int channel)
        {
            switch (channel)
            {
                case 1: return (int)MainV2.comPort.MAV.cs.ch1in;
                case 2: return (int)MainV2.comPort.MAV.cs.ch2in;
                case 3: return (int)MainV2.comPort.MAV.cs.ch3in;
                case 4: return (int)MainV2.comPort.MAV.cs.ch4in;
                case 5: return (int)MainV2.comPort.MAV.cs.ch5in;
                case 6: return (int)MainV2.comPort.MAV.cs.ch6in;
                case 7: return (int)MainV2.comPort.MAV.cs.ch7in;
                case 8: return (int)MainV2.comPort.MAV.cs.ch8in;
                case 9: return (int)MainV2.comPort.MAV.cs.ch9in;
                case 10: return (int)MainV2.comPort.MAV.cs.ch10in;
                case 11: return (int)MainV2.comPort.MAV.cs.ch11in;
                case 12: return (int)MainV2.comPort.MAV.cs.ch12in;
                case 13: return (int)MainV2.comPort.MAV.cs.ch13in;
                case 14: return (int)MainV2.comPort.MAV.cs.ch14in;
                case 15: return (int)MainV2.comPort.MAV.cs.ch15in;
                case 16: return (int)MainV2.comPort.MAV.cs.ch16in;
                default: return 1500;
            }
        }

        private static bool IsReceived(double value)
        {
            return value > LeastPulse && value < MostPulse;
        }

        /// <summary>Whether the transmitter is heard at all: its first channel is there.</summary>
        private static bool HasSignal => IsReceived(GetChannelValue(1));

        private void UpdateChannelMinMax()
        {
            // check for non 0 values
            if (!HasSignal)
                return;

            for (int i = 1; i <= Channels; i++)
            {
                float channelValue = GetChannelValue(i);
                // one that isn't received, or only wasn't for a moment
                if (!IsReceived(channelValue))
                    continue;
                rcmin[i - 1] = Math.Min(rcmin[i - 1], channelValue);
                rcmax[i - 1] = Math.Max(rcmax[i - 1], channelValue);
            }
        }

        private void CaptureTrimValues()
        {
            for (int i = 1; i <= Channels; i++)
            {
                rctrim[i - 1] = Constrain(GetChannelValue(i), i - 1);
            }
        }

        private float Constrain(float chin, int v)
        {
            return Math.Min(Math.Max(chin, rcmin[v]), rcmax[v]);
        }

        /// <summary>Whether a channel has gone from one end to the other since the calibration began.</summary>
        private bool WentAllTheWay(int channel)
        {
            return rcmin[channel - 1] < LowEnd && rcmax[channel - 1] > HighEnd;
        }

        // the one button goes through the steps
        private void BUT_Calibrateradio_Click(object sender, EventArgs e)
        {
            // a double click is one press, not two steps
            if ((DateTime.Now - _stepAt).TotalMilliseconds < SystemInformation.DoubleClickTime)
                return;

            switch (_step)
            {
                case Step.None:
                    StartCalibration();
                    break;
                case Step.Move:
                    if (IsReceived(rcmin[0]))
                        SetStep(Step.Rest);
                    else
                        EndCalibration("Nothing came on channel 1, so nothing was saved. " + WhatToCheck, StatusTone.Error);
                    break;
                case Step.Rest:
                    SaveCalibration();
                    break;
            }
        }

        private void SetStep(Step step)
        {
            _step = step;
            _stepAt = DateTime.Now;
            ShowStep();
        }

        private void StartCalibration()
        {
            // setup rc calib extents
            for (var a = 0; a < rcmin.Length; a++)
            {
                rcmin[a] = 3000;
                rcmax[a] = 0;
                rctrim[a] = 1500;
            }

            // the link is left to the channels for now
            _vehicle = MainV2.comPort.MAV;
            var cs = _vehicle.cs;
            _rates = (cs.raterc, cs.rateattitude, cs.rateposition, cs.ratestatus);
            cs.raterc = CalibrateRate;
            cs.rateattitude = 0;
            cs.rateposition = 0;
            cs.ratestatus = 0;
            RequestRCDataStream(_vehicle, CalibrateRate);

            // often enough that none of what comes is missed
            _timer.Interval = 25;
            SetStep(Step.Move);
        }

        private void EndCalibration(string result = null, StatusTone tone = StatusTone.Done)
        {
            var cs = _vehicle.cs;
            cs.raterc = _rates.Rc;
            cs.rateattitude = _rates.Attitude;
            cs.rateposition = _rates.Position;
            cs.ratestatus = _rates.Status;
            RequestRCDataStream(_vehicle, Math.Max(ShowRate, _rates.Rc));

            _result = result == null ? ((string, StatusTone)?) null : (result, tone);
            if (IsDisposed)
            {
                // the page was closed as it was saving
                if (tone == StatusTone.Error)
                    CustomMessageBox.Show(result, Strings.ERROR);
                return;
            }

            _timer.Interval = 100;
            ReadChannels();
            SetStep(Step.None);
        }

        private async void SaveCalibration()
        {
            CaptureTrimValues();

            var saved = new List<int>();
            var failed = new List<int>();
            for (var a = 0; a < rctrim.Length; a++)
            {
                // min < max and min/max != 0
                // trim < max && trim >= min && trim != 0 && min != max
                if (!(rcmin[a] < rcmax[a] && rcmin[a] != 0 && rcmax[a] != 0 &&
                      rctrim[a] <= rcmax[a] && rctrim[a] >= rcmin[a] && rctrim[a] != 0 &&
                      rcmax[a] - rcmin[a] >= LeastMove))
                    continue;

                _saving = a + 1;
                if (_step != Step.Save)
                    SetStep(Step.Save);
                try
                {
                    if (_vehicle.parent.BaseStream?.IsOpen != true)
                        throw new Exception("not connected");
                    // we want these to save no matter what, the same as they were or not
                    if (await Write("MIN", rcmin[a]) && await Write("MAX", rcmax[a]) && await Write("TRIM", rctrim[a]))
                        saved.Add(_saving);
                }
                catch (Exception ex)
                {
                    log.Error(ex);
                    failed.Add(_saving);
                }
            }

            EndCalibration(ReportOf(saved, failed, out var tone), tone);
        }

        // false for one the vehicle doesn't have
        private Task<bool> Write(string setting, float value)
        {
            var name = "RC" + _saving + "_" + setting;
            return Task.Run(() => _vehicle.parent.setParamAsync(_vehicle.sysid, _vehicle.compid, name, value, true));
        }

        private void BUT_Bindradiodsm2_Click(object sender, EventArgs e)
        {
            BindRadio(0);
        }

        private void BUT_BindradiodsmX_Click(object sender, EventArgs e)
        {
            BindRadio(1);
        }

        private void BUT_Bindradiodsm8_Click(object sender, EventArgs e)
        {
            BindRadio(2);
        }

        private async void BindRadio(int mode)
        {
            var port = MainV2.comPort;
            var sysid = port.sysidcurrent;
            var compid = (byte)port.compidcurrent;
            bool accepted = false;

            _bind.SetResult(null);
            _bind.Enabled = false;
            try
            {
                accepted = await Task.Run(() => port.doCommandAsync(sysid, compid, MAVLink.MAV_CMD.START_RX_PAIR, 0, mode, 0, 0, 0, 0, 0));
            }
            catch (Exception ex)
            {
                log.Error(ex);
            }

            if (IsDisposed)
                return;
            _bind.Enabled = true;
            if (accepted)
                _bind.SetResult(Strings.Put_the_transmitter_in_bind_mode__Receiver_is_waiting);
            else
                _bind.SetResult(Strings.Error_binding + ": the flight controller didn't take it.", StatusTone.Error);
        }
    }
}
