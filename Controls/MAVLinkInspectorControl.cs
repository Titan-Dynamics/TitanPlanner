using MissionPlanner.Utilities;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// The MAVLink Inspector (the FLY screen's Inspector tab, and the <see cref="MAVLinkInspector"/> window): every
    /// message on the link by system, component and message, with each message's rate and bandwidth and its fields'
    /// latest values. Selecting a field graphs it at once, from the readings kept for each message
    /// (<see cref="MAVLinkFieldGraph"/>); selecting anything else, or nothing, shows no graph. Pop out puts the graph in
    /// a window of its own (<see cref="MAVLinkGraphWindow"/>).
    /// </summary>
    public class MAVLinkInspectorControl : UserControl
    {
        // the most readings kept for each message, for a field's graph to start from
        private const int HistoryLimit = 2000;

        private const TextFormatFlags Flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                                              TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix |
                                              TextFormatFlags.NoPadding;

        private enum RowKind
        {
            System,
            Component,
            Message,
            Field
        }

        // what a tree node shows
        private class Row
        {
            public RowKind Kind;
            public uint Sysid;
            public byte Compid;
            public uint Msgid;
            public string Label;

            // dim text after the name: the component's name and bandwidth, the message's id, rate and bandwidth
            public string Detail = "";

            public FieldInfo Field;
            public string Value = "";
            public string Units = "";
        }

        private readonly PacketInspector<MAVLink.MAVLinkMessage> _packets =
            new PacketInspector<MAVLink.MAVLinkMessage>();

        // the last readings of each message, and the latest
        private readonly Dictionary<(uint, byte, uint), Queue<MAVLink.MAVLinkMessage>> _history =
            new Dictionary<(uint, byte, uint), Queue<MAVLink.MAVLinkMessage>>();

        private readonly Dictionary<(uint, byte, uint), MAVLink.MAVLinkMessage> _latest =
            new Dictionary<(uint, byte, uint), MAVLink.MAVLinkMessage>();

        private readonly object _historyLock = new object();
        private volatile int _historyLimit;

        // every node made, shown or not (the search shows those that match), and each message's fields
        private readonly Dictionary<uint, TreeNode> _systems = new Dictionary<uint, TreeNode>();
        private readonly Dictionary<(uint, byte), TreeNode> _components = new Dictionary<(uint, byte), TreeNode>();
        private readonly Dictionary<(uint, byte, uint), TreeNode> _messages = new Dictionary<(uint, byte, uint), TreeNode>();
        private readonly Dictionary<TreeNode, TreeNode[]> _fields = new Dictionary<TreeNode, TreeNode[]>();

        private readonly InspectorTree _tree;
        private readonly SplitContainer _split;
        private readonly MAVLinkFieldGraph _graph;
        private readonly PlaceholderTextBox _searchBox;
        private readonly MyButton _popOut;
        private readonly CheckBox _gcsTraffic;
        private readonly Timer _timer;

        // the search, lower case; while the tree is rebuilt for it, the selection it moves is not the user's
        private string _search = "";
        private bool _rebuilding;
        private readonly Font _nameFont = new Font("Segoe UI", 9F);
        private readonly Font _boldFont = new Font("Segoe UI Semibold", 9F);
        private readonly Font _valueFont = new Font("Consolas", 9F);

        // the widest field name, for the values to line up past it
        private int _fieldNameWidth;
        private Orientation? _arranged;

        private MAVLinkInterface _mav;

        public MAVLinkInspectorControl()
        {
            _tree = new InspectorTree
            {
                Dock = DockStyle.Fill,
                BorderStyle = BorderStyle.None,
                DrawMode = TreeViewDrawMode.OwnerDrawAll,
                FullRowSelect = true,
                HideSelection = false,
                ShowLines = false,
                ShowPlusMinus = true,
                ShowRootLines = true,
                ShowNodeToolTips = true,
                Font = _nameFont,
                ItemHeight = 22,
                Indent = 18
            };
            _tree.DrawNode += DrawRow;
            _tree.AfterSelect += (s, e) =>
            {
                if (!_rebuilding)
                    ShowGraphFor(e.Node);
            };
            _tree.AfterExpand += (s, e) =>
            {
                RefreshValues(e.Node);
                _tree.Invalidate();
            };
            _tree.MouseDown += (s, e) =>
            {
                // a click past the last row selects nothing
                if (_tree.HitTest(e.Location).Node == null)
                    ClearSelection();
            };
            _tree.KeyDown += TreeKeyDown;

            _historyLimit = Math.Min(MAVLinkFieldGraph.SavedPoints, HistoryLimit);
            _graph = new MAVLinkFieldGraph(false) {Dock = DockStyle.Fill};

            _split = new SplitContainer {Dock = DockStyle.Fill, SplitterWidth = 6, Panel2Collapsed = true};
            _split.Panel1.Controls.Add(_tree);
            _split.Panel2.Controls.Add(_graph);
            _split.SizeChanged += (s, e) => Arrange();

            // the search as the Status tab has it, and the GCS traffic box beside it on the same row
            _searchBox = new PlaceholderTextBox
            {
                Dock = DockStyle.Fill,
                Font = new Font(Font.FontFamily, 10),
                PlaceholderText = "Search",
                PlaceholderColor = Color.Gray,
                MinimumSize = new Size(0, 28),
                Height = 28
            };
            _searchBox.TextChanged += (s, e) => Search(_searchBox.Text);

            // the graph's points and Pop out on the search row too
            var points = MAVLinkFieldGraph.PointsBox();
            points.ValueChanged += (s, e) =>
            {
                _graph.Points = (int) points.Value;
                _historyLimit = Math.Min(_graph.Points, HistoryLimit);
            };

            _popOut = new MyButton {Text = "Pop out", Width = 80, Height = 24, Margin = new Padding(0, 2, 10, 0)};
            _popOut.Enabled = false;
            _popOut.Click += (s, e) => PopOut();

            _gcsTraffic = new CheckBox {Text = "Show GCS traffic", AutoSize = true, Margin = new Padding(0, 6, 4, 0)};
            _gcsTraffic.CheckedChanged += (s, e) => SubscribeSent();

            var tools = new FlowLayoutPanel
            {
                Dock = DockStyle.Right,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Padding = new Padding(10, 0, 0, 0)
            };
            tools.Controls.Add(MAVLinkFieldGraph.PointsLabel());
            tools.Controls.Add(points);
            tools.Controls.Add(_popOut);
            tools.Controls.Add(_gcsTraffic);

            var bar = new Panel {Dock = DockStyle.Top, Height = 28};
            bar.Controls.Add(_searchBox);
            bar.Controls.Add(tools);

            Controls.Add(_split);
            Controls.Add(bar);

            _timer = new Timer {Interval = 250};
            _timer.Tick += (s, e) => RefreshTree();
        }

        /// <summary>Starts inspecting the main link (<c>MainV2.comPort</c>).</summary>
        public void Activate()
        {
            Activate(MainV2.comPort);
        }

        public void Activate(MAVLinkInterface mav)
        {
            if (mav == null || mav == _mav)
                return;

            Deactivate();
            _mav = mav;
            _mav.OnPacketReceived += OnPacket;
            SubscribeSent();
            _timer.Start();
            ShowGraphFor(_tree.SelectedNode);
        }

        public void Deactivate()
        {
            _timer.Stop();
            HideGraph();
            if (_mav == null)
                return;

            _mav.OnPacketReceived -= OnPacket;
            _mav.OnPacketSent -= OnPacket;
            _mav = null;
        }

        private void SubscribeSent()
        {
            if (_mav == null)
                return;
            _mav.OnPacketSent -= OnPacket;
            if (_gcsTraffic.Checked)
                _mav.OnPacketSent += OnPacket;
        }

        // on the link's thread
        private void OnPacket(object sender, MAVLink.MAVLinkMessage message)
        {
            _packets.Add(message.sysid, message.compid, message.msgid, message, message.Length);

            var key = (message.sysid, message.compid, message.msgid);
            lock (_historyLock)
            {
                if (!_history.TryGetValue(key, out var readings))
                    _history[key] = readings = new Queue<MAVLink.MAVLinkMessage>();
                readings.Enqueue(message);
                while (readings.Count > _historyLimit)
                    readings.Dequeue();
                _latest[key] = message;
            }
        }

        private void RefreshTree()
        {
            if (!Visible || !_tree.IsHandleCreated)
                return;

            var latest = _packets.GetPacketMessages().ToList();

            var added = latest.Where(a => !_messages.ContainsKey((a.sysid, a.compid, a.msgid))).ToList();
            if (added.Count > 0)
            {
                _tree.BeginUpdate();
                try
                {
                    foreach (var message in added)
                        AddMessage(message);
                }
                finally
                {
                    _tree.EndUpdate();
                }
            }

            foreach (var message in latest)
            {
                TreeNode node;
                if (!_messages.TryGetValue((message.sysid, message.compid, message.msgid), out node))
                    continue;

                var row = (Row) node.Tag;
                try
                {
                    row.Detail = string.Format(CultureInfo.InvariantCulture, "#{0}    {1:0.0} Hz    {2}",
                        message.msgid, _packets.SeenRate(message.sysid, message.compid, message.msgid),
                        Bandwidth(_packets.SeenBps(message.sysid, message.compid, message.msgid)));
                }
                catch (Exception)
                {
                    // the rates are written on the link's thread as they are read here: next time
                }

                if (node.IsExpanded)
                    RefreshValues(node);
            }

            foreach (var pair in _components)
            {
                var row = (Row) pair.Value.Tag;
                var name = MAVLinkFields.ComponentName(row.Compid);
                try
                {
                    var bandwidth = Bandwidth(_packets.SeenBps(row.Sysid, row.Compid));
                    row.Detail = name.Length > 0 ? name + "    " + bandwidth : bandwidth;
                }
                catch (Exception)
                {
                    row.Detail = name;
                }
            }

            _tree.Invalidate();
        }

        private static string Bandwidth(double bytesPerSecond)
        {
            return bytesPerSecond < 1000
                ? bytesPerSecond.ToString("0", CultureInfo.InvariantCulture) + " B/s"
                : (bytesPerSecond / 1000).ToString("0.0", CultureInfo.InvariantCulture) + " kB/s";
        }

        // the message's fields' values from its latest reading
        private void RefreshValues(TreeNode node)
        {
            if (!(node?.Tag is Row row) || row.Kind != RowKind.Message)
                return;

            MAVLink.MAVLinkMessage message;
            lock (_historyLock)
                _latest.TryGetValue((row.Sysid, row.Compid, row.Msgid), out message);
            if (message == null)
                return;

            object data;
            try
            {
                data = message.data;
            }
            catch (Exception)
            {
                return;
            }

            if (data == null)
                return;

            foreach (TreeNode child in node.Nodes)
            {
                var field = (Row) child.Tag;
                field.Value = MAVLinkFields.Format(field.Field, data);
            }
        }

        private TreeNode SystemNode(uint sysid)
        {
            if (_systems.TryGetValue(sysid, out var node))
                return node;

            var label = "System " + sysid;
            node = new TreeNode(label) {Tag = new Row {Kind = RowKind.System, Sysid = sysid, Label = label}};
            _systems[sysid] = node;
            return node;
        }

        private TreeNode ComponentNode(uint sysid, byte compid)
        {
            if (_components.TryGetValue((sysid, compid), out var node))
                return node;

            var label = "Comp " + compid;
            node = new TreeNode(label)
            {
                Tag = new Row {Kind = RowKind.Component, Sysid = sysid, Compid = compid, Label = label}
            };
            _components[(sysid, compid)] = node;
            return node;
        }

        private void AddMessage(MAVLink.MAVLinkMessage message)
        {
            var info = MAVLink.MAVLINK_MESSAGE_INFOS.GetMessageInfo(message.msgid);
            var name = !string.IsNullOrEmpty(info.name) ? info.name : message.msgtypename ?? "MSG " + message.msgid;

            var node = new TreeNode(name)
            {
                Tag = new Row
                {
                    Kind = RowKind.Message, Sysid = message.sysid, Compid = message.compid, Msgid = message.msgid,
                    Label = name
                }
            };

            var fields = new List<TreeNode>();
            if (info.type != null)
            {
                foreach (var field in MAVLinkFields.Of(info.type))
                {
                    var units = MAVLinkFields.Units(field);
                    var description = MAVLinkFields.Description(field);
                    fields.Add(new TreeNode(field.Name)
                    {
                        Tag = new Row
                        {
                            Kind = RowKind.Field, Sysid = message.sysid, Compid = message.compid,
                            Msgid = message.msgid, Label = field.Name, Field = field, Units = units
                        },
                        ToolTipText = units.Length > 0 ? description + " (" + units + ")" : description
                    });
                    _fieldNameWidth = Math.Max(_fieldNameWidth,
                        TextRenderer.MeasureText(field.Name, _nameFont, Size.Empty, Flags).Width);
                }
            }

            _fields[node] = fields.ToArray();
            _messages[(message.sysid, message.compid, message.msgid)] = node;
            if (Shows(node))
                Show(node);
        }

        private void Search(string text)
        {
            var search = (text ?? "").Trim().ToLowerInvariant();
            if (search == _search)
                return;
            _search = search;
            Rebuild();
        }

        // a row's name contains the search, as the Status tab's search matches
        private bool Matches(TreeNode node)
        {
            return _search.Length == 0 || ((Row) node.Tag).Label.ToLowerInvariant().Contains(_search);
        }

        // a message is shown when its name matches, or a field's does
        private bool Shows(TreeNode message)
        {
            return Matches(message) || _fields[message].Any(Matches);
        }

        // all its fields when the message's name matches, else those whose names do
        private TreeNode[] ShownFields(TreeNode message)
        {
            var fields = _fields[message];
            return Matches(message) ? fields : fields.Where(Matches).ToArray();
        }

        // messages opened to show the fields the search found in them, closed again by the next search
        private readonly HashSet<TreeNode> _openedBySearch = new HashSet<TreeNode>();

        // puts a message in the tree, under its system and component, with the fields the search shows
        private void Show(TreeNode message)
        {
            var row = (Row) message.Tag;
            var system = SystemNode(row.Sysid);
            var component = ComponentNode(row.Sysid, row.Compid);

            if (system.TreeView == null)
                Insert(_tree.Nodes, system);
            if (component.Parent == null)
            {
                Insert(system.Nodes, component);
                if (system.Nodes.Count == 1)
                    system.Expand();
            }

            message.Nodes.Clear();
            message.Nodes.AddRange(ShownFields(message));
            if (message.Parent == null)
            {
                Insert(component.Nodes, message);
                if (component.Nodes.Count == 1)
                    component.Expand();
            }

            if (_search.Length > 0 && !Matches(message) && !message.IsExpanded)
            {
                message.Expand();
                _openedBySearch.Add(message);
            }
        }

        // the tree again for the search: the rows shown before keep whether they were open, and the selection stays
        // while the search shows it
        private void Rebuild()
        {
            var selected = _tree.SelectedNode;
            var shown = new HashSet<TreeNode>();
            var open = new HashSet<TreeNode>();
            foreach (var node in _systems.Values.Concat(_components.Values).Concat(_messages.Values))
            {
                if (node.TreeView == null)
                    continue;
                shown.Add(node);
                if (node.IsExpanded && !_openedBySearch.Contains(node))
                    open.Add(node);
            }

            _openedBySearch.Clear();

            _rebuilding = true;
            _tree.BeginUpdate();
            try
            {
                _tree.Nodes.Clear();
                foreach (var node in _systems.Values)
                    node.Nodes.Clear();
                foreach (var node in _components.Values)
                    node.Nodes.Clear();

                foreach (var message in _messages.Values)
                    if (Shows(message))
                        Show(message);
                // those the user had open stay theirs
                _openedBySearch.ExceptWith(open);

                foreach (var node in shown)
                {
                    if (node.TreeView == null || _openedBySearch.Contains(node))
                        continue;
                    // while searching, the systems and components are open, so what it found shows
                    if (open.Contains(node) || _search.Length > 0 && ((Row) node.Tag).Kind != RowKind.Message)
                        node.Expand();
                    else
                        node.Collapse(true);
                }

                foreach (var message in _messages.Values)
                    if (message.IsExpanded)
                        RefreshValues(message);

                _tree.SelectedNode = selected?.TreeView != null ? selected : null;
            }
            finally
            {
                _tree.EndUpdate();
                _rebuilding = false;
            }

            if (selected != null && selected.TreeView == null)
                HideGraph();
            else
                selected?.EnsureVisible();
            _tree.Invalidate();
        }

        // in order: systems and components by number, messages by name
        private static void Insert(TreeNodeCollection nodes, TreeNode node)
        {
            var row = (Row) node.Tag;
            int at = 0;
            while (at < nodes.Count && Compare((Row) nodes[at].Tag, row) < 0)
                at++;
            nodes.Insert(at, node);
        }

        private static int Compare(Row a, Row b)
        {
            switch (a.Kind)
            {
                case RowKind.System:
                    return a.Sysid.CompareTo(b.Sysid);
                case RowKind.Component:
                    return a.Compid.CompareTo(b.Compid);
                default:
                    return string.CompareOrdinal(a.Label, b.Label);
            }
        }

        private void ShowGraphFor(TreeNode node)
        {
            var row = node?.Tag as Row;
            var message = node?.Parent?.Tag as Row;
            if (_mav == null || row == null || row.Kind != RowKind.Field || message == null)
            {
                HideGraph();
                return;
            }

            MAVLink.MAVLinkMessage[] readings;
            lock (_historyLock)
                readings = _history.TryGetValue((row.Sysid, row.Compid, row.Msgid), out var queue)
                    ? queue.ToArray()
                    : new MAVLink.MAVLinkMessage[0];

            var seed = new List<MAVLinkFieldGraph.Sample>(readings.Length);
            foreach (var reading in readings)
            {
                var values = MAVLinkFields.Values(row.Field, reading.data);
                if (values != null)
                    seed.Add(new MAVLinkFieldGraph.Sample
                    {
                        Time = reading.rxtime == DateTime.MinValue ? DateTime.Now : reading.rxtime,
                        Values = values
                    });
            }

            // text, or an array too long to draw
            if (seed.Count == 0 && readings.Length > 0)
            {
                HideGraph();
                return;
            }

            var key = new MAVLinkFieldKey(row.Sysid, row.Compid, row.Msgid, message.Label, row.Field);
            _graph.Follow(_mav, key, seed);
            _popOut.Enabled = true;
            if (_split.Panel2Collapsed)
            {
                _split.Panel2Collapsed = false;
                _arranged = null;
                Arrange();
            }
        }

        private void HideGraph()
        {
            _graph.Stop();
            _popOut.Enabled = false;
            _split.Panel2Collapsed = true;
        }

        private void ClearSelection()
        {
            _tree.SelectedNode = null;
            HideGraph();
            _tree.Invalidate();
        }

        private void PopOut()
        {
            var key = _graph.Key;
            if (key == null || _mav == null)
                return;

            // no owner: it stays up when the inspector is hidden or closed
            new MAVLinkGraphWindow(_mav, key, _graph.Samples()).Show();
        }

        private void TreeKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape)
            {
                ClearSelection();
                e.Handled = true;
            }
            else if (e.KeyData == (Keys.Control | Keys.C) && _tree.SelectedNode?.Tag is Row row)
            {
                var text = row.Kind == RowKind.Field
                    ? (row.Label + " " + row.Value + " " + row.Units).Trim()
                    : (row.Label + " " + row.Detail).Trim();
                try
                {
                    Clipboard.SetText(text);
                }
                catch (Exception)
                {
                    // the clipboard is busy
                }

                e.Handled = true;
            }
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

        private void DrawRow(object sender, DrawTreeNodeEventArgs e)
        {
            var node = e.Node;
            var text = node.Bounds;
            if (e.Bounds.Width <= 0 || e.Bounds.Height <= 0 || e.Bounds.Y < 0 || text.X < 0)
                return;

            var g = e.Graphics;
            var row = node.Tag as Row;
            var back = _tree.BackColor;
            var fore = _tree.ForeColor;
            var accent = MapButton.Accent;
            var dim = Blend(back, fore, 0.55);
            var selected = (e.State & TreeNodeStates.Selected) != 0;
            int y = e.Bounds.Y, h = e.Bounds.Height, right = _tree.ClientSize.Width;

            using (var brush = new SolidBrush(selected ? Blend(back, accent, 0.25) : back))
                g.FillRectangle(brush, 0, y, right, h);
            if (selected)
                using (var bar = new SolidBrush(accent))
                    g.FillRectangle(bar, 0, y, 3, h);

            int x = text.X;
            if (node.Nodes.Count > 0)
                DrawChevron(g, x - _tree.Indent / 2 - 1, y + h / 2, node.IsExpanded, dim);

            if (row == null)
            {
                TextRenderer.DrawText(g, node.Text, _nameFont, new Rectangle(x, y, right - x, h), fore, Flags);
                return;
            }

            var font = row.Kind == RowKind.Field ? _nameFont : _boldFont;
            var nameWidth = TextRenderer.MeasureText(g, row.Label, font, Size.Empty, Flags).Width;
            TextRenderer.DrawText(g, row.Label, font, new Rectangle(x, y, Math.Max(0, right - x), h), fore,
                Flags | TextFormatFlags.EndEllipsis);

            // values and message details line up past the longest field name; a component's follows its name
            var column = row.Kind == RowKind.Field || row.Kind == RowKind.Message
                ? Math.Max(x + nameWidth + 16, _tree.Indent * 4 + _fieldNameWidth + 24)
                : x + nameWidth + 12;
            var width = right - column - 6;
            if (width <= 8)
                return;

            if (row.Kind == RowKind.Field)
            {
                var valueWidth = TextRenderer.MeasureText(g, row.Value, _valueFont, Size.Empty, Flags).Width;
                TextRenderer.DrawText(g, row.Value, _valueFont, new Rectangle(column, y, width, h), accent,
                    Flags | TextFormatFlags.EndEllipsis);
                if (row.Units.Length > 0 && valueWidth + 14 < width)
                    TextRenderer.DrawText(g, row.Units, _nameFont,
                        new Rectangle(column + valueWidth + 8, y, width - valueWidth - 8, h), dim,
                        Flags | TextFormatFlags.EndEllipsis);
            }
            else if (row.Detail.Length > 0)
            {
                TextRenderer.DrawText(g, row.Detail, _nameFont, new Rectangle(column, y, width, h), dim,
                    Flags | TextFormatFlags.EndEllipsis);
            }
        }

        private static void DrawChevron(Graphics g, int cx, int cy, bool expanded, Color color)
        {
            var state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(color, 1.6f))
            {
                var points = expanded
                    ? new[] {new PointF(cx - 4, cy - 2), new PointF(cx, cy + 2), new PointF(cx + 4, cy - 2)}
                    : new[] {new PointF(cx - 2, cy - 4), new PointF(cx + 2, cy), new PointF(cx - 2, cy + 4)};
                g.DrawLines(pen, points);
            }

            g.Restore(state);
        }

        private static Color Blend(Color from, Color to, double amount)
        {
            return Color.FromArgb(
                (int) (from.R + (to.R - from.R) * amount),
                (int) (from.G + (to.G - from.G) * amount),
                (int) (from.B + (to.B - from.B) * amount));
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Deactivate();
                _timer.Dispose();
            }

            base.Dispose(disposing);

            // the tree's font, so after the tree
            if (disposing)
            {
                _nameFont.Dispose();
                _boldFont.Dispose();
                _valueFont.Dispose();
            }
        }

        private class InspectorTree : TreeView
        {
#if !LIB
            private const int TVM_SETEXTENDEDSTYLE = 0x1100 + 44;
            private const int TVS_EX_DOUBLEBUFFER = 0x0004;
            private const int WM_ERASEBKGND = 0x0014;

            [DllImport("user32.dll")]
            private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

            private bool _buffered;

            protected override void OnHandleCreated(EventArgs e)
            {
                base.OnHandleCreated(e);

                // .NET Framework's DoubleBuffered doesn't reach a native control's own painting, so each refresh
                // erased the tree and drew its rows on screen one by one: the tree buffers it itself
                try
                {
                    SendMessage(Handle, TVM_SETEXTENDEDSTYLE, (IntPtr) TVS_EX_DOUBLEBUFFER,
                        (IntPtr) TVS_EX_DOUBLEBUFFER);
                    _buffered = true;
                }
                catch (Exception)
                {
                    // not on Windows: as it was
                }
            }

            protected override void WndProc(ref Message m)
            {
                // the buffer paints the background with the rows
                if (m.Msg == WM_ERASEBKGND && _buffered)
                {
                    m.Result = (IntPtr) 1;
                    return;
                }

                base.WndProc(ref m);
            }
#endif
        }
    }
}
