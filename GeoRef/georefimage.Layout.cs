using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using GMap.NET.WindowsForms;
using MissionPlanner.Controls;
using static MissionPlanner.Grid.SurveyCards;

namespace MissionPlanner.GeoRef
{
    // the window as the map of the flight and its photos, over what was done and the photo picked, and cards of settings beside it:
    // the designer's controls hold the values, off the window
    partial class Georefimage
    {
        private void BuildPage()
        {
            var page = new CardPage {Tight = true};
            page.Add(FilesCard(), 0);
            page.Add(MatchCard(), 8);
            page.Add(AltitudeCard(), 8);
            page.Add(FootprintCard(), 8);

            // the main one is the next to press
            var match = (ButtonCell) Cell.Of(BUT_doit, 0, "Finds where each photo was taken, and puts them on the map and in files beside them");
            var tag = (ButtonCell) Cell.Of(BUT_Geotagimages, 0, "Copies the photos matched to a folder called geotagged, with where they were taken in each");
            void ShowNext()
            {
                match.Tone = BUT_Geotagimages.Enabled ? ButtonTone.Quiet : ButtonTone.Main;
                tag.Tone = BUT_Geotagimages.Enabled ? ButtonTone.Main : ButtonTone.Quiet;
            }

            BUT_Geotagimages.EnabledChanged += (s, e) => ShowNext();
            ShowNext();
            var foot = new CellBar(page, match, Cell.Of(BUT_networklinkgeoref, 0, "Shows the photos matched in Google Earth"), tag) {Height = 44};

            pictureBox1.Paint += (s, e) =>
            {
                if (pictureBox1.ImageLocation == null)
                    Look.DrawLines(e.Graphics, "Click a photo on the map to see it here", Look.Text, Look.Dim(pictureBox1.BackColor), pictureBox1.ClientRectangle,
                        TextFormatFlags.HorizontalCenter);
            };
            myGMAP1.ScaleMode = ScaleModes.Fractional;
            WindowMap.LayOut(this, myGMAP1, page, foot, new CardGrid(200, new CardFrame(TXT_outputlog, 210), new CardFrame(pictureBox1, 210))
                {Tight = true, Shares = new[] {5, 3}});
            WindowMap.Fit(this, 1220, 780);
        }

        private static SettingsCard Card(string title, string about = null)
        {
            return new SettingsCard(title, about) {Tight = true};
        }

        private SettingsCard FilesCard()
        {
            var card = Card("Files");

            Cell PathOf(TextBox box)
            {
                var cell = (TextCell) Cell.Of(box, 150);
                cell.IsPath = true;
                cell.ToolTipWhen = () => box.Text;
                return cell;
            }

            card.Add("Flight log", PathOf(TXT_logfile), Cell.Of(BUT_browselog, 70));
            card.Add("Photos", PathOf(TXT_jpgdir), Cell.Of(BUT_browsedir, 70));
            return card;
        }

        private SettingsCard MatchCard()
        {
            // one of them is on while they are together
            var ways = new[] {RDIO_CAMMsgSynchro, RDIO_trigmsg, RDIO_TimeOffset};
            var group = new Panel();
            group.Controls.AddRange(ways);
            Disposed += (s, e) => group.Dispose();

            var card = Card("Matching the photos");
            card.Add("By", Cell.Choice(() => ways.Select((a, i) => new DropItem(a.Text, i)), () => Array.FindIndex(ways, a => a.Checked),
                a => ways[(int) a].Checked = true));
            void Explain()
            {
                card.About = RDIO_CAMMsgSynchro.Checked ? "The log has a CAM message for each photo the camera took, in the order of the files."
                    : RDIO_trigmsg.Checked ? "The log has a TRIG message for each time the camera was fired, in the order of the files."
                    : "Each photo is where the vehicle was at the time in its file, put right by how far the camera's clock was off.";
                card.LayOut();
            }

            foreach (var way in ways)
                way.CheckedChanged += (s, e) => Explain();
            Explain();

            Func<bool> cam = () => RDIO_CAMMsgSynchro.Checked, trig = () => RDIO_trigmsg.Checked, time = () => RDIO_TimeOffset.Checked;
            var estimate = Cell.Of(BUT_estoffset, 0, "Works it out from the first photos and the log");
            card.Add(label1, estimate, Number(TXT_offsetseconds, -1e6, 1e6, 2, "s")).VisibleWhen = time;
            Tick(card, chk_cammsg).VisibleWhen = time;
            card.Add(lbldrpstart, Number(num_dropfromstart, "photos")).VisibleWhen = () => !time();
            card.Add(label2, Number(num_dropend, "photos")).VisibleWhen = () => !time();
            card.Add(label3, Number(num_minshutter, "s", "One sooner than this after another is left out, as it is the same one reported twice")).VisibleWhen = cam;
            card.Add(label27, Number(TXT_shutterLag, 0, 100000, 0, "ms")).VisibleWhen = cam;
            Tick(card, chk_usegps2);
            return card;
        }

        private SettingsCard AltitudeCard()
        {
            var card = Card("Altitude in the photos");
            Tick(card, chk_camusegpsalt, "As the GPS had it, not the autopilot").VisibleWhen = () => RDIO_CAMMsgSynchro.Checked;
            Tick(card, chk_trigusergpsalt, "As the GPS had it, not the autopilot").VisibleWhen = () => RDIO_trigmsg.Checked;
            Tick(card, CHECK_AMSLAlt_Use, "Otherwise it is above home");
            Under(card.Add(label28, Number(txt_basealt, -1000, 10000, 1, "m")), () => !CHECK_AMSLAlt_Use.Checked).Hint = "Added to it";
            return card;
        }

        private SettingsCard FootprintCard()
        {
            var card = Card("Footprints in the KML", "How much of the ground a photo covers, as its camera sees it.");
            card.Add(label7, Number(num_vfov, "°"));
            card.Add(label8, Number(num_hfov, "°"));
            card.Add(label9, Number(num_camerarotation, "°", "How the camera is turned against the vehicle's nose"));
            return card;
        }
    }
}
