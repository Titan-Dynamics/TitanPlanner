using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// The selected vehicle's sensors as SYS_STATUS reports them: enabled, present, and healthy. Those present come
    /// first; the rest are faint, as their health means nothing.
    /// </summary>
    public partial class ControlSensorsStatus : UserControl
    {
        private static readonly Dictionary<string, string> Names = new Dictionary<string, string>
        {
            {"3D_GYRO", "Gyro"},
            {"3D_ACCEL", "Accelerometer"},
            {"3D_MAG", "Compass"},
            {"3D_GYRO2", "Gyro 2"},
            {"3D_ACCEL2", "Accelerometer 2"},
            {"3D_MAG2", "Compass 2"},
            {"ABSOLUTE_PRESSURE", "Barometer"},
            {"DIFFERENTIAL_PRESSURE", "Airspeed"},
            {"ANGULAR_RATE_CONTROL", "Rate Control"},
            {"ATTITUDE_STABILIZATION", "Attitude Control"},
            {"Z_ALTITUDE_CONTROL", "Altitude Control"},
            {"XY_POSITION_CONTROL", "Position Control"},
            {"RC_RECEIVER", "RC Receiver"},
            {"PREARM_CHECK", "Pre-arm Checks"},
            {"GPS", "GPS"},
            {"AHRS", "AHRS"},
        };

        private static readonly (uint Bit, string Name)[] Sensors = Enum.GetValues(typeof(MAVLink.MAV_SYS_STATUS_SENSOR))
            .Cast<MAVLink.MAV_SYS_STATUS_SENSOR>()
            .Where(s => s != MAVLink.MAV_SYS_STATUS_SENSOR.MAV_SYS_STATUS_EXTENSION_USED)
            .Select(s => ((uint) s, Pretty(s.ToString())))
            .ToArray();

        private readonly SettingsTable table = new SettingsTable
            {RowHeight = Look.RowHeight, EmptyText = "Connect to see the vehicle's sensors."};

        private (bool Seen, uint Enabled, uint Present, uint Health) shown;

        public ControlSensorsStatus()
        {
            InitializeComponent();
            AutoScroll = true;
            table.AddColumn("Sensor", 120, 1).AddColumn("Enabled", 70).AddColumn("Present", 70).AddColumn("Health", 62);
            Controls.Add(table);
        }

        private static string Pretty(string name)
        {
            name = name.Replace("MAV_SYS_STATUS_", "").Trim('_');
            if (Names.TryGetValue(name, out var pretty))
                return pretty;
            return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(name.Replace('_', ' ').ToLowerInvariant());
        }

        private static (bool Seen, uint Enabled, uint Present, uint Health) Read()
        {
            var cs = MainV2.comPort?.MAV?.cs;
            if (cs == null)
                return (false, 0, 0, 0);
            return (cs.sensors_present.seen, cs.sensors_enabled.Value, cs.sensors_present.Value, cs.sensors_health.Value);
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            shown = Read();
            FillTable();
            timer1.Start();
        }

        protected override void OnClientSizeChanged(EventArgs e)
        {
            base.OnClientSizeChanged(e);
            table.Width = ClientSize.Width;
        }

        private void timer1_Tick(object sender, EventArgs e)
        {
            var now = Read();
            bool others = now.Seen != shown.Seen || now.Present != shown.Present;
            shown = now;
            if (others)
                FillTable();
            else
                table.RefreshLive();
        }

        private void FillTable()
        {
            table.ClearRows();
            foreach (var sensor in Sensors.Where(a => shown.Seen).OrderBy(a => (shown.Present & a.Bit) == 0))
            {
                bool In(uint sensors) => (sensors & sensor.Bit) != 0;
                table.AddRow(sensor.Name, new Func<string>(() => In(shown.Enabled) ? "On" : "Off"),
                    new Func<string>(() => In(shown.Present) ? "Yes" : "No"),
                    new ValueCell(() => !In(shown.Present) ? "\u2013" : In(shown.Health) ? "OK" : "Bad")
                    {
                        Live = true,
                        // of one that isn't on it means little
                        Ink = () => In(shown.Present) && In(shown.Enabled) && !In(shown.Health) ? Look.Error : Look.Ink
                    }).FaintWhen = () => !In(shown.Present);
            }

            table.Height = table.FullHeight;
            table.LayOut();
        }
    }
}