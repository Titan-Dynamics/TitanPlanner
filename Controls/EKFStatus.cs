using System;
using System.ComponentModel;
using System.Drawing;
using System.Linq;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// The vehicle's position estimator (its EKF): how far its sensors are from what it expects of them, which of its estimates
    /// are good, as status lights, and what is wrong with it.
    /// </summary>
    public class EKFStatus : CardWindow
    {
        // a limit to look into it, and one past which its position can't be relied on
        private const double Doubtful = 0.5, Bad = 0.8;

        // its estimates, and whether one missing is wrong (red) or only not in use (dim)
        private static readonly (MAVLink.EKF_STATUS_FLAGS Flag, string Name, bool Needed)[] Estimates =
        {
            (MAVLink.EKF_STATUS_FLAGS.EKF_ATTITUDE, "Attitude", true),
            (MAVLink.EKF_STATUS_FLAGS.EKF_VELOCITY_HORIZ, "Horizontal velocity", true),
            (MAVLink.EKF_STATUS_FLAGS.EKF_VELOCITY_VERT, "Vertical velocity", false),
            (MAVLink.EKF_STATUS_FLAGS.EKF_POS_HORIZ_ABS, "Absolute position", true),
            (MAVLink.EKF_STATUS_FLAGS.EKF_POS_HORIZ_REL, "Relative position", false),
            (MAVLink.EKF_STATUS_FLAGS.EKF_POS_VERT_ABS, "Altitude", true),
            (MAVLink.EKF_STATUS_FLAGS.EKF_POS_VERT_AGL, "Height above ground", false),
            (MAVLink.EKF_STATUS_FLAGS.EKF_PRED_POS_HORIZ_ABS, "Predicted absolute position", false),
            (MAVLink.EKF_STATUS_FLAGS.EKF_PRED_POS_HORIZ_REL, "Predicted relative position", false)
        };

        // what is wrong while it is set
        private static readonly (MAVLink.EKF_STATUS_FLAGS Flag, string Name)[] Faults =
        {
            (MAVLink.EKF_STATUS_FLAGS.EKF_UNINITIALIZED, "Not initialized"),
            (MAVLink.EKF_STATUS_FLAGS.EKF_CONST_POS_MODE, "Constant position mode"),
            (MAVLink.EKF_STATUS_FLAGS.EKF_GPS_GLITCHING, "GPS glitching")
        };

        public EKFStatus()
        {
            var texts = new ComponentResourceManager(typeof(EKFStatus));
            Text = texts.GetString("$this.Text");

            var faults = new CardWarning();
            var errors = new SettingsCard();
            void Add(string label, Func<float> value)
            {
                var bar = Cell.Bar(() => value(), 0, 1, () => "");
                bar.Marks = () => new[] {Doubtful, Bad};
                bar.Tint = () => value() > Bad ? Look.Error : value() > Doubtful ? Look.Warning : (Color?) null;
                errors.Add(texts.GetString(label + ".Text"), bar, new ValueCell(() => value().ToString("0.00")) {Live = true, Width = 36});
            }

            Add("label2", () => MainV2.comPort.MAV.cs.ekfvelv);
            Add("label3", () => MainV2.comPort.MAV.cs.ekfposhor);
            Add("label4", () => MainV2.comPort.MAV.cs.ekfposvert);
            Add("label5", () => MainV2.comPort.MAV.cs.ekfcompv);
            Add("label6", () => MainV2.comPort.MAV.cs.ekfteralt);

            bool Is(MAVLink.EKF_STATUS_FLAGS flag) => (MainV2.comPort.MAV.cs.ekfflags & (int) flag) != 0;
            var estimates = new SettingsCard();
            estimates.AddAcross(new LightsCell(Estimates.Select(a =>
                (a.Name, (Func<Light>) (() => Is(a.Flag) ? Light.Good : a.Needed ? Light.Bad : Light.Off))).ToArray()));

            Page.Add(faults, 0);
            Page.Add(errors, 8);
            Page.Add(estimates, 8);
            SetUp(420);
            KeepShowing(() =>
            {
                var wrong = string.Join(" \u00b7 ", Faults.Where(a => Is(a.Flag)).Select(a => a.Name));
                if (faults.Text != wrong)
                    faults.Text = wrong;
            }, 100);
        }
    }
}
