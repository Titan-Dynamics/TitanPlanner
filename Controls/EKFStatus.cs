using System;
using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// How far the vehicle's position estimator (its EKF) finds its sensors from what it expects of them, and what it can tell
    /// of the vehicle now.
    /// </summary>
    public class EKFStatus : CardWindow
    {
        // a limit to look into it, and one past which its position can't be relied on
        private const double Doubtful = 0.5, Bad = 0.8;

        private static readonly (MAVLink.EKF_STATUS_FLAGS Flag, string Name, bool Needed)[] Estimates =
        {
            (MAVLink.EKF_STATUS_FLAGS.EKF_ATTITUDE, "Attitude", true),
            (MAVLink.EKF_STATUS_FLAGS.EKF_VELOCITY_HORIZ, "Horizontal speed", true),
            (MAVLink.EKF_STATUS_FLAGS.EKF_VELOCITY_VERT, "Vertical speed", false),
            (MAVLink.EKF_STATUS_FLAGS.EKF_POS_HORIZ_ABS, "Position on the map", true),
            (MAVLink.EKF_STATUS_FLAGS.EKF_POS_HORIZ_REL, "Position from where it started", false),
            (MAVLink.EKF_STATUS_FLAGS.EKF_POS_VERT_ABS, "Height", true),
            (MAVLink.EKF_STATUS_FLAGS.EKF_POS_VERT_AGL, "Height over the ground below", false),
            (MAVLink.EKF_STATUS_FLAGS.EKF_PRED_POS_HORIZ_ABS, "Position on the map, once armed", false),
            (MAVLink.EKF_STATUS_FLAGS.EKF_PRED_POS_HORIZ_REL, "Position from the start, once armed", false)
        };

        public EKFStatus()
        {
            var texts = new ComponentResourceManager(typeof(EKFStatus));
            Text = texts.GetString("$this.Text");

            var errors = new SettingsCard(null, "How far the sensors are from what the vehicle expects of them. Over 0.5 look into it; over 0.8 its position " +
                                                "can't be relied on.");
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
            var table = new SettingsTable {RowHeight = Look.RowHeight};
            table.AddColumn("What it can tell", 220, 1).AddColumn("", 90, 0, TextFormatFlags.Right);
            foreach (var (flag, name, needed) in Estimates)
                table.AddRow(name, new ValueCell(() => Is(flag) ? "Yes" : "No")
                    {Live = true, Right = true, Ink = () => Is(flag) ? Look.Ink : needed ? Look.Error : Look.Off(Look.Page)});

            // these are wrong when they are so
            void AddState(MAVLink.EKF_STATUS_FLAGS flag, string name)
            {
                table.AddRow(name, new ValueCell(() => Is(flag) ? "Yes" : "No")
                    {Live = true, Right = true, Ink = () => Is(flag) ? Look.Error : Look.Off(Look.Page)});
            }

            AddState(MAVLink.EKF_STATUS_FLAGS.EKF_CONST_POS_MODE, "Has no position to go by");
            AddState(MAVLink.EKF_STATUS_FLAGS.EKF_UNINITIALIZED, "Hasn't started yet");

            Page.Add(errors, 0);
            Page.Add(table, 8);
            SetUp(420);
            KeepShowing(null, 100);
        }
    }
}