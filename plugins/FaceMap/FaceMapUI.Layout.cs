using System;
using System.Collections.Generic;
using System.Windows.Forms;
using MissionPlanner.Controls;
using static MissionPlanner.Grid.SurveyCards;

namespace MissionPlanner
{
    // the window in the survey's look: the map over the benches seen from the side and the numbers, and beside it tabs of cards.
    // The designer's controls hold the values, off the window
    public partial class FaceMapUI
    {
        private readonly List<SettingsCard> _cards = new List<SettingsCard>();
        private SettingsCard _stats;

        private void BuildPage()
        {
            var survey = Pane(tabSimple, FaceCard(), PhotosCard(), MissionCard(), MapCard());
            Pane(tabGrid, PassesCard());
            Pane(tabCamera, TriggerCard(), LensCard());

            var open = Cell.Button("Open", LoadFaceMap);
            open.ToolTip = "Open a survey kept in a file (Ctrl-O)";
            var save = Cell.Button("Save", SaveFaceMap);
            save.ToolTip = "Keep this survey in a file (Ctrl-S)";
            var accept = (ButtonCell) Cell.Of(BUT_Accept, 0, "Puts the survey's waypoints after those of the mission in PLAN");
            accept.Tone = ButtonTone.Main;

            // the benches and what the camera sees of them, drawn as the settings change
            pictureBox1.BorderStyle = BorderStyle.None;
            WindowMap.LayOut(this, map, tabControl1, new CellBar(survey, open, save, accept) {Height = 44},
                new CardGrid(260, new CardFrame(pictureBox1, 230), _stats = StatsCard()) {Tight = true, Shares = new[] {4, 5}});
            WindowMap.Fit(this, 1260, 820);
        }

        private static CardPage Pane(TabPage tab, params SettingsCard[] cards)
        {
            var page = new CardPage {Tight = true};
            foreach (var card in cards)
                page.Add(card, card == cards[0] ? 0 : 8);
            tab.Controls.Clear();
            tab.Controls.Add(page);
            return page;
        }

        private SettingsCard Card(string title)
        {
            var card = new SettingsCard(title) {Tight = true};
            _cards.Add(card);
            return card;
        }

        private SettingsCard FaceCard()
        {
            var card = Card("Face");
            card.Add(label1, Number(NUM_BenchHeight, CurrentState.DistanceUnit));
            card.Add(label4, Number(NUM_angle, "°", "How steep it is: 90 is upright"));
            card.Add(label28, Number(NUM_Benches, null));
            card.Add(label7, Number(NUM_BermDepth, "m", "How far back the next bench stands"));
            card.Add(label6, Number(NUM_toeHeight, "m", "How high the foot of the lowest bench is"));
            Tick(card, CHK_facedirection).Cells[0].ToolTip = "Flies along the other side of the line drawn, facing back to it";
            return card;
        }

        private SettingsCard PhotosCard()
        {
            var card = Card("Photos");
            card.Add(label26, Camera(CMB_camera, "What the passes' distance, the photos' and the numbers under the map are worked out for",
                () => DomainUpDown1_ValueChanged(null, null)));
            card.Add(label2, Number(NUM_Distance, CurrentState.DistanceUnit));
            Func<bool> has = () => CMB_camera.Text != "";
            var up = Number(num_overlap, "%", "How much of a photo the one above it has too");
            var along = Number(num_sidelap, "%", "How much of a photo the next one along the line has too");
            up.EnabledWhen = along.EnabledWhen = has;
            card.Add(label8, up);
            card.Add(label15, along);
            Tick(card, CHK_camPitchUnlock, "Otherwise it looks straight at the face");
            Under(card.Add(label5, Number(NUM_cameraPitch, "°", "How far down it looks")));
            return card;
        }

        private SettingsCard MissionCard()
        {
            var card = Card("Mission");
            card.Add(label24, Number(NUM_UpDownFlySpeed, CurrentState.SpeedUnit, "What the times and the shutter under the map are worked out for"));
            Under(Tick(card, CHK_usespeed, "Otherwise it flies at the vehicle's own"));
            Tick(card, CHK_toandland);
            Under(Tick(card, CHK_toandland_RTL, "Otherwise it lands at home"), () => CHK_toandland.Checked);
            Tick(card, CHK_FollowPathHome);
            return card;
        }

