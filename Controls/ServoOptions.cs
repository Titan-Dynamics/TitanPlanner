using MissionPlanner.Utilities;
using System;
using System.Drawing;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    public partial class ServoOptions : UserControl
    {
        // start at 5 increment each instance
        static int servo = 5;

        public int thisservo { get; set; }

        public ServoOptions()
        {
            InitializeComponent();

            thisservo = servo;

            TXT_rcchannel.Text = "Servo " + thisservo;

            loadSettings();

            servo++;

            TXT_rcchannel.BackColor = Color.Gray;
        }

        void loadSettings()
        {
            string desc = Settings.Instance["Servo" + thisservo + "_desc"];
            string low = Settings.Instance["Servo" + thisservo + "_low"];
            string high = Settings.Instance["Servo" + thisservo + "_high"];

            string highdesc = Settings.Instance["Servo" + thisservo + "_highdesc"];
            string lowdesc = Settings.Instance["Servo" + thisservo + "_lowdesc"];
            string middesc = Settings.Instance["Servo" + thisservo + "_middesc"];

            if (!string.IsNullOrEmpty(low))
            {
                TXT_pwm_low.Text = low;
            }

            if (!string.IsNullOrEmpty(high))
            {
                TXT_pwm_high.Text = high;
            }

            if (!string.IsNullOrEmpty(desc))
            {
                TXT_rcchannel.Text = desc;
            }

            if (!string.IsNullOrEmpty(highdesc))
            {
                BUT_High.Text = highdesc;
            }

            if (!string.IsNullOrEmpty(lowdesc))
            {
                BUT_Low.Text = lowdesc;
            }

            if (!string.IsNullOrEmpty(middesc))
            {
                but_mid.Text = middesc;
            }
        }

        private void BUT_Low_Click(object sender, EventArgs e)
        {
            try
            {
                if (MainV2.comPort.doCommand(MainV2.comPort.sysidcurrent, (byte)MainV2.comPort.compidcurrent, MAVLink.MAV_CMD.DO_SET_SERVO, thisservo, int.Parse(TXT_pwm_low.Text), 0, 0,
                    0, 0, 0))
                {
                    TXT_rcchannel.BackColor = Color.Red;
                }
                else
                {
                    CustomMessageBox.Show(Strings.CommandFailed, Strings.ERROR);
                }
            }
            catch (Exception ex)
            {
                CustomMessageBox.Show(Strings.CommandFailed + ex.ToString(), Strings.ERROR);
            }
        }

        private void BUT_High_Click(object sender, EventArgs e)
        {
            try
            {
                if (MainV2.comPort.doCommand(MainV2.comPort.sysidcurrent, (byte)MainV2.comPort.compidcurrent, MAVLink.MAV_CMD.DO_SET_SERVO, thisservo, int.Parse(TXT_pwm_high.Text), 0, 0,
                    0, 0, 0))
                {
                    TXT_rcchannel.BackColor = Color.Green;
                }
                else
                {
                    CustomMessageBox.Show(Strings.CommandFailed, Strings.ERROR);
                }
            }
            catch (Exception ex)
            {
                CustomMessageBox.Show(Strings.CommandFailed + ex.ToString(), Strings.ERROR);
            }
        }

        private void BUT_Repeat_Click(object sender, EventArgs e)
        {
            try
            {
                if (MainV2.comPort.doCommand(MainV2.comPort.sysidcurrent, (byte)MainV2.comPort.compidcurrent, MAVLink.MAV_CMD.DO_SET_SERVO, thisservo, int.Parse(TXT_pwm_low.Text), 0, 0,
                    0, 0, 0))
                {
                    TXT_rcchannel.BackColor = Color.Red;
                }

                Application.DoEvents();
                System.Threading.Thread.Sleep(200);

                if (MainV2.comPort.doCommand(MainV2.comPort.sysidcurrent, (byte)MainV2.comPort.compidcurrent, MAVLink.MAV_CMD.DO_SET_SERVO, thisservo, int.Parse(TXT_pwm_high.Text), 0, 0,
                    0, 0, 0))
                {
                    TXT_rcchannel.BackColor = Color.Green;
                }

                Application.DoEvents();
                System.Threading.Thread.Sleep(200);

                if (MainV2.comPort.doCommand(MainV2.comPort.sysidcurrent, (byte)MainV2.comPort.compidcurrent, MAVLink.MAV_CMD.DO_SET_SERVO, thisservo, int.Parse(TXT_pwm_low.Text), 0, 0,
                    0, 0, 0))
                {
                    TXT_rcchannel.BackColor = Color.Red;
                }
            }
            catch (Exception ex)
            {
                CustomMessageBox.Show(Strings.CommandFailed + ex.ToString(), Strings.ERROR);
            }
            // MainV2.comPort.doCommand(MainV2.comPort.sysidcurrent, (byte)MainV2.comPort.compidcurrent, MAVLink.MAV_CMD.DO_SET_SERVO, int.Parse(TXT_rcchannel.Text), int.Parse(TXT_pwm_high.Text), 10, 1000, 0, 0, 0);
        }

        private void TXT_pwm_low_TextChanged(object sender, EventArgs e)
        {
            Settings.Instance["Servo" + thisservo + "_low"] = TXT_pwm_low.Text;
        }

        private void TXT_pwm_high_TextChanged(object sender, EventArgs e)
        {
            Settings.Instance["Servo" + thisservo + "_high"] = TXT_pwm_high.Text;
        }

        private void renameToolStripMenuItem_Click(object sender, EventArgs e)
        {
            Control sourcectl = ((ContextMenuStrip)renameToolStripMenuItem.Owner).SourceControl;

            string desc = sourcectl.Text;
            MissionPlanner.Controls.InputBox.Show("Description", "Enter new Description", ref desc);
            sourcectl.Text = desc;

            if (sourcectl == BUT_High)
            {
                Settings.Instance["Servo" + thisservo + "_highdesc"] = desc;
            }
            else if (sourcectl == BUT_Low)
            {
                Settings.Instance["Servo" + thisservo + "_lowdesc"] = desc;
            }
            else if (sourcectl == but_mid)
            {
                Settings.Instance["Servo" + thisservo + "_middesc"] = desc;
            }
            else if (sourcectl == TXT_rcchannel)
            {
                Settings.Instance["Servo" + thisservo + "_desc"] = desc;
            }
        }

        /// <summary>
        /// Its parts as the cells of a table's row: its name, the PWM for low and for high, and its buttons. The button for
        /// where the output is now is lit: as the vehicle reports it, or where it doesn't, as it was last set from here.
        /// </summary>
        internal object[] Cells(Func<bool> enabled, int buttonWidth)
        {
            int Pwm(TextBox box) => int.TryParse(box.Text, out int pwm) ? pwm : 0;

            Cell Number(TextBox box) => Cell.Number(() => Pwm(box), a => box.Text = ((int) a).ToString(), 0, 2500, 10);

            Cell Press(MyButton button, Color sent, Func<int> pwm)
            {
                var cell = (ButtonCell) Cell.Of(button, buttonWidth);
                cell.ToolTipWhen = () => "Sets it to " + pwm() + " µs. Right-click to rename it.";
                cell.EnabledWhen = enabled;
                cell.Live = true;
                cell.On = () =>
                {
                    double now = StatusValues.Read(MainV2.comPort.MAV.cs, "ch" + thisservo + "out") ?? 0;
                    return now > 0 ? now == pwm() : TXT_rcchannel.BackColor == sent;
                };
                return cell;
            }

            var toggle = Cell.Of(BUT_Repeat, buttonWidth, "Low, high, and low again");
            toggle.EnabledWhen = enabled;
            return new object[]
            {
                Cell.Of(TXT_rcchannel, 0, "The vehicle's output " + thisservo + ". Right-click to rename it."),
                Number(TXT_pwm_low), Number(TXT_pwm_high),
                new[]
                {
                    Press(BUT_Low, Color.Red, () => Pwm(TXT_pwm_low)),
                    Press(but_mid, Color.Orange, () => (Pwm(TXT_pwm_high) - Pwm(TXT_pwm_low)) / 2 + Pwm(TXT_pwm_low)),
                    Press(BUT_High, Color.Green, () => Pwm(TXT_pwm_high)), toggle
                }
            };
        }

        /// <summary>Forgets what it was last set to: another vehicle's isn't known.</summary>
        internal void Forget()
        {
            TXT_rcchannel.BackColor = Color.Gray;
        }

        private void But_mid_Click(object sender, EventArgs e)
        {
            try
            {
                if (MainV2.comPort.doCommand(MainV2.comPort.sysidcurrent, (byte)MainV2.comPort.compidcurrent, MAVLink.MAV_CMD.DO_SET_SERVO, thisservo, (int.Parse(TXT_pwm_high.Text) - int.Parse(TXT_pwm_low.Text)) / 2 + int.Parse(TXT_pwm_low.Text), 0, 0,
                    0, 0, 0))
                {
                    TXT_rcchannel.BackColor = Color.Orange;
                }
                else
                {
                    CustomMessageBox.Show(Strings.CommandFailed, Strings.ERROR);
                }
            }
            catch (Exception ex)
            {
                CustomMessageBox.Show(Strings.CommandFailed + ex.ToString(), Strings.ERROR);
            }
        }
    }
}