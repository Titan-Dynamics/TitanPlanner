using MissionPlanner.ArduPilot;
using MissionPlanner.Controls;
using MissionPlanner.Utilities;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Windows.Forms;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    /// <summary>
    /// The Compass page for vehicles without COMPASS_PRIO1_ID, as older firmware is; the others have <see cref="ConfigHWCompass2"/>.
    /// </summary>
    public partial class ConfigHWCompass : MyUserControl, IActivate, IDeactivate
    {
        private const int THRESHOLD_OFS_RED = 600;
        private const int THRESHOLD_OFS_YELLOW = 400;
        private bool startup;

        private enum CompassNumber
        {
            Compass1 = 0,
            Compass2,
            Compass3
        };

        public ConfigHWCompass()
        {
            InitializeComponent();
            BuildPage();
        }

        public void Activate()
        {
            if (MainV2.comPort.BaseStream?.IsOpen != true || !MainV2.comPort.MAV.param.ContainsKey("COMPASS_OFS_X"))
            {
                ShowPresent(false);
                return;
            }

            startup = true;

            if (MainV2.comPort.MAV.cs.version > Version.Parse("3.2.1") &&
                MainV2.comPort.MAV.cs.firmware == Firmwares.ArduCopter2)
            {
                QuickAPM25.Visible = false;
                buttonAPMExternal.Visible = false;
                buttonQuickPixhawk.Visible = false;
                label1.Visible = false;
            }

            if (MainV2.comPort.MAV.cs.version >= Version.Parse("3.7.1") &&
                MainV2.comPort.MAV.cs.firmware == Firmwares.ArduPlane
                || Control.ModifierKeys == Keys.Control)
            {
                groupBoxonboardcalib.Visible = true;
                label4.Visible = true;
                groupBoxmpcalib.Visible = true;
            }
            else if ((MainV2.comPort.MAV.cs.capabilities & (uint)MAVLink.MAV_PROTOCOL_CAPABILITY.COMPASS_CALIBRATION) == 0)
            {
                groupBoxonboardcalib.Visible = false;
                label4.Visible = false;
                groupBoxmpcalib.Visible = true;
            }
            else
            {
                groupBoxonboardcalib.Visible = true;
                label4.Visible = false;
                groupBoxmpcalib.Visible = false;
            }

            // General Compass Settings

            CHK_compass_learn.setup(1, 0, "COMPASS_LEARN", MainV2.comPort.MAV.param);
            if (MainV2.comPort.MAV.param["COMPASS_DEC"] != null)
            {
                var dec = MainV2.comPort.MAV.param["COMPASS_DEC"].Value * MathHelper.rad2deg;

                // the sign is the whole's, so it is on the degrees, of which there can be none
                var min = Math.Abs(dec - (int)dec) * 60;

                TXT_declination_deg.Text = (dec < 0 ? "-" : "") + Math.Abs((int)dec).ToString("0");
                TXT_declination_min.Text = min.ToString("0");
            }

            if (MainV2.comPort.MAV.param["COMPASS_AUTODEC"] != null)
            {
                CHK_autodec.Checked = MainV2.comPort.MAV.param["COMPASS_AUTODEC"].ToString() == "1" ? true : false;
            }


            // Compass 1 settings
            CHK_compass1_use.setup(1, 0, "COMPASS_USE", MainV2.comPort.MAV.param);
            CHK_compass1_external.setup(1, 0, "COMPASS_EXTERNAL", MainV2.comPort.MAV.param);
            CMB_compass1_orient.setup(ParameterMetaDataRepository.GetParameterOptionsInt("COMPASS_ORIENT",
                    MainV2.comPort.MAV.cs.firmware.ToString()), "COMPASS_ORIENT", MainV2.comPort.MAV.param);

            ShowOffsets(LBL_compass1_offset, LBL_compass1_mot, "");

            if (!MainV2.DisplayConfiguration.displayCompassConfiguration)
            {
                CHK_compass1_use.Enabled = false;
                CHK_compass1_external.Enabled = false;
                CMB_compass1_orient.Enabled = false;
            }

            // Compass 2 settings
            if (MainV2.comPort.MAV.param.ContainsKey("COMPASS_EXTERN2"))
            {
                CHK_compass2_use.setup(1, 0, "COMPASS_USE2", MainV2.comPort.MAV.param);
                CHK_compass2_external.setup(1, 0, "COMPASS_EXTERN2", MainV2.comPort.MAV.param);
                CMB_compass2_orient.setup(ParameterMetaDataRepository.GetParameterOptionsInt("COMPASS_ORIENT2",
                    MainV2.comPort.MAV.cs.firmware.ToString()), "COMPASS_ORIENT2", MainV2.comPort.MAV.param);

                CMB_primary_compass.setup(typeof(CompassNumber), "COMPASS_PRIMARY", MainV2.comPort.MAV.param);

                ShowOffsets(LBL_compass2_offset, LBL_compass2_mot, "2");

                if (!MainV2.DisplayConfiguration.displayCompassConfiguration)
                {
                    CHK_compass2_use.Enabled = false;
                    CHK_compass2_external.Enabled = false;
                    CMB_compass2_orient.Enabled = false;
                }

            }
            else
            {
                groupBoxCompass2.Hide();
            }

            if (MainV2.comPort.MAV.param.ContainsKey("COMPASS_EXTERN3"))
            {
                CHK_compass3_external.setup(1, 0, "COMPASS_EXTERN3", MainV2.comPort.MAV.param);
                CHK_compass3_use.setup(1, 0, "COMPASS_USE3", MainV2.comPort.MAV.param);
                CMB_compass3_orient.setup(ParameterMetaDataRepository.GetParameterOptionsInt("COMPASS_ORIENT3",
                    MainV2.comPort.MAV.cs.firmware.ToString()), "COMPASS_ORIENT3", MainV2.comPort.MAV.param);

                ShowOffsets(LBL_compass3_offset, LBL_compass3_mot, "3");

                if (!MainV2.DisplayConfiguration.displayCompassConfiguration)
                {
                    CHK_compass3_use.Enabled = false;
                    CHK_compass3_external.Enabled = false;
                    CMB_compass3_orient.Enabled = false;
                }
            }
            else
            {
                groupBoxCompass3.Hide();
            }

            mavlinkComboBoxfitness.setup(ParameterMetaDataRepository.GetParameterOptionsInt("COMPASS_CAL_FIT",
                    MainV2.comPort.MAV.cs.firmware.ToString()), "COMPASS_CAL_FIT", MainV2.comPort.MAV.param);

            ShowRelevantFields();

            if (!MainV2.DisplayConfiguration.displayCompassConfiguration)
            {
                CHK_compass_learn.Enabled = false;
                CHK_autodec.Enabled = false;
                CMB_primary_compass.Enabled = false;
            }

            startup = false;
            ShowPresent(true);
            _calibration.Listen();
            timer1.Start();
        }

        // a compass's offsets, in color where they are high or it has none yet, and what is taken off for its motors
        private void ShowOffsets(Label offsets, Label motors, string number)
        {
            var param = MainV2.comPort.MAV.param;
            int[] Of(string what) => new[] { "_X", "_Y", "_Z" }.Select(a => (int)(param["COMPASS_" + what + number + a]?.Value ?? 0)).ToArray();

            var at = Of("OFS");
            int most = absmax(at[0], at[1], at[2]);
            offsets.Text = most == 0 ? "Not calibrated" : string.Join(", ", at);
            if (most > THRESHOLD_OFS_RED)
                offsets.ForeColor = Look.Error;
            else if (most > THRESHOLD_OFS_YELLOW || most == 0)
                offsets.ForeColor = Look.Warning;
            else
                offsets.ResetForeColor();

            var by = Of("MOT");
            motors.Text = by.All(a => a == 0) ? "None" : string.Join(", ", by);
        }

        // Find the maximum absolute value of three values. Used to detect abnormally high or
        // low compass offsets.
        private int absmax(int val1, int val2, int val3)
        {
            return Math.Max(Math.Max(Math.Abs(val1), Math.Abs(val2)), Math.Abs(val3));
        }

        public void Deactivate()
        {
            timer1.Stop();
            _calibration.StopListening();
            if (_calibration.NeedsReboot && MainV2.comPort.BaseStream?.IsOpen == true)
                _calibration.AskToReboot();
        }

        private void BUT_MagCalibration_Click(object sender, EventArgs e)
        {
            MagCalib.DoGUIMagCalib();
            Activate(); // Necessary to refresh offset values displayed on form
        }

        private void linkLabel1_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
        {
            try
            {
                //System.Diagnostics.Process.Start("http://www.ngdc.noaa.gov/geomagmodels/Declination.jsp");
                Process.Start(new ProcessStartInfo("http://www.magnetic-declination.com/") { UseShellExecute = true });
            }
            catch
            {
                CustomMessageBox.Show(
                    "Webpage open failed... do you have a virus?\nhttp://www.magnetic-declination.com/", "Mag");
            }
        }

        private void TXT_declination_Validating(object sender, CancelEventArgs e)
        {
            float ans = 0;
            e.Cancel = !float.TryParse(TXT_declination_deg.Text, out ans);
        }

        private void TXT_declination_Validated(object sender, EventArgs e)
        {
            if (startup)
                return;
            try
            {
                if (MainV2.comPort.MAV.param["COMPASS_DEC"] == null)
                {
                    CustomMessageBox.Show(Strings.ErrorFeatureNotEnabled, Strings.ERROR);
                }
                else
                {
                    var dec = 0.0f;
                    try
                    {
                        var deg = TXT_declination_deg.Text;

                        var min = TXT_declination_min.Text;

                        dec = Math.Abs(float.Parse(deg)) + Math.Abs(float.Parse(min)) / 60;
                        // the minutes go the way the degrees do
                        if (deg.Trim().StartsWith("-") || min.Trim().StartsWith("-"))
                            dec = -dec;
                    }
                    catch
                    {
                        CustomMessageBox.Show(Strings.InvalidNumberEntered, Strings.ERROR);
                        return;
                    }

                    ParamWriteQueue.Write("COMPASS_DEC", dec * MathHelper.deg2rad);
                }
            }
            catch
            {
                CustomMessageBox.Show(string.Format(Strings.ErrorSetValueFailed, "COMPASS_DEC"), Strings.ERROR);
            }
        }

        private void CHK_enablecompass_CheckedChanged(object sender, EventArgs e)
        {
            // I am commenting this out with caution. I don't see why
            // enabling/disabling the compass shoudl change whether or
            // not autodec is enabled, but am keeping code here and commented
            // just in case I'm missing something.
            //if (((CheckBox) sender).Checked)
            //{
            //    CHK_autodec.Enabled = true;
            //    TXT_declination_deg.Enabled = true;
            //    TXT_declination_min.Enabled = true;
            // }
            //else
            //{
            //    CHK_autodec.Enabled = false;
            //    TXT_declination_deg.Enabled = false;
            //    TXT_declination_min.Enabled = false;
            //}

            if (startup)
                return;
            try
            {
                if (MainV2.comPort.MAV.param["MAG_ENABLE"] == null)
                {
                    CustomMessageBox.Show(Strings.ErrorFeatureNotEnabled, Strings.ERROR);
                }
                else
                {
                    MainV2.comPort.setParam(MainV2.comPort.sysidcurrent, (byte)MainV2.comPort.compidcurrent, "MAG_ENABLE", ((CheckBox)sender).Checked ? 1 : 0);
                }
            }
            catch
            {
                CustomMessageBox.Show(string.Format(Strings.ErrorSetValueFailed, "MAG_ENABLE"), Strings.ERROR);
            }
        }

        private async void BUT_MagCalibrationLog_Click(object sender, EventArgs e)
        {
            var minthro = "30";
            if (DialogResult.Cancel ==
                InputBox.Show("Min Throttle", "Use only data above this throttle percent.", ref minthro))
                return;

            var ans = 0;
            int.TryParse(minthro, out ans);

            await MagCalib.ProcessLog(ans).ConfigureAwait(true);
        }

        private void CHK_autodec_CheckedChanged(object sender, EventArgs e)
        {
            if (((CheckBox)sender).Checked)
            {
                TXT_declination_deg.Enabled = false;

                TXT_declination_min.Enabled = false;
            }
            else
            {
                TXT_declination_deg.Enabled = true;
                TXT_declination_min.Enabled = true;
            }

            if (startup)
                return;
            try
            {
                if (MainV2.comPort.MAV.param["COMPASS_AUTODEC"] == null)
                {
                    CustomMessageBox.Show("Not Available on " + MainV2.comPort.MAV.cs.firmware);
                }
                else
                {
                    ParamWriteQueue.Write("COMPASS_AUTODEC", ((CheckBox)sender).Checked ? 1 : 0);
                }
            }
            catch
            {
                CustomMessageBox.Show("Set COMPASS_AUTODEC Failed");
            }
        }

        private void linkLabel1_LinkClicked_1(object sender, LinkLabelLinkClickedEventArgs e)
        {
            try
            {
                Process.Start(new ProcessStartInfo("https://www.youtube.com/watch?v=DmsueBS0J3E") { UseShellExecute = true });
            }
            catch
            {
                CustomMessageBox.Show(Strings.ERROR + " https://www.youtube.com/watch?v=DmsueBS0J3E");
            }
        }

        private void BUT_OBmagcalstart_Click(object sender, EventArgs e)
        {
            _calibration.Start();
        }

        private void BUT_OBmagcalaccept_Click(object sender, EventArgs e)
        {
            _calibration.Accept();
        }

        private void BUT_OBmagcalcancel_Click(object sender, EventArgs e)
        {
            _calibration.Cancel();
        }

        private void timer1_Tick(object sender, EventArgs e)
        {
            _calibration.Show();
        }

        private void buttonQuickPixhawk_Click(object sender, EventArgs e)
        {
            if (!MainV2.comPort.BaseStream.IsOpen)
            {
                CustomMessageBox.Show(Strings.ErrorNotConnected);
                MainV2.View.Reload();
                return;
            }

            bool newer = CustomMessageBox.Show("Is the firmware newer than Copter 3.01 or Plane 2.74?", "", MessageBoxButtons.YesNo) ==
                         (int)DialogResult.Yes;
            SetUp(("COMPASS_USE", 1), ("COMPASS_USE2", 1), ("COMPASS_USE3", 0), ("COMPASS_EXTERNAL", newer ? 1 : 0), ("COMPASS_EXTERN2", 0),
                ("COMPASS_EXTERN3", 0), ("COMPASS_PRIMARY", 0), ("COMPASS_LEARN", 1),
                ("COMPASS_ORIENT", (int)(newer ? Rotation.ROTATION_NONE : Rotation.ROTATION_ROLL_180)));
        }

        /// <summary>Writes those of these that the vehicle has, and shows them.</summary>
        private void SetUp(params (string Name, double Value)[] settings)
        {
            var known = settings.Where(a => MainV2.comPort.MAV.param.ContainsKey(a.Name)).ToList();
            int left = known.Count;
            foreach (var (name, value) in known)
            {
                ParamWriteQueue.Write(name, value, ok =>
                {
                    if (--left == 0 && !IsDisposed && timer1.Enabled)
                        Activate();
                });
            }
        }

        private void QuickAPM25_Click(object sender, EventArgs e)
        {
            if (!MainV2.comPort.BaseStream.IsOpen)
            {
                CustomMessageBox.Show(Strings.ErrorNotConnected);
                MainV2.View.Reload();
                return;
            }

            SetUp(("COMPASS_ORIENT", (int)Rotation.ROTATION_NONE), ("COMPASS_USE", 1), ("COMPASS_USE2", 0), ("COMPASS_USE3", 0),
                ("COMPASS_EXTERNAL", 0), ("COMPASS_EXTERN2", 0), ("COMPASS_EXTERN3", 0), ("COMPASS_PRIMARY", 0), ("COMPASS_LEARN", 1));
        }

        private void buttonAPMExternal_Click(object sender, EventArgs e)
        {
            if (!MainV2.comPort.BaseStream.IsOpen)
            {
                CustomMessageBox.Show(Strings.ErrorNotConnected);
                MainV2.View.Reload();
                return;
            }

            SetUp(("COMPASS_ORIENT", (int)Rotation.ROTATION_ROLL_180), ("COMPASS_EXTERNAL", 1), ("COMPASS_EXTERN2", 0), ("COMPASS_EXTERN3", 0),
                ("COMPASS_USE", 1), ("COMPASS_USE2", 0), ("COMPASS_USE3", 0), ("COMPASS_PRIMARY", 0), ("COMPASS_LEARN", 1));
        }

        private void CHK_compass(object sender, EventArgs e)
        {
            ShowRelevantFields();
        }

        private void ShowRelevantFields()
        {
            TXT_declination_deg.Enabled = !CHK_autodec.Checked;
            TXT_declination_min.Enabled = !CHK_autodec.Checked;

            CMB_compass1_orient.Visible = CHK_compass1_external.Checked;
            CMB_compass2_orient.Visible = CHK_compass2_external.Checked;
            CMB_compass3_orient.Visible = CHK_compass3_external.Checked;

            LBL_compass1_mot.Visible = CHK_compass1_use.Checked;
            LBL_compass1_offset.Visible = CHK_compass1_use.Checked;

            LBL_compass2_mot.Visible = CHK_compass2_use.Checked;
            LBL_compass2_offset.Visible = CHK_compass2_use.Checked;

            LBL_compass3_mot.Visible = CHK_compass3_use.Checked;
            LBL_compass3_offset.Visible = CHK_compass3_use.Checked;

            // Toggle primary compass controls as appropriate
            CMB_primary_compass.Visible = MainV2.comPort.MAV.param.ContainsKey("COMPASS_PRIMARY");
            LBL_primary_compass.Visible = MainV2.comPort.MAV.param.ContainsKey("COMPASS_PRIMARY");
        }

        private void but_largemagcal_Click(object sender, EventArgs e)
        {
            _calibration.CalibrateByHeading();
        }
    }
}