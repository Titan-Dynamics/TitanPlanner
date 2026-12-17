using log4net;
using MissionPlanner.Controls;
using MissionPlanner.Utilities;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    /// <summary>
    /// Setup's Battery Monitor page: a card for each battery (<see cref="BatteryCard"/>), two in use side by side where there is
    /// room, and the low battery alert this computer gives.
    /// </summary>
    public class ConfigBatteryMonitoring : MyUserControl, IActivate, IDeactivate
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        // the least width a battery's settings are easy to read in, and the most batteries there are readings of
        private const int LeastCard = 430, MostBatteries = 9;

        // an autopilot has gone down by then, so one that is heard is back
        private const int RebootSeconds = 6;

        private readonly Timer _timer = new Timer {Interval = 250};
        private List<BatteryCard> _batteries = new List<BatteryCard>();
        private CardPage _cards;
        private string _shown;
        private DateTime? _rebooted;

        public ConfigBatteryMonitoring()
        {
            Name = "ConfigBatteryMonitoring";
            Size = new Size(1000, 600);
            _timer.Tick += timer1_Tick;
            Disposed += (sender, e) => _timer.Dispose();
        }

        public void Activate()
        {
            // as the vehicle is now: its settings can have been changed elsewhere, and it has others with another monitor
            Build();
            _timer.Start();
        }

        public void Deactivate()
        {
            _timer.Stop();
            ParamWriteQueue.Flush();
        }

        private void Build()
        {
            var was = _cards;
            _shown = ToShow();
            _batteries = Numbers().Select(a => new BatteryCard(a, this)).ToList();
            _cards = new CardPage("Battery Monitor",
                "How the vehicle measures its batteries. Plug one in, and check the voltage here against a multimeter's.");
            if (_batteries.Count == 0)
                _cards.Add(new CardText(Connected ? "This vehicle has no battery monitors." : "Connect to a vehicle to set up its batteries.", 9.5F), 20);
            for (int i = 0; i < _batteries.Count; i++)
            {
                int gap = i == 0 ? 20 : 12;
                // two in use are beside each other, and one that is off is a row
                if (_batteries[i].On && i + 1 < _batteries.Count && _batteries[i + 1].On)
                    _cards.Add(new CardGrid(LeastCard, _batteries[i].Card, _batteries[++i].Card) {Packed = true}, gap);
                else
                    _cards.Add(_batteries[i].Card, gap);
            }

            _cards.Add(AlertCard());

            ThemeManager.ApplyThemeTo(_cards);
            Controls.Add(_cards);
            if (was == null)
                return;
            _cards.AutoScrollPosition = new Point(0, -was.AutoScrollPosition.Y);
            was.Dispose();
        }

        private static bool Connected => MainV2.comPort?.BaseStream?.IsOpen == true;

        // the first two, the others in use, and one more to turn on
        private static IEnumerable<int> Numbers()
        {
            if (!Connected)
                return new int[0];
            int last = Enumerable.Range(1, MostBatteries).LastOrDefault(BatteryCard.IsOn);
            return Enumerable.Range(1, MostBatteries).Take(Math.Max(2, last + 1)).Where(BatteryCard.IsThere);
        }

        // what the cards are for: which batteries, and whether each is on
        private static string ToShow()
        {
            return string.Join(" ", Numbers().Select(a => a + (BatteryCard.IsOn(a) ? " on" : "")));
        }

        /// <summary>One was turned on or off: it goes to its place, and the next to turn on comes or goes.</summary>
        internal void ShowBatteries()
        {
            if (_shown != ToShow())
                Build();
        }

        #region Reboot

        /// <summary>Whether the autopilot is on its way back from a reboot asked for here.</summary>
        internal bool Rebooting => _rebooted != null;

        internal bool CanReboot => !Rebooting && !_batteries.Any(a => a.Writing);

        internal void Reboot()
        {
            if (CustomMessageBox.Show("Are you sure you want to reboot the autopilot?", "Reboot", MessageBoxButtons.YesNo) != (int)DialogResult.Yes)
                return;

            var vehicle = MainV2.comPort.MAV;
            bool rebooted = false;
            try
            {
                rebooted = MainV2.comPort.doReboot(false, true);
            }
            catch (Exception ex)
            {
                log.Error(ex);
            }

            if (!rebooted)
            {
                CustomMessageBox.Show(Strings.CommandFailed, Strings.ERROR);
                return;
            }

            BatteryCard.HasStarted(vehicle);
            if (IsDisposed)
                return;
            // over USB it has been connected anew, with the parameters it has now
            if (MainV2.comPort.MAV != vehicle)
                Build();
            else
                _rebooted = DateTime.UtcNow;
        }

        // the settings of the monitor it has started with come with its parameters, read again as it is back
        private void ReadAgainOnceBack()
        {
            if (_rebooted == null || (DateTime.UtcNow - _rebooted.Value).TotalSeconds < RebootSeconds || !Connected ||
                (DateTime.UtcNow - MainV2.comPort.MAV.lastvalidpacket).TotalSeconds > 1)
                return;

            _rebooted = null;
            try
            {
                MainV2.comPort.getParamList();
            }
            catch (Exception ex)
            {
                log.Error(ex);
                CustomMessageBox.Show(Strings.ErrorReceivingParams, Strings.ERROR);
            }

            if (!IsDisposed)
                Build();
        }

        #endregion

        private void timer1_Tick(object sender, EventArgs e)
        {
            foreach (var battery in _batteries)
                battery.Card.RefreshLive();
            ReadAgainOnceBack();
        }

        #region Alert

        private static SettingsCard AlertCard()
        {
            var card = new SettingsCard("Low battery alert", "What the vehicle does when its battery is low is set on Failsafe.");
            card.Add(BatteryCard.Text("CHK_speechbattery"), Cell.Tick(() => Alerts, SetAlert))
                .WithHint("This computer says it for battery 1, every 30 seconds while it is low");
            AddAlert(card, "Below", Threshold("speechbatteryvolt", 0.1, 1, "V"));
            AddAlert(card, "Or with less left than", Threshold("speechbatterypercent", 1, 0, "%"));
            AddAlert(card, "What it says", new TextCell(() => Settings.Instance["speechbattery"], a => Settings.Instance["speechbattery"] = a)
                {Width = 360, ToolTip = "{batv} is said as the voltage, and {batp} as the percentage left"});
            return card;
        }

        private static void AddAlert(SettingsCard card, string name, Cell cell)
        {
            var row = card.Add(name, cell);
            row.Indented = true;
            row.VisibleWhen = () => Alerts;
        }

        private static NumberCell Threshold(string setting, double step, int decimals, string units)
        {
            return new NumberCell(() => Settings.Instance.GetDouble(setting), a => Settings.Instance[setting] = a.ToString(), () => 0, () => 1000,
                step, decimals) {Units = units};
        }

        private static bool Alerts => Settings.Instance.GetBoolean("speechbatteryenabled") && Settings.Instance.GetBoolean("speechenable");

        private static void SetAlert(bool on)
        {
            Settings.Instance["speechbatteryenabled"] = on.ToString();
            if (!on)
                return;

            // nothing is said with speech off
            Settings.Instance["speechenable"] = true.ToString();
            MainV2.speechEnable = true;
            foreach (var (setting, usual) in new[]
                     {
                         ("speechbattery", "WARNING, Battery at {batv} Volt, {batp} percent"), ("speechbatteryvolt", 9.6.ToString()),
                         ("speechbatterypercent", 20.ToString())
                     })
            {
                if (Settings.Instance[setting] == null)
                    Settings.Instance[setting] = usual;
            }
        }

        #endregion
    }
}
