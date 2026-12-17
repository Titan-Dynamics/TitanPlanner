using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;
using log4net;
using MissionPlanner.Controls;
using MissionPlanner.Controls.Logs;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    /// <summary>
    /// The compasses' calibration, which the vehicle does itself, as both compass pages have it: a card of steps, and one for a
    /// vehicle too big for them. The steps show what the vehicle says while the page is open: how far each compass is
    /// (MAG_CAL_PROGRESS), then how it went (MAG_CAL_REPORT, sent over and over until it is rebooted). So one left going on, or
    /// started elsewhere, shows too.
    /// </summary>
    public sealed class CompassCalibration
    {
        /// <summary>What the vehicle has said of a compass.</summary>
        private sealed class Compass
        {
            // one that failed is tried again a moment after that is said
            private static readonly TimeSpan Retry = TimeSpan.FromSeconds(3);

            /// <summary>It is being calibrated: how far that is, in percent, and which try it is.</summary>
            public bool Trying;

            public int Percent, Attempt;

            /// <summary>How its last try went, and when that was first said; null before one has ended.</summary>
            public MAVLink.mavlink_mag_cal_report_t? Report;

            public DateTime ReportAt;

            /// <summary>The vehicle has kept what came of it, or it was ended before anything did.</summary>
            public bool Saved, Stopped;

            public bool Heard => Trying || Stopped || Report != null;

            public bool Done => Report?.cal_status == (byte) MAVLink.MAG_CAL_STATUS.MAG_CAL_SUCCESS;

            public bool Failed => Report != null && !Done;

            /// <summary>Nothing more is to come of it.</summary>
            public bool Over => !Trying && !(Failed && DateTime.Now - ReportAt < Retry);
        }

        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        // the vehicle calibrates the first three it has
        private const int Most = 3;
        private const int BarWidth = 420, ButtonWidth = 120;

        // how long the vehicle can say nothing of one that is going on before the page does
        private static readonly TimeSpan Quiet = TimeSpan.FromSeconds(5);

        private readonly Compass[] _compasses = Enumerable.Range(0, Most).Select(a => new Compass()).ToArray();
        private readonly ConcurrentQueue<MAVLink.MAVLinkMessage> _heard = new ConcurrentQueue<MAVLink.MAVLinkMessage>();
        private readonly SettingsRow[] _rows;
        private readonly SettingsRow _note, _last;
        private readonly ButtonCell _start;

        private MAVLinkInterface _port;
        private uint _sysid;
        private byte _compid;
        private int[] _subscriptions = new int[0];

        // started with nothing heard of it yet; accepted or canceled; a command on its way
        private bool _waiting, _ended, _sending, _wasOver;
        private DateTime _heardAt, _deafUntil, _saidUntil;
        private string _said;
        private StatusTone _saidTone;

        /// <param name="nameOf">What a compass is called, by its place in the vehicle's order.</param>
        /// <param name="start">The page's buttons, for <see cref="Start"/>, <see cref="Accept"/> and <see cref="Cancel"/>.</param>
        public CompassCalibration(Func<int, string> nameOf, ButtonCell start, ButtonCell accept, ButtonCell cancel)
        {
            foreach (var button in new[] {start, accept, cancel})
            {
                button.Width = ButtonWidth;
                // one shows only while it can be pressed
                if (button.Control != null)
                    button.Control.Enabled = true;
            }

            _start = start;
            start.VisibleWhen = () => !Open;
            cancel.VisibleWhen = () => Open;

            Card = new SettingsCard("Calibrate", "For a new vehicle, and again after moving a compass, changing its orientation, or " +
                                                 "fitting something near it that is magnetic or draws a lot of current.");
            Card.AddStep("Take the vehicle outside",
                "Well away from cars, buildings, metal and power lines. Keep keys, phones and magnets away from it.");
            Card.AddStep("Turn it around every axis",
                "Press Start. Hold it with its nose, tail, left, right, top and bottom down in turn, and turn it slowly all the way " +
                "around at each, until every bar is full.", cancel, start);
            _note = Card.Add("");
            _note.Indented = true;
            _note.VisibleWhen = () => !string.IsNullOrEmpty(_note.Hint);
            _rows = _compasses.Select((a, i) =>
            {
                var row = Card.Add(() => nameOf(i), new BarCell(() => _compasses[i].Percent, () => 0, () => 100)
                    {Text = () => BarText(_compasses[i]), Live = true, Width = BarWidth, VisibleWhen = () => _compasses[i].Heard});
                row.Indented = true;
                return row;
            }).ToArray();

            Card.AddStep("Keep what is calibrated",
                    "Each compass is saved as it finishes. If one doesn't, Accept ends the calibration with those that have.", accept)
                .VisibleWhen = () => Open && _compasses.Any(a => a.Done);
            var reboot = Cell.Button("Reboot", Reboot, ButtonTone.Main);
            reboot.Width = ButtonWidth;
            _last = Card.AddStep("Reboot the vehicle", "", reboot);
            _last.VisibleWhen = () => NeedsReboot;
        }

        /// <summary>The steps. The page adds the fitness after them, under its own name.</summary>
        public SettingsCard Card { get; }

        /// <summary>One has ended, however it was started.</summary>
        public event Action Finished;

        /// <summary>The vehicle has been told to reboot.</summary>
        public event Action Rebooted;

        /// <summary>Whether something else has to be done before one can start, so Start isn't the thing to do.</summary>
        public Func<bool> NotYet { get; set; }

        private bool Running => _waiting || _compasses.Any(a => !a.Over);

        // there is one to accept or cancel
        private bool Open => Running || _compasses.Any(a => a.Done && !a.Saved);

        /// <summary>Whether the vehicle doesn't arm until it is rebooted, as it doesn't once it has calibrated, canceled or not.</summary>
        public bool NeedsReboot => !Open && (_ended || _compasses.Any(a => a.Saved));

        #region What the vehicle says

        /// <summary>Hears the vehicle, for while the page is open.</summary>
        public void Listen()
        {
            StopListening();
            _port = MainV2.comPort;
            _sysid = _port.sysidcurrent;
            _compid = (byte) _port.compidcurrent;
            _heardAt = DateTime.Now;
            _subscriptions = new[] {MAVLink.MAVLINK_MSG_ID.MAG_CAL_PROGRESS, MAVLink.MAVLINK_MSG_ID.MAG_CAL_REPORT}
                .Select(a => _port.SubscribeToPacketType(a, Hear, _sysid, _compid)).ToArray();
        }

        public void StopListening()
        {
            foreach (var id in _subscriptions)
                _port.UnSubscribeToPacketType(id);
            _subscriptions = new int[0];
        }

        // on the link's thread
        private bool Hear(MAVLink.MAVLinkMessage packet)
        {
            _heard.Enqueue(packet);
            return true;
        }

        private void TakeHeard()
        {
            while (_heard.TryDequeue(out var packet))
            {
                // what was said before it ended can come a little after
                if (DateTime.Now >= _deafUntil)
                    Take(packet);
            }
        }

        private void Take(MAVLink.MAVLinkMessage packet)
        {
            if (packet.msgid == (uint) MAVLink.MAVLINK_MSG_ID.MAG_CAL_PROGRESS)
            {
                var progress = (MAVLink.mavlink_mag_cal_progress_t) packet.data;
                if (progress.compass_id >= Most)
                    return;

                var compass = _compasses[progress.compass_id];
                // a calibrated one is being calibrated again; one that failed keeps why while it is tried again
                if (compass.Done)
                    compass.Report = null;
                compass.Saved = compass.Stopped = false;
                compass.Trying = true;
                compass.Percent = progress.completion_pct;
                compass.Attempt = progress.attempt;
            }
            else
            {
                var report = (MAVLink.mavlink_mag_cal_report_t) packet.data;
                // one that hasn't ended has nothing to report
                if (report.compass_id >= Most || report.cal_status < (byte) MAVLink.MAG_CAL_STATUS.MAG_CAL_SUCCESS)
                    return;

                var compass = _compasses[report.compass_id];
                if (compass.Trying || compass.Report == null)
                    compass.ReportAt = DateTime.Now;
                compass.Trying = compass.Stopped = false;
                compass.Report = report;
                compass.Percent = compass.Done ? 100 : 0;
                compass.Saved = compass.Done && report.autosaved == 1;
            }

            _waiting = _ended = false;
            _heardAt = DateTime.Now;
        }

        #endregion

        #region What is shown

        /// <summary>Shows what the vehicle has said since. For the page's timer.</summary>
        public void Show()
        {
            TakeHeard();
            for (int i = 0; i < Most; i++)
            {
                var compass = _compasses[i];
                _rows[i].Hint = Tell(compass);
                _rows[i].Tone = !compass.Failed ? StatusTone.Info : compass.Over ? StatusTone.Error : StatusTone.Warning;
            }

            if (Running && DateTime.Now - _heardAt > Quiet)
            {
                _note.Tone = StatusTone.Warning;
                _note.Hint = _waiting
                    ? "The vehicle says nothing of a calibration. Check that a compass is connected and in use."
                    : "Nothing heard from the vehicle for a while. Check the link.";
            }
            else
            {
                _note.Tone = _saidTone;
                _note.Hint = DateTime.Now < _saidUntil ? _said : null;
            }

            _last.Hint = !_compasses.Any(a => a.Saved) ? "Nothing was changed, but the vehicle doesn't arm until it has been rebooted."
                : (_compasses.Any(a => a.Stopped) ? "What was calibrated is saved, and the rest keep what they had. " : "The calibration is saved. ") +
                  "The vehicle doesn't arm until it has been rebooted.";
            _start.Tone = NeedsReboot || NotYet?.Invoke() == true ? ButtonTone.Quiet : ButtonTone.Main;
            Card.RefreshLive();

            bool over = NeedsReboot;
            if (over && !_wasOver)
                Finished?.Invoke();
            _wasOver = over;
        }

        private void Say(string text, StatusTone tone = StatusTone.Error, int seconds = 60)
        {
            _said = text;
            _saidTone = tone;
            _saidUntil = DateTime.Now.AddSeconds(seconds);
        }

        private static string BarText(Compass compass)
        {
            return compass.Trying ? (compass.Attempt > 1 ? "Attempt " + compass.Attempt + ", " : "") + compass.Percent + "%"
                : compass.Done ? "Calibrated" : compass.Failed ? "Failed" : "Stopped";
        }

        private static string Tell(Compass compass)
        {
            if (compass.Report == null)
                return null;

            var report = compass.Report.Value;
            return compass.Done
                ? "Fitness " + report.fitness.ToString("0.0") + " (lower is better), offsets " + report.ofs_x.ToString("0") + ", " +
                  report.ofs_y.ToString("0") + ", " + report.ofs_z.ToString("0")
                : (compass.Over ? "It failed: " : "The last try failed: ") + Why((MAVLink.MAG_CAL_STATUS) report.cal_status);
        }

        private static string Why(MAVLink.MAG_CAL_STATUS status)
        {
            switch (status)
            {
                case MAVLink.MAG_CAL_STATUS.MAG_CAL_FAILED_ORIENTATION:
                    return "it isn't mounted as its orientation says";
                case MAVLink.MAG_CAL_STATUS.MAG_CAL_FAILED_RADIUS:
                    return "the field around it is much stronger or weaker than the earth's";
                case MAVLink.MAG_CAL_STATUS.MAG_CAL_FAILED_OFFSETS:
                    return "something magnetic is too near it";
                case MAVLink.MAG_CAL_STATUS.MAG_CAL_FAILED_DIAG_SCALING:
                    return "metal near it distorts what it reads";
                default:
                    return "its readings didn't fit closely enough";
            }
        }

        #endregion

        #region What is done

        /// <summary>Starts one for all the compasses in use: each is saved as it is calibrated, and tried again where it fails.</summary>
        public async void Start()
        {
            var since = DateTime.Now;
            var taken = await Send(MAVLink.MAV_CMD.DO_START_MAG_CAL, 1, 1);
            if (taken == true)
            {
                Forget();
                _waiting = true;
                _heardAt = DateTime.Now;
            }
            else if (taken == false)
            {
                Say("The vehicle didn't start: " + (await Reason(since) ?? "it has to be disarmed, with a compass connected and in use."));
            }

            Show();
        }

        /// <summary>Ends it, with those that are calibrated.</summary>
        public async void Accept()
        {
            // the vehicle ends it either way, and says no where one wasn't calibrated yet
            if (await Send(MAVLink.MAV_CMD.DO_ACCEPT_MAG_CAL, 0, 1) != null)
                End(true);
        }

        /// <summary>Ends it. Those the vehicle has saved already stay so.</summary>
        public async void Cancel()
        {
            if (await Send(MAVLink.MAV_CMD.DO_CANCEL_MAG_CAL, 0, 1) != null)
                End(false);
        }

        private void End(bool keep)
        {
            TakeHeard();
            foreach (var compass in _compasses.Where(a => a.Heard))
            {
                compass.Trying = false;
                compass.Saved |= keep && compass.Done;
                if (compass.Saved)
                    continue;
                compass.Report = null;
                compass.Stopped = true;
            }

            _waiting = false;
            _ended = true;
            _deafUntil = DateTime.Now.AddSeconds(1);
            Show();
        }

        public void Reboot()
        {
            try
            {
                if (!_port.doReboot())
                {
                    CustomMessageBox.Show("Reboot failed. Please reboot the autopilot by hand.", Strings.ERROR);
                    return;
                }
            }
            catch (Exception ex)
            {
                log.Error(ex);
                CustomMessageBox.Show(Strings.ErrorCommunicating, Strings.ERROR);
                return;
            }

            // what it still says of the last calibration until it goes down is over
            Forget();
            _deafUntil = DateTime.Now.AddSeconds(4);
            Say("The vehicle is rebooting. Give it a few seconds before you start.", StatusTone.Info, 15);
            Rebooted?.Invoke();
            Show();
        }

        /// <summary>Reboots the vehicle where that is wanted, as a page is left without it.</summary>
        public void AskToReboot()
        {
            if (CustomMessageBox.Show("Reboot required, reboot now?", "Reboot", CustomMessageBox.MessageBoxButtons.YesNo) ==
                CustomMessageBox.DialogResult.Yes)
                Reboot();
        }

        private void Forget()
        {
            while (_heard.TryDequeue(out _))
            {
            }

            for (int i = 0; i < Most; i++)
                _compasses[i] = new Compass();
            _waiting = _ended = false;
            _deafUntil = DateTime.MinValue;
        }

        // whether the vehicle took a command; null for one it didn't answer, which is told
        private async Task<bool?> Send(MAVLink.MAV_CMD command, float retry, float save)
        {
            if (_sending)
                return null;

            _sending = true;
            Say(null);
            try
            {
                return await _port.doCommandAsync(_sysid, _compid, command, 0, retry, save, 0, 0, 0, 0).ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                log.Error(ex);
                Say("The vehicle didn't answer. Check the link and try again.");
                Show();
                return null;
            }
            finally
            {
                _sending = false;
            }
        }

        // the vehicle says why it refused in a message of its own, which comes about with its answer
        private async Task<string> Reason(DateTime since)
        {
            await Task.Delay(800).ConfigureAwait(true);
            var messages = _port.MAVlist[_sysid, _compid].cs.messages;
            lock (messages)
            {
                return messages.Where(a => a.time >= since).Select(a => a.message).FirstOrDefault(a =>
                    a.IndexOf("compass", StringComparison.OrdinalIgnoreCase) >= 0 && !a.StartsWith("PreArm") && !a.EndsWith("failed to start"));
            }
        }

        #endregion

        #region A large vehicle

        private ActionCard _largeVehicle;

        /// <summary>The card for a vehicle that can't be turned around: its compasses are calibrated from the heading it has.</summary>
        /// <param name="button">The page's button, for <see cref="CalibrateByHeading"/>.</param>
        public ActionCard LargeVehicleCard(string title, MyButton button)
        {
            return _largeVehicle = new ActionCard(title, "For a vehicle too big to turn around. Point it in a direction you know, with a GPS " +
                                                         "fix, and enter its heading from true north.", 0, button);
        }

        public async void CalibrateByHeading()
        {
            var text = "";
            if (InputBox.Show("Large Vehicle MagCal", "The vehicle's heading now, in degrees from true north (not magnetic).\n" +
                                                      "It needs a GPS fix.", ref text) != DialogResult.OK)
                return;

            if (!double.TryParse(text, out var heading) || heading < -360 || heading > 360)
            {
                _largeVehicle.SetResult("Enter the heading as a number of degrees, from 0 to 360.", StatusTone.Error);
                return;
            }

            try
            {
                bool taken = await _port.doCommandAsync(_sysid, _compid, MAVLink.MAV_CMD.FIXED_MAG_CAL_YAW, (float) heading, 0, 0, 0, 0, 0, 0)
                    .ConfigureAwait(true);
                _largeVehicle.SetResult(taken
                    ? "Calibrated for a heading of " + heading.ToString("0.#") + "°."
                    : "The vehicle refused. Check that it has a GPS fix, and that its compasses are connected.", taken ? StatusTone.Done : StatusTone.Error);
            }
            catch (Exception ex)
            {
                log.Error(ex);
                _largeVehicle.SetResult("The vehicle didn't answer. Check the link and try again.", StatusTone.Error);
            }
        }

        #endregion
    }
}
