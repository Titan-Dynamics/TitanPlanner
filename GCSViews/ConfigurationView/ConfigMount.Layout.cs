using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using MissionPlanner.Controls;
using MissionPlanner.Properties;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    // the page as cards: the gimbal, each of its axes with what it needs once it has an output, where it points by itself, and
    // the shutter. Its cells read the vehicle's parameters by the names it has them by, so there is nothing to fill in.
    public partial class ConfigMount
    {
        // two in a row of a narrow card, and one as wide as both
        private const int AngleWidth = 84, PulseWidth = 96, ChoiceWidth = AngleWidth + 8 + PulseWidth;

        // at one scale, the vehicle in the same place, and without the empty space round the camera's
        private static readonly Image TiltPicture = Part(Resources.cameraGimalPitch1, new Rectangle(0, 24, 350, 151));
        private static readonly Image RollPicture = Resources.cameraGimalRoll1;
        private static readonly Image PanPicture = Resources.cameraGimalYaw;

        private readonly List<SettingsCard> _cards = new List<SettingsCard>();
        private readonly CardText _none = new CardText("This vehicle's firmware has no camera gimbal.", 9.5F);
        private SettingsCard _gimbal, _shutter;
        private CardGrid _axes, _others;
        private CardStack _angles;
        private CardPage _page;

        private static Image Part(Bitmap picture, Rectangle part) => picture.Clone(part, picture.PixelFormat);

        // the camera of Windows' icon font, in one color as the menu's icons are; where the font isn't there, the old picture
        private static Image CameraPicture()
        {
            foreach (var name in new[] {"Segoe Fluent Icons", "Segoe MDL2 Assets"})
            {
                using (var font = new Font(name, 56, GraphicsUnit.Pixel))
                {
                    if (!string.Equals(font.Name, name, StringComparison.OrdinalIgnoreCase))
                        continue;
                    var picture = new Bitmap(64, 64);
                    using (var g = Graphics.FromImage(picture))
                    using (var ink = new SolidBrush(Look.Blend(Look.Surface, Look.Ink, 0.8)))
                    using (var middle = new StringFormat {Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center})
                    {
                        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                        g.DrawString("\uE722", font, ink, new RectangleF(0, 0, picture.Width, picture.Height), middle);
                    }

                    return picture;
                }
            }

            return Part(Resources.Shutter, new Rectangle(104, 7, 139, 136));
        }

        private void BuildPage()
        {
            var texts = new ComponentResourceManager(typeof(ConfigMount));
            string Text(string name) => texts.GetString(name + ".Text");
            string tilt = Text("label5"), roll = Text("label6"), pan = Text("label15");

            // what it is, and once that is another than the flight controller started with, a way to start it with that
            void AddType(SettingsCard card, params string[] names)
            {
                card.Add(Text("label43"), Choice(220, ReadHidden, names));
                card.Add("Reboot to use this", new ButtonCell(() => "Reboot", Reboot)
                    {Width = 90, Tone = ButtonTone.Main, EnabledWhen = () => _writing.Count == 0}).VisibleWhen = () => IsNew(NameOf(names));
            }

            _gimbal = NewCard("Gimbal");
            AddType(_gimbal, "MNT1_TYPE", "MNT_TYPE");
            _gimbal.Add("Mode at startup", Choice(220, null, "MNT1_DEFLT_MODE", "MNT_DEFLT_MODE", "MNT_MODE")).VisibleWhen = () => GimbalOn;
            _gimbal.Add("Full stick turns it at", Amount("°/s", 0, 90, 5, 0, "MNT1_RC_RATE"))
                .VisibleWhen = () => GimbalOn;

            SettingsCard Axis(string name, Image picture, int function, int option, string setting, string older, string input,
                string least, string most, double end, string steady = null)
            {
                var card = NewCard(name);
                card.Picture = picture;
                // one without a servo stays where it is
                bool Turns() => !GimbalByServo || Which(_outputs, function) != null;
                card.Add("Servo output", Pick(_outputs, function, ChoiceWidth)).VisibleWhen = () => GimbalByServo;
                foreach (var (to, which) in new[] {(least, "MIN"), (most, "MAX")})
                {
                    var angle = Amount("°", -end, end, 5, 0, "MNT1_" + setting + "_" + which, "MNT_ANG" + which + "_" + older, 100);
                    angle.Width = AngleWidth;
                    card.Add(to, angle, Pulse(() => GimbalByServo ? OfOutput(function, which) : null, PulseWidth)).VisibleWhen = Turns;
                }

                card.Add(Text("mavlinkCheckBoxTR"), Reversed(function)).VisibleWhen = () => GimbalByServo;
                var channel = Pick(_channels, option, ChoiceWidth);
                channel.VisibleWhen = () => Has("MNT1_TYPE") && _channels.Names.Count > 0;
                card.Add(Text("label22"), OldChannel("MNT_RC_IN_" + input), channel).VisibleWhen = Turns;
                // newer firmware always does
                if (steady != null)
                    card.Add(steady, Tick("MNT_STAB_" + input)).VisibleWhen = Turns;
                return card;
            }

            _axes = new CardGrid(290,
                Axis(tilt, TiltPicture, TiltOutput, TiltOption, "PITCH", "TIL", "TILT", "Down to", "Up to", 90,
                    Text("CHK_stab_tilt")),
                Axis(roll, RollPicture, RollOutput, RollOption, "ROLL", "ROL", "ROLL", "Left to", "Right to", 180,
                    Text("CHK_stab_roll")),
                Axis(pan, PanPicture, PanOutput, PanOption, "YAW", "PAN", "PAN", "Left to", "Right to", 180));

            SettingsCard Angles(string name, string setting)
            {
                var card = NewCard(name);
                foreach (var (axis, letter) in new[] {(tilt, "Y"), (roll, "X"), (pan, "Z")})
                    card.Add(axis, Amount("°", -180, 180, 5, 1, "MNT1_" + setting + letter, "MNT_" + setting + letter));
                return card;
            }

            _angles = new CardStack(Angles(Text("groupBox5"), "NEUTRAL_"), Angles(Text("groupBox4"), "RETRACT_"));

            _shutter = NewCard(Text("label41"));
            _shutter.Picture = CameraPicture();
            Disposed += (s, e) => _shutter.Picture.Dispose();
            bool Pushes() => ShutterByServo && Which(_outputs, CameraOutput) != null;
            AddType(_shutter, "CAM1_TYPE", "CAM_TRIGG_TYPE");
            _shutter.Add("Servo output", Pick(_outputs, CameraOutput, 220)).VisibleWhen = () => ShutterByServo;
            _shutter.Add(Text("label36"), Pulse(() => OfOutput(CameraOutput, "MIN"), 106), Pulse(() => OfOutput(CameraOutput, "MAX"), 106))
                .VisibleWhen = Pushes;
            _shutter.Add("Relay", Pick(_relays, CameraRelay, 220)).VisibleWhen = () => ShutterByRelay;
            _shutter.Add(Text("label38"), Pulse(() => NameOf("CAM1_SERVO_ON", "CAM_SERVO_ON"), 106)).VisibleWhen = Pushes;
            _shutter.Add(Text("label38"), Choice(106, null, "CAM1_RELAY_ON", "CAM_RELAY_ON")).VisibleWhen = () => ShutterByRelay;
            _shutter.Add(Text("label37"), Pulse(() => NameOf("CAM1_SERVO_OFF", "CAM_SERVO_OFF"), 106)).VisibleWhen = Pushes;
            var held = Amount("s", 0, 5, 0.1, 2, "CAM1_DURATION", "CAM_DURATION", 10);
            held.Width = 106;
            _shutter.Add("Held for", held).VisibleWhen = () => Pushes() || ShutterByRelay;
            _shutter.Add(Text("label22"), Pick(_channels, CameraOption, 220))
                .VisibleWhen = () => Shutter != 0;

            _others = new CardGrid(400, _shutter, _angles) {Packed = true};

            var wiki = ActionCard.Button<SecondaryButton>(Text("LNK_wiki"), OpenWiki);
            wiki.Width = 72;
            _page = new CardPage("Camera Gimbal", "Set up the gimbal and camera shutter", wiki);
            _page.Add(_gimbal, 20);
            _page.Add(_axes, 10);
            _page.Add(_others);
            _page.Add(_none, 20);
            Controls.Add(_page);
        }

        private SettingsCard NewCard(string title)
        {
            var card = new SettingsCard(title);
            _cards.Add(card);
            return card;
        }

        #region Its cells

        // one of a parameter's options
        private ChoiceCell Choice(int width, Action then, params string[] names)
        {
            string Name() => NameOf(names);
            return new ChoiceCell(() => OptionsOf(Name()).Select(a => new DropItem(a.Value, a.Key)), () => Whole(Name()), a =>
            {
                if ((int) a != Whole(Name()))
                    Write(Name(), (int) a, then);
            }) {Width = width, VisibleWhen = () => Name() != null, ToolTipWhen = () => About(Name())};
        }

        // a number, with how many of the older parameter's units make one of it
        private NumberCell Amount(string units, double least, double most, double step, int decimals, string name, string older = null, double per = 1)
        {
            string Name() => NameOf(name, older);
            double Per() => Name() == older ? per : 1;
            return new NumberCell(() => Value(Name()) / Per(), a => Write(Name(), a * Per(), null, EditDelayMs), () => least, () => most, step, decimals)
                {Units = units, Trimmed = true, VisibleWhen = () => Name() != null, ToolTipWhen = () => About(Name())};
        }

        private NumberCell Pulse(Func<string> name, int width)
        {
            return new NumberCell(() => Value(name()), a => Write(name(), a, null, EditDelayMs), () => 800, () => 2200, 10)
                {Width = width, Units = "µs", VisibleWhen = () => name() != null, ToolTipWhen = () => About(name())};
        }

        private TickCell Tick(string name)
        {
            return new TickCell(() => Whole(name) == 1, a => Write(name, a ? 1 : 0)) {VisibleWhen = () => Has(name), ToolTipWhen = () => About(name)};
        }

        // 1 for a reversed output and 0 for one that isn't, or -1 and 1 on older firmware
        private TickCell Reversed(int function)
        {
            string Name() => OfOutput(function, "REVERSED", "REV");
            bool Older() => Name().EndsWith("_REV", StringComparison.Ordinal);
            return new TickCell(() => Name() != null && Whole(Name()) == (Older() ? -1 : 1), a => Write(Name(), Older() ? a ? -1 : 1 : a ? 1 : 0))
                {VisibleWhen = () => Name() != null, ToolTipWhen = () => About(Name())};
        }

        // which of the outputs, channels or relays does something, with what each of the others is for
        private ChoiceCell Pick(Slots slots, int what, int width)
        {
            // not one of the sticks' channels, unless it is that already
            bool Shown(string name) => slots != _channels || Slots.NumberOf(name) > 4 || Whole(name) == what;
            return new ChoiceCell(
                () => new[] {new DropItem("None")}.Concat(slots.Names.Where(Shown)
                    .Select(a => new DropItem(TextOf(slots, a), a) {Detail = Whole(a) == what ? null : UseOf(slots, a)})),
                () => Which(slots, what), a => Give(slots, (string) a, what))
            {
                Width = width, FaintWhen = () => Which(slots, what) == null, VisibleWhen = () => slots.Names.Count > 0,
                ToolTipWhen = () => About(Which(slots, what))
            };
        }

        // by its number, in a parameter of the gimbal's
        private ChoiceCell OldChannel(string name)
        {
            return new ChoiceCell(() => new[] {new DropItem("None", 0)}.Concat(Enumerable.Range(5, 12).Select(a => new DropItem("Channel " + a, a))),
                () => Whole(name), a => Write(name, (int) a))
            {
                Width = ChoiceWidth, FaintWhen = () => Whole(name) == 0, VisibleWhen = () => Has(name), ToolTipWhen = () => About(name)
            };
        }

        #endregion

        /// <summary>Shows what goes with what the vehicle has now.</summary>
        private void ShowPage()
        {
            _page.SuspendLayout();
            _gimbal.Visible = HasGimbal;
            _gimbal.About = !Has("MNT1_TYPE") || !GimbalOn || GimbalSettings.Any(Has) ? null
                : _reading ? "Reading its settings from the vehicle…" : "Its settings come once the vehicle has restarted and is connected again.";
            _axes.Visible = GimbalOn;
            _angles.Visible = GimbalOn;
            _shutter.Visible = ShutterName != null;
            _none.Visible = !HasGimbal && ShutterName == null;
            foreach (var card in _cards)
                card.LayOut();
            _page.ResumeLayout(true);
        }
    }
}
