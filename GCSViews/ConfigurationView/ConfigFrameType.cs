using MissionPlanner.ArduPilot;
using MissionPlanner.Controls;
using System;
using System.ComponentModel;
using System.Linq;
using System.Windows.Forms;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    /// <summary>
    /// Frame Type for a copter from before ArduCopter 3.5, whose firmware is for one class of frame, so only the type is
    /// picked: <see cref="ConfigFrameClassType"/>'s tiles of them.
    /// </summary>
    public class ConfigFrameType : MyUserControl, IActivate, IDeactivate
    {
        private readonly DefaultSettings configDefaultSettings1 = new DefaultSettings();
        private readonly PictureTile[] _tiles;

        public ConfigFrameType()
        {
            Name = "ConfigFrameType";
            var texts = new ComponentResourceManager(typeof(ConfigFrameType));

            // as the vehicle says its class: the rest are a quad's, or the Y6's
            var vehicle = MainV2.comPort.MAV.aptype;
            int own = (int) (vehicle == MAVLink.MAV_TYPE.HEXAROTOR ? motor_frame_class.MOTOR_FRAME_HEXA
                : vehicle == MAVLink.MAV_TYPE.OCTOROTOR ? motor_frame_class.MOTOR_FRAME_OCTA : motor_frame_class.MOTOR_FRAME_QUAD);
            const int quad = (int) motor_frame_class.MOTOR_FRAME_QUAD, y6 = (int) motor_frame_class.MOTOR_FRAME_Y6;
            _tiles = new[] {(Frame.X, own), (Frame.Plus, own), (Frame.H, quad), (Frame.V, quad), (Frame.VTail, quad), (Frame.Y, y6)}
                .Select(a =>
                {
                    var tile = ConfigFrameClassType.ShapeTile(a.Item2, (int) a.Item1, a.Item1 == Frame.X ? "Y6A too" : null);
                    tile.Click += (s, e) => DoChange(a.Item1);
                    return tile;
                }).ToArray();

            configDefaultSettings1.Title = texts.GetString("groupBox1.Text");
            configDefaultSettings1.OnChange += configDefaultSettings1_OnChange;

            var page = new CardPage(texts.GetString("groupBox2.Text"),
                "Where the motors are and how they are numbered. Restart the flight controller after changing it.");
            page.Add(new CardText(ConfigFrameClassType.ShapesAbout + ".", 9.5F, dim: true));
            page.Add(new CardGrid(ConfigFrameClassType.LeastTile, _tiles.ToArray<Control>()) {Tiled = true});
            page.Add(configDefaultSettings1, 20);
            Controls.Add(page);
        }

        public void Activate()
        {
            if (!MainV2.comPort.MAV.param.ContainsKey("FRAME"))
            {
                Enabled = false;
                return;
            }

            ShowFrame((Frame) (int) Math.Round(MainV2.comPort.MAV.param["FRAME"].Value));
        }

        public void Deactivate()
        {
            MainV2.comPort.giveComport = false;
        }

        private void configDefaultSettings1_OnChange(object sender, EventArgs e)
        {
            Activate();
        }

        private void ShowFrame(Frame frame)
        {
            foreach (var tile in _tiles)
                tile.Picked = (int) tile.Tag == (int) frame;
        }

        private void DoChange(Frame frame)
        {
            ShowFrame(frame);
            SetFrameParam(frame);
        }

        private void SetFrameParam(Frame frame)
        {
            // one that fails is reported, and the page shows what the vehicle has
            ParamWriteQueue.Write("FRAME", (int) frame, ok =>
            {
                if (!ok && !IsDisposed)
                    Activate();
            });
        }
    }
}
