using MissionPlanner.Utilities;
using System;
using System.Drawing;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    public partial class RelayOptions : UserControl
    {
        // start at 0 increment each instance
        static int relay = 0;

        public int thisrelay { get; set; }

        public RelayOptions()
        {
            InitializeComponent();

            thisrelay = relay;

            TXT_rcchannel.Text = "Relay " + (thisrelay+1).ToString();

            loadSettings();

            relay++;

            TXT_rcchannel.BackColor = Color.Gray;
        }

        void loadSettings()
        {
            string desc = Settings.Instance["Relay" + thisrelay + "_desc"];

            string highdesc = Settings.Instance["Relay" + thisrelay + "_highdesc"];
            string lowdesc = Settings.Instance["Relay" + thisrelay + "_lowdesc"];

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
        }

        private void BUT_Low_Click(object sender, EventArgs e)
        {
            try
            {
                if (MainV2.comPort.doCommand(MainV2.comPort.sysidcurrent, (byte)MainV2.comPort.compidcurrent, MAVLink.MAV_CMD.DO_SET_RELAY, thisrelay, 0, 0, 0,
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
                if (MainV2.comPort.doCommand(MainV2.comPort.sysidcurrent, (byte)MainV2.comPort.compidcurrent, MAVLink.MAV_CMD.DO_SET_RELAY, thisrelay, 1, 0, 0,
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
                if (MainV2.comPort.doCommand(MainV2.comPort.sysidcurrent, (byte)MainV2.comPort.compidcurrent, MAVLink.MAV_CMD.DO_SET_RELAY, thisrelay, 0, 0, 0,
                    0, 0, 0))
                {
                    TXT_rcchannel.BackColor = Color.Red;
                }

                Application.DoEvents();
                System.Threading.Thread.Sleep(200);

                if (MainV2.comPort.doCommand(MainV2.comPort.sysidcurrent, (byte)MainV2.comPort.compidcurrent, MAVLink.MAV_CMD.DO_SET_RELAY, thisrelay, 1, 0, 0,
                    0, 0, 0))
                {
                    TXT_rcchannel.BackColor = Color.Green;
                }

                Application.DoEvents();
                System.Threading.Thread.Sleep(200);

                if (MainV2.comPort.doCommand(MainV2.comPort.sysidcurrent, (byte)MainV2.comPort.compidcurrent, MAVLink.MAV_CMD.DO_SET_RELAY, thisrelay, 0, 0, 0,
                    0, 0, 0))
                {
                    TXT_rcchannel.BackColor = Color.Red;
                }
            }
            catch (Exception ex)
            {
                CustomMessageBox.Show(Strings.CommandFailed + ex.ToString(), Strings.ERROR);
            }
        }

        /// <summary>
        /// Its parts as the cells of a table's row: its name, and its buttons. The button for what it was last set to from here
        /// is lit.
        /// </summary>
        internal object[] Cells(Func<bool> enabled, int buttonWidth)
        {
            Cell Press(MyButton button, Color sent, string toolTip)
            {
                var cell = (ButtonCell) Cell.Of(button, buttonWidth, toolTip);
                cell.EnabledWhen = enabled;
                cell.On = () => TXT_rcchannel.BackColor == sent;
                return cell;
            }

            return new object[]
            {
                Cell.Of(TXT_rcchannel, 0, "The vehicle's relay " + (thisrelay + 1) + ". Right-click to rename it."),
                new[]
                {
                    Press(BUT_Low, Color.Red, "Right-click to rename it"), Press(BUT_High, Color.Green, "Right-click to rename it"),
                    Press(BUT_Repeat, Color.Empty, "Low, high, and low again")
                }
            };
        }

        /// <summary>Forgets what it was last set to: another vehicle's isn't known.</summary>
        internal void Forget()
        {
            TXT_rcchannel.BackColor = Color.Gray;
        }

        private void renameToolStripMenuItem_Click(object sender, EventArgs e)
        {
            Control sourcectl = ((ContextMenuStrip)renameToolStripMenuItem.Owner).SourceControl;

            string desc = sourcectl.Text;
            MissionPlanner.Controls.InputBox.Show("Description", "Enter new Description", ref desc);
            sourcectl.Text = desc;

            if (sourcectl == BUT_High)
            {
                Settings.Instance["Relay" + thisrelay + "_highdesc"] = desc;
            }
            else if (sourcectl == BUT_Low)
            {
                Settings.Instance["Relay" + thisrelay + "_lowdesc"] = desc;
            }
            else if (sourcectl == TXT_rcchannel)
            {
                Settings.Instance["Relay" + thisrelay + "_desc"] = desc;
            }
        }
    }
}