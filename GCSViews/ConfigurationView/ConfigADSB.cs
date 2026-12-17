using log4net;
using MissionPlanner.Controls;
using MissionPlanner.Controls.Logs;
using MissionPlanner.Utilities;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    /// <summary>
    /// Setup's ADSB page: the receiver or transponder, the aircraft kept track of, avoiding them, and what the transponder tells
    /// about this one. Each parameter is written as it is changed; the flight ID and registration are the transponder's own,
    /// sent to it with their Save.
    /// </summary>
    public partial class ConfigADSB : MyUserControl, IActivate, IDeactivate
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        // each hides the rest of its settings from the vehicle's list while it is off
        private static readonly string[] Enables = {"ADSB_TYPE", "ADSB_ENABLE", "AVD_ENABLE"};

        private const string Saving = "Saving…";

        // every parameter there is a row for
        private readonly List<string> _names = new List<string>();

        // the systems whose transponder has answered
        private readonly HashSet<uint> _transponders = new HashSet<uint>();
        private MAVLinkInterface _port;
        private bool _active, _asked, _reading, _again;

        public ConfigADSB()
        {
            InitializeComponent();
            BuildPage();
        }

        private static MAVLink.MAVLinkParamList Param => MainV2.comPort.MAV.param;

        private static bool AdsbOn => Param["ADSB_TYPE"]?.Value > 0 || Param["ADSB_ENABLE"]?.Value > 0;

        private static bool AvoidanceOn => Param["AVD_ENABLE"]?.Value > 0;

        /// <summary>Whether the vehicle lists any of a group's settings besides its enable.</summary>
        private bool Lists(string group)
        {
            return _names.Except(Enables).Any(a => a.StartsWith(group) && Param.ContainsKey(a));
        }

        public void Activate()
        {
            _active = true;
            _port = MainV2.comPort;
            _port.OnPacketReceived += PacketReceived;
            MAVLinkInterface.ParamWritten += ParamWritten;

            _asked = false;
            ReadCards();
            TurnedOn();
        }

        public void Deactivate()
        {
            _active = false;
            MAVLinkInterface.ParamWritten -= ParamWritten;
            if (_port != null)
                _port.OnPacketReceived -= PacketReceived;
            ParamWriteQueue.Flush();
        }

        // from the link's thread
        private void OnWindow(Action action)
        {
            LogStyle.Post(this, () =>
            {
                if (_active)
                    action();
            });
        }

        private void ParamWritten(string name)
        {
            if (!Enables.Contains(name))
                return;
            OnWindow(() =>
            {
                // it can have been changed elsewhere
                ReadCards();
                TurnedOn();
            });
        }

        /// <summary>Has what is behind an enable that is on now: its settings from the vehicle, and the transponder's own.</summary>
        private async void TurnedOn()
        {
            ShowOn();
            if (_reading)
            {
                _again = true;
                return;
            }

            bool ask = AdsbOn && !_asked;
            _asked |= ask;
            // none of its settings is listed where it was off as the list was read
            var hidden = new[] {("ADSB_", AdsbOn), ("AVD_", AvoidanceOn)}.Where(a => a.Item2 && !Lists(a.Item1))
                .SelectMany(a => _names.Except(Enables).Where(b => b.StartsWith(a.Item1))).ToList();
            if (!ask && hidden.Count == 0)
                return;

            _reading = true;
            ShowOn();
            try
            {
                var port = MainV2.comPort;
                var (sysid, compid) = (port.sysidcurrent, (byte) port.compidcurrent);
                var reading = Task.Run(() =>
                {
                    if (ask)
                    {
                        Ask(MAVLink.MAVLINK_MSG_ID.UAVIONIX_ADSB_OUT_CFG_FLIGHTID);
                        Ask(MAVLink.MAVLINK_MSG_ID.UAVIONIX_ADSB_OUT_CFG_REGISTRATION);
                    }

                    if (hidden.Count > 0)
                        ParamWriteByName.ReadBatch(port, sysid, compid, hidden, () => !_active);
                });

                // they show as they come: one this firmware doesn't have can take seconds to give up on
                int shown = 0;
                while (await Task.WhenAny(reading, Task.Delay(300)) != reading && !IsDisposed)
                {
                    int come = hidden.Count(Param.ContainsKey);
                    if (come == shown)
                        continue;
                    shown = come;
                    ReadCards();
                    ShowOn();
                }

                await reading;
            }
            catch (Exception ex)
            {
                // the link closed
                log.Error(ex);
            }

            _reading = false;
            if (IsDisposed)
                return;
            if (hidden.Count > 0)
                ReadCards();
            ShowOn();
            // another one turned on meanwhile
            if (!_again)
                return;
            _again = false;
            TurnedOn();
        }

        private void ReadCards()
        {
            _page.SuspendLayout();
            foreach (var card in _cards)
                card.ReadParams();
            _page.ResumeLayout();
        }

        #region The transponder's own

        /// <summary>Asks for one of them. A transponder on a serial port of the vehicle gets what is sent to everyone.</summary>
        private static void Ask(MAVLink.MAVLINK_MSG_ID what)
        {
            MainV2.comPort.generatePacket(MAVLink.MAVLINK_MSG_ID.UAVIONIX_ADSB_GET, new MAVLink.mavlink_uavionix_adsb_get_t((uint) what),
                MainV2.comPort.sysidcurrent, MainV2.comPort.compidcurrent);
        }

        private void PacketReceived(object sender, MAVLink.MAVLinkMessage message)
        {
            if (message.msgid == (uint) MAVLink.MAVLINK_MSG_ID.UAVIONIX_ADSB_OUT_CFG_FLIGHTID)
            {
                var id = message.ToStructure<MAVLink.mavlink_uavionix_adsb_out_cfg_flightid_t>().flight_id;
                OnWindow(() => Answered(message.sysid, txt_flid, _flightId, id));
            }
            else if (message.msgid == (uint) MAVLink.MAVLINK_MSG_ID.UAVIONIX_ADSB_OUT_CFG_REGISTRATION)
            {
                var id = message.ToStructure<MAVLink.mavlink_uavionix_adsb_out_cfg_registration_t>().registration;
                OnWindow(() => Answered(message.sysid, txt_acreg, _registration, id));
            }
        }

        private void Answered(uint sysid, TextBox box, SettingsRow row, byte[] id)
        {
            _transponders.Add(sysid);
            var has = Encoding.ASCII.GetString(id);
            has = has.Substring(0, has.IndexOf('\0') < 0 ? has.Length : has.IndexOf('\0')).Trim();
            if (row.Hint == Saving)
                row.Hint = has == box.Text ? "Saved in the transponder." : "The transponder kept the one it had.";
            box.Text = has;
            ShowOn();
        }

        private void but_saveflid_Click(object sender, EventArgs e)
        {
            Save(txt_flid, _flightId, MAVLink.MAVLINK_MSG_ID.UAVIONIX_ADSB_OUT_CFG_FLIGHTID,
                id => new MAVLink.mavlink_uavionix_adsb_out_cfg_flightid_t(id));
        }

        private void but_saveacreg_Click(object sender, EventArgs e)
        {
            Save(txt_acreg, _registration, MAVLink.MAVLINK_MSG_ID.UAVIONIX_ADSB_OUT_CFG_REGISTRATION,
                id => new MAVLink.mavlink_uavionix_adsb_out_cfg_registration_t(id));
        }

        private async void Save(TextBox box, SettingsRow row, MAVLink.MAVLINK_MSG_ID what, Func<byte[], object> message)
        {
            // as they are sent over the air: eight letters, digits or spaces
            box.Text = new string(box.Text.ToUpperInvariant().Where(a => a >= 'A' && a <= 'Z' || a >= '0' && a <= '9' || a == ' ').Take(8).ToArray())
                .Trim();
            var id = Encoding.ASCII.GetBytes(box.Text.PadRight(8) + "\0");
            row.Hint = Saving;
            try
            {
                // twice, as nothing says it has arrived; what the transponder has then is asked for
                var port = MainV2.comPort;
                for (int i = 0; i < 2; i++)
                {
                    port.sendPacket(message(id), port.sysidcurrent, port.compidcurrent);
                    await Task.Delay(200);
                }

                Ask(what);
                await Task.Delay(3000);
                if (row.Hint == Saving)
                    row.Hint = "The transponder didn't say it has it.";
            }
            catch (Exception ex)
            {
                row.Hint = null;
                CustomMessageBox.Show(Strings.ErrorCommunicating + "\n" + ex.Message, Strings.ERROR);
            }
        }

        #endregion
    }
}