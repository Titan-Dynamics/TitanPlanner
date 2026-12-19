using MissionPlanner.Comms;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Drawing;
using MissionPlanner.Utilities;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// The connection corner of the top bar, two rows of fields. Not connected: what to connect to (the port box), split for a
    /// network link's port number (TCP and UDP), over what that link needs, its baud rate (a serial port) or its address (TCP),
    /// or a box that is off for the rest. Connected: the vehicles (the vehicle list) over Link Stats in small
    /// (<see cref="LinkStatsButton"/>), which opens them. What the port fields hold is what TCP and UDP open with: the
    /// settings they read (TCP_host, TCP_port, UDP_port), their questions answered with those (<see cref="AnswerPrompts"/>).
    /// </summary>
    public partial class ConnectionControl : UserControl
    {
        /// <summary>
        /// While set, a TCP or UDP link opening takes what its fields hold (in the settings it asks with) as the answers to its
        /// questions, which aren't shown.
        /// </summary>
        public static volatile bool AnswerPrompts;

        private readonly TextField _port = new TextField(), _host = new TextField();
        private readonly ComboBox _off = new ComboBox {DropDownStyle = ComboBoxStyle.DropDownList, Enabled = false, TabStop = false};
        private readonly LinkStatsButton _stats = new LinkStatsButton();
        private bool _connected;

        public ConnectionControl()
        {
            InitializeComponent();
            this.linkLabel1.Click += (sender, e) =>
            {
                ShowLinkStats?.Invoke(this, EventArgs.Empty);
            };
            _stats.Click += (sender, e) => ShowLinkStats?.Invoke(this, EventArgs.Empty);
            Restyle();
        }

        // the designer's width, which the menu bar was made for, and two rows of boxes in its height
        private const int DesignWidth = 238;
        private const int RowHeight = 22;
        private const int RowGap = 3;
        // the port number beside the port box, and the room between them
        private const int PortWidth = 64, Gap = 6;

        // what TCP and UDP open with until something else is typed
        private const string DefaultTcpHost = "127.0.0.1", DefaultTcpPort = "5760", DefaultUdpPort = "14550";
        private bool ready, arranging;

        // MainV2 scales its controls to its font (AutoScaleMode.Font), this one's designer widths with them, to about
        // three quarters: the boxes keep to the widths that gives
        private float scaleX = 1;

        // what the port box can have that isn't a serial port: what has no baud rate
        private static readonly string[] NoBaud = {"UDP", "UDPCl", "TCP", "WS", "AUTO"};

        private enum Kinds
        {
            Serial,
            Tcp,
            Udp,
            Other
        }

        // what the port box has: an extra connection's label is one of the others
        private Kinds Kind
        {
            get
            {
                var port = cmb_Connection.Text ?? "";
                if (port.Equals("TCP", StringComparison.OrdinalIgnoreCase))
                    return Kinds.Tcp;
                if (port.Equals("UDP", StringComparison.OrdinalIgnoreCase))
                    return Kinds.Udp;
                if (port.Length == 0 || Array.Exists(NoBaud, name => string.Equals(name, port, StringComparison.OrdinalIgnoreCase)) ||
                    MainV2.instance?.ExtraConnectionList?.Any(a => a.Label == port) == true)
                    return Kinds.Other;
                return Kinds.Serial;
            }
        }

        /// <summary>
        /// The corner's look, nothing of what it does: the boxes as the app's fields are (<see cref="ComboLook"/>), in two even
        /// rows (Arrange).
        /// </summary>
        private void Restyle()
        {
            var font = new Font("Segoe UI", 8.25F);
            SuspendLayout();

            // the vehicles are picked, not typed
            cmb_sysid.DropDownStyle = ComboBoxStyle.DropDownList;
            foreach (var combo in new[] {cmb_Connection, cmb_Baud, cmb_sysid, _off})
            {
                combo.Font = font;
                ComboLook.SetHeight(combo, RowHeight);
            }

            // a port with the name MainV2 looked up as it read the ports: a lookup here (WMI, up to a second a port) would hold
            // the list up as it opens
            ComboLook.Apply(cmb_Connection, port => (port + " " + SerialPort.GetCachedNiceName(port.ToString())).Trim());
            ready = true;

            linkLabel1.Font = font;
            linkLabel1.Visible = false;

            // the fields in the boxes' font and colors, which they are drawn in beside them
            foreach (var field in new[] {_port, _host})
            {
                field.Font = font;
                field.Fill = () => cmb_Connection.BackColor;
                field.Ink = () => cmb_Connection.ForeColor;
            }

            // an empty one is the usual port or address
            _port.Hint = "Port";
            _host.Hint = "IP address";
            _port.Digits = true;
            _port.Changed += text =>
            {
                bool udp = Kind == Kinds.Udp;
                Settings.Instance[udp ? "UDP_port" : "TCP_port"] = text.Length > 0 ? text : udp ? DefaultUdpPort : DefaultTcpPort;
            };
            _host.Changed += text => Settings.Instance["TCP_host"] = text.Trim().Length > 0 ? text.Trim() : DefaultTcpHost;
            ComboLook.Hint(cmb_Baud, "Baud rate");
            _stats.Font = font;
            _stats.Fill = () => cmb_Connection.BackColor;
            _stats.Visible = false;
            Controls.AddRange(new Control[] {_port, _host, _off, _stats});

            // the second row and the port number for what the port box has
            cmb_Connection.TextChanged += (s, e) => ShowForPort();
            cmb_Connection.SelectedIndexChanged += (s, e) => ShowForPort();
            ShowForPort();

            MinimumSize = Size.Empty;
            Arrange();
            ResumeLayout(false);
        }

        protected override void ScaleControl(SizeF factor, BoundsSpecified specified)
        {
            if ((specified & BoundsSpecified.Width) != 0)
                scaleX *= factor.Width;
            base.ScaleControl(factor, specified);
        }

        // after a scale too: the boxes are scaled after this control, and lay out once they have been
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            Arrange();
        }

        // the boxes half as wide again as the designer's, for the names in them
        private const float Widen = 1.5f;

        private int Scaled(int designed)
        {
            return (int) Math.Round(designed * Widen * scaleX);
        }

        /// <summary>
        /// The two rows, at the designer's width as MainV2 scales it. Not connected: the port box, with the port number beside
        /// it for TCP and UDP, over the baud box (a serial port), the address (TCP) or a box that is off. Connected: the vehicles
        /// over Link Stats in small.
        /// </summary>
        private void Arrange()
        {
            if (arranging)
                return;
            arranging = true;
            try
            {
                if (!ready)
                    return;

                int width = Scaled(DesignWidth), second = RowHeight + RowGap;
                var kind = Kind;
                bool network = !_connected && (kind == Kinds.Tcp || kind == Kinds.Udp);

                cmb_Connection.Visible = !_connected;
                _port.Visible = network;
                cmb_Baud.Visible = !_connected && kind == Kinds.Serial;
                _host.Visible = !_connected && kind == Kinds.Tcp;
                _off.Visible = !_connected && kind != Kinds.Serial && kind != Kinds.Tcp;
                cmb_sysid.Visible = _stats.Visible = _connected;

                if (_connected)
                {
                    cmb_sysid.SetBounds(0, 0, width, RowHeight);
                    _stats.SetBounds(0, second, width, RowHeight);
                }
                else
                {
                    int port = network ? width - PortWidth - Gap : width;
                    cmb_Connection.SetBounds(0, 0, port, RowHeight);
                    _port.SetBounds(width - PortWidth, 0, PortWidth, RowHeight);
                    foreach (var below in new Control[] {cmb_Baud, _host, _off})
                        below.SetBounds(0, second, width, RowHeight);
                }

                Size = new Size(width, second + RowHeight);
            }
            finally
            {
                arranging = false;
            }
        }

        /// <summary>
        /// The second row and the port number for what the port box has, the fields holding what that link last opened with. Only
        /// what shows: what the boxes hold, and whether MainV2 has them enabled, stay as they are.
        /// </summary>
        private void ShowForPort()
        {
            var kind = Kind;
            if (kind == Kinds.Tcp)
            {
                _port.Text = Setting("TCP_port", DefaultTcpPort);
                _host.Text = Setting("TCP_host", DefaultTcpHost);
            }
            else if (kind == Kinds.Udp)
            {
                _port.Text = Setting("UDP_port", DefaultUdpPort);
            }

            Arrange();
        }

        private static string Setting(string key, string otherwise)
        {
            var value = Settings.Instance[key]?.ToString();
            return string.IsNullOrWhiteSpace(value) ? otherwise : value.Trim();
        }

        public event EventHandler ShowLinkStats;

        public ComboBox CMB_baudrate
        {
            get { return this.cmb_Baud; }
        }

        public ComboBox CMB_serialport
        {
            get { return this.cmb_Connection; }
        }


        /// <summary>
        /// Called from the main form - set whether we are connected or not currently.
        /// UI will be updated accordingly
        /// </summary>
        /// <param name="isConnected">Whether we are connected</param>
        public void IsConnected(bool isConnected)
        {
            cmb_Baud.Enabled = !isConnected;
            cmb_Connection.Enabled = !isConnected;
            if (_connected != isConnected)
            {
                _connected = isConnected;
                Arrange();
            }

            UpdateSysIDS();
        }

        private void ConnectionControl_MouseClick(object sender, MouseEventArgs e)
        {

        }

        public void UpdateSysIDS()
        {
            cmb_sysid.SelectedIndexChanged -= CMB_sysid_SelectedIndexChanged;

            var oldidx = cmb_sysid.SelectedIndex;

            cmb_sysid.Items.Clear();

            int selectidx = -1;

            var all = new List<port_sysid>();
            foreach (var port in MainV2.Comports.ToArray())
            {
                var list = port.MAVlist.GetRawIDS();

                foreach (ulong item in list)
                {
                    var temp = new port_sysid() { compid = (byte)item, sysid = (uint)(item >> 8), port = port };

                    // exclude GCS's from the list
                    if (temp.compid == (int)MAVLink.MAV_COMPONENT.MAV_COMP_ID_MISSIONPLANNER)
                        continue;

                    all.Add(temp);
                }
            }

            // by the vehicles' numbers, then their components', the links' order where those are alike: not as they were first
            // heard, which a swarm's are from the last
            foreach (var temp in all.OrderBy(a => a.sysid).ThenBy(a => a.compid))
            {
                var idx = cmb_sysid.Items.Add(temp);

                if (temp.port == MainV2.comPort && temp.sysid == MainV2.comPort.sysidcurrent && temp.compid == MainV2.comPort.compidcurrent)
                {
                    selectidx = idx;
                }
            }

            if (/*oldidx == -1 && */ selectidx != -1)
            {
                cmb_sysid.SelectedIndex = selectidx;
            }

            cmb_sysid.SelectedIndexChanged += CMB_sysid_SelectedIndexChanged;
        }

        internal struct port_sysid
        {
            internal MAVLinkInterface port;
            internal uint sysid;
            internal int compid;
        }

        private void CMB_sysid_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (cmb_sysid.SelectedItem == null)
                return;

            var temp = (port_sysid)cmb_sysid.SelectedItem;

            foreach (var port in MainV2.Comports)
            {
                if (port == temp.port)
                {
                    MainV2.comPort = port;
                    MainV2.comPort.sysidcurrent = temp.sysid;
                    MainV2.comPort.compidcurrent = temp.compid;

                    // the vehicles of a link are loaded in the background after the connect: one that is waiting
                    // goes to the front of that queue, and only one it can't load gets the download with the dialog
                    // Ctrl skips the parameters, the background download as well
                    var loading = Control.ModifierKeys == Keys.Control
                        ? (VehicleParamLoader.IsComplete(MainV2.comPort.MAV) ? ParamLoadState.Loaded : ParamLoadState.None)
                        : VehicleParamLoader.Instance.Prioritise(MainV2.comPort, temp.sysid, (byte) temp.compid);

                    if (loading == ParamLoadState.Loaded)
                    {
                        // what shows this vehicle's parameters reloads on this, as after a download
                        MainV2.comPort.OnParamListChanged();
                    }
                    else if ((loading == ParamLoadState.NeedsManual || loading == ParamLoadState.Failed ||
                              (loading == ParamLoadState.None &&
                               MainV2.comPort.MAV.param.TotalReceived < MainV2.comPort.MAV.param.TotalReported)) &&
                        /*MainV2.comPort.MAV.compid == (byte)MAVLink.MAV_COMPONENT.MAV_COMP_ID_AUTOPILOT1 && */
                        !(Control.ModifierKeys == Keys.Control))
                        MainV2.comPort.getParamList();

                    MainV2.View.Reload();
                }
            }
        }

        private void cmb_sysid_Format(object sender, ListControlConvertEventArgs e)
        {
            var temp = (port_sysid)e.Value;
            MAVLink.MAV_COMPONENT compid = (MAVLink.MAV_COMPONENT)temp.compid;
            string mavComponentHeader = "MAV_COMP_ID_";
            string mavComponentString = null;

            foreach (var port in MainV2.Comports)
            {
                if (port == temp.port)
                {
                    if (compid == (MAVLink.MAV_COMPONENT)1)
                    {
                        //use Autopilot type as displaystring instead of "FCS1"
                        mavComponentString = port.MAVlist[temp.sysid, temp.compid].aptype.ToString();
                    }
                    else
                    {
                        //use name from enum if it exists, use the component ID otherwise
                        mavComponentString = compid.ToString();
                        if (mavComponentString.Length > mavComponentHeader.Length)
                        {
                            //remove "MAV_COMP_ID_" header
                            mavComponentString = mavComponentString.Remove(0, mavComponentHeader.Length);
                        }

                        if (temp.port.MAVlist[temp.sysid, temp.compid].CANNode)
                            mavComponentString =
                                temp.compid + " " + temp.port.MAVlist[temp.sysid, temp.compid].VersionString;
                    }
                    // the vehicle's number first, where there are several, then what of it and on which link
                    var several = cmb_sysid.Items.Cast<port_sysid>().Select(a => a.sysid).Distinct().Skip(1).Any();
                    e.Value = (several ? temp.sysid + " \u00B7 " : "") + Words(mavComponentString) + " \u00B7 " +
                              temp.port.BaseStream.PortName;
                }
            }
        }

        private static readonly HashSet<string> Acronyms = new HashSet<string>
            {"ADSB", "CAN", "ESC", "GCS", "GPS", "IMU", "ODID", "OSD", "RC", "TXRX", "UART", "UAV", "UDP", "VTOL"};

        // an enum's name, such as FIXED_WING, as Fixed wing, but for acronyms and numbers; one written otherwise as it is
        private static string Words(string name)
        {
            if (name.Any(char.IsLower))
                return name.Replace('_', ' ');
            var words = name.Replace('_', ' ').Split(new[] {' '}, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < words.Length; i++)
            {
                var word = words[i];
                if (Acronyms.Contains(word.ToUpperInvariant()) || word.Any(char.IsDigit))
                    continue;
                word = word.ToLowerInvariant();
                words[i] = i == 0 ? char.ToUpperInvariant(word[0]) + word.Substring(1) : word;
            }

            return string.Join(" ", words);
        }
    }

    /// <summary>
    /// A text box in a field drawn as the boxes beside it are (<see cref="ComboLook"/>): the same fill, edge, outline under the
    /// pointer and with the keyboard, and its text where theirs is, so it takes a box's place to the pixel. Empty and not typed
    /// in, it shows its <see cref="Hint"/> there, as <see cref="PlaceholderTextBox"/> does: the text box hidden, back for a
    /// click or the keyboard.
    /// </summary>
    internal sealed class TextField : Control
    {
        private readonly TextBox _box = new TextBox {BorderStyle = BorderStyle.None, AutoSize = false, TabStop = true};
        private bool _hover, _setting;
        private string _hint;

        public TextField()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.IBeam;
            Controls.Add(_box);
            _box.GotFocus += (s, e) => Invalidate();
            _box.LostFocus += (s, e) =>
            {
                ShowBox();
                Invalidate();
            };
            _box.MouseEnter += (s, e) => SetHover(true);
            _box.MouseLeave += (s, e) => SetHover(ClientRectangle.Contains(PointToClient(MousePosition)));
            _box.TextChanged += (s, e) =>
            {
                if (_setting)
                    return;
                if (Digits)
                {
                    var digits = new string(_box.Text.Where(char.IsDigit).ToArray());
                    if (digits != _box.Text)
                    {
                        int at = Math.Max(0, _box.SelectionStart - (_box.Text.Length - digits.Length));
                        _box.Text = digits;
                        _box.SelectionStart = at;
                        return;
                    }
                }

                Changed?.Invoke(_box.Text);
            };
        }

        /// <summary>Its text as it is typed.</summary>
        public event Action<string> Changed;

        /// <summary>Only digits, as a port number.</summary>
        public bool Digits { get; set; }

        /// <summary>What it is for, shown in it while it is empty: "Port".</summary>
        public string Hint
        {
            get { return _hint; }
            set
            {
                _hint = value;
                ShowBox();
            }
        }

        // the text box while there is text or it is being typed in; the hint otherwise
        private void ShowBox(bool typing = false)
        {
            bool shown = typing || _box.Focused || _box.Text.Length > 0 || string.IsNullOrEmpty(Hint);
            if (_box.Visible != shown)
                _box.Visible = shown;
            Invalidate();
        }

        // the keyboard to it goes to its text box
        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            ShowBox(true);
            _box.Focus();
        }

        public Func<Color> Fill { get; set; }

        public Func<Color> Ink { get; set; }

        /// <summary>Its text, set without counting as typed.</summary>
        public override string Text
        {
            get { return _box.Text; }
            set
            {
                if (_box.Text == (value ?? ""))
                    return;
                _setting = true;
                _box.Text = value ?? "";
                _setting = false;
                ShowBox();
            }
        }

        protected override void OnFontChanged(EventArgs e)
        {
            base.OnFontChanged(e);
            _box.Font = Font;
            PerformLayout();
        }

        // the text where the boxes' is: in from the left as theirs, in the middle of the height
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            int high = _box.Font.Height;
            _box.SetBounds(6, (Height - high) / 2, Math.Max(0, Width - 12), high);
        }

        private void SetHover(bool hover)
        {
            if (hover == _hover)
                return;
            _hover = hover;
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            SetHover(true);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            SetHover(ClientRectangle.Contains(PointToClient(MousePosition)));
        }

        // anywhere on it is the text's
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            ShowBox(true);
            _box.Focus();
            _box.SelectAll();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var fill = Fill?.Invoke() ?? Look.FieldOn(Look.Behind(this));
            var ink = Ink?.Invoke() ?? Look.Ink;
            if (_box.BackColor != fill)
                _box.BackColor = fill;
            if (_box.ForeColor != ink)
                _box.ForeColor = ink;
            e.Graphics.Clear(Look.Behind(this));
            Look.DrawField(e.Graphics, ClientRectangle, fill, _hover, _box.Focused, Enabled);
            if (!_box.Visible && !string.IsNullOrEmpty(Hint))
                TextRenderer.DrawText(e.Graphics, Hint, Font, new Rectangle(6, 0, Math.Max(0, Width - 12), Height), Look.Dim(fill), Look.OneLine);
        }
    }
}
