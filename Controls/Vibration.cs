using System;
using System.ComponentModel;
using System.Drawing;

namespace MissionPlanner.Controls
{
    /// <summary>How much the vehicle's accelerometers shake, along each axis, and how often each has hit its limit.</summary>
    public class Vibration : CardWindow
    {
        // a limit to look into it, and one past which the position and height go wrong
        private const double Doubtful = 30, Bad = 60;

        public Vibration()
        {
            var texts = new ComponentResourceManager(typeof(Vibration));
            Text = texts.GetString("$this.Text");

            var shakes = new SettingsCard(null, "Under 30 is fine. Over 60 the vehicle can lose its height and position.");
            void Add(string label, Func<float> value)
            {
                var bar = Cell.Bar(() => value(), 0, 90, () => "");
                bar.Marks = () => new[] {Doubtful, Bad};
                bar.Tint = () => value() > Bad ? Look.Error : value() > Doubtful ? Look.Warning : (Color?) null;
                shakes.Add(texts.GetString(label + ".Text"), bar, new ValueCell(() => value().ToString("0")) {Live = true, Width = 36});
            }

            Add("label3", () => MainV2.comPort.MAV.cs.vibex);
            Add("label4", () => MainV2.comPort.MAV.cs.vibey);
            Add("label5", () => MainV2.comPort.MAV.cs.vibez);

            var clips = new SettingsCard(texts.GetString("label8.Text"), "How often each accelerometer has hit its limit. It should stay at 0 in flight, but " +
                                                                        "for a few as it lands.");
            void AddClips(string label, Func<uint> count)
            {
                clips.Add(texts.GetString(label + ".Text"),
                    new ValueCell(() => count().ToString()) {Live = true, Ink = () => count() > 0 ? Look.Warning : Look.Ink});
            }

            AddClips("label2", () => MainV2.comPort.MAV.cs.vibeclip0);
            AddClips("label7", () => MainV2.comPort.MAV.cs.vibeclip1);
            AddClips("label6", () => MainV2.comPort.MAV.cs.vibeclip2);

            Page.Add(shakes, 0);
            Page.Add(clips, 8);
            SetUp(380);
            KeepShowing(null, 100);
        }
    }
}