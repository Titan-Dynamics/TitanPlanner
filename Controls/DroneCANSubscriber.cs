using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using DroneCAN;
using MissionPlanner.Utilities;
using System.Linq;
using DroneCAN;

namespace MissionPlanner.Controls
{
    public class DroneCANSubscriber: MyUserControl, IActivate, IDeactivate
    {
        private ComboBox cmb_msg;
        private NumericUpDown num_lines;
        private TextBox txt_packet;
        private string selectedmsgid;
        private DroneCAN.DroneCAN can;
        private string targettype;
        private readonly Timer _timer = new Timer {Interval = 1000};

        /// <param name="selectedmsgid">The inspector's selection: node/message/field.</param>
        /// <param name="message">The kind of message written out at first, by its name.</param>
        public DroneCANSubscriber(DroneCAN.DroneCAN can, string selectedmsgid, string message = null)
        {
            this.selectedmsgid = selectedmsgid;
            this.can=can;
            targettype = message;
            InitializeComponent();
            LayOut();
            _timer.Tick += (sender, e) => AddSeen();
        }

        // the kind of message and how many lines are kept in a bar over the messages
        private void LayOut()
        {
            Text = "DroneCAN messages";
            Size = new Size(620, 560);
            MinimumSize = new Size(380, 260);

            var message = FieldBox.Of("Message", cmb_msg);
            message.Width = 320;
            num_lines.Minimum = 10;
            num_lines.Increment = 100;
            num_lines.Font = MapButton.TextFont;
            num_lines.Width = 80;
            num_lines.Margin = new Padding(0, (FieldBox.FieldHeight - num_lines.Height) / 2, 0, 0);
            var lines = new Label
            {
                Text = "Lines kept", AutoSize = false, Font = MapButton.TextFont, TextAlign = ContentAlignment.MiddleLeft,
                Margin = new Padding(12, 0, 6, 0)
            };
            lines.Size = new Size(TextRenderer.MeasureText(lines.Text, lines.Font).Width, FieldBox.FieldHeight);
            var bar = new ToolBarRow {Dock = DockStyle.Top};
            bar.AddSettings(message, lines, num_lines);

            txt_packet.Dock = DockStyle.Fill;
            txt_packet.ReadOnly = true;
            txt_packet.WordWrap = false;
            txt_packet.BorderStyle = BorderStyle.None;
            txt_packet.Font = new Font("Consolas", 9F);

            Controls.Clear();
            Controls.Add(txt_packet);
            Controls.Add(bar);
        }

        // the kinds of message heard, in name order, to pick from
        private void AddSeen()
        {
            List<string> seen;
            lock (msgtypes)
                seen = msgtypes.OrderBy(a => a, StringComparer.Ordinal).ToList();
            if (seen.SequenceEqual(cmb_msg.Items.Cast<string>()))
                return;

            var picked = targettype;
            cmb_msg.Items.Clear();
            cmb_msg.Items.AddRange(seen.ToArray());
            cmb_msg.SelectedItem = picked;
            targettype = picked;
        }



        private void InitializeComponent()
        {
            this.cmb_msg = new System.Windows.Forms.ComboBox();
            this.num_lines = new System.Windows.Forms.NumericUpDown();
            this.txt_packet = new System.Windows.Forms.TextBox();
            ((System.ComponentModel.ISupportInitialize)(this.num_lines)).BeginInit();
            this.SuspendLayout();
            // 
            // cmb_msg
            // 
            this.cmb_msg.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left) 
            | System.Windows.Forms.AnchorStyles.Right)));
            this.cmb_msg.FormattingEnabled = true;
            this.cmb_msg.Location = new System.Drawing.Point(124, 3);
            this.cmb_msg.Name = "cmb_msg";
            this.cmb_msg.Size = new System.Drawing.Size(221, 21);
            this.cmb_msg.TabIndex = 0;
            this.cmb_msg.SelectedIndexChanged += new System.EventHandler(this.cmb_msg_SelectedIndexChanged);
            // 
            // num_lines
            // 
            this.num_lines.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.num_lines.Location = new System.Drawing.Point(351, 4);
            this.num_lines.Maximum = new decimal(new int[] {
            10000,
            0,
            0,
            0});
            this.num_lines.Name = "num_lines";
            this.num_lines.Size = new System.Drawing.Size(61, 20);
            this.num_lines.TabIndex = 1;
            this.num_lines.Value = new decimal(new int[] {
            100,
            0,
            0,
            0});
            // 
            // txt_packet
            // 
            this.txt_packet.Anchor = ((System.Windows.Forms.AnchorStyles)((((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Bottom) 
            | System.Windows.Forms.AnchorStyles.Left) 
            | System.Windows.Forms.AnchorStyles.Right)));
            this.txt_packet.Location = new System.Drawing.Point(3, 30);
            this.txt_packet.Multiline = true;
            this.txt_packet.Name = "txt_packet";
            this.txt_packet.ScrollBars = System.Windows.Forms.ScrollBars.Both;
            this.txt_packet.Size = new System.Drawing.Size(409, 299);
            this.txt_packet.TabIndex = 2;
            // 
            // UAVCANSubscriber
            // 
            this.Controls.Add(this.txt_packet);
            this.Controls.Add(this.num_lines);
            this.Controls.Add(this.cmb_msg);
            this.Name = "UAVCANSubscriber";
            this.Size = new System.Drawing.Size(419, 337);
            ((System.ComponentModel.ISupportInitialize)(this.num_lines)).EndInit();
            this.ResumeLayout(false);
            this.PerformLayout();

        }

        private void cmb_msg_SelectedIndexChanged(object sender, System.EventArgs e)
        {
            targettype = cmb_msg.Text;
        }

        public void Activate()
        {
            cmb_msg.Items.Clear();
            // the kind picked shows before it is heard
            if (!string.IsNullOrEmpty(targettype))
                lock (msgtypes)
                    if (!msgtypes.Contains(targettype))
                        msgtypes.Add(targettype);
            AddSeen();

            can.MessageReceived += Can_MessageReceived;
            _timer.Start();
        }

        List<string> msgtypes = new List<string>();

        // on the bus's thread
        private void Can_MessageReceived(CANFrame frame, object msg, byte transferID)
        {
            var name = msg.GetType().Name;
            if (name == targettype)
            {
                // the node that sent it and when, over what it says
                var item = "Node " + frame.SourceNode + ", " + DateTime.Now.ToString("HH:mm:ss.fff") + "\n" +
                           msg.ToJSON(Newtonsoft.Json.Formatting.Indented);
                this.BeginInvokeIfRequired(()=>{
                    var lines = item.Split(new char[] {'\n' ,'\r'}, System.StringSplitOptions.RemoveEmptyEntries);

                    var newlines = txt_packet.Lines.OfType<string>().ToList();
                    newlines.AddRange(lines);
                    // the newest, as many as are kept, and in view
                    txt_packet.Lines = newlines.Skip(Math.Max(0, newlines.Count - (int) num_lines.Value)).ToArray();
                    txt_packet.SelectionStart = txt_packet.TextLength;
                    txt_packet.ScrollToCaret();
                });
            }

            lock (msgtypes)
                if (!msgtypes.Contains(name))
                    msgtypes.Add(name);
        }

        public void Deactivate()
        {
            _timer.Stop();
            can.MessageReceived -= Can_MessageReceived;
        }
    }
}