using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using MissionPlanner.Controls;
using MissionPlanner.Utilities;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
using MissionPlanner.GCSViews;

namespace MissionPlanner.Controls
{
    public partial class MavCommandSelection : CardWindow
    {
        public MavCommandSelection()
        {
            InitializeComponent();
            BuildWindow();
            loadFromSettings();
        }

        private void BuildWindow()
        {
            var delete = new DataGridViewTextBoxColumn {Width = 36, ReadOnly = true, AutoSizeMode = DataGridViewAutoSizeColumnMode.None};
            myDataGridView1.Columns.Add(delete);
            myDataGridView1.RowHeadersVisible = false;
            myDataGridView1.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            foreach (var column in new[] {param1, param2, param3, param4, param5, param6, param7})
                column.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            var look = TableLook.Of(myDataGridView1);
            look.EmptyText = () => "None added yet";
            look.Column(delete).Icon = CellIcon.Delete;
            myDataGridView1.CellClick += (s, e) =>
            {
                if (e.RowIndex >= 0 && e.ColumnIndex == delete.Index)
                    myDataGridView1.Rows.RemoveAt(e.RowIndex);
            };

            Page.Add(new CardText(label1.Text, 9.5F, dim: true), 0);
            Page.Add(new ControlRow(myDataGridView1, 300), 10);
            Page.FillsDown = true;
            var save = (ButtonCell) Cell.Of(btn_Save, 110);
            save.Tone = ButtonTone.Main;
            SetUp(940, Cell.Of(btn_AddLine), save);
        }

        //All commands that added (not including ID)
        public Dictionary<string, string[]> commands = new Dictionary<string, string[]>();
        //ID of addedd commands that are not in MAV_CMD enum
        public Dictionary<string, ushort> extraCommands = new Dictionary<string, ushort>();


        private void loadFromSettings()
        {

            commands.Clear();
            extraCommands.Clear();
            // none added yet
            if (Settings.Instance["PlannerExtraCommand"] == null)
                return;

            try
            {
                commands = JsonConvert.DeserializeObject<Dictionary<string, string[]>>(Settings.Instance["PlannerExtraCommand"]);
                extraCommands = JsonConvert.DeserializeObject<Dictionary<string, ushort>>(Settings.Instance["PlannerExtraCommandIDs"]);
            }
            catch { }

            foreach (var cmd in commands)
            {
                //Is it a cmd already in the Mavlink Library ?
                if (Enum.IsDefined(typeof(MAVLink.MAV_CMD), cmd.Key))
                {
                    //Yes no need to look up extraCommands
                    var selectedrow = myDataGridView1.Rows.Add();
                    myDataGridView1.Rows[selectedrow].Cells[msgid.Index].Value = ((ushort)Enum.Parse(typeof(MAVLink.MAV_CMD),cmd.Key)).ToString();
                    myDataGridView1.Rows[selectedrow].Cells[msgname.Index].Value = cmd.Key;
                    myDataGridView1.Rows[selectedrow].Cells[param1.Index].Value = cmd.Value[0];
                    myDataGridView1.Rows[selectedrow].Cells[param2.Index].Value = cmd.Value[1];
                    myDataGridView1.Rows[selectedrow].Cells[param3.Index].Value = cmd.Value[2];
                    myDataGridView1.Rows[selectedrow].Cells[param4.Index].Value = cmd.Value[3];
                    myDataGridView1.Rows[selectedrow].Cells[param5.Index].Value = cmd.Value[4];
                    myDataGridView1.Rows[selectedrow].Cells[param6.Index].Value = cmd.Value[5];
                    myDataGridView1.Rows[selectedrow].Cells[param7.Index].Value = cmd.Value[6];
                }
                else
                {
                    var selectedrow = myDataGridView1.Rows.Add();
                    myDataGridView1.Rows[selectedrow].Cells[msgid.Index].Value = extraCommands[cmd.Key];
                    myDataGridView1.Rows[selectedrow].Cells[msgname.Index].Value = cmd.Key;
                    myDataGridView1.Rows[selectedrow].Cells[param1.Index].Value = cmd.Value[0];
                    myDataGridView1.Rows[selectedrow].Cells[param2.Index].Value = cmd.Value[1];
                    myDataGridView1.Rows[selectedrow].Cells[param3.Index].Value = cmd.Value[2];
                    myDataGridView1.Rows[selectedrow].Cells[param4.Index].Value = cmd.Value[3];
                    myDataGridView1.Rows[selectedrow].Cells[param5.Index].Value = cmd.Value[4];
                    myDataGridView1.Rows[selectedrow].Cells[param6.Index].Value = cmd.Value[5];
                    myDataGridView1.Rows[selectedrow].Cells[param7.Index].Value = cmd.Value[6];
                }
            }


        }


