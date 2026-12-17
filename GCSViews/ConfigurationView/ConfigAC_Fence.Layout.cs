using System;
using System.ComponentModel;
using System.Linq;
using MissionPlanner.Controls;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    // the page as cards: the fence, each kind of it with its tick and its limit, and what the vehicle does at it
    public partial class ConfigAC_Fence
    {
        private PageParams _params;
        private SettingsCard _fence, _crossed;
        private CardText _none;

        private static MAVLink.MAVLinkParamList Param => MainV2.comPort.MAV.param;

        private static string Firmware => MainV2.comPort.MAV.cs.firmware.ToString();

        // older firmware only lists the others while it is
        private static bool IsOn()
        {
            return PageParams.Whole("FENCE_ENABLE") > 0;
        }

        private void BuildPage()
        {
            Name = "ConfigAC_Fence";
            var texts = new ComponentResourceManager(typeof(ConfigAC_Fence));
            string Text(string name) => texts.GetString(name + ".Text");
            _params = new PageParams(this, ShowOn);

            _fence = new SettingsCard("The fence");
            _fence.Add(Text("label3enable"), _params.Add("FENCE_ENABLE", Cell.ParamTick(1, 0, "FENCE_ENABLE"), turns: true))
                .WithHint("A switch on the radio can turn it on and off too: pick Fence Enable for it on Flight Modes.");
            var byItself = PageParams.Worded(_params.Cells(IsOn, "FENCE_AUTOENABLE"), "No", "From takeoff until landing",
                "From takeoff, all but the lowest while landing", "While armed");
            byItself[0].Width = 290;
            _fence.Add("Turn it on by itself", byItself);
            _fence.Add(Text("label6maxalt"), Kind(MaxAltitude, "FENCE_ALT_MAX", From("FENCE_ALT_MAX_TP"), Distance("FENCE_ALT_MAX", 10, 1000)));
            _fence.Add(Text("label8minalt"), Kind(MinAltitude, "FENCE_ALT_MIN", From("FENCE_ALT_MIN_TP"), Distance("FENCE_ALT_MIN", -100, 100)))
                .WithHint("It counts once the vehicle has been higher.");
            _fence.Add(Text("label7maxrad"), Kind(Circle, "FENCE_RADIUS", Distance("FENCE_RADIUS", 30, 65536)));
            _fence.Add("Areas and circles of your own", Kind(Polygons, "FENCE_TYPE")).WithHint("Draw them on the PLAN screen, under Fence.");
            _fence.Add("Stop before it by", Distance("FENCE_MARGIN", 1, 10)).WithHint("In the modes that hold a position, such as Loiter.");
            _fence.Add("Options", _params.Cells(IsOn, "FENCE_OPTIONS"));

            _crossed = new SettingsCard("When it is crossed");
            _crossed.Add(Text("label5action"), _params.Cells(IsOn, "FENCE_ACTION"));
            _crossed.Add(Text("label2rtlalt"), Param.ContainsKey("RTL_ALT_M") ? Distance("RTL_ALT_M", 1, 500) : Distance("RTL_ALT", 1, 500, 100))
                .WithHint("It climbs to this, above home, before it flies back.");

            _none = new CardText("This vehicle's firmware has no geofence.", 9.5F);

            var page = new CardPage(Text("label1gftitle"), "Keeps the vehicle from flying too high or too far, and brings it back if it does.");
            page.Add(_fence, 20);
            page.Add(_crossed);
            page.Add(_none, 20);
            Controls.Add(page);
        }

        // a kind's limit, while it is on, and its tick
        private Cell[] Kind(int kind, string name, params Cell[] limit)
        {
            bool On() => (_kinds & kind) != 0;
            foreach (var cell in limit)
            {
                var has = cell.VisibleWhen;
                cell.VisibleWhen = () => On() && has();
            }

            var tick = Cell.Tick(On, a => TurnKind(kind, a));
            tick.VisibleWhen = () => Param.ContainsKey("FENCE_TYPE") && Param.ContainsKey(name);
            tick.ToolTip = Cell.Description("FENCE_TYPE", Firmware);
            return limit.Append(tick).ToArray();
        }

        // what a height is from, on newer firmware
        private Cell From(string name)
        {
            var cell = _params.Cells(IsOn, name)[0];
            cell.Width = 150;
            return cell;
        }

        // in the app's units, of a parameter in meters, or in those of the scale
        private Cell Distance(string name, float least, float most, float scale = 1)
        {
            var number = new MavlinkNumericUpDown();
            var cell = Cell.Of(number, toolTip: Cell.Description(name, Firmware));
            PageParams.In(CurrentState.DistanceUnit, new[] {cell});
            cell.Read = () =>
            {
                float units = (float) CurrentState.fromDistDisplayUnit(scale);
                number.setup(least, most, units, 1, name, Param);
                // its range is in the parameter's units
                number.Maximum = Math.Max(number.Maximum, (decimal) Math.Round(most * scale / units));
            };
            return _params.Add(name, cell, IsOn);
        }

        private void ShowOn()
        {
            bool has = Param.ContainsKey("FENCE_ENABLE");
            _fence.Visible = _crossed.Visible = has;
            _none.Visible = !has;
        }
    }
}
