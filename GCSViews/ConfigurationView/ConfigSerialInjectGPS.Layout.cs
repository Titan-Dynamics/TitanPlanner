using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using MissionPlanner.Comms;
using MissionPlanner.Controls;
using MissionPlanner.Utilities;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    // the page: where the corrections come from, and the setup of a base station, beside the map; what comes in and goes out
    // under them; and the positions kept for the base station. The designer's controls hold the values, off the page.
    public partial class ConfigSerialInjectGPS
    {
        private const string Ntrip = "NTRIP", Ublox = "UBlox M8P/F9P", Septentrio = "Septentrio", Unicore = "Unicore UM982",
            Base = "Base";

        // the ways in besides a port of this computer
        private static readonly string[] Network = {"UDP Host", "UDP Client", "TCP Client", Ntrip};

        // what is heard from the base, and after how many seconds without it is missed
        private static readonly (string Name, char System, int Seconds)[] Parts =
            {(Base, ' ', 20), ("GPS", 'G', 5), ("GLONASS", 'R', 5), ("Galileo", 'E', 5), ("BeiDou", 'B', 5), ("QZSS", 'Q', 5)};

        // when each was heard last, and the satellites the base has
        private static readonly ConcurrentDictionary<string, DateTime> Heard = new ConcurrentDictionary<string, DateTime>();
        private static readonly Dictionary<char, List<rtcm3.ob>> Satellites = new Dictionary<char, List<rtcm3.ob>>();

        // high enough for the satellites' bars to be read
        private readonly SettingsTable _heard = new SettingsTable {RowHeight = 56};
        private readonly SettingsTable _saved = new SettingsTable {EmptyText = "None yet. Save the position once it is found, or add one that you know."};
        private SettingsCard _setup, _live;
        private SettingsRow _survey, _messages;
        private ActionCard _add;
        private int _received, _sent;

        private bool IsSource(string source) => CMB_serialport.Text == source;

        private bool IsReceiver(string type) => chk_autoconfig.Checked && !IsSource(Ntrip) && comboBoxConfigType.Text == type;

        private void BuildPage()
        {
            var tips = new ComponentResourceManager(typeof(ConfigSerialInjectGPS));
            string Tip(Control control) => Cell.Wrap(tips.GetString(control.Name + ".ToolTip") ?? "", 80);

            // what they say is shown, whether what they are on is there or not
            foreach (var label in new[] {lbl_svin, label7, label8, label9, label10})
                label.Parent = null;

            var source = (ChoiceCell) Cell.Of(CMB_serialport, 200);
            source.TextOf = a => SourceName((string) a);
            source.EnabledWhen = () => !threadrun;
            CMB_serialport.DropDown += (s, e) => ListSources();
            var speed = Cell.Of(CMB_baudrate, 200);
            speed.VisibleWhen = () => CMB_baudrate.Enabled && CMB_serialport.Text.Length > 0;
            speed.EnabledWhen = () => !threadrun;
            var connect = (ButtonCell) Cell.Of(BUT_connect, 96);
            connect.On = () => !threadrun;
            connect.EnabledWhen = () => threadrun || CMB_serialport.Text.Length > 0;
            var type = (ChoiceCell) Cell.Of(comboBoxConfigType, 200);
            type.TextOf = a => (string) a == Ublox ? "u-blox F9P or M8P" : (string) a;
            type.VisibleWhen = () => !IsSource(Ntrip);

            var from = new SettingsCard("Where the corrections come from");
            from.Add("Source", source, connect);
            from.Add("Speed", speed);
            from.Add(chk_sendgga, Cell.Of(chk_sendgga, 0, Tip(chk_sendgga)))
                .WithHint("Some services need it, to send corrections for where you are (VRS)").VisibleWhen = () => IsSource(Ntrip);
            from.Add(check_sendntripv1, Cell.Of(check_sendntripv1, 0, Tip(check_sendntripv1)))
                .WithHint("For an older service, such as one of RTKLIB").VisibleWhen = () => IsSource(Ntrip);
            from.Add(chk_autoconfig, Cell.Of(chk_autoconfig, 0, Tip(chk_autoconfig)))
                .WithHint("For a receiver plugged in here as the base station").VisibleWhen = () => !IsSource(Ntrip);
            from.Add("Receiver", type).Indented = true;

            _setup = new SettingsCard("Base station") {Visible = false};
            AddUblox(Tip);
            AddSeptentrio(Tip);
            CMB_serialport.SelectedIndexChanged += (s, e) => ShowReceiver();
            comboBoxConfigType.SelectedIndexChanged += (s, e) => ShowReceiver();
            chk_autoconfig.CheckedChanged += (s, e) => ShowReceiver();

            _live = new SettingsCard("What comes in and goes out");
            _live.AddAcross(new ReadingCell(Named(label3), () => _received + " B/s"), new ReadingCell(Named(label4), () => _sent + " B/s"),
                new ReadingCell("The vehicle's GPS", FixName));
            _messages = _live.Add(label6, new ButtonCell(() => "Clear", () => labelmsgseen_Click(null, null))
                {ToolTip = "Counts them from nothing again", EnabledWhen = () => !msgseen.IsEmpty});

            AddHeard();
            AddSaved();
            DressMap();

            var page = new CardPage("RTK/GPS Inject",
                "Sends corrections to the vehicle's GPS, for it to know where it is to within a few centimeters (RTK). They come from a " +
                "base station of your own, or from a service on the internet (NTRIP).");
            page.Add(new CardGrid(400, new CardStack(from, _setup), new CardFrame(myGMAP1, 280)), 20);
            page.Add(_live);
            page.Add(_heard);
            page.Add(_add);
            page.Add(_saved);

            var off = Controls.Cast<Control>().Concat(new Control[] {lbl_svin, label7, label8, label9, label10}).ToList();
            Controls.Clear();
            Controls.Add(page);
            Disposed += (s, e) =>
            {
                off.ForEach(a => a.Dispose());
                // it is the same one for every page there has been
                rtcm3.ObsMessage -= Rtcm3_ObsMessage;
            };
        }

        private static string Named(Control label) => label.Text.Trim().TrimEnd(':');

        #region The source

        // the ports there are now, and the other ways in
        private void ListSources()
        {
            var was = CMB_serialport.Text;
            var sources = SerialPort.GetPortNames().Concat(Network).ToArray();
            if (CMB_serialport.Items.Cast<string>().SequenceEqual(sources))
                return;
            CMB_serialport.Items.Clear();
            CMB_serialport.Items.AddRange(sources);
            CMB_serialport.Text = was;
        }

        private static string SourceName(string source)
        {
            switch (source)
            {
                case "UDP Host":
                    return "UDP, sent to this computer";
                case "UDP Client":
                    return "UDP, from another computer";
                case "TCP Client":
                    return "TCP, from another computer";
                case Ntrip:
                    return "NTRIP service";
                default:
                    return source;
            }
        }

        #endregion

        #region The base station

        private void AddUblox(Func<Control, string> tip)
        {
            _setup.Add(label1, Number(txt_surveyinAcc, 0.01, 100, 0.1, 3, "m", tip(label1))).VisibleWhen = () => IsReceiver(Ublox);
            var time = _setup.Add(label2, Number(txt_surveyinDur, 1, 86400, 10, 0, "s", tip(label1)));
            time.Indented = true;
            time.VisibleWhen = () => IsReceiver(Ublox);
            _setup.Add(chk_m8p_130p, Cell.Of(chk_m8p_130p, 0, tip(chk_m8p_130p)))
                .WithHint("Both this one and the vehicle's are an F9P, or an M8P with firmware 1.30 or later").VisibleWhen = () => IsReceiver(Ublox);

            // off until there is one
            var save = Cell.Of(but_save_basepos, 0, tip(but_save_basepos));
            save.EnabledWhen = () => IsFound(MainV2.comPort.MAV.cs.Base);
            _survey = _setup.Add(() => SurveyState().Name, Cell.Of(but_restartsvin, 0, tip(but_restartsvin)), save);
            _survey.VisibleWhen = () => IsReceiver(Ublox);
        }

        private void AddSeptentrio(Func<Control, string> tip)
        {
            void Add(Control label, params Cell[] cells)
            {
                _setup.Add(label, cells).VisibleWhen = () => IsReceiver(Septentrio);
            }

            Cell Coordinate(TextBox box, double least, double most, int decimals, string units)
            {
                var cell = Number(box, least, most, 1, decimals, units, null, CultureInfo.CurrentCulture);
                cell.EnabledWhen = () => chk_septentriofixedposition.Checked;
                return cell;
            }

            Cell Constellation(CheckBox box)
            {
                var cell = (TickCell) Cell.Of(box, 0, tip(box));
                cell.Text = box.Text;
                return cell;
            }

            _setup.Add(chk_septentriofixedposition, Cell.Of(chk_septentriofixedposition, 0, tip(chk_septentriofixedposition)))
                .WithHint("Where its antenna is. Without it, it finds that by itself").VisibleWhen = () => IsReceiver(Septentrio);
            Add(label14, Coordinate(input_septentriofixedatitude, -90, 90, 9, "°"));
            Add(label17, Coordinate(input_septentriofixedlongitude, -180, 180, 9, "°"));
            Add(label18, Cell.Of(button_septentriosetposition), Coordinate(input_septentriofixedaltitude, -1000, 30000, 4, "m"));
            Add(label21);
            _setup.AddAcross(Constellation(chk_septentriogps), Constellation(chk_septentrioglonass), Constellation(chk_septentriogalileo),
                Constellation(chk_septentriobeidou)).VisibleWhen = () => IsReceiver(Septentrio);
            Add(label19, Cell.Of(cmb_septentriortcmamount, 120, tip(label19)));
            var interval = (NumberCell) Cell.Of(input_septentriortcminterval, 0, tip(label20));
            interval.Units = "s";
            Add(label20, Cell.Of(button_septentriortcminterval), interval);
        }

        // a box of the designer's that holds a number as its text
        private static NumberCell Number(TextBox box, double least, double most, double step, int decimals, string units, string tip,
            CultureInfo culture = null)
        {
            culture = culture ?? CultureInfo.InvariantCulture;
            return new NumberCell(() => double.TryParse(box.Text, NumberStyles.Float, culture, out double value) ? value : double.NaN,
                    a => box.Text = a.ToString("0." + new string('#', decimals), culture), () => least, () => most, step, decimals)
                {Units = units, ToolTip = tip, Trimmed = true};
        }

        // the card is for the kind of receiver there is
        private void ShowReceiver()
        {
            _setup.About = IsReceiver(Unicore) ? label22.Text.Trim()
                : IsReceiver(Septentrio) ? "Put its antenna where it sees the whole sky, and keep it there."
                : "The receiver measures its own position first, in a survey. Put its antenna where it sees the whole sky, and keep it there.";
            _setup.Visible = chk_autoconfig.Checked && !IsSource(Ntrip) && comboBoxConfigType.Text.Length > 0;
            bool ublox = IsReceiver(Ublox);
            _add.Visible = _saved.Visible = ublox;
            _setup.LayOut();
        }

        private (string Name, string What) SurveyState()
        {
            if (basepos != PointLatLngAlt.Zero)
                return ("Uses a saved position", (basepos.Tag?.Length > 0 ? basepos.Tag + ". " : "") + "Only right with the antenna where it was.");
            if (!threadrun || !lbl_svin.Visible)
                return ("Survey", "Starts once the receiver is connected.");
            return (lbl_svin.Text, string.Join(", ", new[] {label7, label8, label9, label10}.Where(a => a.Visible).Select(a => a.Text)));
        }

        private static bool IsFound(PointLatLngAlt position)
        {
            return position != null && (position.Lat != 0 || position.Lng != 0);
        }

        // the grid holds them, and is off the page
        private void AddSaved()
        {
            _add = new ActionCard("Saved positions",
                "With the antenna back at one of these, the base station works at once, without a survey.", 0,
                ActionCard.Button<SecondaryButton>("Add Position", () =>
                {
                    int row = dg_basepos.Rows.Add("0", "0", "0", "New position", "Use", "Delete");
                    foreach (var column in new DataGridViewColumn[] {Lat, Long, Alt, BaseName1})
                        dg_basepos_CellEndEdit(dg_basepos, new DataGridViewCellEventArgs(column.Index, row));
                    ShowSaved();
                }));
            var right = TextFormatFlags.Right;
            _saved.AddColumn(BaseName1.HeaderText, 180, 3).AddColumn(Lat.HeaderText, 150, 2, right).AddColumn(Long.HeaderText, 150, 2, right)
                .AddColumn(Alt.HeaderText, 120, 1, right).AddColumn("", 120);
        }

        private void ShowSaved()
        {
            _saved.ClearRows();
            foreach (DataGridViewRow row in dg_basepos.Rows)
            {
                if (row.IsNewRow)
                    continue;

                int index = row.Index;
                string Get(DataGridViewColumn column) => Convert.ToString(dg_basepos[column.Index, index].Value, CultureInfo.InvariantCulture);
                void Set(DataGridViewColumn column, string value)
                {
                    dg_basepos[column.Index, index].Value = value;
                    dg_basepos_CellEndEdit(dg_basepos, new DataGridViewCellEventArgs(column.Index, index));
                }

                double Value(DataGridViewColumn column) =>
                    double.TryParse(Get(column), NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? value : 0;
                NumberCell Coordinate(DataGridViewColumn column, double least, double most, int decimals, double step) =>
                    new NumberCell(() => Value(column), a => Set(column, a.ToString(CultureInfo.InvariantCulture)), () => least, () => most, step, decimals)
                        {Trimmed = true};

                bool InUse() => basepos != PointLatLngAlt.Zero && basepos.Lat == Value(Lat) && basepos.Lng == Value(Long) && basepos.Alt == Value(Alt);
                void Press(DataGridViewColumn column) => dg_basepos_CellContentClick(dg_basepos, new DataGridViewCellEventArgs(column.Index, index));

                _saved.AddRow(new TextCell(() => Get(BaseName1), a => Set(BaseName1, a)), Coordinate(Lat, -90, 90, 9, 0.0000001),
                    Coordinate(Long, -180, 180, 9, 0.0000001), Coordinate(Alt, -1000, 30000, 3, 0.1),
                    new Cell[]
                    {
                        new ButtonCell(() => InUse() ? "In use" : "Use", () => Press(Use)) {Width = 80, On = InUse, EnabledWhen = () => !InUse()},
                        Cell.IconButton(RowIcon.Delete, () =>
                        {
                            // one that isn't there isn't used either
                            if (InUse())
                                ForgetBasePos();
                            Press(Delete);
                            ShowSaved();
                        }, "Delete it")
                    }).Mark = () => InUse() ? Look.Accent : (Color?) null;
            }

            _saved.LayOut();
        }

        #endregion

        #region What comes in

        private static string KindOf(int message)
        {
            switch (message)
            {
                case 1005:
                case 1006:
                // a moving u-blox base
                case 4072:
                    return Base;
                case int gps when gps >= 1001 && gps <= 1004 || gps >= 1071 && gps <= 1077:
                    return "GPS";
                case int glonass when glonass >= 1009 && glonass <= 1012 || glonass >= 1081 && glonass <= 1087:
                    return "GLONASS";
                case int galileo when galileo >= 1091 && galileo <= 1097:
                    return "Galileo";
                case int qzss when qzss >= 1111 && qzss <= 1117:
                    return "QZSS";
                case int beidou when beidou >= 1121 && beidou <= 1127:
                    return "BeiDou";
                default:
                    return null;
            }
        }

        private void AddHeard()
        {
            _heard.AddColumn("From the base", 130, 1).AddColumn("Heard", 130, 1).AddColumn("Satellites", 80, 0, TextFormatFlags.HorizontalCenter)
                .AddColumn("Signal, good from 40 dB", 420, 5);
            var names = new Dictionary<string, Control> {{Base, label5}, {"GPS", label12}, {"GLONASS", label13}, {"Galileo", label16}, {"BeiDou", label15}};
            foreach (var part in Parts)
            {
                var name = names.TryGetValue(part.Name, out var label) ? Named(label) : part.Name;
                var row = _heard.AddRow(name,
                    new ValueCell(() => AgeOf(part.Name, part.Seconds).Text) {Live = true, Ink = () => AgeOf(part.Name, part.Seconds).Ink},
                    part.Name == Base ? null : new ValueCell(() => In(part.System).Count > 0 ? In(part.System).Count.ToString() : "") {Live = true, Middle = true},
                    part.Name == Base ? (Cell) new ValueCell(Position) {Live = true, Copies = true, VisibleWhen = () => Position().Length > 0}
                        : new SatellitesCell(() => In(part.System)));
                // only over Asia and Australia
                if (part.Name == "QZSS")
                    row.VisibleWhen = () => In(part.System).Count > 0;
            }
        }

        private static List<rtcm3.ob> In(char system)
        {
            return Satellites.TryGetValue(system, out var all) ? all : new List<rtcm3.ob>();
        }

        private static (string Text, Color Ink) AgeOf(string part, int seconds)
        {
            if (!Heard.TryGetValue(part, out var at))
                return ("Not yet", Look.Dim(Look.Page));
            int age = (int) (DateTime.Now - at).TotalSeconds;
            // only what is missed stands out
            return age <= seconds ? ("Receiving", Look.Ink)
                : (age < 120 ? age + " s ago" : age / 60 + " min ago", Look.Warning);
        }

        private static string Position()
        {
            var position = MainV2.comPort.MAV.cs.Base;
            return !Heard.ContainsKey(Base) || !IsFound(position) ? ""
                : string.Format(CultureInfo.InvariantCulture, "{0:0.0000000}, {1:0.0000000}, {2:0.00} m", position.Lat, position.Lng, position.Alt);
        }

        private static string FixName()
        {
            var stream = MainV2.comPort.BaseStream;
            return stream == null || !stream.IsOpen ? "No vehicle" : ToolStripVehicleState.GetFixTypeString((int) MainV2.comPort.MAV.cs.gpsstatus);
        }

        private void ShowSatellites(List<rtcm3.ob> obs)
        {
            Satellites[obs[0].sys] = obs.OrderBy(a => a.prn).ToList();
            _heard.RefreshLive();
        }

        /// <summary>What has changed since the last time. For the timer.</summary>
        private void ShowLive()
        {
            var seen = msgseen.OrderBy(a => a.Key).Select(a => Regex.Replace(a.Key, "^(Rtcm|Sbp|Ubx|Can)(?=.)", b => b.Value.ToUpperInvariant() + " ") +
                                                              ": " + a.Value).ToList();
            _messages.Hint = seen.Count > 0 ? string.Join(", ", seen) : "None yet";
            _survey.Hint = SurveyState().What;
            foreach (var surface in new CellSurface[] {_live, _heard, _setup})
                surface.RefreshLive();
        }

        /// <summary>A constellation's satellites, each as a bar of its signal over its number.</summary>
        private sealed class SatellitesCell : Cell
        {
            // the signal a bar is empty and full at, and from where it is good, in dB-Hz
            private const int Least = 25, Most = 55, Good = 40;

            private readonly Func<List<rtcm3.ob>> _get;

            public SatellitesCell(Func<List<rtcm3.ob>> get)
            {
                _get = get;
                Live = true;
                ToolTipWhen = () => Wrap(string.Join(", ", _get().Select(a => a.sys + a.prn.ToString() + ": " + a.snr + " dB")), 80);
            }

            protected internal override string Shows => string.Join(" ", _get().Select(a => a.prn + ":" + a.snr));

            protected internal override int Wanted => 220;

            protected internal override bool Fills => true;

            protected internal override bool CanUse => false;

            protected internal override Cursor CursorAt(Rectangle r, Point at) => Cursors.Default;

            protected internal override void Paint(Graphics g, Rectangle r, CellLook look)
            {
                var all = _get();
                int step = Math.Min(26, (r.Width - Look.CellPad * 2) / Math.Max(1, all.Count)), foot = Look.Small.Height;
                for (int i = 0; i < all.Count; i++)
                {
                    var bar = new Rectangle(r.X + Look.CellPad + i * step, r.Y + 5, Math.Max(2, step - 8), r.Height - foot - 8);
                    Flat.DrawBar(g, bar, 0, (all[i].snr - Least) / (double) (Most - Least), Look.BarTrack(look.Back),
                        all[i].snr >= Good ? Look.BarFill(look.Back) : Look.Blend(look.Back, Look.Ink, 0.35), true);
                    if (step >= 14)
                        TextRenderer.DrawText(g, all[i].prn.ToString(), Look.Small, new Rectangle(bar.X - 4, bar.Bottom + 1, bar.Width + 8, foot),
                            Look.Dim(look.Back), Look.OneLine & ~TextFormatFlags.EndEllipsis | TextFormatFlags.HorizontalCenter);
                }
            }
        }

        #endregion

        // the zoom down its right edge and the imagery's attribution beside it, as the app's other maps have them
        private void DressMap()
        {
            const int edge = 8;
            var zoom = new MapZoom(myGMAP1);
            myGMAP1.EmptyTileColor = Color.Gray;
            myGMAP1.ShowCenter = myGMAP1.ShowCopyright = false;
            myGMAP1.OverlayPanel = new MapPanels(myGMAP1, zoom);
            myGMAP1.Paint += (s, e) =>
            {
                var g = e.Graphics;
                var was = g.Save();
                g.SmoothingMode = SmoothingMode.AntiAlias;
                // ClearType fringes on the translucent fills
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                var size = myGMAP1.ClientSize;
                zoom.Bounds = new Rectangle(size.Width - edge - MapZoom.Width, edge, MapZoom.Width, size.Height - edge * 2);
                zoom.Draw(g);
                MapButton.DrawAttribution(g, myGMAP1.MapProvider?.Copyright,
                    RectangleF.FromLTRB(edge, edge, zoom.Bounds.Left - edge, size.Height - edge / 2f));
                g.Restore(was);
            };
        }
    }
}
