using MissionPlanner.ArduPilot.Mavlink;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using static MAVLink;

namespace MissionPlanner.Controls
{
    public partial class VideoStreamSelector : CardWindow
    {

        public string gstreamer_pipeline = "";
        public (uint System, byte Component)? CameraAddress { get; private set; }

        private sealed class StreamChoice
        {
            public string Name { get; set; }
            public mavlink_video_stream_information_t Stream { get; set; }
            public (uint System, byte Component) Camera { get; set; }
        }
        public VideoStreamSelector()
        {
            InitializeComponent();
            BuildWindow();

            // Populate the combobox with the available video streams
            cmb_detectedstreams.DisplayMember = "Name";
            cmb_detectedstreams.ValueMember = "Stream";
            cmb_detectedstreams.DataSource = CameraProtocol.VideoStreams.Select(x => new StreamChoice
            {
                Name = System.Text.Encoding.UTF8.GetString(x.Value.name).Split('\0')[0],
                Stream = x.Value,
                Camera = (x.Key.Item1, x.Key.Item2)
            }).ToList();
        }

        private void BuildWindow()
        {
            cmb_detectedstreams.DropDownStyle = ComboBoxStyle.DropDownList;
            var streams = (ChoiceCell) Cell.Of(cmb_detectedstreams, 380);
            streams.Placeholder = "It reports none";
            var card = new SettingsCard(null, "Plays a stream the camera reports, or any other from its GStreamer pipeline.");
            card.Add(label1, streams);
            card.Add(label2, Cell.Of(txt_gstreamraw, 380));
            Page.Add(card, 0);

            var connect = (ButtonCell) Cell.Of(but_launch, 110);
            connect.Tone = ButtonTone.Main;
            SetUp(580, connect);
            AcceptButton = but_launch;
        }

        private void but_launch_Click(object sender, EventArgs e)
        {
            if(txt_gstreamraw.Text != "")
            {
                gstreamer_pipeline = txt_gstreamraw.Text;
                if (cmb_detectedstreams.SelectedItem is StreamChoice choice && gstreamer_pipeline == CameraProtocol.GStreamerPipeline(choice.Stream))
                    CameraAddress = choice.Camera;
                DialogResult = DialogResult.OK;
            }
            
            Close();
        }

        private void cmb_detectedstreams_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (cmb_detectedstreams.SelectedValue == null)
                return;
            txt_gstreamraw.Text = CameraProtocol.GStreamerPipeline((mavlink_video_stream_information_t)cmb_detectedstreams.SelectedValue);
        }
    }
}
