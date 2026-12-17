using System;
using System.Windows.Forms;
using MissionPlanner.ArduPilot;
using MissionPlanner.Controls;
using MissionPlanner.Properties;
using MissionPlanner.Utilities;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    // how the page looks: a tile for each firmware, the release to install, how it is going, and the other ways to install
    // one, each with what it does
    public partial class ConfigFirmwareManifest
    {
        // in the box's order
        private static readonly APFirmware.RELEASE_TYPES[] Releases =
            {APFirmware.RELEASE_TYPES.OFFICIAL, APFirmware.RELEASE_TYPES.BETA, APFirmware.RELEASE_TYPES.DEV};

        private readonly ComboBox _releases = new ComboBox();
        private readonly CardWarning _warning = new CardWarning();
        private readonly StatusCard _status = new StatusCard();
        private PictureTile[] _tiles;
        private ActionCard _allFirmware;
        private SegmentBox _releaseBox;

        private void BuildPage()
        {
            SuspendLayout();

            _releases.Items.AddRange(new object[] {"Official", "Beta", "Dev"});
            _releases.SelectedIndex = 0;
            _releases.SelectedIndexChanged += (s, e) => ChooseRelease(Releases[_releases.SelectedIndex]);
            _releaseBox = new SegmentBox(_releases, "Official", "Beta", "Dev");

            _tiles = new[]
            {
                Tile("Plane", "Fixed wing and VTOL", APFirmware.MAV_TYPE.FIXED_WING, Resources.APM_airframes_001),
                // one firmware for every frame, which is chosen once it is installed
                Tile("Copter", "Tri, quad, Y6, hexa, octa", APFirmware.MAV_TYPE.Copter, Resources.FW_icons_2013_logos_04),
                Tile("Helicopter", "Traditional", APFirmware.MAV_TYPE.HELICOPTER, Resources.APM_airframes_08),
                Tile("Rover", "Cars and boats", APFirmware.MAV_TYPE.GROUND_ROVER, Resources.rover_11),
                Tile("Sub", "Underwater vehicles", APFirmware.MAV_TYPE.SUBMARINE, Resources.sub),
                Tile("Antenna Tracker", "Points at the vehicle", APFirmware.MAV_TYPE.ANTENNA_TRACKER,
                    Resources.Antenna_Tracker_01)
            };

            _allFirmware = new ActionCard("All firmware",
                "Choose from every board, vehicle and version, for a board that isn't recognized or another version.", 0,
                ActionCard.Button<SecondaryButton>("Browse", () => LookForPort(APFirmware.MAV_TYPE.Copter, true)));

            var page = new CardPage("Install Firmware",
                "Plug the flight controller in over USB, then pick what it's for. The firmware for its board is found, " +
                "downloaded and installed.", _releaseBox);
            page.Add(_warning, 16);
            page.Add(new CardGrid(148, _tiles), 20);
            page.Add(_status);
            page.AddHeading("Other firmware");
            page.Add(new CardGrid(400, _allFirmware,
                new ActionCard("Firmware file",
                    "Install an .apj, .px4, .hex, .bin or .dfu file from this computer.", 0,
                    ActionCard.Button<SecondaryButton>("Load File", LoadFile))));
            page.AddHeading("Bootloader");
            page.Add(new CardGrid(400,
                new ActionCard("Force bootloader",
                    "Restart the board on the port picked at the top right into its bootloader, ready to take firmware.", 0,
                    ActionCard.Button<SecondaryButton>("Restart", ForceBootloader)),
                new ActionCard("Update bootloader",
                    "Replace the board's bootloader with the one in its firmware. It takes up to 5 minutes, and a board that " +
                    "is unplugged while it does may not start again.", 0, DangerButton("Update", UpdateBootloader))));
            Controls.Add(page);

            Name = "ConfigFirmwareManifest";
            ResumeLayout(false);
        }

        private PictureTile Tile(string name, string covers, APFirmware.MAV_TYPE type, System.Drawing.Image picture)
        {
            var tile = new PictureTile(name, covers, picture) {Tag = type, Enabled = false, Note = ""};
            tile.Click += (s, e) => Install(tile);
            return tile;
        }

        internal static SecondaryButton DangerButton(string text, Action click)
        {
            var button = ActionCard.Button<SecondaryButton>(text, click);
            button.Danger = true;
            return button;
        }
    }
}
