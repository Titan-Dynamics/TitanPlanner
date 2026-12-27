using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using MissionPlanner.Controls;
using MissionPlanner.Controls.Logs;
using MissionPlanner.Utilities;
using static DroneCAN.DroneCAN;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    /// <summary>
    /// How the DroneCAN page looks: a bar with the way to the bus and what there is to do with it, its nodes in a table over
    /// what they say, and beside them the one picked, with what can be done with it and its statistics. The designer's
    /// controls hold the values.
    /// </summary>
    public partial class ConfigDroneCAN
    {
        // this computer's, which is on the bus too
        private const byte OwnNode = 127;

        // a node says how it is once a second: one that hasn't for this many has gone, or doesn't get through
        private const int SilentAfter = 5;

        // the node picked is beside the tables where the page is this wide, and under them where it isn't
        private const int WideEnough = 1000, PaneWidth = 340;

        // the ways to the bus, the one that leaves the link to the vehicle as it is first
        private static readonly Dictionary<ConnectionTypes, string> Ways = new Dictionary<ConnectionTypes, string>
        {
            {ConnectionTypes.MAVLinkCAN1, "MAVLink, CAN 1"},
            {ConnectionTypes.MAVLinkCAN2, "MAVLink, CAN 2"},
            {ConnectionTypes.SLCAN, "SLCAN"},
            {ConnectionTypes.MCastCan1, "Multicast, CAN 1"},
            {ConnectionTypes.MCastCan2, "Multicast, CAN 2"}
        };

        private readonly CardWarning _notice = new CardWarning {Mild = true, Dock = DockStyle.Fill};
        private FieldBox _adapter;
        private SplitContainer _sides;
        private Orientation? _arranged;
        private SettingsCard _node, _noStatistics;
        private SettingsRow _unique;
        private SettingsTable _bus, _transfers;

        private DroneCANModel Picked => uAVCANModelBindingSource.Current as DroneCANModel;

        private ConnectionTypes Way => (ConnectionTypes) cmb_interfacetype.SelectedItem;

        private void BuildPage()
        {
            // off the page they have none of their choices without one
            cmb_interfacetype.BindingContext = cmb_networkinterface.BindingContext = new BindingContext();
            cmb_interfacetype.Format += (s, e) => e.Value = Ways[(ConnectionTypes) e.ListItem];
            cmb_interfacetype.DataSource = Ways.Keys.ToArray();
            var way = FieldBox.Of("Connect by", cmb_interfacetype);
            _adapter = FieldBox.Of("Network adapter", cmb_networkinterface);
            _adapter.Width = 220;

            CHK_checkupdate.Text = "Check for updates";
            chk_log.Text = "Log to a file";
            chk_canonclose.Text = "Exit SLCAN on leaving";
            var tips = new ToolTip(components);
            tips.SetToolTip(but_filter, Translations.Of("Which of the bus's messages the autopilot passes on. Fewer of them leave more of a slow link for the rest."));
            tips.SetToolTip(but_uavcaninspector, Translations.Of("Every message on the bus, by node, with its values and graphs of them"));
            tips.SetToolTip(CHK_checkupdate, Translations.Of("Looks for newer firmware for each node as it is found"));
            tips.SetToolTip(chk_log, Translations.Of("Saves what is on the bus to a .can file in the log folder, from when it is connected"));
            tips.SetToolTip(chk_canonclose, Translations.Of("Closes SLCAN on the port when you disconnect or leave this page, so it can be used for MAVLink again"));

            var bar = new ToolBarRow {Dock = DockStyle.Top, Name = "canBar"};
            bar.AddSettings(way, _adapter, ToolBarRow.Button(but_connect, 96), ToolBarRow.Tick(CHK_checkupdate),
                ToolBarRow.Tick(chk_log), ToolBarRow.Tick(chk_canonclose));
            bar.AddButtons(but_filter, but_uavcaninspector);
            but_filter.Width += MenuButton.ArrowRoom;
            but_connect.Margin = new Padding(0, but_connect.Margin.Top, 12, but_connect.Margin.Bottom);

            var notice = new Panel {Dock = DockStyle.Top, Padding = new Padding(8, 0, 8, 8), Height = 0};
            notice.Controls.Add(_notice);
            void FitNotice() => notice.Height = _notice.Text.Length == 0 ? 0 : _notice.HeightFor(notice.Width - 16) + 8;
            notice.SizeChanged += (s, e) => FitNotice();
            _notice.TextChanged += (s, e) => FitNotice();

            InitNodes();
            InitLog();
            InitMenu();

            // as large as it can be to start with, for the parts to have their least sizes
            var tables = new SplitContainer
            {
                Size = new Size(1000, 600), Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, FixedPanel = FixedPanel.Panel2,
                Panel1MinSize = 90, Panel2MinSize = 60, SplitterDistance = 420
            };
            tables.Panel1.Controls.Add(myDataGridView1);
            tables.Panel2.Controls.Add(DGDebug);
            _sides = new SplitContainer {Size = new Size(1400, 800), Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel2, Panel2Collapsed = true};
            _sides.Panel1.Controls.Add(tables);
            _sides.Panel2.Controls.Add(BuildNode());
            _sides.SizeChanged += (s, e) => Arrange();
            SplitterBar.Apply(_sides, tables);

            Controls.Clear();
            Controls.Add(_sides);
            Controls.Add(notice);
            Controls.Add(bar);
        }

        #region The bus

        // the way used last, or the one there is to the bus from here
        private void ChooseWay()
        {
            if (!Enum.TryParse(Settings.Instance["dronecan_interface"], out ConnectionTypes way))
                way = MainV2.comPort.BaseStream?.IsOpen == true ? ConnectionTypes.MAVLinkCAN1 : ConnectionTypes.SLCAN;
            cmb_interfacetype.SelectedItem = way;
            ShowWay();
        }

        // what goes with the way to the bus, and with whether it is connected
        private void ShowWay()
        {
            // before the page is whole
            if (_adapter == null || _sides == null)
                return;

            var way = Way;
            _adapter.Visible = way == ConnectionTypes.MCastCan1 || way == ConnectionTypes.MCastCan2;
            chk_canonclose.Visible = way == ConnectionTypes.SLCAN;
            chk_log.Enabled = !isConnected;
            but_filter.Visible = way == ConnectionTypes.MAVLinkCAN1 || way == ConnectionTypes.MAVLinkCAN2;
            but_filter.Enabled = but_uavcaninspector.Enabled = isConnected;
            _notice.Text = way == ConnectionTypes.SLCAN
                ? "SLCAN takes over the link: MAVLink stops, and the vehicle is no longer connected. To connect to it again, leave this page " +
                  "and wait 2 seconds."
                : "";
            ShowNodes();
        }

        // in place of the nodes while there are none
        private string WhatToDo()
        {
            if (isConnected)
                return "Listening for nodes.\nIf none turns up, check the wiring and the power of the bus, and that the autopilot's CAN port is on.";

            switch (Way)
            {
                case ConnectionTypes.SLCAN:
                    return "Press Connect to find the nodes over SLCAN: those of the autopilot that is connected, or of a USB to CAN adapter on " +
                           "the port chosen at the top of the window.";
                case ConnectionTypes.MCastCan1:
                case ConnectionTypes.MCastCan2:
                    return "Press Connect to find the nodes of a bus that an autopilot or simulator sends over the network.";
                default:
                    return MainV2.comPort.BaseStream?.IsOpen == true
                        ? "Press Connect to find the nodes on the autopilot's CAN bus, over the link it is connected by."
                        : "Connect to the vehicle first, then press Connect here to find the nodes on its CAN bus.";
            }
        }

        #endregion

        #region The nodes

        private void InitNodes()
        {
            var table = TableLook.Of(myDataGridView1);
            table.EmptyText = WhatToDo;
            myDataGridView1.Dock = DockStyle.Fill;
            myDataGridView1.RowHeadersVisible = myDataGridView1.MultiSelect = myDataGridView1.AllowUserToResizeRows = false;
            myDataGridView1.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            // by their ID, as they are kept
            foreach (DataGridViewColumn column in myDataGridView1.Columns)
                column.SortMode = DataGridViewColumnSortMode.NotSortable;

            void Lay(DataGridViewColumn column, string heading, int width, Action<TableCell, DroneCANModel> draw = null)
            {
                column.HeaderText = heading;
                column.Width = width;
                if (draw != null)
                    table.Column(column).Draw = cell => draw(cell, allnodes[cell.Row]);
            }

            void Text(TableCell cell, string text, Color ink) => Look.DrawText(cell.Graphics, text, Look.Text, ink, cell.Bounds);

            Lay(iDDataGridViewTextBoxColumn, "ID", 46);
            iDDataGridViewTextBoxColumn.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            Lay(nameDataGridViewTextBoxColumn, "Name", 200, DrawName);
            nameDataGridViewTextBoxColumn.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            nameDataGridViewTextBoxColumn.MinimumWidth = 150;
            Lay(modeDataGridViewTextBoxColumn, "Mode", 124, (cell, node) =>
            {
                var (text, ink) = ModeNow(node, cell);
                Text(cell, text, ink);
            });
            Lay(healthDataGridViewTextBoxColumn, "Health", 74, (cell, node) => Text(cell, cell.Text,
                !IsHeard(node) ? Look.Dim(cell.Back) : node.Health == "OK" ? cell.Ink : node.Health == "Warning" ? Look.Warning : Look.Error));
            Lay(uptimeDataGridViewTextBoxColumn, "Running for", 90, (cell, node) => Text(cell, Lasting(node.Uptime), Look.Dim(cell.Back)));
            Lay(hardwareVersionDataGridViewTextBoxColumn, "Hardware", 78,
                (cell, node) => Text(cell, node.ID == OwnNode ? "" : cell.Text, Look.Dim(cell.Back)));
            Lay(SoftwareVersion, "Firmware", 116, DrawFirmware);
            // beside the table, with the rest of what the node picked says
            SoftwareCRC.Visible = false;
            Lay(Menu, "", 68);

            uAVCANModelBindingSource.CurrentChanged += (s, e) => ShowNode();
            myDataGridView1.CellDoubleClick += (s, e) =>
            {
                if (e.RowIndex >= 0 && e.ColumnIndex != Menu.Index && CanAsk)
                    menu_parameters_Click(s, e);
            };
            // what its menu is for is the node it is opened on
            myDataGridView1.CellMouseDown += (s, e) =>
            {
                if (e.Button == MouseButtons.Right && e.RowIndex >= 0)
                    uAVCANModelBindingSource.Position = e.RowIndex;
            };
        }

        // in the order of their IDs. The one picked stays so, unless that is only this computer
        private void AddNode(DroneCANModel node)
        {
            var picked = Picked == null || Picked.ID == OwnNode ? null : Picked;
            lock (allnodes)
            {
                int at = allnodes.FindIndex(a => a.ID > node.ID);
                allnodes.Insert(at < 0 ? allnodes.Count : at, node);
            }

            uAVCANModelBindingSource.ResetBindings(false);
            uAVCANModelBindingSource.Position = picked == null ? 0 : allnodes.IndexOf(picked);
            ShowNode();
        }

        // for the bus's thread, while others are added on the window's
        private DroneCANModel[] NodesOf(byte id)
        {
            lock (allnodes)
                return allnodes.Where(a => a.ID == id).ToArray();
        }

        private bool IsHeard(DroneCANModel node)
        {
            return isConnected && (DateTime.Now - node.LastHeard).TotalSeconds < SilentAfter;
        }

        // whether there is a node picked, on the bus, to have something done
        private bool CanAsk => isConnected && Picked != null && Picked.ID != OwnNode;

        private static string HealthOf(byte health)
        {
            switch (health)
            {
                case (byte) uavcan_protocol_NodeStatus.UAVCAN_PROTOCOL_NODESTATUS_HEALTH_OK:
                    return "OK";
                case (byte) uavcan_protocol_NodeStatus.UAVCAN_PROTOCOL_NODESTATUS_HEALTH_WARNING:
                    return "Warning";
                case (byte) uavcan_protocol_NodeStatus.UAVCAN_PROTOCOL_NODESTATUS_HEALTH_ERROR:
                    return "Error";
                default:
                    return "Critical";
            }
        }

        private static string ModeOf(byte mode)
        {
            switch (mode)
            {
                case (byte) uavcan_protocol_NodeStatus.UAVCAN_PROTOCOL_NODESTATUS_MODE_OPERATIONAL:
                    return "Operational";
                case (byte) uavcan_protocol_NodeStatus.UAVCAN_PROTOCOL_NODESTATUS_MODE_INITIALIZATION:
                    return "Starting";
                case (byte) uavcan_protocol_NodeStatus.UAVCAN_PROTOCOL_NODESTATUS_MODE_MAINTENANCE:
                    return "Maintenance";
                case (byte) uavcan_protocol_NodeStatus.UAVCAN_PROTOCOL_NODESTATUS_MODE_SOFTWARE_UPDATE:
                    return "Updating";
                case (byte) uavcan_protocol_NodeStatus.UAVCAN_PROTOCOL_NODESTATUS_MODE_OFFLINE:
                    return "Offline";
                default:
                    return "Mode " + mode;
            }
        }

        // what it said last, or that it has gone quiet
        private (string Text, Color Ink) ModeNow(DroneCANModel node, TableCell cell)
        {
            if (!isConnected)
                return ("Not connected", Look.Dim(cell.Back));
            if (!IsHeard(node))
                return ("Silent for " + Lasting(DateTime.Now - node.LastHeard), Look.Warning);
            return (node.Mode, node.Mode == "Operational" ? cell.Ink
                : node.Mode == "Updating" ? Look.AccentOn(cell.Back)
                : node.Mode == "Offline" ? Look.Error
                : Look.Warning);
        }

        private static string Lasting(TimeSpan time)
        {
            return (time.Days > 0 ? time.Days + " d " : "") +
                   time.ToString(time.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss", CultureInfo.InvariantCulture);
        }

        private static void DrawName(TableCell cell, DroneCANModel node)
        {
            bool own = node.ID == OwnNode, named = !own && node.Name != "?";
            Look.DrawText(cell.Graphics, own ? "This computer" : named ? node.Name : "Asking for its name...", named ? Look.RowName : Look.Text,
                named ? cell.Ink : Look.Dim(cell.Back), cell.Bounds);
        }

        // "1.4.8A3F2C1" is version 1.4, made from a commit
        private static (string Version, string Commit) PartsOf(string firmware)
        {
            var parts = (firmware ?? "").Split('.');
            return parts.Length < 3 ? (firmware ?? "", "") : (parts[0] + "." + parts[1], parts[2] == "0" ? "" : parts[2]);
        }

        private static void DrawFirmware(TableCell cell, DroneCANModel node)
        {
            // this computer says it has none
            if (node.ID == OwnNode)
                return;
            var version = PartsOf(node.SoftwareVersion).Version;
            Look.DrawText(cell.Graphics, version, Look.Text, cell.Ink, cell.Bounds);
            if (node.NewFirmware == null)
                return;

            // and the one there is for it
            int after = Look.WidthOf(version, Look.Text) + 4;
            Look.DrawText(cell.Graphics, "\u2192 " + node.NewFirmware, Look.Text, Look.AccentOn(cell.Back),
                new Rectangle(cell.Bounds.X + after, cell.Bounds.Y, Math.Max(0, cell.Bounds.Width - after), cell.Bounds.Height));
        }

        private void InitMenu()
        {
            ToolStripMenuItem Item(string text, EventHandler click)
            {
                var item = new ToolStripMenuItem(text);
                item.Click += click;
                return item;
            }

            menu_update.Text = "Update Firmware";
            menu_updatebeta.Text = "Update to Beta Firmware";
            menu_passthrough.Text = "GPS Over TCP: Here3";
            menu_passthrough4.Text = "GPS Over TCP: Here3+ or Here4";
            menu_passthrough.ToolTipText = menu_passthrough4.ToolTipText =
                "Has a program such as u-center reach the GPS in this node, through a TCP port of this computer";
            contextMenu1.Items.Clear();
            contextMenu1.Items.AddRange(new ToolStripItem[]
            {
                menu_parameters, Item("Files", menu_files_Click), new ToolStripSeparator(),
                menu_update, menu_updatebeta, Item("Update From a File...", menu_updatefile_Click), new ToolStripSeparator(),
                menu_passthrough, menu_passthrough4, new ToolStripSeparator(),
                menu_restart
            });
            contextMenu1.Opening += (s, e) =>
            {
                e.Cancel = Picked == null;
                foreach (var item in contextMenu1.Items.OfType<ToolStripMenuItem>())
                    item.Enabled = CanAsk;
            };
        }

        #endregion

        #region The node picked

        private Control BuildNode()
        {
            Cell Do(string text, EventHandler what, string tip, ButtonTone tone = ButtonTone.Quiet)
            {
                var cell = Cell.Button(text, () => what(this, EventArgs.Empty), tone);
                cell.EnabledWhen = () => CanAsk;
                cell.ToolTip = tip;
                return cell;
            }

            _node = new SettingsCard("Node") {Tight = true};
            _node.AddAcross(Do("Parameters", menu_parameters_Click, "Its settings, to see and change", ButtonTone.Main),
                Do("Update", menu_update_Click, "Finds its newest firmware on the internet and sends it. Right-click the node for other firmware."),
                Do("Files", menu_files_Click, "The files it has, where it has some"), Do("Restart", menu_restart_Click, "Starts it again"));

            void Detail(string name, Func<DroneCANModel, string> of)
            {
                string Now() => Picked == null ? "" : of(Picked) ?? "";
                _node.Add(name, new ValueCell(Now) {Live = true, Copies = true, VisibleWhen = () => Now().Length > 0});
            }

            Detail("Newer firmware", a => a.NewFirmware);
            Detail("Firmware", a =>
            {
                var (version, commit) = PartsOf(a.SoftwareVersion);
                return commit.Length == 0 ? version : version + ", " + commit;
            });
            // 0 is of one that doesn't say
            Detail("Firmware CRC", a => a.SoftwareCRC == 0 ? null : a.SoftwareCRC.ToString("X16"));
            Detail("Hardware", a => a.HardwareVersion);
            Detail("Vendor status code", a => a.VSC.ToString());
            var copy = Cell.Button("Copy", () => Clipboard.SetText(Picked.HardwareUID));
            copy.VisibleWhen = () => !string.IsNullOrEmpty(Picked?.HardwareUID);
            _unique = _node.Add("Unique ID", copy);

            const TextFormatFlags right = TextFormatFlags.Right;
            _noStatistics = new SettingsCard("Statistics", "This node doesn't send any. One that runs ArduPilot does once bit 2 of its DEBUG parameter is set.")
                {Tight = true};
            _bus = new SettingsTable {RowHeight = 24};
            _bus.AddColumn("On the bus", 110, 2).AddColumn("CAN 1", 70, 1, right).AddColumn("CAN 2", 70, 1, right).AddColumn("CAN 3", 70, 1, right);
            void Frames(string name, Func<dronecan_protocol_CanStats, long> count, bool wrong = false, string tip = null)
            {
                _bus.AddRow(new object[] {name}.Concat(Enumerable.Range(0, 3).Select(a => Counter(() =>
                    Picked != null && Picked.CanStats.TryGetValue((byte) a, out var now) ? count(now) : (long?) null, wrong, tip))).ToArray());
            }

            Frames("Received", a => a.rx_received);
            Frames("Receive errors", a => a.rx_errors, true);
            Frames("Receive overflows", a => a.rx_overflow, true);
            Frames("To be sent", a => a.tx_requests);
            Frames("Sent", a => a.tx_success, tip: "It counts to 65,535 and starts over");
            Frames("Rejected", a => a.tx_rejected, true);
            Frames("Send overflows", a => a.tx_overflow, true);
            Frames("Timed out", a => a.tx_timedout, true);
            Frames("Aborted", a => a.tx_abort, true);
            Frames("Bus off", a => a.busoff_errors, true);

            _transfers = new SettingsTable {RowHeight = 24};
            _transfers.AddColumn("In its messages", 150, 2).AddColumn("Frames", 70, 1, right);
            void Transfers(string name, Func<dronecan_protocol_Stats, long> count, bool wrong = false)
            {
                _transfers.AddRow(name, Counter(() => Picked?.Stats == null ? (long?) null : count(Picked.Stats), wrong));
            }

            Transfers("Received", a => a.rx_frames);
            Transfers("Sent", a => a.tx_frames);
            Transfers("Send errors", a => a.tx_errors, true);
            Transfers("Out of memory", a => a.rx_error_oom, true);
            Transfers("Internal errors", a => a.rx_error_internal, true);
            Transfers("Start missed", a => a.rx_error_missed_start, true);
            Transfers("Wrong toggle", a => a.rx_error_wrong_toggle, true);
            Transfers("Too short", a => a.rx_error_short_frame, true);
            Transfers("Wrong checksum", a => a.rx_error_bad_crc, true);
            Transfers("Ignored, for another node", a => a.rx_ignored_wrong_address);
            Transfers("Ignored, not wanted", a => a.rx_ignored_not_wanted);
            Transfers("Ignored, out of turn", a => a.rx_ignored_unexpected_tid);

            var pane = new CardPage {Tight = true};
            pane.Add(new CardGrid(300, _node, new CardStack(_noStatistics, _bus, _transfers) {Tight = true}) {Tight = true, Packed = true}, 0);
            return pane;
        }

        // in amber where it counts what went wrong, and some did
        private static Cell Counter(Func<long?> count, bool wrong, string tip = null)
        {
            return new ValueCell(() => count()?.ToString("N0", CultureInfo.InvariantCulture) ?? "")
            {
                Live = true, Right = true, VisibleWhen = () => count() != null, Ink = () => wrong && count() > 0 ? Look.Warning : Look.Ink, ToolTip = tip
            };
        }

        private void TakeStatistics(byte id, object message)
        {
            foreach (var node in NodesOf(id))
            {
                if (message is dronecan_protocol_CanStats bus)
                    node.CanStats[bus.@interface] = bus;
                else if (message is dronecan_protocol_Stats transfers)
                    node.Stats = transfers;
            }
        }

        // what the nodes said since
        private void ShowNodes()
        {
            myDataGridView1.Invalidate();
            ShowNode();
        }

        private void ShowNode()
        {
            var node = Picked;
            bool shown = node != null && node.ID != OwnNode;
            if (_sides.Panel2Collapsed == shown)
            {
                _sides.Panel2Collapsed = !shown;
                _arranged = null;
                Arrange();
            }

            if (!shown)
                return;

            var title = "Node " + node.ID;
            if (_node.Title != title)
                _node.Title = title;
            _node.About = node.Name == "?" ? "It hasn't said its name yet." : node.Name;
            _unique.Hint = node.HardwareUID;
            _bus.Visible = node.CanStats.Count > 0;
            _transfers.Visible = node.Stats != null;
            _noStatistics.Visible = node.CanStats.Count == 0 && node.Stats == null;
            foreach (var surface in new CellSurface[] {_node, _bus, _transfers})
                surface.RefreshLive();
        }

        private void Arrange()
        {
            if (_sides.Panel2Collapsed || _sides.Width <= 0 || _sides.Height <= 0)
                return;

            var way = _sides.Width >= WideEnough ? Orientation.Vertical : Orientation.Horizontal;
            if (_arranged == way)
                return;

            bool beside = way == Orientation.Vertical;
            try
            {
                _sides.Orientation = way;
                _sides.SplitterDistance = Math.Max(_sides.Panel1MinSize,
                    beside ? _sides.Width - PaneWidth - _sides.SplitterWidth : _sides.Height * 55 / 100);
                _arranged = way;
            }
            catch (Exception)
            {
                // too small to split: as it was
            }
        }

        #endregion

        #region What the nodes say

        private void InitLog()
        {
            var table = TableLook.Of(DGDebug);
            table.EmptyText = () => "What the nodes say shows here.";
            DGDebug.Dock = DockStyle.Fill;
            DGDebug.ReadOnly = true;
            DGDebug.RowHeadersVisible = DGDebug.AllowUserToResizeRows = false;
            DGDebug.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            // to be copied, once someone picks some: the table picks one itself as they come
            bool picked = false;
            DGDebug.MouseDown += (s, e) => picked = true;
            DGDebug.RowsAdded += (s, e) => LogStyle.Post(DGDebug, () =>
            {
                if (!picked)
                    DGDebug.ClearSelection();
            });

            // the last one, where it was added to the designer's
            var time = new DataGridViewTextBoxColumn {HeaderText = "Time", Width = 72, ReadOnly = true};
            DGDebug.Columns.Add(time);
            time.DisplayIndex = 0;
            foreach (DataGridViewColumn column in DGDebug.Columns)
                column.SortMode = DataGridViewColumnSortMode.NotSortable;
            Node.Width = 56;
            Node.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            Level.Width = 76;
            Source.Width = 130;
            UAVText.HeaderText = "Message";
            table.Column(time).Dim = table.Column(Source).Dim = true;
            table.Column(Level).Draw = cell =>
            {
                bool wrong = cell.Text == "3", warns = cell.Text == "2";
                Look.DrawText(cell.Graphics, wrong ? "Error" : warns ? "Warning" : cell.Text == "1" ? "Info" : "Debug", Look.Text,
                    wrong ? Look.Error : warns ? Look.Warning : Look.Dim(cell.Back), cell.Bounds);
            };
        }

        #endregion

        #region Which messages come

        // those this page goes by, which are let through to start with. 0 is those of nodes that have no ID yet
        private readonly HashSet<ushort> _wanted = new HashSet<ushort>
        {
            0,
            uavcan_protocol_NodeStatus.UAVCAN_PROTOCOL_NODESTATUS_DT_ID,
            uavcan_protocol_GetNodeInfo_req.UAVCAN_PROTOCOL_GETNODEINFO_REQ_DT_ID,
            uavcan_protocol_RestartNode_req.UAVCAN_PROTOCOL_RESTARTNODE_REQ_DT_ID,
            uavcan_protocol_param_GetSet_req.UAVCAN_PROTOCOL_PARAM_GETSET_REQ_DT_ID,
            uavcan_protocol_param_ExecuteOpcode_req.UAVCAN_PROTOCOL_PARAM_EXECUTEOPCODE_REQ_DT_ID,
            uavcan_protocol_file_BeginFirmwareUpdate_req.UAVCAN_PROTOCOL_FILE_BEGINFIRMWAREUPDATE_REQ_DT_ID,
            uavcan_protocol_file_Read_req.UAVCAN_PROTOCOL_FILE_READ_REQ_DT_ID,
            uavcan_protocol_file_GetInfo_req.UAVCAN_PROTOCOL_FILE_GETINFO_REQ_DT_ID,
            uavcan_protocol_dynamic_node_id_Allocation.UAVCAN_PROTOCOL_DYNAMIC_NODE_ID_ALLOCATION_DT_ID,
            uavcan_protocol_debug_LogMessage.UAVCAN_PROTOCOL_DEBUG_LOGMESSAGE_DT_ID
        };

        private bool _filtered;

        private IEnumerable<DropItem> FilterChoices()
        {
            yield return new DropItem("All messages") {Ticked = !_filtered};

            // a request and its answer have one ID
            string NameOf(Type type) => type.Name.EndsWith("_req") || type.Name.EndsWith("_res") ? type.Name.Substring(0, type.Name.Length - 4) : type.Name;
            bool apart = true;
            foreach (var message in MSG_INFO.Select(a => (Name: NameOf(a.type), Id: a.msgid)).Distinct().OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase))
            {
                yield return new DropItem(message.Name, message.Id)
                    {Ticked = _wanted.Contains(message.Id), Detail = message.Id.ToString(CultureInfo.InvariantCulture), Apart = apart};
                apart = false;
            }
        }

        // all of them on, or off for those ticked; ticking one turns to those ticked
        private void TakeChoice(DropItem choice)
        {
            if (choice.Value is ushort id)
            {
                _filtered = true;
                if (!_wanted.Remove(id))
                    _wanted.Add(id);
            }
            else
            {
                _filtered = !_filtered;
            }

            ((SecondaryButton) but_filter).On = _filtered;
            SendFilter();
        }

        // the autopilot keeps to it until it has another, whoever asks for the messages
        private void SendFilter()
        {
            if (!mavlinkCANRun)
                return;

            // 16 to a message: the first has them in place of those before, and the rest are added
            var ids = _filtered ? _wanted.OrderBy(a => a).ToArray() : new ushort[0];
            for (int i = 0; i == 0 || i < ids.Length; i += 16)
            {
                var some = ids.Skip(i).Take(16).ToArray();
                var how = i == 0 ? MAVLink.CAN_FILTER_OP.CAN_FILTER_REPLACE : MAVLink.CAN_FILTER_OP.CAN_FILTER_ADD;
                try
                {
                    MainV2.comPort.sendPacket(new MAVLink.mavlink_can_filter_modify_t(some.MakeSize(16), (byte) MainV2.comPort.sysidcurrent,
                            (byte) MainV2.comPort.compidcurrent, BusInUse, (byte) how, (byte) some.Length),
                        MainV2.comPort.sysidcurrent, (byte) MainV2.comPort.compidcurrent);
                }
                catch (Exception ex)
                {
                    Console.WriteLine(ex.ToString());
                }
            }
        }

        #endregion
    }
}
