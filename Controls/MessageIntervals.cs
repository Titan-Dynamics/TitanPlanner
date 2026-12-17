using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    /// <summary>Sets how often the vehicle sends a MAVLink message, or all of them, until it restarts.</summary>
    public sealed class MessageIntervals : CardWindow
    {
        private string _message = nameof(MAVLink.MAVLINK_MSG_ID.ATTITUDE);
        private double _hz = 10;
        private bool _busy;

        public MessageIntervals()
        {
            Text = "Message Intervals";
            var names = Enum.GetNames(typeof(MAVLink.MAVLINK_MSG_ID)).OrderBy(a => a).ToList();
            var message = Cell.Choice(() => names.Select(a => new DropItem(a, a)), () => _message, a => _message = (string) a);
            message.Width = 260;
            var card = new SettingsCard(null, "How often the vehicle sends a MAVLink message on this link, until it restarts.");
            card.Add("Message", message);
            card.Add("Times a second", Cell.Number(() => _hz, a => _hz = a, 0, 200, 1, 0, "Hz")).WithHint("0 for as often as it does by itself");
            Page.Add(card, 0);

            var all = Cell.Button("Set for all", () => Set(names.ToArray()));
            var one = Cell.Button("Set", () => Set(_message), ButtonTone.Main);
            one.Width = 110;
            all.EnabledWhen = one.EnabledWhen = () => !_busy;
            SetUp(460, all, one);
        }

        private async void Set(params string[] messages)
        {
            var link = MainV2.comPort;
            if (link?.BaseStream == null || !link.BaseStream.IsOpen)
            {
                Say(Strings.PleaseConnect, true);
                return;
            }

            // in microseconds
            float interval = _hz > 0 ? (float) (1000000 / _hz) : 0;
            uint system = link.sysidcurrent;
            byte component = (byte) link.compidcurrent;
            bool all = messages.Length > 1;
            _busy = true;
            Say("Setting");
            try
            {
                bool done = await Task.Run(() => messages.Select(a => link.doCommand(system, component, MAVLink.MAV_CMD.SET_MESSAGE_INTERVAL,
                    (float) (int) Enum.Parse(typeof(MAVLink.MAVLINK_MSG_ID), a), interval, 0, 0, 0, 0, 0, !all)).ToList().All(a => a));
                var what = all ? "All are asked for" : messages[0];
                Say(all || done ? _hz > 0 ? what + " " + _hz + " times a second" : what + " as often as the vehicle does by itself"
                    : "The vehicle doesn't send " + messages[0], !all && !done);
            }
            catch (Exception ex)
            {
                Say(ex.Message, true);
            }

            _busy = false;
        }
    }
}
