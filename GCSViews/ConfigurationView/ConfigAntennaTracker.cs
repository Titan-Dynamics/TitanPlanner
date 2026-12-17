using MissionPlanner.ArduPilot;
using MissionPlanner.Controls;
using MissionPlanner.Utilities;
using System;
using System.Collections;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    [KeyboardShortcutScope("Parameter pages", 3)]
    public partial class ConfigAntennaTracker : MyUserControl, IActivate, IDeactivate
    {
        // from http://stackoverflow.com/questions/2512781/winforms-big-paragraph-tooltip/2512895#2512895
        private const int maximumSingleLineTooltipLength = 50;
        private static Hashtable tooltips = new Hashtable();
        private readonly Hashtable changes = new Hashtable();
        internal bool startup = true;

        public ConfigAntennaTracker()
        {
            InitializeComponent();
            BuildPage();
        }

        public void Activate()
        {
            if (MainV2.comPort.BaseStream?.IsOpen != true)
            {
                Enabled = false;
                return;
            }
            if (MainV2.comPort.MAV.cs.firmware == Firmwares.ArduTracker)
            {
                Enabled = true;
            }
            else
            {
                Enabled = false;
                return;
            }

            startup = true;

            changes.Clear();

            mavlinkComboBox1.setup(
                ParameterMetaDataRepository.GetParameterOptionsInt("AHRS_ORIENTATION",
                    MainV2.comPort.MAV.cs.firmware.ToString()), "AHRS_ORIENTATION", MainV2.comPort.MAV.param);
            mavlinkComboBoxservo_yaw_type.setup(
                ParameterMetaDataRepository.GetParameterOptionsInt("SERVO_YAW_TYPE",
                    MainV2.comPort.MAV.cs.firmware.ToString()), "SERVO_YAW_TYPE", MainV2.comPort.MAV.param);
            mavlinkComboBoxservo_pitch_type.setup(
            ParameterMetaDataRepository.GetParameterOptionsInt("SERVO_PITCH_TYPE",
                MainV2.comPort.MAV.cs.firmware.ToString()), "SERVO_PITCH_TYPE", MainV2.comPort.MAV.param);

            mavlinkComboBoxalt_source.setup(
            ParameterMetaDataRepository.GetParameterOptionsInt("ALT_SOURCE",
                MainV2.comPort.MAV.cs.firmware.ToString()), "ALT_SOURCE", MainV2.comPort.MAV.param);


            // newer firmware has a servo's limits with the output it is on, and RC1_ and RC2_ are the radio's
            _yawOutput = OutputOf(TrackerYaw, 1);
            _pitchOutput = OutputOf(TrackerPitch, 2);
            string yaw = "SERVO" + _yawOutput, pitch = "SERVO" + _pitchOutput;

            // yaw
            mavlinkNumericUpDown1.setup(900, 2200, 1, 1, new[] {yaw + "_MIN", "RC1_MIN"}, MainV2.comPort.MAV.param);
            mavlinkNumericUpDown2.setup(900, 2200, 1, 1, new[] {yaw + "_MAX", "RC1_MAX"}, MainV2.comPort.MAV.param);
            mavlinkNumericUpDown3.setup(900, 2200, 1, 1, new[] {yaw + "_TRIM", "RC1_TRIM"}, MainV2.comPort.MAV.param);
            mavlinkCheckBox1.setup(new double[] {1, -1}, new double[] {0, 1}, new[] {yaw + "_REVERSED", "RC1_REV"}, MainV2.comPort.MAV.param);

            // pitch
            mavlinkNumericUpDown6.setup(900, 2200, 1, 1, new[] {pitch + "_MIN", "RC2_MIN"}, MainV2.comPort.MAV.param);
            mavlinkNumericUpDown5.setup(900, 2200, 1, 1, new[] {pitch + "_MAX", "RC2_MAX"}, MainV2.comPort.MAV.param);
            mavlinkNumericUpDown4.setup(900, 2200, 1, 1, new[] {pitch + "_TRIM", "RC2_TRIM"}, MainV2.comPort.MAV.param);
            mavlinkCheckBox2.setup(new double[] {1, -1}, new double[] {0, 1}, new[] {pitch + "_REVERSED", "RC2_REV"}, MainV2.comPort.MAV.param);

            // ranges
            mavlinkNumericUpDown7.setup(0, 360, 1, 1, "YAW_RANGE", MainV2.comPort.MAV.param);
            mavlinkNumericUpDown8.setup(-90, 90, 1, 1, "PITCH_MIN", MainV2.comPort.MAV.param);
            mavlinkNumericUpDown19.setup(-90, 90, 1, 1, "PITCH_MAX", MainV2.comPort.MAV.param);

            // yaw gain
            mavlinkNumericUpDown9.setup(0, 100, 1, .1f, "YAW2SRV_P", MainV2.comPort.MAV.param);
            mavlinkNumericUpDown10.setup(0, 100, 1, .1f, "YAW2SRV_I", MainV2.comPort.MAV.param);
            mavlinkNumericUpDown11.setup(0, 100, 1, .1f, "YAW2SRV_D", MainV2.comPort.MAV.param);
            mavlinkNumericUpDown12.setup(0, 100, 1, 1, "YAW2SRV_IMAX", MainV2.comPort.MAV.param);
            mavlinkNumericUpDown13.setup(0, 100, 1, .1f, "YAW_SLEW_TIME", MainV2.comPort.MAV.param);

            // pitch gain
            mavlinkNumericUpDown14.setup(0, 100, 1, .1f, "PITCH2SRV_P", MainV2.comPort.MAV.param);
            mavlinkNumericUpDown15.setup(0, 100, 1, .1f, "PITCH2SRV_I", MainV2.comPort.MAV.param);
            mavlinkNumericUpDown16.setup(0, 100, 1, .1f, "PITCH2SRV_D", MainV2.comPort.MAV.param);
            mavlinkNumericUpDown17.setup(0, 100, 1, 1, "PITCH2SRV_IMAX", MainV2.comPort.MAV.param);
            mavlinkNumericUpDown18.setup(0, 100, 1, .1f, "PITCH_SLEW_TIME", MainV2.comPort.MAV.param);

            foreach (var card in _cards)
                card.LayOut();

            timer1.Start();

            startup = false;
        }

        // what an output is set to for the tracker's servos (SERVO1_FUNCTION), and the output of each
        private const int TrackerYaw = 71, TrackerPitch = 72;
        private int _yawOutput = 1, _pitchOutput = 2;

        // the output that does something, or the one it has been on from the start
        private static int OutputOf(int function, int usual)
        {
            return Enumerable.Range(1, 32).Where(a => MainV2.comPort.MAV.param["SERVO" + a + "_FUNCTION"]?.Value == function)
                .DefaultIfEmpty(usual).First();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            // the shortcuts are the [KeyboardShortcut] methods below
            return KeyboardShortcuts.Handle(this, ref msg, keyData);
        }

        [KeyboardShortcut(Keys.Control | Keys.S, "Write the changed parameters")]
        private void ShortcutWrite()
        {
            BUT_writePIDS_Click(null, null);
        }

        private static string AddNewLinesForTooltip(string text)
        {
            if (text.Length < maximumSingleLineTooltipLength)
                return text;
            var lineLength = (int)Math.Sqrt(text.Length) * 2;
            var sb = new StringBuilder();
            var currentLinePosition = 0;
            for (var textIndex = 0; textIndex < text.Length; textIndex++)
            {
                // If we have reached the target line length and the next      
                // character is whitespace then begin a new line.   
                if (currentLinePosition >= lineLength &&
                    char.IsWhiteSpace(text[textIndex]))
                {
                    sb.Append(Environment.NewLine);
                    currentLinePosition = 0;
                }
                // If we have just started a new line, skip all the whitespace.    
                if (currentLinePosition == 0)
                    while (textIndex < text.Length && char.IsWhiteSpace(text[textIndex]))
                        textIndex++;
                // Append the next character.     
                if (textIndex < text.Length) sb.Append(text[textIndex]);
                currentLinePosition++;
            }
            return sb.ToString();
        }

        private void BUT_writePIDS_Click(object sender, EventArgs e)
        {
            var temp = (Hashtable)changes.Clone();

            foreach (string value in temp.Keys)
            {
                try
                {
                    if ((float)changes[value] > MainV2.comPort.MAV.param[value].Value * 2.0f)
                        if (
                            CustomMessageBox.Show(value + " has more than doubled the last input. Are you sure?",
                                "Large Value", MessageBoxButtons.YesNo) == (int)DialogResult.No)
                            return;

                    if (MainV2.comPort.BaseStream == null || !MainV2.comPort.BaseStream.IsOpen)
                    {
                        CustomMessageBox.Show("Your are not connected", Strings.ERROR);
                        return;
                    }

                    MainV2.comPort.setParam(value, (float)changes[value]);

                    try
                    {
                        // set control as well
                        var textControls = Controls.Find(value, true);
                        if (textControls.Length > 0)
                        {
                            textControls[0].BackColor = Color.FromArgb(0x43, 0x44, 0x45);
                        }
                    }
                    catch
                    {
                    }
                }
                catch
                {
                    CustomMessageBox.Show(string.Format(Strings.ErrorSetValueFailed, value), Strings.ERROR);
                }
            }
        }

        /// <summary>
        ///     Handles the Click event of the BUT_rerequestparams control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="System.EventArgs" /> instance containing the event data.</param>
        protected void BUT_rerequestparams_Click(object sender, EventArgs e)
        {
            if (!MainV2.comPort.BaseStream.IsOpen)
                return;

            ((Control)sender).Enabled = false;

            try
            {
                MainV2.comPort.getParamList();
            }
            catch (Exception ex)
            {
                CustomMessageBox.Show(Strings.ErrorReceivingParams + ex, Strings.ERROR);
            }


            ((Control)sender).Enabled = true;


            Activate();
        }

        private void BUT_refreshpart_Click(object sender, EventArgs e)
        {
            if (!MainV2.comPort.BaseStream.IsOpen)
                return;

            ((Control)sender).Enabled = false;


            updateparam(this);

            ((Control)sender).Enabled = true;


            Activate();
        }

        private void updateparam(Control parentctl)
        {
            foreach (Control ctl in parentctl.Controls)
            {
                if (typeof(NumericUpDown) == ctl.GetType() || typeof(ComboBox) == ctl.GetType())
                {
                    try
                    {
                        MainV2.comPort.GetParam(ctl.Name);
                    }
                    catch
                    {
                    }
                }

                if (ctl.Controls.Count > 0)
                {
                    updateparam(ctl);
                }
            }
        }

        private void BUT_test_yaw_Click(object sender, EventArgs e)
        {
            Test(1, TestPulse(myTrackBar1, mavlinkNumericUpDown1, mavlinkNumericUpDown2, mavlinkCheckBox1));
        }

        private void BUT_test_pitch_Click(object sender, EventArgs e)
        {
            Test(2, TestPulse(myTrackBar2, mavlinkNumericUpDown6, mavlinkNumericUpDown5, mavlinkCheckBox2));
        }

        // as far between the servo's ends as the slider is between its own, the other way round for a reversed one
        private double TestPulse(MyTrackBar slider, NumericUpDown least, NumericUpDown most, CheckBox reversed)
        {
            return reversed.Checked
                ? map(slider.Value, slider.Maximum, slider.Minimum, (double)least.Value, (double)most.Value)
                : map(slider.Value, slider.Minimum, slider.Maximum, (double)least.Value, (double)most.Value);
        }

        // a tracker takes 1 for yaw and 2 for pitch, whatever outputs they are on, and goes into its servo test mode
        private async void Test(int servo, double output)
        {
            try
            {
                if (!await MainV2.comPort.doCommandAsync(MainV2.comPort.sysidcurrent, (byte)MainV2.comPort.compidcurrent,
                        MAVLink.MAV_CMD.DO_SET_SERVO, servo, (float)output, 0, 0, 0, 0, 0))
                    CustomMessageBox.Show(Strings.CommandFailed, Strings.ERROR);
            }
            catch
            {
                CustomMessageBox.Show(Strings.ErrorNoResponse, Strings.ERROR);
            }
        }

        private double map(double x, double in_min, double in_max, double out_min, double out_max)
        {
            return (x - in_min) * (out_max - out_min) / (in_max - in_min) + out_min;
        }

        private void timer1_Tick(object sender, EventArgs e)
        {
            lbl_yawpwm.Text = Output(_yawOutput);
            lbl_pitchpwm.Text = Output(_pitchOutput);
            foreach (var card in _cards)
                card.RefreshLive();
        }

        private static string Output(int output)
        {
            return StatusValues.Read(MainV2.comPort.MAV.cs, "ch" + output + "out")?.ToString("0");
        }

        public void Deactivate()
        {
            timer1.Stop();
        }
    }
}