        private SettingsCard MapCard()
        {
            var card = Card(groupBox4.Text);
            card.AddAcross(WithText(CHK_boundary), WithText(CHK_grid), WithText(CHK_markers));
            return card;
        }

        private SettingsCard PassesCard()
        {
            var card = Card(tabGrid.Text);
            card.Add(label43, Number(NUM_toepoint, "m")).WithHint("5 m at least");
            card.Add(label53, Number(NUM_toepoint_runs, null)).WithHint("With the camera further down each time");
            Tick(card, CHK_extraimages, "One before it turns at a corner and one after");
            Under(card.Add(LBL_copter_delay, Number(NUM_copter_delay, "s")), () => CHK_extraimages.Checked);
            return card;
        }

        private SettingsCard TriggerCard()
        {
            var card = Card(groupBox3.Text);
            AddTrigger(card, rad_trigdist, rad_digicam, rad_repeatservo, rad_do_set_servo, chk_stopstart);
            Func<bool> pulses = () => rad_repeatservo.Checked, held = () => rad_do_set_servo.Checked;
            card.Add(label16, Number(NUM_reptservo, null)).VisibleWhen = pulses;
            card.Add(label18, Number(num_reptpwm, "µs")).VisibleWhen = pulses;
            card.Add(label17, Number(NUM_repttime, "s")).VisibleWhen = pulses;
            card.Add(label42, Number(num_setservono, null)).VisibleWhen = held;
            card.Add(label39, Number(num_setservolow, "µs")).VisibleWhen = held;
            card.Add(label41, Number(num_setservohigh, "µs")).VisibleWhen = held;
            return card;
        }

        private SettingsCard LensCard()
        {
            var card = Card(groupBox2.Text);
            card.Add(label11, Number(NUM_focallength, "mm"));
            card.Add(label10, Number(TXT_senswidth, 0.1, 1000, 2, "mm"));
            card.Add(label9, Number(TXT_sensheight, 0.1, 1000, 2, "mm"));
            card.Add(label13, Number(TXT_imgwidth, 1, 100000, 0, "px"));
            card.Add(label14, Number(TXT_imgheight, 1, 100000, 0, "px"));
            card.AddAcross(Cell.Of(BUT_samplephoto, 0, "Reads the focal length and the image's size from a photo the camera took"),
                Cell.Of(BUT_save, 0, "Keeps these under a name in the list of cameras"));
            return card;
        }

        private SettingsCard StatsCard()
        {
            var card = new SettingsCard {Tight = true};
            bool Has() => grid != null && grid.Count > 0;
            bool HasCamera() => Has() && CMB_camera.Text != "";

            Cell Small(Label name, Label value, Func<bool> has, string toolTip = null)
            {
                var cell = Reading(name, value, has, toolTip);
                cell.Small = true;
                return cell;
            }

            card.AddAcross(Reading(label31, lbl_flighttime, Has, "At four fifths of the flying speed"), Reading(label23, lbl_distance, Has),
                Reading(label34, lbl_pictures, HasCamera));
            card.AddAcross(Small(label33, lbl_strips, Has), Small(label25, lbl_distbetweenlines, HasCamera),
                Small(label27, lbl_spacing, HasCamera), Small(label35, lbl_photoevery, HasCamera));
            card.AddAcross(Small(label30, lbl_footprint, HasCamera, "What a photo covers of the face"),
                Small(label29, lbl_grndres, HasCamera, "What a pixel covers on the face"),
                Small(label44, lbl_minshutter, HasCamera, "Any slower, and a photo is blurred by more than half a pixel"),
                Small(label36, lbl_turnrad, Has, "At a 35° bank"));
            card.AddAcross(Small(label22, lbl_initialalt, Has, "Of the first pass"),
                Small(label40, lbl_gndelev, Has, "The lowest and the highest ground under the lines, above sea level"));
            return card;
        }

        // after the passes are worked out
        private void ShowResults()
        {
            _stats.RefreshLive();
            foreach (var card in _cards)
                card.RefreshLive();
        }
    }
}
