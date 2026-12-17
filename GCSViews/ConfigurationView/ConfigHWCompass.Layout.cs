using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using MissionPlanner.Controls;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    // the page as the newer one looks: the designer's controls hold the values and the texts, off the page
    public partial class ConfigHWCompass
    {
        private readonly SettingsTable _table = new SettingsTable();
        private SettingsCard _settings;
        private CompassCalibration _calibration;
        private ActionCard _withApp, _large, _quick;
        private CardText _others, _boards, _none;
        private CardPage _page;

        private void BuildPage()
        {
            _table.AddColumn("Compass", 120, 2).AddColumn(CHK_compass1_use.Text, 90, 0, TextFormatFlags.HorizontalCenter)
                .AddColumn(CHK_compass1_external.Text, 110, 0, TextFormatFlags.HorizontalCenter).AddColumn("Orientation", 160, 3)
                .AddColumn(LBL_compass1_offset.Text, 130, 2).AddColumn(LBL_compass1_mot.Text, 150, 2);
            AddCompass(groupBoxCompass1, "COMPASS_USE", CHK_compass1_use, "COMPASS_EXTERNAL", CHK_compass1_external, "COMPASS_ORIENT",
                CMB_compass1_orient, LBL_compass1_offset, LBL_compass1_mot);
            AddCompass(groupBoxCompass2, "COMPASS_USE2", CHK_compass2_use, "COMPASS_EXTERN2", CHK_compass2_external, "COMPASS_ORIENT2",
                CMB_compass2_orient, LBL_compass2_offset, LBL_compass2_mot);
            AddCompass(groupBoxCompass3, "COMPASS_USE3", CHK_compass3_use, "COMPASS_EXTERN3", CHK_compass3_external, "COMPASS_ORIENT3",
                CMB_compass3_orient, LBL_compass3_offset, LBL_compass3_mot);

            _settings = new SettingsCard(groupBoxGeneralSettings.Text);
            var primary = Cell.Of(CMB_primary_compass, 0, Tip("COMPASS_PRIMARY"));
            // there is one to choose only of several
            primary.VisibleWhen = () => groupBoxCompass2.Visible;
            _settings.Add(LBL_primary_compass, primary).WithHint("The one the vehicle goes by as long as it works");
            _settings.Add(CHK_autodec.Text, Cell.Of(CHK_autodec, 0, Tip("COMPASS_AUTODEC")))
                .WithHint("The difference between magnetic and true north, worked out from the GPS position");
            var declination = _settings.Add("Declination", Cell.Of(TXT_declination_deg, 64, Tip("COMPASS_DEC")), Cell.Of(label2),
                Cell.Of(TXT_declination_min, 64, Tip("COMPASS_DEC")), Cell.Of(label3),
                Cell.Button(linkLabelmagdec.Text, () => linkLabel1_LinkClicked(this, null)));
            declination.Indented = true;
            declination.VisibleWhen = () => !CHK_autodec.Checked;
            _settings.Add(CHK_compass_learn.Text, Cell.Of(CHK_compass_learn, 0, Tip("COMPASS_LEARN")))
                .WithHint("The vehicle corrects the calibration as it flies");

            var names = new[] {label7, label8, label9};
            _calibration = new CompassCalibration(i => names[i].Text, (ButtonCell) Cell.Of(BUT_OBmagcalstart),
                (ButtonCell) Cell.Of(BUT_OBmagcalaccept), (ButtonCell) Cell.Of(BUT_OBmagcalcancel));
            _calibration.Card.Title = groupBoxonboardcalib.Text;
            _calibration.Card.Add(label10, Cell.Of(mavlinkComboBoxfitness, 0, Tip("COMPASS_CAL_FIT"))).WithHint(label6.Text);

            _others = new CardText("Other ways to calibrate", 10.5F, FontStyle.Bold);
            _withApp = new ActionCard(groupBoxmpcalib.Text,
                "For a vehicle that can't calibrate by itself: turn it around every axis while the app records what its compasses read.", 0,
                Button(linkLabel1, () => linkLabel1_LinkClicked_1(this, null)), Button(BUT_MagCalibrationLive, () => BUT_MagCalibration_Click(this, null)));
            var title = but_largemagcal.Text;
            but_largemagcal.Text = "Enter Heading";
            _large = _calibration.LargeVehicleCard(title, Button(but_largemagcal, () => but_largemagcal_Click(this, null)));
            _boards = new CardText("Older boards", 10.5F, FontStyle.Bold);
            _quick = new ActionCard("Quick setup", label1.Text, 0, Button(buttonQuickPixhawk, () => buttonQuickPixhawk_Click(this, null)),
                Button(QuickAPM25, () => QuickAPM25_Click(this, null)), Button(buttonAPMExternal, () => buttonAPMExternal_Click(this, null)));
            _none = new CardText("This vehicle has no compass, or its compasses are turned off.", 9.5F);

            _page = new CardPage(label5.Text, "Which compasses the vehicle uses, how they are mounted, and their calibration.");
            _page.SuspendLayout();
            _page.Add(_none, 20);
            _page.Add(_table, 20);
            _page.Add(_settings);
            _page.Add(_calibration.Card);
            _page.Add(_others, 26);
            _page.Add(_withApp);
            _page.Add(_large);
            _page.Add(_boards, 26);
            _page.Add(_quick);
            _page.ResumeLayout(false);
            Controls.Clear();
            Controls.Add(_page);
        }

        private void AddCompass(Control name, string useName, CheckBox use, string externalName, CheckBox external, string orientName, Control orient,
            Control offsets, Control motors)
        {
            _table.AddRow(new ValueCell(() => name.Text) {Strong = true}, Cell.Of(use, 0, Tip(useName)), Cell.Of(external, 0, Tip(externalName)),
                new[] {Cell.Of(orient, 0, Tip(orientName)), new ValueCell(() => "As the board") {Dim = true, VisibleWhen = () => !external.Checked}},
                Cell.Of(offsets), Cell.Of(motors)).VisibleWhen = () => name.Visible;
        }

        private static string Tip(string param)
        {
            return Cell.Description(param, MainV2.comPort.MAV.cs.firmware.ToString());
        }

        // does what one of the page's does, with its text, and less weight than Start
        private static SecondaryButton Button(Control old, Action click)
        {
            var button = ActionCard.Button<SecondaryButton>(old.Text, click);
            button.Width = Math.Max(button.Width, Look.ButtonWidth(old.Text));
            return button;
        }

        // what the code has left of the page for this vehicle
        private void ShowPresent(bool compasses)
        {
            bool onboard = compasses && groupBoxonboardcalib.Visible;
            _none.Visible = !compasses;
            _table.Visible = _settings.Visible = _large.Visible = compasses;
            _calibration.Card.Visible = _others.Visible = onboard;
            _withApp.Visible = compasses && groupBoxmpcalib.Visible;
            _boards.Visible = _quick.Visible = compasses && buttonQuickPixhawk.Visible;
        }
    }
}
