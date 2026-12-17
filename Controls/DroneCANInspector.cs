using Microsoft.Diagnostics.Runtime.Interop;
using MissionPlanner.Utilities;
using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using DroneCAN;
using ZedGraph;

namespace MissionPlanner.Controls
{
    public class DroneCANInspector : Form
    {
        private TreeView treeView1;
        private Timer timer1;
        private IContainer components;

        private PacketInspector<(DroneCAN.CANFrame frame, object message)>
            pktinspect = new PacketInspector<(DroneCAN.CANFrame, object)>();
        private MyButton but_graphit;
        private SecondaryButton but_subscribe;
        private DroneCAN.DroneCAN can;

        // where the values go, past the longest name
        private int valuesAt;

        public DroneCANInspector(DroneCAN.DroneCAN can)
        {
            InitializeComponent();

            var bar = new ToolBarRow {Dock = DockStyle.Top};
            bar.AddButtons(but_graphit, but_subscribe);
            Controls.Add(bar);
            TreeLook.Apply(treeView1).DrawAfter = DrawDetails;

            this.can = can;

            can.MessageReceived += Can_MessageReceived;

            pktinspect.NewSysidCompid += (sender, args) =>
            {

            };

            timer1.Tick += (sender, args) => Update();

            timer1.Start();

            ThemeManager.ApplyThemeTo(this);
        }

        private void Can_MessageReceived(DroneCAN.CANFrame frame, object msg, byte transferID)
        {
            pktinspect.Add(frame.SourceNode, 0, frame.MsgTypeID, (frame, msg), frame.SizeofEntireMsg);
        }

        public new void Update()
        {
            treeView1.BeginUpdate();

            bool added = false;

            foreach (var dronecanMessage in pktinspect.GetPacketMessages())
            {
                TreeNode sysidnode;
                TreeNode msgidnode;

                var sysidnodes = treeView1.Nodes.Find(dronecanMessage.frame.SourceNode.ToString(), false);
                if (sysidnodes.Length == 0)
                {
                    sysidnode = new TreeNode("ID " + dronecanMessage.frame.SourceNode)
                    {
                        Name = dronecanMessage.frame.SourceNode.ToString(),
                        NodeFont = Look.Strong
                    };
                    treeView1.Nodes.Add(sysidnode);
                    added = true;
                }
                else
                    sysidnode = sysidnodes.First();

                sysidnode.Tag = can.GetNodeName(dronecanMessage.frame.SourceNode) + "    " +
                                MAVLinkInspectorControl.Bandwidth(pktinspect.SeenBps(dronecanMessage.frame.SourceNode, 0));

                var msgidnodes = sysidnode.Nodes.Find(dronecanMessage.frame.MsgTypeID.ToString(), false);
                if (msgidnodes.Length == 0)
                {
                    msgidnode = new TreeNode(dronecanMessage.message.GetType().Name)
                    {
                        Name = dronecanMessage.frame.MsgTypeID.ToString(),
                        NodeFont = Look.Strong
                    };
                    sysidnode.Nodes.Add(msgidnode);
                    added = true;
                }
                else
                    msgidnode = msgidnodes.First();

                var seenrate = (pktinspect.SeenRate(dronecanMessage.frame.SourceNode, 0, dronecanMessage.frame.MsgTypeID));

                msgidnode.Tag = "#" + dronecanMessage.frame.MsgTypeID + "    " + seenrate.ToString("0.0 Hz") + "    " +
                                MAVLinkInspectorControl.Bandwidth(pktinspect.SeenBps(dronecanMessage.frame.SourceNode, 0, dronecanMessage.frame.MsgTypeID));

                var minfo = DroneCAN.DroneCAN.MSG_INFO.First(a => a.Item1 == dronecanMessage.Item2.GetType());
                var fields = minfo.Item1.GetFields().Where(f => !f.IsLiteral).ToArray();

                PopulateMSG(fields, msgidnode, dronecanMessage.message);
            }

            if (added)
                treeView1.Sort();

            treeView1.EndUpdate();
        }

        // a field's value and its type, and the name, rate and bandwidth of what has fields
        private void DrawDetails(Graphics g, TreeNode node, Rectangle room, Color back)
        {
            int from = node.Parent == null ? room.X + 12 : Math.Max(room.X + 16, valuesAt);
            var rest = new Rectangle(from, room.Y, Math.Max(0, room.Right - from - 6), room.Height);
            if (node.Tag is ValueTuple<string, string> field)
                TreeLook.DrawValue(g, rest, field.Item1, field.Item2, back);
            else if (node.Tag is string note)
                TreeLook.DrawNote(g, rest, note, back);
        }

        private TreeNode AddField(TreeNode to, string name)
        {
            var node = new TreeNode(name) {Name = name};
            to.Nodes.Add(node);
            valuesAt = Math.Max(valuesAt, (node.Level + 1) * treeView1.Indent + Look.WidthOf(name, Look.Text) + 24);
            return node;
        }

