using MissionPlanner.Controls;
using MissionPlanner.Controls.Logs;
using MissionPlanner.Utilities;
using System;
using System.Drawing;
using System.Windows.Forms;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    public partial class ConfigHWPX4Flow : MyUserControl, IActivate, IDeactivate
    {
        bool focusmode = false;

        OpticalFlow _flow = null;

        public ConfigHWPX4Flow()
        {
            BuildPage();
        }

        public void Activate()
        {
            bool open = MainV2.comPort.BaseStream?.IsOpen == true || MainV2.comPort.logreadmode;
            but_focusmode.Enabled = open;
            ShowMode();
            if (!open)
                return;

            _flow = new OpticalFlow(MainV2.comPort, MainV2.comPort.sysidcurrent,
                (byte)MainV2.comPort.compidcurrent);

            // setup bitmap to screen
            _flow.newImage += (s, eh) =>
            {
                var image = eh.Image.ToSKImage().ToBitmap();
                LogStyle.Post(this, () => ShowPicture(image));
            };
        }

        private void but_focusmode_Click(object sender, EventArgs e)
        {
            focusmode = !focusmode;
            _flow.CalibrationMode(focusmode);
            ShowMode();
        }

        public void Deactivate()
        {
            if (_flow != null)
            {
                _flow.CalibrationMode(false);
                _flow.Close();
                _flow = null;
            }

            focusmode = false;
        }

        private void ShowPicture(Image image)
        {
            var was = imagebox.Image;
            imagebox.Image = image;
            _picture.Visible = true;
            was?.Dispose();
        }
    }
}
