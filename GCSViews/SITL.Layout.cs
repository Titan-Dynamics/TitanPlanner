using System;
using System.Drawing;
using System.Windows.Forms;
using MissionPlanner.ArduPilot;
using MissionPlanner.Controls;
using MissionPlanner.Properties;
using MissionPlanner.Utilities;

namespace MissionPlanner.GCSViews
{
    // the screen as a map to put home on, and beside it the vehicles to start over cards for home, the options and swarms: the
    // designer's controls hold the values, off the screen
    public partial class SITL
    {
        private void BuildPage()
        {
            // two by two in the pane's width
            var vehicles = new CardGrid(150, Tile(label4, "Quad, hexa, octa", Resources.FW_icons_2013_logos_04, pictureBoxquad_Click),
                Tile(label6, "Fixed wing", Resources.APM_airframes_001, pictureBoxplane_Click),
                Tile(label5, "Car", Resources.rover_11, pictureBoxrover_Click),
                Tile(label3, "Traditional", Resources.APM_airframes_08, pictureBoxheli_Click)) {Tight = true};

            var page = new CardPage {Tight = true};
            page.Add(vehicles, 0);
            page.Add(HomeCard(), 8);
            page.Add(OptionsCard(), 8);
            page.Add(SwarmCard(), 8);
            WindowMap.LayOut(this, myGMAP1, page);
        }

        private static PictureTile Tile(Control name, string what, Image picture, EventHandler start)
        {
            var tile = new PictureTile(name.Text, what, picture, 72) {Note = "Start"};
            tile.Click += start;
            return tile;
        }

        private SettingsCard HomeCard()
        {
            var card = new SettingsCard(groupBox3.Text, "Where the vehicle starts. Click on the map to put it there.") {Tight = true};
            card.Add(label_location, Cell.Of(cmb_location, 204));
            var heading = (NumberCell) Cell.Of(NUM_heading);
            heading.Units = "°";
            card.Add(label1, heading);
            var find = (ButtonCell) Cell.Of(findLoc, 0, "Goes to a place or an address");
            var add = (ButtonCell) Cell.Of(addCustomLoc, 0, "Adds home as it is now to the locations, under a name you give");
            find.Tone = add.Tone = ButtonTone.Main;
            card.AddAcross(find, add, Cell.Of(removeCustomLoc, 0, "Takes the location shown off the list"));
            return card;
        }

        private SettingsCard OptionsCard()
        {
            var card = new SettingsCard(groupBox4.Text) {Tight = true};
            cmb_version.DropDownStyle = ComboBoxStyle.DropDownList;
            card.Add(label9, Cell.Of(cmb_version, 168));
            // one that isn't listed can be typed
            var model = (ChoiceCell) Cell.Of(cmb_model, 168, "The frame or simulator behind it, by ArduPilot's name for it");
            model.TextOf = a => a as string == "" ? "Vehicle's own" : null;
            cmb_model.SelectedIndex = 0;
            card.Add(label7, model);
            var speed = (NumberCell) Cell.Of(num_simspeed, 0, "How many times as fast as it would be");
            speed.Units = "x";
            card.Add(label2, speed);
            card.Add(chk_wipe, Cell.Of(chk_wipe)).WithHint("Forgets those it was left with");
            card.Add(label8, Cell.Of(txt_cmdline, 168));
            return card;
        }

        // by what there is several of, each on one link for all of them or a link each
        private SettingsCard SwarmCard()
        {
            var card = new SettingsCard("Swarm",
                "Starts as many as you say. On one link they all come over the first one's; with a link each, each is connected by itself.")
                {Tight = true};

            Cell Start(string links, string toolTip, Action start)
            {
                return new ButtonCell(() => links, start) {Width = 92, ToolTip = toolTip};
            }

            Cell One(Firmwares vehicle, string toolTip) => Start("One link", toolTip, () => StartSwarmChain(vehicle));
            Cell Each(Firmwares vehicle, string toolTip) => Start("A link each", toolTip, () => _ = StartSwarmSeperate(vehicle));

            card.Add("Copters", One(Firmwares.ArduCopter2, KeyboardShortcuts.Label("Starts copters on one link", typeof(SITL), nameof(ShortcutSwarmChain))),
                Each(Firmwares.ArduCopter2, KeyboardShortcuts.Label("Starts copters with a link each", typeof(SITL), nameof(ShortcutSwarmSeparate))));
            card.Add("Planes", One(Firmwares.ArduPlane, null), Each(Firmwares.ArduPlane, null));
            card.Add("Rovers", Each(Firmwares.ArduRover, null));
            return card;
        }
    }
}