        private void PopulateMSG(FieldInfo[] Fields, TreeNode MsgIdNode, object message)
        {
            foreach (var field in Fields)
            {
                if (!MsgIdNode.Nodes.ContainsKey(field.Name))
                {
                    AddField(MsgIdNode, field.Name);
                }

                object value = field.GetValue(message);

                if (field.Name == "time_unix_usec")
                {
                    DateTime date1 = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
                    try
                    {
                        value = date1.AddMilliseconds((ulong)value / 1000);
                    }
                    catch
                    {
                    }
                }

                if (field.FieldType.IsArray)
                {
                    var subtype = value.GetType();

                    var value2 = (Array)value;

                    if (field.Name == "param_id" || field.Name == "text" ||
                        field.Name == "string_value" || field.Name == "name") // param_value
                    {
                        value = ASCIIEncoding.ASCII.GetString((byte[])value2);
                    }
                    else if (value2.Length > 0)
                    {
                        if (field.FieldType.IsClass)
                        {
                            var elementtype = field.FieldType.GetElementType();
                            var fields = elementtype.GetFields().Where(f => !f.IsLiteral).ToArray();

                            if (!elementtype.IsPrimitive)
                            {
                                int a = 0;
                                foreach (var valuei in value2)
                                {
                                    var name = field.Name + "[" + a.ToString() + "]" ;
                                    if (!MsgIdNode.Nodes[field.Name].Nodes.ContainsKey(name))
                                    {
                                        AddField(MsgIdNode.Nodes[field.Name], name);
                                    }

                                    PopulateMSG(fields, MsgIdNode.Nodes[field.Name].Nodes[name], valuei);
                                    a++;
                                }
                                continue;
                            }
                        }
                        value = value2.Cast<object>().Aggregate((a, b) => a + "," + b);
                    } 
                    else if (value2.Length == 0)
                    {
                        value = null;
                    }
                }

                if (!field.FieldType.IsArray && field.FieldType.IsClass)
                {
                    PopulateMSG(field.FieldType.GetFields().Where(f => !f.IsLiteral).ToArray(), MsgIdNode.Nodes[field.Name], value);
                    continue;
                }
                
                MsgIdNode.Nodes[field.Name].Tag = (Convert.ToString(value), field.FieldType.Name);
            }
        }

        private void InitializeComponent()
        {
            this.components = new System.ComponentModel.Container();
            this.treeView1 = new System.Windows.Forms.TreeView();
            this.timer1 = new System.Windows.Forms.Timer(this.components);
            this.but_graphit = new MissionPlanner.Controls.MyButton();
            this.but_subscribe = new MissionPlanner.Controls.SecondaryButton();
            this.SuspendLayout();
            // 
            // treeView1
            // 
            this.treeView1.Dock = System.Windows.Forms.DockStyle.Fill;
            this.treeView1.Name = "treeView1";
            this.treeView1.TabIndex = 0;
            this.treeView1.AfterSelect += new System.Windows.Forms.TreeViewEventHandler(this.treeView1_AfterSelect);
            // 
            // timer1
            // 
            this.timer1.Interval = 333;
            // 
            // but_graphit
            // 
            this.but_graphit.Enabled = false;
            this.but_graphit.Name = "but_graphit";
            this.but_graphit.TabIndex = 4;
            this.but_graphit.Text = "Graph It";
            this.but_graphit.UseVisualStyleBackColor = true;
            this.but_graphit.Click += new System.EventHandler(this.but_graphit_Click);
            // 
            // but_subscribe
            // 
            this.but_subscribe.Enabled = false;
            this.but_subscribe.Name = "but_subscribe";
            this.but_subscribe.TabIndex = 5;
            this.but_subscribe.Text = "Subscribe";
            this.but_subscribe.UseVisualStyleBackColor = true;
            this.but_subscribe.Click += new System.EventHandler(this.but_subscribe_Click);
            // 
            // UAVCANInspector
            // 
            this.ClientSize = new System.Drawing.Size(860, 520);
            this.Controls.Add(this.treeView1);
            this.Name = "UAVCANInspector";
            this.Text = "DroneCAN Inspector";
            this.FormClosing += new System.Windows.Forms.FormClosingEventHandler(this.MAVLinkInspector_FormClosing);
            this.ResumeLayout(false);

        }

        private void MAVLinkInspector_FormClosing(object sender, FormClosingEventArgs e)
        {
            can.MessageReceived -= Can_MessageReceived;

            timer1.Stop();
        }

        private string selectedmsgid;

        private void treeView1_AfterSelect(object sender, TreeViewEventArgs e)
        {
            if (e == null || e.Node == null || e.Node.Parent == null)
                return;

            int throwaway = 0;
            //if (int.TryParse(e.Node.Parent.Name, out throwaway))
            {
                selectedmsgid = e.Node.Name;
                var current = e.Node.Parent;
                while (current != null)
                {
                    selectedmsgid = current.Name + "/" + selectedmsgid;
                    current = current.Parent;
                }

                but_graphit.Enabled = true;
                but_subscribe.Enabled = true;
            }
            //else
            {
               // but_graphit.Enabled = false;
            }
        }

