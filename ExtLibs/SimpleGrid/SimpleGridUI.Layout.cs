using System;
using System.Windows.Forms;
using MissionPlanner.Controls;
using static MissionPlanner.Grid.SurveyCards;

namespace MissionPlanner.SimpleGrid
{
    // the window in the survey's look: the map over its numbers, and cards of settings beside it. The designer's controls hold the
    // values, off the window
    public partial class GridUI
    {
        private SettingsCard _lines, _stats;

        private void BuildPage()
        {
            _lines = new SettingsCard(groupBox6.Text) {Tight = true};
            _lines.Add(label1, Number(NUM_altitude, CurrentState.AltUnit));
            _lines.Add(label4, Number(NUM_angle, "°", "Which way the lines go. They start out along the area's longest side."));
            _lines.Add(label2, Number(NUM_Distance, "m"));
            CMB_startfrom.DropDownStyle = ComboBoxStyle.DropDownList;
            var start = (ChoiceCell) Cell.Of(CMB_startfrom, 176, "The corner the first line is nearest to");
            start.TextOf = StartText;
            _lines.Add(label6, start);
            _lines.Add(label5, Pair(NUM_overshoot, NUM_overshoot2)).WithHint("Past each line's end, out and back");
            _lines.Add(label24, Number(NUM_UpDownFlySpeed, CurrentState.SpeedUnit)).WithHint("Set at the start of the mission");
            Tick(_lines, CHK_internals);
            Under(_lines.Add(label3, Number(NUM_spacing, "m")), () => CHK_internals.Checked);

            var shown = new SettingsCard(groupBox4.Text) {Tight = true};
            shown.AddAcross(WithText(chk_boundary), WithText(chk_grid), WithText(chk_markers));

            var page = new CardPage {Tight = true};
            page.Add(_lines, 0);
            page.Add(shown, 8);

            var accept = (ButtonCell) Cell.Of(BUT_Accept, 0, "Puts the lines' waypoints after those of the mission in PLAN");
            accept.Tone = ButtonTone.Main;

            Func<bool> has = () => grid != null && grid.Count > 0;
            _stats = new SettingsCard {Tight = true};
            _stats.AddAcross(Reading(label22, lbl_area, has), Reading(label23, lbl_distance, has), Reading(label33, lbl_strips, has),
                Reading(label25, lbl_distbetweenlines, has));

            WindowMap.LayOut(this, map, page, new CellBar(page, accept) {Height = 44}, _stats);
            WindowMap.Fit(this, 1120, 700);
        }

        // after the lines are worked out
        private void ShowResults()
        {
            _stats.About = grid.Count > 0 ? null : "No line crosses the area: bring the lines closer together, or make the area larger.";
            _stats.RefreshLive();
        }
    }
}
