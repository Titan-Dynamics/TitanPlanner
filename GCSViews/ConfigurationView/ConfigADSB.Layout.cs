using System;
using System.Linq;
using MissionPlanner.Controls;
using MissionPlanner.Utilities;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    // the page as cards; the designer's text boxes and buttons have the transponder's own, off the page
    public partial class ConfigADSB
    {
        private SettingsCard _receiver, _traffic, _avoidance, _aircraft;
        private SettingsCard[] _cards;
        private SettingsRow _flightId, _registration;
        private CardText _none;
        private CardPage _page;

        private void BuildPage()
        {
            _receiver = new SettingsCard("Receiver or transponder");
            _receiver.Add("Type", Setting("ADSB_TYPE", "ADSB_ENABLE"));
            With(() => AdsbOn,
                _receiver.Add("Receive and send", Setting("ADSB_RF_SELECT")),
                _receiver.Add("What its radio can do", Setting("ADSB_RF_CAPABLE")),
                _receiver.Add("Options", Setting("ADSB_OPTIONS")));

            _traffic = new SettingsCard("Aircraft around");
            _traffic.Add("Farthest away", Setting("ADSB_LIST_RADIUS"));
            _traffic.Add("Highest above the vehicle", Setting("ADSB_LIST_ALT"));
            _traffic.Add("Most at a time", Setting("ADSB_LIST_MAX"));
            _traffic.Add("Always keep", Setting("ADSB_ICAO_SPECL"));
            _traffic.Add("Write to the log", Setting("ADSB_LOG"));

            _avoidance = new SettingsCard("Avoidance");
            _avoidance.Add("Avoid other aircraft", Cell.ParamTick(1, 0, "AVD_ENABLE"));
            _names.Add("AVD_ENABLE");
            With(() => AvoidanceOn,
                _avoidance.Add("When one may come too near", Setting("AVD_W_ACTION")),
                Under(_avoidance.Add("Within", Apart("AVD_W_DIST"))),
                Under(_avoidance.Add("In the next", Setting("AVD_W_TIME"))),
                _avoidance.Add("When one is about to", Setting("AVD_F_ACTION")),
                Under(_avoidance.Add("Within", Apart("AVD_F_DIST"))),
                Under(_avoidance.Add("In the next", Setting("AVD_F_TIME"))),
                Under(_avoidance.Add("Not below", Setting("AVD_F_ALT_MIN"))),
                Under(_avoidance.Add("Afterwards", Setting("AVD_F_RCVRY"))),
                _avoidance.Add("Keep away from crewed aircraft", Apart("AVD_WCLR")),
                Under(_avoidance.Add("A near miss is within", Apart("AVD_NMAC"))),
                _avoidance.Add("Keep away from drones", Apart("AVD_UAV")),
                _avoidance.Add("Leave out parked ones", In(Setting("AVD_GND_ALT"), "m above home"), Setting("AVD_GND_SPD")),
                Under(_avoidance.Add("Until they are faster for", Setting("AVD_GND_DEB"))),
                _avoidance.Add("Leave out one that stands still for", Setting("AVD_LOC_STALE_S")),
                _avoidance.Add("Most at a time", Setting("AVD_OBS_MAX")));

            _aircraft = new SettingsCard("This aircraft");
            _aircraft.Add("ICAO address", Setting("ADSB_ICAO_ID"));
            _aircraft.Add("Squawk code", In(Setting("ADSB_SQUAWK"), null));
            _aircraft.Add("Kind of aircraft", Setting("ADSB_EMIT_TYPE"));
            _aircraft.Add("Size", Setting("ADSB_LEN_WIDTH"));
            _aircraft.Add("GPS antenna, from the middle", Setting("ADSB_OFFSET_LAT"));
            _aircraft.Add("GPS antenna, from the nose", Setting("ADSB_OFFSET_LON"));
            _flightId = _aircraft.Add(label2, Own(txt_flid, 120), Own(but_saveflid));
            _registration = _aircraft.Add(label1, Own(txt_acreg, 120), Own(but_saveacreg));

            // what the vehicle has besides, such as a newer one's, at the end of its card
            var firmware = MainV2.comPort.MAV.cs.firmware.ToString();
            foreach (var name in Param.Keys.Where(a => a.StartsWith("ADSB_") || a.StartsWith("AVD_")).Except(_names).OrderBy(a => a).ToList())
            {
                var title = ParameterMetaDataRepository.GetParameterMetaData(name, ParameterMetaDataConstants.DisplayName, firmware);
                bool avoidance = name.StartsWith("AVD_");
                With(() => avoidance ? AvoidanceOn : AdsbOn,
                    (avoidance ? _avoidance : _receiver).Add(string.IsNullOrEmpty(title) ? name : title, Setting(name)));
            }

            _none = new CardText("This vehicle's firmware has no ADS-B.", 9.5F);
            _cards = new[] {_receiver, _traffic, _avoidance, _aircraft};

            _page = new CardPage("ADS-B", "Set up an ADS-B receiver or transponder");
            _page.Add(_receiver, 20);
            _page.Add(_traffic);
            _page.Add(_avoidance);
            _page.Add(_aircraft);
            _page.Add(_none, 20);
            Controls.Clear();
            Controls.Add(_page);
        }

        private Cell Setting(params string[] names)
        {
            _names.AddRange(names);
            return Cell.Param(names);
        }

        private static Cell In(Cell cell, string units)
        {
            if (cell is NumberCell number)
                number.Units = units;
            return cell;
        }

        // a distance over the ground and one in height
        private Cell[] Apart(string name)
        {
            return new[] {In(Setting(name + "_XY"), "m across"), In(Setting(name + "_Z"), "m up or down")};
        }

        // of the transponder's own, which can be changed once one has answered
        private Cell Own(System.Windows.Forms.Control control, int width = 0)
        {
            var cell = Cell.Of(control, width);
            cell.EnabledWhen = () => _transponders.Count == 1;
            return cell;
        }

        private static SettingsRow Under(SettingsRow row)
        {
            row.Indented = true;
            return row;
        }

        private static void With(Func<bool> on, params SettingsRow[] rows)
        {
            foreach (var row in rows)
                row.VisibleWhen = on;
        }

        /// <summary>Shows what goes with what is on, and says what is still to come.</summary>
        private void ShowOn()
        {
            string About(string group, bool on, string about)
            {
                return !on || Lists(group) ? about
                    : _reading ? "Reading its settings from the vehicle…" : "Its settings come once the vehicle has restarted and is connected again.";
            }

            _page.SuspendLayout();
            bool adsb = Param.ContainsKey("ADSB_TYPE") || Param.ContainsKey("ADSB_ENABLE"), avoidance = Param.ContainsKey("AVD_ENABLE");
            _receiver.Visible = adsb;
            _traffic.Visible = _aircraft.Visible = AdsbOn && Lists("ADSB_");
            _avoidance.Visible = avoidance;
            _none.Visible = !adsb && !avoidance;

            _receiver.About = About("ADSB_", AdsbOn, null);
            _avoidance.About = About("AVD_", AvoidanceOn, null);

            if (_said != _transponders.Count)
            {
                _said = _transponders.Count;
                _flightId.Hint = _registration.Hint = _said > 1 ? "More than one transponder answered." : _said == 0 ? "The transponder hasn't answered." : null;
            }

            foreach (var card in _cards)
                card.LayOut();
            _page.ResumeLayout();
        }

        // how many transponders had answered as their rows' hints were written
        private int _said = -1;
    }
}
