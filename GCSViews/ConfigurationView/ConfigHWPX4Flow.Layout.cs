using System;
using System.ComponentModel;
using System.Windows.Forms;
using MissionPlanner.Controls;
using MissionPlanner.Controls.Logs;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    // the page as cards: focus mode, and under it the sensor's picture once it sends one
    public partial class ConfigHWPX4Flow
    {
        private const string Leave = "Leave Focus Mode";

        private readonly PictureBox imagebox = new PictureBox {SizeMode = PictureBoxSizeMode.Zoom};
        private MyButton but_focusmode;
        private string _enter;
        private ActionCard _focus;
        private CardFrame _picture;

        private void BuildPage()
        {
            Name = "ConfigHWPX4Flow";
            var texts = new ComponentResourceManager(typeof(ConfigHWPX4Flow));
            string Text(string name) => texts.GetString(name + ".Text");

            _enter = Text("but_focusmode");
            but_focusmode = ActionCard.Button<MyButton>(_enter, () => but_focusmode_Click(but_focusmode, EventArgs.Empty));
            but_focusmode.Width = Math.Max(120, Math.Max(Look.ButtonWidth(_enter), Look.ButtonWidth(Leave)));
            _focus = new ActionCard("Focus the lens",
                "Point the sensor at something with fine detail, as far away as the ground will mostly be. In focus mode it sends only its picture, " +
                "sharper than it needs: loosen the lens's ring and turn the lens until the picture is sharp, then tighten the ring.", 0, but_focusmode);
            _picture = new CardFrame("What it sees", imagebox, 380) {Visible = false};

            var page = new CardPage(Text("label3"), "For the PX4Flow sensor itself, connected to this computer over USB in place of the vehicle.");
            page.Add(_focus, 20);
            page.Add(_picture);
            Controls.Add(page);
            Disposed += (s, e) => imagebox.Image?.Dispose();
        }

        private void ShowMode()
        {
            but_focusmode.Text = focusmode ? Leave : _enter;
            _focus.SetResult(!but_focusmode.Enabled ? "Connect to the sensor first."
                : focusmode && !_picture.Visible ? "Its picture shows here as it comes." : null,
                but_focusmode.Enabled ? StatusTone.Done : StatusTone.Warning);
        }
    }
}
