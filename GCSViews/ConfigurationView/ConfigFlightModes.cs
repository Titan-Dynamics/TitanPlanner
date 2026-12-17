using MissionPlanner.ArduPilot;
using MissionPlanner.Controls;
using MissionPlanner.Utilities;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows.Forms;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    public partial class ConfigFlightModes : MyUserControl, IActivate, IDeactivate
    {
        [Flags]
        public enum SimpleMode
        {
            None = 0,
            Simple1 = 1,
            Simple2 = 2,
            Simple3 = 4,
            Simple4 = 8,
            Simple5 = 16,
            Simple6 = 32
        }

        private readonly Timer _timer = new Timer();
        private bool _modeChannelInitializing;
        // set while Activate fills the controls from the params, so only user changes are written
        private bool _loading;

        // the parameters in the RC options: these unless the user has listed others
        private static readonly string[] UsualParams =
        {
            "RC5_OPTION",
            "RC6_OPTION",
            "RC7_OPTION",
            "RC8_OPTION",
            "RC9_OPTION",
            "RC10_OPTION",
            "RC11_OPTION",
            "RC12_OPTION"
        };

        public string[] UserParamOptions { get; set; } = UsualParams;

        public ConfigFlightModes()
        {
            try
            {
                InitializeComponent();

                BuildPage();

                _timer.Interval = 100;
                _timer.Tick += timer_Tick;

                CB_simple1.CheckedChanged += simple_CheckedChanged;
                CB_simple2.CheckedChanged += simple_CheckedChanged;
                CB_simple3.CheckedChanged += simple_CheckedChanged;
                CB_simple4.CheckedChanged += simple_CheckedChanged;
                CB_simple5.CheckedChanged += simple_CheckedChanged;
                CB_simple6.CheckedChanged += simple_CheckedChanged;
                chk_ss1.CheckedChanged += simple_CheckedChanged;
                chk_ss2.CheckedChanged += simple_CheckedChanged;
                chk_ss3.CheckedChanged += simple_CheckedChanged;
                chk_ss4.CheckedChanged += simple_CheckedChanged;
                chk_ss5.CheckedChanged += simple_CheckedChanged;
                chk_ss6.CheckedChanged += simple_CheckedChanged;

                // Load user-defined params from settings
                if (Settings.Instance.ContainsKey("FlightModeUserParams"))
                    UserParamOptions = Settings.Instance["FlightModeUserParams"].Split(',').Select(a => a.Trim()).ToArray();
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex.ToString());
            }
        }

        public void Activate()
        {
            HoldLayout();
            try
            {
                ReadModes();
                LoadUserParams();
            }
            finally
            {
                ShowPresent();
            }

            _timer.Start();
        }

        private void ReadModes()
        {
            _loading = true;

            if (MainV2.comPort.MAV.cs.firmware == Firmwares.ArduPlane ||
                MainV2.comPort.MAV.cs.firmware == Firmwares.Ateryx) // APM
            {
                CB_simple1.Visible = false;
                CB_simple2.Visible = false;
                CB_simple3.Visible = false;
                CB_simple4.Visible = false;
                CB_simple5.Visible = false;
                CB_simple6.Visible = false;

                chk_ss1.Visible = false;
                chk_ss2.Visible = false;
                chk_ss3.Visible = false;
                chk_ss4.Visible = false;
                chk_ss5.Visible = false;
                chk_ss6.Visible = false;

                linkLabel1_ss.Visible = false;

                try
                {
                    updateDropDown(CMB_fmode1, "FLTMODE1");
                    updateDropDown(CMB_fmode2, "FLTMODE2");
                    updateDropDown(CMB_fmode3, "FLTMODE3");
                    updateDropDown(CMB_fmode4, "FLTMODE4");
                    updateDropDown(CMB_fmode5, "FLTMODE5");
                    updateDropDown(CMB_fmode6, "FLTMODE6");

                    CMB_fmode1.SelectedValue = int.Parse(MainV2.comPort.MAV.param["FLTMODE1"].ToString());
                    CMB_fmode2.SelectedValue = int.Parse(MainV2.comPort.MAV.param["FLTMODE2"].ToString());
                    CMB_fmode3.SelectedValue = int.Parse(MainV2.comPort.MAV.param["FLTMODE3"].ToString());
                    CMB_fmode4.SelectedValue = int.Parse(MainV2.comPort.MAV.param["FLTMODE4"].ToString());
                    CMB_fmode5.SelectedValue = int.Parse(MainV2.comPort.MAV.param["FLTMODE5"].ToString());
                    CMB_fmode6.SelectedValue = int.Parse(MainV2.comPort.MAV.param["FLTMODE6"].ToString());
                }
                catch
                {
                }
            }
            else if (MainV2.comPort.MAV.cs.firmware == Firmwares.ArduRover) // APM
            {
                CB_simple1.Visible = false;
                CB_simple2.Visible = false;
                CB_simple3.Visible = false;
                CB_simple4.Visible = false;
                CB_simple5.Visible = false;
                CB_simple6.Visible = false;

                chk_ss1.Visible = false;
                chk_ss2.Visible = false;
                chk_ss3.Visible = false;
                chk_ss4.Visible = false;
                chk_ss5.Visible = false;
                chk_ss6.Visible = false;

                linkLabel1_ss.Visible = false;

                try
                {
                    updateDropDown(CMB_fmode1, "MODE1");
                    updateDropDown(CMB_fmode2, "MODE2");
                    updateDropDown(CMB_fmode3, "MODE3");
                    updateDropDown(CMB_fmode4, "MODE4");
                    updateDropDown(CMB_fmode5, "MODE5");
                    updateDropDown(CMB_fmode6, "MODE6");

                    CMB_fmode1.SelectedValue = int.Parse(MainV2.comPort.MAV.param["MODE1"].ToString());
                    CMB_fmode2.SelectedValue = int.Parse(MainV2.comPort.MAV.param["MODE2"].ToString());
                    CMB_fmode3.SelectedValue = int.Parse(MainV2.comPort.MAV.param["MODE3"].ToString());
                    CMB_fmode4.SelectedValue = int.Parse(MainV2.comPort.MAV.param["MODE4"].ToString());
                    CMB_fmode5.SelectedValue = int.Parse(MainV2.comPort.MAV.param["MODE5"].ToString());
                    CMB_fmode6.SelectedValue = int.Parse(MainV2.comPort.MAV.param["MODE6"].ToString());
                }
                catch
                {
                }
            }
            else if (MainV2.comPort.MAV.cs.firmware == Firmwares.ArduCopter2) // ac2
            {
                if (MainV2.DisplayConfiguration.standardFlightModesOnly)
                {
                    CB_simple1.Visible = false;
                    CB_simple2.Visible = false;
                    CB_simple3.Visible = false;
                    CB_simple4.Visible = false;
                    CB_simple5.Visible = false;
                    CB_simple6.Visible = false;

                    chk_ss1.Visible = false;
                    chk_ss2.Visible = false;
                    chk_ss3.Visible = false;
                    chk_ss4.Visible = false;
                    chk_ss5.Visible = false;
                    chk_ss6.Visible = false;

                    linkLabel1_ss.Visible = false;
                }
                try
                {
                    updateDropDown(CMB_fmode1, "FLTMODE1");
                    updateDropDown(CMB_fmode2, "FLTMODE2");
                    updateDropDown(CMB_fmode3, "FLTMODE3");
                    updateDropDown(CMB_fmode4, "FLTMODE4");
                    updateDropDown(CMB_fmode5, "FLTMODE5");
                    updateDropDown(CMB_fmode6, "FLTMODE6");

                    CMB_fmode1.SelectedValue = int.Parse(MainV2.comPort.MAV.param["FLTMODE1"].ToString());
                    CMB_fmode2.SelectedValue = int.Parse(MainV2.comPort.MAV.param["FLTMODE2"].ToString());
                    CMB_fmode3.SelectedValue = int.Parse(MainV2.comPort.MAV.param["FLTMODE3"].ToString());
                    CMB_fmode4.SelectedValue = int.Parse(MainV2.comPort.MAV.param["FLTMODE4"].ToString());
                    CMB_fmode5.SelectedValue = int.Parse(MainV2.comPort.MAV.param["FLTMODE5"].ToString());
                    CMB_fmode6.SelectedValue = int.Parse(MainV2.comPort.MAV.param["FLTMODE6"].ToString());
                    CMB_fmode6.Enabled = true;

                    if (MainV2.comPort.MAV.param.ContainsKey("SIMPLE"))
                    {
                        var simple = int.Parse(MainV2.comPort.MAV.param["SIMPLE"].ToString());

                        CB_simple1.Checked = ((simple >> 0 & 1) == 1);
                        CB_simple2.Checked = ((simple >> 1 & 1) == 1);
                        CB_simple3.Checked = ((simple >> 2 & 1) == 1);
                        CB_simple4.Checked = ((simple >> 3 & 1) == 1);
                        CB_simple5.Checked = ((simple >> 4 & 1) == 1);
                        CB_simple6.Checked = ((simple >> 5 & 1) == 1);
                    }

                    if (MainV2.comPort.MAV.param.ContainsKey("SUPER_SIMPLE"))
                    {
                        var simple = int.Parse(MainV2.comPort.MAV.param["SUPER_SIMPLE"].ToString());

                        chk_ss1.Checked = ((simple >> 0 & 1) == 1);
                        chk_ss2.Checked = ((simple >> 1 & 1) == 1);
                        chk_ss3.Checked = ((simple >> 2 & 1) == 1);
                        chk_ss4.Checked = ((simple >> 3 & 1) == 1);
                        chk_ss5.Checked = ((simple >> 4 & 1) == 1);
                        chk_ss6.Checked = ((simple >> 5 & 1) == 1);
                    }
                }
                catch
                {
                }
            }
            else if (MainV2.comPort.MAV.cs.firmware == Firmwares.PX4) // APM
            {
                CB_simple1.Visible = false;
                CB_simple2.Visible = false;
                CB_simple3.Visible = false;
                CB_simple4.Visible = false;
                CB_simple5.Visible = false;
                CB_simple6.Visible = false;

                chk_ss1.Visible = false;
                chk_ss2.Visible = false;
                chk_ss3.Visible = false;
                chk_ss4.Visible = false;
                chk_ss5.Visible = false;
                chk_ss6.Visible = false;

                linkLabel1_ss.Visible = false;

                try
                {
                    updateDropDown(CMB_fmode1, "COM_FLTMODE1");
                    CMB_fmode1.DataSource = ParameterMetaDataRepository.GetParameterOptionsInt("COM_FLTMODE1", "PX4");
                    updateDropDown(CMB_fmode2, "COM_FLTMODE2");
                    CMB_fmode2.DataSource = ParameterMetaDataRepository.GetParameterOptionsInt("COM_FLTMODE2", "PX4");
                    updateDropDown(CMB_fmode3, "COM_FLTMODE3");
                    CMB_fmode3.DataSource = ParameterMetaDataRepository.GetParameterOptionsInt("COM_FLTMODE3", "PX4");
                    updateDropDown(CMB_fmode4, "COM_FLTMODE4");
                    CMB_fmode4.DataSource = ParameterMetaDataRepository.GetParameterOptionsInt("COM_FLTMODE4", "PX4");
                    updateDropDown(CMB_fmode5, "COM_FLTMODE5");
                    CMB_fmode5.DataSource = ParameterMetaDataRepository.GetParameterOptionsInt("COM_FLTMODE5", "PX4");
                    updateDropDown(CMB_fmode6, "COM_FLTMODE6");
                    CMB_fmode6.DataSource = ParameterMetaDataRepository.GetParameterOptionsInt("COM_FLTMODE6", "PX4");

                    CMB_fmode1.SelectedValue = int.Parse(MainV2.comPort.MAV.param["COM_FLTMODE1"].ToString());
                    CMB_fmode2.SelectedValue = int.Parse(MainV2.comPort.MAV.param["COM_FLTMODE2"].ToString());
                    CMB_fmode3.SelectedValue = int.Parse(MainV2.comPort.MAV.param["COM_FLTMODE3"].ToString());
                    CMB_fmode4.SelectedValue = int.Parse(MainV2.comPort.MAV.param["COM_FLTMODE4"].ToString());
                    CMB_fmode5.SelectedValue = int.Parse(MainV2.comPort.MAV.param["COM_FLTMODE5"].ToString());
                    CMB_fmode6.SelectedValue = int.Parse(MainV2.comPort.MAV.param["COM_FLTMODE6"].ToString());
                }
                catch
                {
                }
            }

            _loading = false;

            SetupModeChannelSelector();
        }

        // what the vehicle didn't take goes back to what it has
        private void Written(bool ok)
        {
            if (!ok && !IsDisposed)
                ReadModes();
        }

        public void Deactivate()
        {
            _timer.Stop();
        }

        private void timer_Tick(object sender, EventArgs e)
        {
            try
            {
                MainV2.comPort.MAV.cs.UpdateCurrentSettings(null);
            }
            catch
            {
            }

            ShowLive();
        }

        // the parameter with the channel the mode switch is on, or null
        private static string ModeChannelParam =>
            new[] { "FLTMODE_CH", "MODE_CH" }.FirstOrDefault(MainV2.comPort.MAV.param.ContainsKey);

        private static int ModeChannel => ModeChannelParam == null ? 0 : (int)MainV2.comPort.MAV.param[ModeChannelParam].Value;

        private static int ReadChannel(int channel)
        {
            return (int)(StatusValues.Read(MainV2.comPort.MAV.cs, "ch" + channel + "in") ?? 0);
        }

        // from arducopter code
        private byte readSwitch(float inpwm)
        {
            var pulsewidth = (int)inpwm; // default for Arducopter

            if (pulsewidth > 1230 && pulsewidth <= 1360) return 1;
            if (pulsewidth > 1360 && pulsewidth <= 1490) return 2;
            if (pulsewidth > 1490 && pulsewidth <= 1620) return 3;
            if (pulsewidth > 1620 && pulsewidth <= 1749) return 4; // Software Manual
            if (pulsewidth >= 1750) return 5; // Hardware Manual
            return 0;
        }

        // The mode params by firmware: FLTMODEn, MODEn on Rover, COM_FLTMODEn on PX4
        private static string ModeParam(string number)
        {
            return new[] { "FLTMODE", "MODE", "COM_FLTMODE" }.Select(a => a + number)
                .FirstOrDefault(MainV2.comPort.MAV.param.ContainsKey);
        }

        // A dropdown writes its param as soon as the user picks a mode, like the RC Options rows.
        private void WriteFlightMode(ComboBox cmb)
        {
            if (_loading || cmb.SelectedValue == null)
                return;

            int value;
            if (!int.TryParse(cmb.SelectedValue.ToString(), out value))
                return;

            var param = ModeParam(cmb.Name.Substring(cmb.Name.Length - 1));
            if (param != null)
                ParamWriteQueue.Write(param, value, Written);
        }

        // SIMPLE and SUPER_SIMPLE (Copter) hold one bit per flight mode slot
        private void simple_CheckedChanged(object sender, EventArgs e)
        {
            if (_loading || MainV2.comPort.MAV.cs.firmware != Firmwares.ArduCopter2)
                return;

            if (Array.IndexOf(new[] { CB_simple1, CB_simple2, CB_simple3, CB_simple4, CB_simple5, CB_simple6 },
                    sender) >= 0)
                WriteSimpleMask("SIMPLE", CB_simple1, CB_simple2, CB_simple3, CB_simple4, CB_simple5, CB_simple6);
            else
                WriteSimpleMask("SUPER_SIMPLE", chk_ss1, chk_ss2, chk_ss3, chk_ss4, chk_ss5, chk_ss6);
        }

        private void WriteSimpleMask(string param, params CheckBox[] slots)
        {
            if (!MainV2.comPort.MAV.param.ContainsKey(param))
                return;

            var value = 0;
            for (var i = 0; i < slots.Length; i++)
            {
                if (slots[i].Checked)
                    value |= 1 << i;
            }

            ParamWriteQueue.Write(param, value, Written);
        }

        private void updateDropDown(ComboBox ctl, string param)
        {
            var firmware = MainV2.comPort.MAV.cs.firmware;
            var modes = ArduPilot.Common.getModesList(MainV2.comPort.MAV);
            // Initialising is only the mode a plane starts in
            if (firmware == Firmwares.ArduPlane)
                modes.RemoveAll(a => a.Key == 16);
            // it can be set to one that isn't listed, such as a quadplane's on a plane that isn't one
            var now = MainV2.comPort.MAV.param[param];
            if (now != null && modes.All(a => a.Key != (int)now.Value))
                modes.Add(new KeyValuePair<int, string>((int)now.Value,
                    ArduPilot.Common.getModesList(firmware).FirstOrDefault(a => a.Key == (int)now.Value).Value ?? "Mode " + now.Value));

            ctl.DataSource = modes;
            ctl.DisplayMember = "Value";
            ctl.ValueMember = "Key";
        }

        private void linkLabel1_ss_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
        {
            try
            {
                Process.Start(new ProcessStartInfo("https://ardupilot.org/copter/docs/simpleandsuper-simple-modes.html") { UseShellExecute = true });
            }
            catch
            {
                CustomMessageBox.Show(Strings.ERROR +
                                      " https://ardupilot.org/copter/docs/simpleandsuper-simple-modes.html");
            }
        }

        private void flightmode_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (MainV2.comPort.MAV.cs.firmware == Firmwares.ArduCopter2)
            {
                var sender2 = (Control)sender;
                var currentmode = sender2.Text.ToLower();

                if (currentmode.Contains("althold") || currentmode.Contains("auto") ||
                    currentmode.Contains("autotune") || currentmode.Contains("land") ||
                    currentmode.Contains("loiter") || currentmode.Contains("ofloiter") ||
                    currentmode.Contains("poshold") || currentmode.Contains("rtl") ||
                    currentmode.Contains("sport") || currentmode.Contains("stabilize") ||
                    currentmode.Contains("flowhold") || currentmode.Contains("zigzag"))
                {
                    //CMB_fmode1
                    //CB_simple1
                    //chk_ss1

                    var number = sender2.Name.Substring(sender2.Name.Length - 1);

                    findandenableordisable("CB_simple" + number, true);
                    findandenableordisable("chk_ss" + number, true);
                }
                else
                {
                    var number = sender2.Name.Substring(sender2.Name.Length - 1);

                    findandenableordisable("CB_simple" + number, false);
                    findandenableordisable("chk_ss" + number, false);
                }
            }

            WriteFlightMode((ComboBox)sender);
        }

        private void findandenableordisable(string ctl, bool enable)
        {
            var item = Simple.Concat(SuperSimple).FirstOrDefault(a => a.Name == ctl);

            if (item != null)
            {
                item.Enabled = enable;
            }
        }

        private void SetupModeChannelSelector()
        {
            _modeChannelInitializing = true;

            // after the data source is cleared, which clears them: the list showed its pairs as "[8, Channel 8]" once the page
            // had opened before
            CMB_modeChannel.DataSource = null;
            CMB_modeChannel.DisplayMember = "Value";
            CMB_modeChannel.ValueMember = "Key";

            var list = new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<int, string>>();
            list.Add(new System.Collections.Generic.KeyValuePair<int, string>(0, "Disabled"));
            for (var i = 1; i <= 16; i++)
            {
                list.Add(new System.Collections.Generic.KeyValuePair<int, string>(i, "Channel " + i));
            }

            CMB_modeChannel.DataSource = list;

            var current = ModeChannel;

            if (current < 0) current = 0;
            if (current > 16) current = 16;

            CMB_modeChannel.SelectedValue = current;

            _modeChannelInitializing = false;
        }

        private void CMB_modeChannel_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_modeChannelInitializing || ModeChannelParam == null)
                return;

            ParamWriteQueue.Write(ModeChannelParam, (int)CMB_modeChannel.SelectedValue, Written);
        }

        private void EditUserParams()
        {
            var opts = string.Join("\r\n", UserParamOptions);
            if (InputBox.Show("RC Options", "The parameters to list, one a line. Leave it empty for the usual ones.", ref opts, false, true) !=
                DialogResult.OK)
                return;

            var names = opts.Split(new[] { ',', '\n', '\r' }).Select(a => a.Trim().ToUpperInvariant()).Where(a => a.Length > 0)
                .Distinct().ToArray();
            UserParamOptions = names.Length > 0 ? names : UsualParams;
            Settings.Instance["FlightModeUserParams"] = string.Join(",", UserParamOptions);
            LoadUserParams();
        }

        private void LoadUserParams()
        {
            _options.ClearRows();
            foreach (var option in UserParamOptions)
            {
                if (MainV2.comPort.MAV.param.ContainsKey(option))
                    AddOption(option);
            }

            _options.LayOut();
        }
    }
}
