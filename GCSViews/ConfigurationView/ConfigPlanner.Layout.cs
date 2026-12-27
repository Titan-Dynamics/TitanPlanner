using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using MissionPlanner.Controls;
using MissionPlanner.Utilities;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    // the page as cards: the designer's controls hold the values, off the page. Those not on a card are set elsewhere: the
    // maps' in their own settings windows, the video's on the Video tab, and the HUD's color in the theme
    public partial class ConfigPlanner
    {
        // what takes a while to find is looked for once the page has come up
        private const int LaterMs = 300;

        private void BuildPage()
        {
            Controls.Clear();

            var page = new CardPage("TitanPlanner", "Application settings");
            page.Add(ProfileCard(), 20);
            // two side by side on all but a narrow page
            page.Add(new CardGrid(420, GeneralCard(), AppearanceCard(), UnitsCard(), ConnectionCard(), RatesCard(), MessagesCard(),
                MapsCard(), UpdatesCard()) {Packed = true});
            page.AddHeading("Keyboard shortcuts");
            page.Add(ShortcutsTable());
            Controls.Add(page);
        }

        private static SettingsRow Tick(SettingsCard card, CheckBox box)
        {
            return card.Add(box, Cell.Of(box));
        }

        private static Cell Choice(ComboBox combo, Func<object, string> text, int width = 0)
        {
            var cell = (ChoiceCell) Cell.Of(combo, width);
            cell.TextOf = text;
            return cell;
        }

        // on one line, over the settings it has
        private SettingsCard ProfileCard()
        {
            var card = new SettingsCard();
            var save = (ButtonCell) Cell.Of(BUT_saveconfig, toolTip: "Keeps the settings in use under a name you give");
            save.Tone = ButtonTone.Main;
            var reset = Cell.Button("Reset", ResetAllSettings, ButtonTone.Danger);
            reset.ToolTip = "Every setting back to its default. TitanPlanner closes and starts again.";
            card.Add("Settings profile", Cell.Of(CMB_configprofile), save, reset);
            return card;
        }

        private SettingsCard UnitsCard()
        {
            var card = new SettingsCard("Units", label99.Text);
            card.Add(label97, Cell.Of(CMB_distunits));
            card.Add(label98, Choice(CMB_speedunits, SpeedText));
            card.Add(label6, Cell.Of(CMB_altunits));
            return card;
        }

        private static string SpeedText(object unit)
        {
            switch (unit as string)
            {
                case nameof(speeds.meters_per_second):
                    return "Meters per second";
                case nameof(speeds.fps):
                    return "Feet per second";
                case nameof(speeds.kph):
                    return "Kilometers per hour";
                case nameof(speeds.mph):
                    return "Miles per hour";
                case nameof(speeds.knots):
                    return "Knots";
                default:
                    return null;
            }
        }

        private SettingsCard AppearanceCard()
        {
            var card = new SettingsCard("Appearance");
            // together as wide as the boxes under them
            card.Add(label4, Choice(CMB_theme, ThemeText, 142),
                Cell.Of(BUT_themecustom, 70, "Edit the theme's colors, the HUD's too, or make one of your own"));
            card.Add(label93, Cell.Of(CMB_language));
            card.Add("Autohide top bar", Cell.Tick(() => MainV2.instance.AutoHideBar, a => MainV2.instance.AutoHideBar = a));
            card.Add("Always start full screen", Cell.Tick(() => Settings.Instance.GetBoolean("always_fullscreen", true),
                a => Settings.Instance["always_fullscreen"] = a.ToString()));
            return card;
        }

        // its file's name: TitanDynamics.mpsystheme is Titan Dynamics, and one of the user's is as they named it
        private static string ThemeText(object file)
        {
            var name = Path.GetFileNameWithoutExtension((string) file);
            return Path.GetExtension((string) file) == ".mpsystheme"
                ? string.Concat(name.Select((a, i) => i > 0 && char.IsUpper(a) && char.IsLower(name[i - 1]) ? " " + a : a.ToString()))
                : name;
        }

        private SettingsCard ConnectionCard()
        {
            var card = new SettingsCard("Connection");
            Tick(card, CHK_autoconnectusb);
            Tick(card, CHK_loadwponconnect);
            Tick(card, CHK_params_bg);
            card.Add("Download other aircraft's parameters in the background", Cell.Tick(() => VehicleParamLoader.Enabled,
                    a => Settings.Instance[VehicleParamLoader.EnabledSetting] = a.ToString()));
            // as it is loaded, or the page is laid out again for it
            CHK_AutoParamCommit.Visible = MainV2.DisplayConfiguration.displayParamCommitButton;
            Tick(card, CHK_AutoParamCommit);
            Tick(card, CHK_resetapmonconnect);
            card.Add(label7, Cell.Of(num_gcsid));
            return card;
        }

        private SettingsCard RatesCard()
        {
            var card = new SettingsCard(label101.Text);
            var boxes = new[] {CMB_rateattitude, CMB_rateposition, CMB_ratestatus, CMB_raterc, CMB_ratesensors};

            // in Hz for attitude, position, status, RC and sensors; the one in use is filled
            Cell Preset(string name, string toolTip, params int[] rates)
            {
                return new ButtonCell(() => name, () => SetRates(rates[0], rates[1], rates[2], rates[3], rates[4]))
                {
                    ToolTip = toolTip, On = () => boxes.Zip(rates, (box, rate) => box.Text == rate.ToString()).All(a => a)
                };
            }

            card.Add("Preset", Preset("Fast", "4 Hz for all", 4, 4, 4, 4, 4),
                // CurrentState's defaults
                Preset("Medium", "Attitude 4 Hz, the rest 2 Hz", 4, 2, 2, 2, 2),
                Preset("Slow", "Attitude 2 Hz, the rest 1 Hz, and no RC", 2, 1, 1, 0, 1));
            card.Add(label102, Rate(CMB_rateattitude));
            card.Add(label103, Rate(CMB_rateposition));
            card.Add(label104, Rate(CMB_ratestatus));
            card.Add(label107, Rate(CMB_raterc));
            card.Add(label33, Rate(CMB_ratesensors));
            return card;
        }

        private static Cell Rate(ComboBox combo)
        {
            return Choice(combo, a => a as string == "-1" ? "Vehicle's own" : a as string == "0" ? "Off" : a + " Hz", 140);
        }

        private SettingsCard MessagesCard()
        {
            var card = new SettingsCard("Messages and speech");
            card.Add("Lowest severity", Cell.Of(CMB_severity)).WithHint(label8.Text);
            Tick(card, chk_norcreceiver);
            card.Add("Show a flight summary on disarm", Cell.Tick(() => FlightTracking.ShowSummary, a => FlightTracking.ShowSummary = a));
            card.Add("Vario", new ButtonCell(() => Vario.run ? Strings.Stop : Strings.Start, () => BUT_Vario_Click(BUT_Vario, EventArgs.Empty))
                {On = () => Vario.run});
            Tick(card, CHK_enablespeech);

            // under it while it is on. Ticked, each asks what to say, which its tooltip then has
            void Spoken(CheckBox box, params string[] says)
            {
                var cell = Cell.Of(box);
                cell.ToolTipWhen = () => string.Join("\n", says.Select(a => Settings.Instance[a]).Where(a => !string.IsNullOrEmpty(a)));
                box.Visible = true;
                var row = card.Add(box, cell);
                row.Indented = true;
                row.VisibleWhen = () => CHK_enablespeech.Checked;
            }

            Spoken(CHK_speechArmedOnly);
            Spoken(CHK_speechwaypoint, "speechwaypoint");
            Spoken(CHK_speechmode, "speechmode");
            Spoken(CHK_speecharmdisarm, "speecharm", "speechdisarm");
            Spoken(CHK_speechbattery, "speechbattery");
            Spoken(CHK_speechaltwarning, "speechalt");
            Spoken(CHK_speechlowspeed, "speechlowgroundspeed", "speechlowairspeed");
            Spoken(CHK_speechadsb);
            Spoken(CHK_speechcustom, "speechcustom");
            return card;
        }

        private SettingsCard GeneralCard()
        {
            var card = new SettingsCard("General");
            var folder = (TextCell) Cell.Of(txt_log_dir, 200);
            folder.IsPath = true;
            folder.ToolTipWhen = () => txt_log_dir.Text;
            card.Add(label3, folder, Cell.Of(BUT_logdirbrowse));
            Tick(card, CHK_Password);
            Tick(card, chk_slowMachine);
            Tick(card, chk_analytics);
            Tick(card, CHK_mavdebug);
            return card;
        }

        // the settings with a window of their own
        private SettingsCard MapsCard()
        {
            const int wide = 110;
            var card = new SettingsCard("Maps and joystick");
            card.Add("2D map", new ButtonCell(() => "Settings", () =>
            {
                if (FlightData.instance != null)
                    FlightData.instance.ShowMap2DSettings();
                else
                    Map2DSettingsDialog.Show(this);
            }) {Width = wide});
            card.Add("3D map", new ButtonCell(() => "Settings", () =>
            {
                if (FlightData.instance != null)
                    FlightData.instance.ShowMap3DSettings();
                else
                    Map3DSettingsDialog.Show(this, Map3DSettings.Load());
            }) {Width = wide});
            card.Add(label96, Cell.Of(BUT_Joystick, wide));
            return card;
        }

        private SettingsCard UpdatesCard()
        {
            const int wide = 130;
            var card = new SettingsCard("Updates");
            card.Add("Newest version", new ButtonCell(() => "Check for Updates", CheckForUpdates) {Width = wide, Tone = ButtonTone.Main});
            card.Add("Newest development build", new ButtonCell(() => "Update to Dev", UpdateToDev) {Width = wide});
            Tick(card, CHK_beta);
            card.Add("Manual downloads", new ButtonCell(() => "GitHub Releases", OpenReleases) {Width = wide});
            DescribeBuild(card);
            return card;
        }

        // the running build and how many releases behind it is, once GitHub answers
        private static async void DescribeBuild(SettingsCard card)
        {
            string text;
            try
            {
                await Task.Delay(LaterMs);
                text = await Task.Run(() => Utilities.Update.DescribeRunningBuild());
            }
            catch
            {
                text = "Couldn't compare this build with the releases.";
            }

            if (!card.IsDisposed)
                card.About = text;
        }

        private static SettingsTable ShortcutsTable()
        {
            var table = new SettingsTable {RowHeight = Look.RowHeight};
            table.AddColumn("Where", 140).AddColumn("Keys", 210).AddColumn("Function", 200, 1);
            ListShortcuts(table);
            return table;
        }

        /// <summary>
        /// The keyboard shortcuts, by where they work, read from their [KeyboardShortcut] declarations: a shortcut
        /// added or changed in the code shows here as it is.
        /// </summary>
        private static async void ListShortcuts(SettingsTable table)
        {
            await Task.Delay(LaterMs);
            var shortcuts = await Task.Run(() => KeyboardShortcuts.All);
            if (table.IsDisposed)
                return;

            // of a run of keys (Ctrl-1 to Ctrl-0) its ends
            KeysCell KeysOf(List<Keys> keys)
            {
                var shown = keys.Count > 2 ? new[] {keys[0], keys[keys.Count - 1]} : keys.ToArray();
                return new KeysCell(keys.Count > 2 ? "to" : "or", shown.Select(KeyboardShortcuts.Parts).ToArray());
            }

            string scope = null;
            foreach (var shortcut in shortcuts)
            {
                table.AddRow(shortcut.Scope == scope ? null : new ValueCell(() => shortcut.Scope) {Strong = true}, KeysOf(shortcut.Keys),
                    shortcut.Description);
                scope = shortcut.Scope;
            }

            table.LayOut();
        }
    }
}