        //Check if the given id or name is already in the table
        private bool checkIDandName(ushort cmdId, string cmdName)
        {

            bool retval = false;

            for (int i = 0; i < myDataGridView1.RowCount; i++)
            {
                string cmdNameRow = myDataGridView1.Rows[i].Cells[msgname.Index].Value.ToString();
                if (cmdNameRow == cmdName)
                {
                    retval = true;
                    break;
                }
                ushort cmdIdRow = ushort.Parse(myDataGridView1.Rows[i].Cells[msgid.Index].Value.ToString());
                if (cmdIdRow == cmdId)
                {
                    retval = true;
                    break;
                }
            }
            return retval;
        }

        private void btn_AddLine_Click(object sender, EventArgs e)
        {
            var cmdid = "";
            if (InputBox.Show("Add a Command", "The command's ID, such as 183", ref cmdid) != DialogResult.OK)
                return;
            if (!ushort.TryParse(cmdid, out _))
            {
                CustomMessageBox.Show("A command's ID is a number from 0 to 65535.", Strings.ERROR);
                return;
            }

            try
            {

                if (cmdid != "-1")
                {
                    ushort i = ushort.Parse(cmdid);
                    string a = ((MAVLink.MAV_CMD)i).ToString();

                    if (checkIDandName(i, a))
                    {
                        CustomMessageBox.Show(a + " is in the list already.");
                        return;
                    }

                    if (a == i.ToString())
                    {
                        string cmdName = "NEW_COMMAND";
                        if (InputBox.Show("Add a Command", "MAVLink has none of this ID. What is it called?", ref cmdName) == DialogResult.OK &&
                            cmdName.Length > 0)
                        {
                            if (checkIDandName(i, cmdName))
                            {
                                CustomMessageBox.Show(cmdName + " is in the list already.");
                                return;
                            }
                            var selectedrow = myDataGridView1.Rows.Add();
                            myDataGridView1.Rows[selectedrow].Cells[msgid.Index].Value = i.ToString();
                            myDataGridView1.Rows[selectedrow].Cells[msgname.Index].Value = cmdName;
                            myDataGridView1.Rows[selectedrow].Cells[param5.Index].Value = "Lat";
                            myDataGridView1.Rows[selectedrow].Cells[param6.Index].Value = "Long";
                            myDataGridView1.Rows[selectedrow].Cells[param7.Index].Value = "Alt";
                        }
                    }
                    else
                    {
                        var selectedrow = myDataGridView1.Rows.Add();
                        myDataGridView1.Rows[selectedrow].Cells[msgid.Index].Value = i.ToString();
                        myDataGridView1.Rows[selectedrow].Cells[msgname.Index].Value = a;
                        myDataGridView1.Rows[selectedrow].Cells[param5.Index].Value = "Lat";
                        myDataGridView1.Rows[selectedrow].Cells[param6.Index].Value = "Long";
                        myDataGridView1.Rows[selectedrow].Cells[param7.Index].Value = "Alt";

                    }

                }
            }
            catch { }
        }

        private void btnSave_Click(object sender, EventArgs e)
        {
            //Go through the rows and fill up data table
            commands.Clear();
            extraCommands.Clear();
            for (int i = 0; i < myDataGridView1.RowCount; i++)
            {
                try
                {

                    string cmdName = myDataGridView1.Rows[i].Cells[msgname.Index].Value.ToString();
                    ushort cmdId = ushort.Parse(myDataGridView1.Rows[i].Cells[msgid.Index].Value.ToString());

                    string[] p = new string[7];

                    p[0] = myDataGridView1.Rows[i].Cells[param1.Index].Value?.ToString();
                    p[1] = myDataGridView1.Rows[i].Cells[param2.Index].Value?.ToString();
                    p[2] = myDataGridView1.Rows[i].Cells[param3.Index].Value?.ToString();
                    p[3] = myDataGridView1.Rows[i].Cells[param4.Index].Value?.ToString();
                    p[4] = myDataGridView1.Rows[i].Cells[param5.Index].Value?.ToString();
                    p[5] = myDataGridView1.Rows[i].Cells[param6.Index].Value?.ToString();
                    p[6] = myDataGridView1.Rows[i].Cells[param7.Index].Value?.ToString();


                    commands.Add(cmdName, p);
                    if (!Enum.IsDefined(typeof(MAVLink.MAV_CMD), cmdId))
                    {
                        extraCommands.Add(cmdName, cmdId);
                    }
                }
                catch { }
            }

            Settings.Instance["PlannerExtraCommand"] = JsonConvert.SerializeObject(commands);
            Settings.Instance["PlannerExtraCommandIDs"] =  JsonConvert.SerializeObject(extraCommands);

            //This needed in case the user already have a mission in the planner tab with added items.
            MainV2.instance.FlightPlanner.updateCMDParams();

            this.Close();

        }

    }
}
