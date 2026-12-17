using MissionPlanner.Controls;
using MissionPlanner.Utilities;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    /// <summary>
    /// What the vehicle records of its vibration, to find the frequencies its filters are to take out, and the windows that show
    /// them from a log.
    /// </summary>
    public class ConfigFFT : MyUserControl, IActivate, IDeactivate
    {
        /*
        INS_LOG_BAT_CNT is just the number of samples taken. Must be at least
        twice the frequency you're interested in.
        INS_LOG_BAT_MASK is the mask of the IMUs to be logged into the match.
            With only one IMU a value of "1" will be OK.
        */

        private readonly SettingsCard _batches = new SettingsCard("What is recorded",
            "Batches of an IMU's samples, as they are too many to have all of them in the log. Reboot the vehicle after a change.");
        private readonly CardWarning _cannot = new CardWarning {Mild = true};
        private readonly ActionCard _clash;
        private readonly Timer _timer = new Timer {Interval = 500};

        private static string Firmware => MainV2.comPort.MAV.cs.firmware.ToString();

        public ConfigFFT()
        {
            // wide enough for a few of the options that are on
            Cell Options(string name)
            {
                var cell = Cell.Param(name);
                cell.Width = 340;
                return cell;
            }

            _batches.Add("IMUs", Options("INS_LOG_BAT_MASK")).WithHint("With none there are no batches");
            _batches.Add("Samples in a batch", Cell.Param("INS_LOG_BAT_CNT")).WithHint("More tell close frequencies apart");
            _batches.Add("How they are taken", Options("INS_LOG_BAT_OPT")).WithHint("At the sensor's own rate, and before or after the filters");
            _batches.Add("The rest of the log", Options("LOG_BITMASK")).WithHint("What else the vehicle records");

            _clash = new ActionCard("The log is too full for batches",
                "Fast or raw IMU data is recorded as well, which leaves no room for them.", 0,
                ActionCard.Button<SecondaryButton>("Turn It Off", TurnOffClash)) {Tint = () => Look.Warning};

            var page = new CardPage("FFT Setup",
                "Finds the frequencies a vehicle vibrates at, such as its propellers', for the filters to take out.");
            page.Add(_cannot, 20);
            page.Add(_batches, 20);
            page.Add(_clash);
            page.Add(new CardGrid(380,
                new ActionCard("Frequencies", "After a flight, open its log: a graph for each gyro and accelerometer of how strong each frequency is.", 0,
                    ActionCard.Button<MyButton>("FFT", () => new fftui().Show())),
                new ActionCard("Frequencies over the flight", "The same as a picture over time, to see which go up and down with the throttle.", 0,
                    ActionCard.Button<SecondaryButton>("Spectrogram", () => new SpectrogramUI().Show()))));

            Name = "ConfigFFT";
            Size = new Size(1000, 600);
            Controls.Add(page);
            // what is changed here is written a little later
            _timer.Tick += (s, e) => ShowClash();
        }

        public void Activate()
        {
            bool can = MainV2.comPort.MAV.param.ContainsKey("INS_LOG_BAT_CNT");
            _batches.Visible = can;
            _cannot.Text = can ? "" : "This vehicle's firmware can't record batches of IMU samples. A log with raw IMU data shows the frequencies too.";
            _batches.ReadParams();
            ShowClash();
            _timer.Start();
        }

        public void Deactivate()
        {
            _timer.Stop();
            MainV2.comPort.giveComport = false;
        }

        // the log's options that go with batches badly, as the vehicle's parameters name them
        private static long ClashingBits()
        {
            return ParameterMetaDataRepository.GetParameterBitMaskInt("LOG_BITMASK", Firmware)
                .Where(a => Regex.IsMatch(a.Value, "(fast|raw).?imu|imu.?(fast|raw)", RegexOptions.IgnoreCase)).Aggregate(0L, (a, b) => a | 1L << b.Key);
        }

        private void ShowClash()
        {
            var logged = MainV2.comPort.MAV.param["LOG_BITMASK"];
            _clash.Visible = logged != null && ((long) logged.Value & ClashingBits()) != 0 &&
                             (MainV2.comPort.MAV.param["INS_LOG_BAT_MASK"]?.Value ?? 0) != 0;
        }

        private void TurnOffClash()
        {
            var logged = MainV2.comPort.MAV.param["LOG_BITMASK"];
            if (logged != null)
                ParamWriteQueue.Write("LOG_BITMASK", (long) logged.Value & ~ClashingBits(), ok =>
                {
                    if (!IsDisposed)
                        _batches.ReadParams();
                });
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _timer.Dispose();
            base.Dispose(disposing);
        }
    }
}
