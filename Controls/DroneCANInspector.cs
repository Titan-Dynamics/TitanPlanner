using MissionPlanner.Utilities;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// The DroneCAN Inspector, laid out as the MAVLink one is (<see cref="MAVLinkInspectorControl"/>): every message on the bus by
    /// node and message, with each message's rate and bandwidth and its fields' latest values, a search over their names, and
    /// the field picked graphed beside them at once (<see cref="MAVLinkFieldGraph"/>), from the readings kept of each message.
    /// Messages as text has the messages of the kind picked written out as they come (<see cref="DroneCANSubscriber"/>).
    /// </summary>
    public class DroneCANInspector : Form
    {
        // the most readings kept of each message, for a field's graph to start from
        private const int HistoryLimit = 2000;

        // byte arrays that are text
        private static readonly HashSet<string> TextFields = new HashSet<string>
            {"param_id", "text", "string_value", "name", "source", "path", "key"};

        private readonly TreeView treeView1 = new TreeView {Dock = DockStyle.Fill, ShowNodeToolTips = true};
        private readonly Timer timer1 = new Timer {Interval = 333};
        private readonly PacketInspector<(DroneCAN.CANFrame frame, object message)> pktinspect =
            new PacketInspector<(DroneCAN.CANFrame, object)>();

        // the last readings of each message of each node
        private readonly Dictionary<(byte, uint), Queue<(DateTime Time, object Message)>> _history =
            new Dictionary<(byte, uint), Queue<(DateTime, object)>>();

        private readonly SplitContainer _split = new SplitContainer {Dock = DockStyle.Fill, SplitterWidth = 6, Panel2Collapsed = true};
        private readonly MAVLinkFieldGraph _graph = new MAVLinkFieldGraph(true) {Dock = DockStyle.Fill};
        private readonly PlaceholderTextBox _search = new PlaceholderTextBox
            {Dock = DockStyle.Fill, PlaceholderText = "Search", MinimumSize = new Size(0, 28), Height = 28};
        private readonly CheckBox _gcsTraffic = new CheckBox {Text = "GCS traffic", AutoSize = true, Margin = new Padding(0, 6, 10, 0)};
        private readonly SecondaryButton but_subscribe = new SecondaryButton {Text = "Messages as text", Enabled = false};
        private readonly DroneCAN.DroneCAN can;

        // the search, lower case
        private string _find = "";

        // where the values go, past the longest name
        private int valuesAt;
        private Orientation? _arranged;

        // the field graphed: its node, its message's key, the way to it in the message, and what it is called
        private (byte Node, uint Key, string[] Path, string Name)? _graphed;

        private string selectedmsgid;

        public DroneCANInspector(DroneCAN.DroneCAN can)
        {
            this.can = can;
            Text = "DroneCAN Inspector";
            ClientSize = new Size(960, 600);
            MinimumSize = new Size(480, 320);
            StartPosition = FormStartPosition.CenterScreen;
            Icon = MainV2.instance?.Icon;

            TreeLook.Apply(treeView1).DrawAfter = DrawDetails;
            // nodes in the order of their IDs, a node's messages by name, a message's fields as it has them; the node
            // being added has no place yet, so the level is the placed one's
            treeView1.TreeViewNodeSorter = Comparer<TreeNode>.Create((a, b) =>
            {
                var placed = a.TreeView != null ? a : b;
                if (placed.Level == 0)
                    return int.Parse(a.Name).CompareTo(int.Parse(b.Name));
                return placed.Level == 1 ? string.CompareOrdinal(a.Text, b.Text) : 0;
            });
            treeView1.AfterSelect += treeView1_AfterSelect;
            // a click past the last row picks nothing
            treeView1.MouseDown += (s, e) =>
            {
                if (treeView1.HitTest(e.Location).Node == null)
                    treeView1.SelectedNode = null;
            };
            treeView1.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape)
                    treeView1.SelectedNode = null;
            };

            _graph.PopOut += (s, e) => PopOut();
            _split.Panel1.Controls.Add(treeView1);
            _split.Panel2.Controls.Add(_graph);
            _split.SizeChanged += (s, e) => Arrange();
            SplitterBar.Apply(_split);

            // the search and what goes with it on one row, as the MAVLink Inspector has them
            _search.Font = new Font(Font.FontFamily, 10);
            _search.TextChanged += (s, e) => Search();
            _gcsTraffic.CheckedChanged += (s, e) => Search();
            but_subscribe.Size = new Size(Look.ButtonWidth(but_subscribe.Text), 26);
            but_subscribe.Margin = new Padding(0, 1, 0, 1);
            but_subscribe.Click += but_subscribe_Click;
            new ToolTip().SetToolTip(but_subscribe, Translations.Of("The messages of the kind picked, written out in full as they come"));
            var tools = new FlowLayoutPanel
            {
                Dock = DockStyle.Right, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false,
                Padding = new Padding(10, 0, 0, 0)
            };
            tools.Controls.AddRange(new Control[] {_gcsTraffic, but_subscribe});
            var bar = new Panel
                {Dock = DockStyle.Top, Padding = StatusControl.SearchPadOverEdge, Height = 28 + StatusControl.SearchPadOverEdge.Vertical};
            bar.Controls.Add(_search);
            bar.Controls.Add(tools);

            Controls.Add(_split);
            Controls.Add(bar);
            FormClosing += MAVLinkInspector_FormClosing;

            can.MessageReceived += Can_MessageReceived;

            timer1.Tick += (sender, args) => Update();

            timer1.Start();

            ThemeManager.ApplyThemeTo(this);
            _search.ApplyTheme();
        }

        // a request, an answer and a message can have one ID
        private static uint KeyOf(DroneCAN.CANFrame frame)
        {
            return frame.MsgTypeID | (frame.IsServiceMsg ? 1u << 16 : 0) | (frame.IsServiceMsg && frame.SvcIsRequest ? 1u << 17 : 0);
        }

        // on the bus's thread
        private void Can_MessageReceived(DroneCAN.CANFrame frame, object msg, byte transferID)
        {
            var key = KeyOf(frame);
            pktinspect.Add(frame.SourceNode, 0, key, (frame, msg), frame.SizeofEntireMsg);

            lock (_history)
            {
                if (!_history.TryGetValue((frame.SourceNode, key), out var readings))
                    _history[(frame.SourceNode, key)] = readings = new Queue<(DateTime, object)>();
                readings.Enqueue((DateTime.Now, msg));
                while (readings.Count > Math.Min(_graph.Points, HistoryLimit))
                    readings.Dequeue();
            }

            var graphed = _graphed;
            if (graphed == null || graphed.Value.Node != frame.SourceNode || graphed.Value.Key != key)
                return;
            var values = Values(msg, graphed.Value.Path);
            if (values != null)
                _graph.Add(new MAVLinkFieldGraph.Sample {Time = DateTime.Now, Values = values});
        }

        private static FieldInfo[] FieldsOf(Type type)
        {
            return type.GetFields().Where(f => !f.IsLiteral).ToArray();
        }

        // a message shows where its name or a field's has the search in it
        private bool Shows(Type type)
        {
            return _find.Length == 0 || type.Name.ToLowerInvariant().Contains(_find) ||
                   FieldsOf(type).Any(a => a.Name.ToLowerInvariant().Contains(_find));
        }

        // the tree again for the search, on what was picked if it still shows
        private void Search()
        {
            _find = _search.Text.Trim().ToLowerInvariant();
            var picked = selectedmsgid;
            treeView1.BeginUpdate();
            treeView1.Nodes.Clear();
            valuesAt = 0;
            treeView1.EndUpdate();
            Update();

            TreeNode node = null;
            var nodes = treeView1.Nodes;
            foreach (var name in (picked ?? "").Split(new[] {'/'}, StringSplitOptions.RemoveEmptyEntries))
            {
                node = nodes.Find(name, false).FirstOrDefault();
                if (node == null)
                    break;
                nodes = node.Nodes;
            }

            treeView1.SelectedNode = node;
            if (node == null)
                HideGraph();
        }

        public new void Update()
        {
            treeView1.BeginUpdate();

            foreach (var dronecanMessage in pktinspect.GetPacketMessages())
            {
                TreeNode sysidnode;
                TreeNode msgidnode;

                var frame = dronecanMessage.frame;
                var type = dronecanMessage.message.GetType();
                if (frame.SourceNode == can.SourceNode && !_gcsTraffic.Checked || !Shows(type))
                    continue;

                var key = KeyOf(frame);
                var sysidnodes = treeView1.Nodes.Find(frame.SourceNode.ToString(), false);
                if (sysidnodes.Length == 0)
                {
                    sysidnode = new TreeNode("Node " + frame.SourceNode)
                    {
                        Name = frame.SourceNode.ToString(),
                        NodeFont = Look.Strong
                    };
                    treeView1.Nodes.Add(sysidnode);
                }
                else
                    sysidnode = sysidnodes.First();

                // its name once it has said it
                var nodeName = can.GetNodeName(frame.SourceNode);
                sysidnode.Tag = (nodeName == "?" ? "" : nodeName + "    ") +
                                MAVLinkInspectorControl.Bandwidth(pktinspect.SeenBps(frame.SourceNode, 0));

                var msgidnodes = sysidnode.Nodes.Find(key.ToString(), false);
                if (msgidnodes.Length == 0)
                {
                    msgidnode = new TreeNode(type.Name)
                    {
                        Name = key.ToString(),
                        NodeFont = Look.Strong
                    };
                    sysidnode.Nodes.Add(msgidnode);
                    // open as it gets its first message
                    if (sysidnode.Nodes.Count == 1)
                        sysidnode.Expand();
                }
                else
                    msgidnode = msgidnodes.First();

                var seenrate = pktinspect.SeenRate(frame.SourceNode, 0, key);

                msgidnode.Tag = "#" + frame.MsgTypeID + "    " + seenrate.ToString("0.0 Hz") + "    " +
                                MAVLinkInspectorControl.Bandwidth(pktinspect.SeenBps(frame.SourceNode, 0, key));

                PopulateMSG(FieldsOf(type), msgidnode, dronecanMessage.message);
                // what the search found in it shows
                if (_find.Length > 0 && !type.Name.ToLowerInvariant().Contains(_find) && !msgidnode.IsExpanded)
                    msgidnode.Expand();
            }

            treeView1.EndUpdate();
            treeView1.Invalidate();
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

        // as many as it says it has, where it says so (text_len)
        private static int LengthOf(object message, FieldInfo field, int length)
        {
            var given = message.GetType().GetField(field.Name + "_len");
            return given == null ? length : Math.Min(length, Convert.ToInt32(given.GetValue(message)));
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
                // a message this computer sends can leave out what it doesn't use
                if (value == null)
                    continue;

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
                    var value2 = (Array)value;
                    int length = LengthOf(message, field, value2.Length);

                    if (TextFields.Contains(field.Name) && value is byte[] bytes)
                    {
                        value = Encoding.ASCII.GetString(bytes, 0, length).TrimEnd('\0');
                    }
                    else if (length > 0)
                    {
                        if (field.FieldType.IsClass)
                        {
                            var elementtype = field.FieldType.GetElementType();
                            var fields = FieldsOf(elementtype);

                            if (!elementtype.IsPrimitive)
                            {
                                int a = 0;
                                foreach (var valuei in value2.Cast<object>().Take(length))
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
                        value = string.Join(", ", value2.Cast<object>().Take(length));
                    }
                    else
                    {
                        value = null;
                    }
                }

                if (!field.FieldType.IsArray && field.FieldType.IsClass)
                {
                    PopulateMSG(FieldsOf(field.FieldType), MsgIdNode.Nodes[field.Name], value);
                    continue;
                }

                MsgIdNode.Nodes[field.Name].Tag = (Convert.ToString(value, CultureInfo.InvariantCulture), field.FieldType.Name);
            }
        }

        private void MAVLinkInspector_FormClosing(object sender, FormClosingEventArgs e)
        {
            can.MessageReceived -= Can_MessageReceived;

            timer1.Stop();
            _graph.Stop();
        }

        private void treeView1_AfterSelect(object sender, TreeViewEventArgs e)
        {
            if (e == null || e.Node == null || e.Node.Parent == null)
            {
                but_subscribe.Enabled = false;
                HideGraph();
                return;
            }

            selectedmsgid = e.Node.Name;
            var current = e.Node.Parent;
            while (current != null)
            {
                selectedmsgid = current.Name + "/" + selectedmsgid;
                current = current.Parent;
            }

            but_subscribe.Enabled = true;
            ShowGraphFor(e.Node);
        }

        // the numbers of the field at the end of a path through a message: its value, or each element of an array
        private static double[] Values(object message, string[] path)
        {
            object data = message, parent = null;
            string last = null;
            try
            {
                foreach (var part in path)
                {
                    parent = data;
                    // an element of the array before it
                    int open = part.IndexOf('[');
                    if (open >= 0)
                    {
                        data = ((IList) data)[int.Parse(part.Substring(open + 1).TrimEnd(']'), CultureInfo.InvariantCulture)];
                        continue;
                    }

                    data = data.GetType().GetField(part).GetValue(data);
                    last = part;
                }
            }
            catch (Exception)
            {
                return null;
            }

            bool IsNumber(Type type) => type != null && type.IsPrimitive && type != typeof(bool) && type != typeof(char);
            if (data is Array array)
            {
                int length = parent == null || last == null ? array.Length : LengthOf(parent, parent.GetType().GetField(last), array.Length);
                if (length == 0 || length > MAVLinkFields.MaxSeries || TextFields.Contains(last ?? "") || !IsNumber(array.GetType().GetElementType()))
                    return null;
                return array.Cast<object>().Take(length).Select(a => Convert.ToDouble(a, CultureInfo.InvariantCulture)).ToArray();
            }

            return data != null && IsNumber(data.GetType()) ? new[] {Convert.ToDouble(data, CultureInfo.InvariantCulture)} : null;
        }

        // the field picked, graphed from the readings kept; nothing for what isn't numbers
        private void ShowGraphFor(TreeNode node)
        {
            var names = new List<string>();
            for (var at = node; at.Parent != null; at = at.Parent)
                names.Insert(0, at.Name);
            if (names.Count < 2 || !(node.Tag is ValueTuple<string, string>))
            {
                HideGraph();
                return;
            }

            var id = byte.Parse(RootOf(node).Name);
            var key = uint.Parse(names[0]);
            var path = names.Skip(1).ToArray();
            (DateTime Time, object Message)[] readings;
            lock (_history)
                readings = _history.TryGetValue((id, key), out var kept) ? kept.ToArray() : new (DateTime, object)[0];

            var seed = readings.Select(a => (a.Time, Values: Values(a.Message, path))).Where(a => a.Values != null)
                .Select(a => new MAVLinkFieldGraph.Sample {Time = a.Time, Values = a.Values}).ToList();
            if (seed.Count == 0 && readings.Length > 0)
            {
                HideGraph();
                return;
            }

            var message = RootOf(node).Nodes[names[0]].Text;
            var name = message + "." + string.Join(".", path) + ", node " + id;
            _graphed = (id, key, path, name);
            _graph.Follow(path.Last(), message + "." + string.Join(".", path), "", seed);
            if (_split.Panel2Collapsed)
            {
                _split.Panel2Collapsed = false;
                _arranged = null;
                Arrange();
            }
        }

        private static TreeNode RootOf(TreeNode node)
        {
            while (node.Parent != null)
                node = node.Parent;
            return node;
        }

        private void HideGraph()
        {
            _graphed = null;
            _graph.Stop();
            _split.Panel2Collapsed = true;
        }

        private void PopOut()
        {
            var graphed = _graphed;
            if (graphed == null)
                return;

            var (id, key, path, name) = graphed.Value;
            var seed = _graph.Samples();
            // no owner: it stays up when the inspector is closed
            new MAVLinkGraphWindow(name, _graph.Derivative, graph =>
            {
                graph.Follow(path.Last(), name, "", seed);
                DroneCAN.DroneCAN.MessageRecievedDel feed = (frame, msg, transfer) =>
                {
                    if (frame.SourceNode != id || KeyOf(frame) != key)
                        return;
                    var values = Values(msg, path);
                    if (values != null)
                        graph.Add(new MAVLinkFieldGraph.Sample {Time = DateTime.Now, Values = values});
                };
                can.MessageReceived += feed;
                return () => can.MessageReceived -= feed;
            }).Show();
        }

        // the graph beside the tree in a wide space, under it in a tall one
        private void Arrange()
        {
            if (_split.Panel2Collapsed || _split.Width <= 0 || _split.Height <= 0)
                return;

            var orientation = _split.Width > _split.Height * 1.2 ? Orientation.Vertical : Orientation.Horizontal;
            if (_arranged == orientation)
                return;

            _split.Orientation = orientation;
            var length = orientation == Orientation.Vertical ? _split.Width : _split.Height;
            try
            {
                _split.SplitterDistance = Math.Max(_split.Panel1MinSize, length * 45 / 100);
            }
            catch (Exception)
            {
                // too small to split: as it was
            }

            _arranged = orientation;
        }

        private void but_subscribe_Click(object sender, EventArgs e)
        {
            var message = treeView1.SelectedNode;
            if (String.IsNullOrEmpty(selectedmsgid) || message?.Parent == null)
                return;
            while (message.Parent.Parent != null)
                message = message.Parent;
            new DroneCANSubscriber(can, selectedmsgid, message.Text).ShowUserControl();
        }
    }
}
