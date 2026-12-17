using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using MissionPlanner.ArduPilot;
using MissionPlanner.Controls;
using MissionPlanner.Properties;
using MissionPlanner.Utilities;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    // how the page looks: a tile for each class of multirotor, one for each shape the class in use can have, and lists of
    // everything else the firmware has, which is all there is for a rover or a helicopter
    public partial class ConfigFrameClassType
    {
        internal const int LeastTile = 112;

        internal const string ShapesAbout = "From above, with the front at the top. Green motors turn clockwise and blue ones " +
                                            "counterclockwise. The numbers are those of the motors on Servo Output";

        // the shapes' order: those most fly first
        private static readonly int[] ShapeOrder = {1, 12, 18, 13, 14, 0, 3, 2, 15, 4, 5, 19, 10, 11, 6, 17, 16};

        private readonly CardWarning _warning = new CardWarning();
        private readonly CardGrid _classes = new CardGrid(LeastTile) {Tiled = true};
        private readonly CardGrid _shapes = new CardGrid(LeastTile) {Tiled = true};
        private CardText _shapesTitle, _shapesAbout;
        private SettingsCard _all;
        private List<DropItem> _classOptions, _typeOptions;
        private PictureTile[] _classTiles = new PictureTile[0], _shapeTiles = new PictureTile[0];
        // the class whose shapes show
        private int _shapesOf = -1;

        private void BuildPage()
        {
            var texts = new ComponentResourceManager(typeof(ConfigFrameClassType));
            string Named(string name) => texts.GetString(name + ".Text");
            string classTitle = Named("groupBox3"), typeTitle = Named("groupBox2");

            var firmware = MainV2.comPort.MAV.cs.firmware;
            _classOptions = Options(_classParam);
            _typeOptions = Options(_typeParam);
            bool rover = firmware == Firmwares.ArduRover, heli = MainV2.comPort.MAV.aptype == MAVLink.MAV_TYPE.HELICOPTER;
            bool multirotor = !rover && !heli;

            var page = new CardPage("Frame Type", (rover ? "What the vehicle is, and how its wheels are laid out."
                : heli ? "Which helicopter it is." : "How many motors there are, where they are and how they are numbered.") +
                " Restart the flight controller after changing it.");
            if (multirotor)
            {
                // those the firmware has
                PictureTile Tile(motor_frame_class frame, string name, string about, Image picture)
                {
                    var option = _classOptions.FirstOrDefault(a => (int) a.Value == (int) frame);
                    if (option == null)
                        return null;
                    var tile = picture != null ? new PictureTile(name, about, picture, 64)
                        : new PictureTile(name, about, (g, box, back, ink) => FrameDiagram.Of((int) frame, 0)?.Draw(g, Rectangle.Inflate(box, -8, 0), back), 64);
                    tile.Tag = (int) frame;
                    tile.Click += (s, e) => DoClass(frame);
                    return tile;
                }

                _classTiles = new[]
                {
                    Tile(motor_frame_class.MOTOR_FRAME_QUAD, Named("radioButtonQuad"), "4 motors", Resources.FW_icons_2013_logos_04),
                    Tile(motor_frame_class.MOTOR_FRAME_HEXA, Named("radioButtonHexa"), "6 motors", Resources.FW_icons_2013_logos_10),
                    Tile(motor_frame_class.MOTOR_FRAME_OCTA, Named("radioButtonOcta"), "8 motors", Resources.FW_icons_2013_logos_12),
                    Tile(motor_frame_class.MOTOR_FRAME_OCTAQUAD, Named("radioButtonOctaQuad"), "8 motors, 4 arms", Resources.FW_icons_2013_logos_06),
                    Tile(motor_frame_class.MOTOR_FRAME_Y6, Named("radioButtonY6"), "6 motors, 3 arms", Resources.FW_icons_2013_logos_07),
                    Tile(motor_frame_class.MOTOR_FRAME_TRI, Named("radioButtonTri"), "3 motors", Resources.FW_icons_2013_logos_08),
                    firmware == Firmwares.ArduPlane ? Tile(motor_frame_class.MOTOR_FRAME_TAILSITTER, "Single or dual", "Tailsitters", null)
                        : Tile(motor_frame_class.MOTOR_FRAME_TAILSITTER, "Bicopter", "2 motors", null),
                    Tile(motor_frame_class.MOTOR_FRAME_HELI, Named("radioButtonHeli"), "Needs heli firmware", Resources.FW_icons_2013_logos_13)
                }.Where(a => a != null).ToArray();
                _classes.SetCards(_classTiles);

                page.AddHeading(classTitle);
                page.Add(_classes);
                // under the classes, so one that is picked stays where it is as this comes
                page.Add(_warning);
                _shapesTitle = new CardText(typeTitle, 10.5F, FontStyle.Bold);
                _shapesAbout = new CardText("", 9.5F, dim: true);
                page.Add(_shapesTitle, 26);
                page.Add(_shapesAbout, 4);
                page.Add(_shapes);
            }

            _all = new SettingsCard(multirotor ? "Any other frame" : null,
                multirotor ? "Every class and type the firmware has, for a frame that isn't above." : null);
            _all.Add(classTitle, All(_classParam, _classOptions, () => (int) work_frame_class, a => DoClass((motor_frame_class) a)));
            if (!heli)
                _all.Add(typeTitle, All(_typeParam, _typeOptions, () => (int) work_frame_type, a => DoType((motor_frame_type) a)));
            page.Add(_all, 20);
            Controls.Add(page);
        }

        private static List<DropItem> Options(string param)
        {
            return ParameterMetaDataRepository.GetParameterOptionsInt(param, MainV2.comPort.MAV.cs.firmware.ToString())
                .Select(a => new DropItem(a.Value, a.Key)).ToList();
        }

        private static Cell All(string param, List<DropItem> options, Func<int> get, Action<int> set)
        {
            var cell = Cell.Choice(() => options, () => get(), a => set((int) a));
            cell.ToolTip = Cell.Description(param, MainV2.comPort.MAV.cs.firmware.ToString());
            return cell;
        }

        // the shapes ArduPilot has for a class, as it numbers them
        private IEnumerable<int> ShapesOf(int frame)
        {
            return MotorFrameImages.Frames.Where(a => a.frameClass == frame).Select(a => SameShape(frame, a.frameType))
                .Where(a => _typeOptions.Count == 0 || _typeOptions.Any(b => (int) b.Value == a))
                .OrderBy(a => Array.IndexOf(ShapeOrder, a));
        }

        // a Y6 flies as Y6A with any type that isn't another Y6's, and a deca has one X
        private static int SameShape(int frame, int type)
        {
            return frame == (int) motor_frame_class.MOTOR_FRAME_Y6 && type != 10 && type != 11 || frame == 14 && type == 14 ? 1 : type;
        }

        /// <summary>A tile of a shape: its name, what sets it apart unless told otherwise, and its motors.</summary>
        internal static PictureTile ShapeTile(int frame, int type, string apart = null)
        {
            var (name, about) = ShapeName(frame, type);
            var diagram = FrameDiagram.Of(frame, frame == (int) motor_frame_class.MOTOR_FRAME_Y6 && type == 1 ? 0 : type);
            return new PictureTile(name, apart ?? about, (g, box, back, ink) => diagram?.Draw(g, box, back, ink), 84) {Tag = type};
        }

        private static (string Name, string About) ShapeName(int frame, int type)
        {
            // four arms as an X has, of which an H only turns the other way
            bool four = frame == (int) motor_frame_class.MOTOR_FRAME_QUAD || frame == (int) motor_frame_class.MOTOR_FRAME_OCTAQUAD;
            switch (type)
            {
                case 0: return ("Plus", "One arm forward");
                case 1: return frame == (int) motor_frame_class.MOTOR_FRAME_Y6 ? ("Y6A", "The older Y6") : ("X", "ArduPilot's order");
                case 2: return ("V", "Wider at the front");
                case 3: return ("H", four ? "Turns opposite to X" : "Arms in an H");
                case 4: return ("V-tail", "Rear blows outward");
                case 5: return ("A-tail", "Rear blows inward");
                case 6: return ("Plus", "Turns the other way");
                case 10: return ("Y6B", "Top props clockwise");
                case 11: return ("Y6F", "FireFly Y6");
                case 12: return ("Betaflight X", "Props in");
                case 13: return ("DJI X", "DJI's order");
                case 14: return ("Clockwise X", "Numbered clockwise");
                case 15: return ("I", "An H on its side");
                case 16: return ("Plus", "No yaw from torque");
                case 17: return ("X", "No yaw from torque");
                case 18: return ("Betaflight X", "Props out");
                case 19: return ("Y4", "2 motors at the rear");
                default: return (type.ToString(), "");
            }
        }

        // the class and type in use, with the shapes of the class
        private void ShowFrame()
        {
            int frame = (int) work_frame_class, type = SameShape(frame, (int) work_frame_type);
            foreach (var tile in _classTiles)
                tile.Picked = (int) tile.Tag == frame;

            if (_shapesTitle != null && _shapesOf != frame)
            {
                _shapesOf = frame;
                var shapes = ShapesOf(frame).ToList();
                // with one there is nothing to pick
                _shapeTiles = shapes.Count < 2 ? new PictureTile[0] : shapes.Select(a => ShapeTile(frame, a)).ToArray();
                foreach (var tile in _shapeTiles)
                    tile.Click += (s, e) => DoType((motor_frame_type) (int) ((Control) s).Tag);
                _shapes.SetCards(_shapeTiles);
                bool pairs = new[] {motor_frame_class.MOTOR_FRAME_OCTAQUAD, motor_frame_class.MOTOR_FRAME_Y6,
                    motor_frame_class.MOTOR_FRAME_DODECAHEXA}.Contains(work_frame_class);
                _shapesAbout.Text = ShapesAbout + (pairs ? ", the top one's first." : ".");
                _shapesTitle.Visible = _shapesAbout.Visible = _shapes.Visible = _shapeTiles.Length > 0;
            }

            foreach (var tile in _shapeTiles)
                tile.Picked = (int) tile.Tag == type;

            string NameOf(List<DropItem> options, int value) => options.FirstOrDefault(a => (int) a.Value == value)?.Text ?? value.ToString();
            _warning.Text = frame == 0 ? "No frame is set, so the motors don't run. Pick yours above."
                : _shapeTiles.Length > 0 && !_shapeTiles.Any(a => a.Picked)
                    ? NameOf(_classOptions, frame) + " has no type " + NameOf(_typeOptions, type) + ", so its motors don't run. Pick one below."
                : "";
            _all.LayOut();
        }
    }
}
