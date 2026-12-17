using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using MissionPlanner.Controls;
using MissionPlanner.Controls.Logs;
using ZedGraph;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    // the page as cards: the steps to take beside what is measured meanwhile, and the graph of it
    public partial class ConfigCompassMot
    {
        // how many of the vehicle's messages show
        private const int Messages = 5;

        private readonly ThemedGraph zedGraphControl1 = new ThemedGraph();
        private readonly Timer timer1 = new Timer {Interval = 200};
        private SettingsCard _steps, _now;
        private SettingsRow _finish, _says;

        private void BuildPage()
        {
            Name = "ConfigCompassMot";
            _steps = new SettingsCard("Calibrate");
            _finish = _steps.Add(() => incompassmot ? "Raise the throttle to 50–75%, then lower it" : "Throttle all the way down",
                new ButtonCell(() => "Start", StartCompassMot) {Tone = ButtonTone.Main, Width = 90, VisibleWhen = () => !incompassmot},
                new ButtonCell(() => "Finish", FinishCompassMot) {Tone = ButtonTone.Main, Width = 90, VisibleWhen = () => incompassmot});

            string Reading(Func<MAVLink.mavlink_compassmot_status_t, string> text) => _status == null ? "–" : text(_status.Value);
            _now = new SettingsCard("Readings");
            _now.AddAcross(new ReadingCell("Throttle", () => Reading(a => (a.throttle / 10.0).ToString("0") + "%")),
                new ReadingCell("Current", () => Reading(a => a.current.ToString("0.0") + " A")),
                new ReadingCell("Interference", () => Reading(a => a.interference + "%")));
            _now.Add("Compensation", Cell.Value(() => Reading(a =>
                $"{a.CompensationX:0.00}   {a.CompensationY:0.00}   {a.CompensationZ:0.00}")));
            _says = _now.Add("Messages");

            var page = new CardPage("Compass/Motor Calibration", "Measure the motors' effect on the compass");
            page.Add(new CardWarning {Text = "The motors spin. Reverse the props or tie the vehicle down."}, 16);
            page.Add(new CardGrid(400, _steps, _now));
            page.Add(new CardFrame(zedGraphControl1, 230, "By throttle"));
            Controls.Add(page);

            timer1.Tick += timer1_Tick;
            Disposed += (s, e) => timer1.Dispose();
        }

        private void ShowRunning(string wrong = null)
        {
            interference.Line.Color = GraphLook.Lines[0];
            current.Line.Color = GraphLook.Lines[1];
            // the current's scale, at the right, as the graph's look has the one at the left
            var pane = zedGraphControl1.GraphPane;
            pane.Y2Axis.Color = pane.YAxis.Color;
            pane.Y2Axis.MajorTic.Color = pane.YAxis.MajorTic.Color;
            pane.Y2Axis.MinorTic.Color = pane.YAxis.MinorTic.Color;
            // each keeps its own angle
            foreach (var (to, from) in new[] {(pane.Y2Axis.Scale.FontSpec, pane.YAxis.Scale.FontSpec), (pane.Y2Axis.Title.FontSpec, pane.YAxis.Title.FontSpec)})
            {
                to.Family = from.Family;
                to.Size = from.Size;
                to.IsBold = from.IsBold;
                to.FontColor = from.FontColor;
            }

            _finish.Hint = wrong;
            _finish.Tone = wrong == null ? StatusTone.Info : StatusTone.Error;
            _steps.LayOut();
            zedGraphControl1.Invalidate();
        }

        private void ShowMessages(List<string> messages)
        {
            _says.Hint = messages.Count == 0 ? null : string.Join("\n", messages.Skip(messages.Count - Messages));
            _says.Tone = messages.Contains(Failed) ? StatusTone.Error : messages.Contains(Succeeded) ? StatusTone.Done : StatusTone.Info;
        }
    }
}