        int history = 50;

        private void but_graphit_Click(object sender, EventArgs e)
        {
            InputBox.Show("Points", "Points of history?", ref history);
            var form = new Form() { Size = new Size(640, 480) };
            var zg1 = new ZedGraphControl() { Dock = DockStyle.Fill };
            var msgpath = selectedmsgid.Split('/');
            var nodeid = int.Parse(msgpath[0]);
            var msgid = int.Parse(msgpath[1]);
            var path = msgpath.Skip(2);
            var msgidfield = msgpath.Last();
            var line = new LineItem(msgidfield, new RollingPointPairList(history), Color.Red, SymbolType.None);
            zg1.GraphPane.Title.Text = "";

            zg1.GraphPane.CurveList.Add(line);

            zg1.GraphPane.XAxis.Type = AxisType.Date;
            zg1.GraphPane.XAxis.Scale.Format = "HH:mm:ss.fff";
            zg1.GraphPane.XAxis.Scale.MajorUnit = DateUnit.Minute;
            zg1.GraphPane.XAxis.Scale.MinorUnit = DateUnit.Second;

            var timer = new Timer() { Interval = 100 };
            DroneCAN.DroneCAN.MessageRecievedDel msgrecv = (frame, msg, id) =>
            {
                if (frame.SourceNode == nodeid && frame.MsgTypeID == msgid)
                {
                    object data = msg;
                    foreach (var subpath in path)
                    {
                        // array member
                        if (subpath.Contains("["))
                        {
                            var count = subpath.Split('[', ']');
                            var index = int.Parse(count[1]);
                            data = ((IList) data)[index];
                            continue;
                        }
                        var field = data.GetType().GetField(subpath);
                        data = field.GetValue(data);
                    }

                    var item = data;

                    if (item.GetType().IsClass && !item.GetType().IsArray)
                    {
                        var items = data.GetType().GetFields();
                        var dict = items.ToDictionary(ks => ks.Name, es => es.GetValue(item));

                        zg1.GraphPane.CurveList.Remove(line);

                        int a = 0;
                        foreach (var newitem in dict)
                        {
                            var label = msgidfield + "." + newitem.Key;
                            var lines = zg1.GraphPane.CurveList.Where(ci =>
                                ci.Label.Text == label || ci.Label.Text.StartsWith(label + " "));
                            if (lines.Count() == 0)
                            {
                                line = new LineItem(label, new RollingPointPairList(history), color[a % color.Length],
                                    SymbolType.None);
                                zg1.GraphPane.CurveList.Add(line);
                            }
                            else
                                line = (LineItem) lines.First();
                            
                            AddToGraph(newitem.Value, zg1, newitem.Key, line);
                            a++;
                        }
                        return;
                    }

                    AddToGraph(item, zg1, msgidfield, line);
                }
            };
            can.MessageReceived += msgrecv;
            timer.Tick += (o, args) =>
            {
                // Make sure the Y axis is rescaled to accommodate actual data
                zg1.AxisChange();

                // Force a redraw

                zg1.Invalidate();

            };
            form.Controls.Add(zg1);
            form.Closing += (o2, args2) => { can.MessageReceived -= msgrecv; };
            ThemeManager.ApplyThemeTo(form);
            form.Show(this);
            timer.Start();
            but_graphit.Enabled = false;
        }

        Color[] color = new Color[]
            {Color.Red, Color.Green, Color.Blue, Color.Black, Color.Violet, Color.Orange};

        private void AddToGraph(object item, ZedGraphControl zg1, string msgidfield, LineItem line)
        {
            if (item is IEnumerable)
            {
                int a = 0;
                foreach (var subitem in (IEnumerable) item)
                {
                    if (subitem is IConvertible)
                    {
                        while (zg1.GraphPane.CurveList.Count < (a + 1))
                        {
                            zg1.GraphPane.CurveList.Add(new LineItem(msgidfield + "[" + a + "]",
                                new RollingPointPairList(history), color[a % color.Length],
                                SymbolType.None));
                        }

                        zg1.GraphPane.CurveList[a].AddPoint(new XDate(DateTime.Now),
                            ((IConvertible) subitem).ToDouble(null));
                        a++;
                    }
                }
            }
            else if (item is IConvertible)
            {
                line.AddPoint(new XDate(DateTime.Now),
                    ((IConvertible) item).ToDouble(null));
            } 
            else if (item.GetType().IsClass)
            {

            }
            else
            {
                line.AddPoint(new XDate(DateTime.Now),
                    (double) (dynamic) item);
            }
        }

        private void but_subscribe_Click(object sender, EventArgs e)
        {
            if(String.IsNullOrEmpty(selectedmsgid))
                return;
            new DroneCANSubscriber(can, selectedmsgid).ShowUserControl();
        }
    }
}
