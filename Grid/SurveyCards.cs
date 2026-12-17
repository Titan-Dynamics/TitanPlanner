using System;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using MissionPlanner.Controls;

namespace MissionPlanner.Grid
{
    /// <summary>
    /// What the surveys' windows have alike on their cards: Survey (Grid)'s, and those of the Simple Grid and Face Map plugins.
    /// </summary>
    public static class SurveyCards
    {
        public static SettingsRow Tick(SettingsCard card, CheckBox box, string hint = null)
        {
            return card.Add(box, Cell.Of(box)).WithHint(hint);
        }

        /// <summary>A tick with its text beside it, for several in one row.</summary>
        public static Cell WithText(CheckBox box)
        {
            var cell = (TickCell) Cell.Of(box);
            cell.Text = box.Text;
            return cell;
        }

        public static SettingsRow Under(SettingsRow row, Func<bool> when = null)
        {
            row.Indented = true;
            row.VisibleWhen = when;
            return row;
        }

        public static NumberCell Number(NumericUpDown box, string units, string toolTip = null, int width = 0)
        {
            var cell = (NumberCell) Cell.Of(box, width, toolTip);
            cell.Units = units;
            return cell;
        }

        /// <summary>A number that is kept as text.</summary>
        public static NumberCell Number(TextBox box, double least, double most, int decimals, string units)
        {
            return new NumberCell(() => double.TryParse(box.Text, out var value) ? value : double.NaN,
                a => box.Text = a.ToString(CultureInfo.CurrentCulture), () => least, () => most, decimals == 0 ? 1 : 0.1, decimals)
                {Units = units, Trimmed = true, Live = true};
        }

        /// <summary>A distance for the lines flown out and one for those flown back.</summary>
        public static Cell[] Pair(NumericUpDown there, NumericUpDown back)
        {
            return new Cell[] {Number(there, "m", "Of the lines flown out", 84), Number(back, "m", "Of the lines flown back", 84)};
        }

        /// <summary>The camera, of those in the list, or none.</summary>
        /// <param name="none">Works the survey out again without one, as the list says nothing of that.</param>
        public static Cell Camera(ComboBox cameras, string toolTip, Action none)
        {
            return new ChoiceCell(
                () => new[] {new DropItem("None", "")}.Concat(cameras.Items.Cast<string>().Select((a, i) => new DropItem(a, a) {Apart = i == 0})),
                () => cameras.Text, a =>
                {
                    if ((string) a != "")
                    {
                        cameras.Text = (string) a;
                        return;
                    }

                    // a name that isn't in the list has no index to go
                    cameras.SelectedIndex = -1;
                    cameras.Text = "";
                    none();
                }) {Live = true, ToolTip = toolTip};
        }

        /// <summary>How the photos are taken, and what goes with the way chosen. The ways are in a group box still, which has one of them on.</summary>
        /// <param name="onlyLines">Not in the turns, for the first and the third of them.</param>
        public static void AddTrigger(SettingsCard card, RadioButton byDistance, RadioButton atPoints, RadioButton pulsed, RadioButton held,
            CheckBox onlyLines)
        {
            var ways = new[] {byDistance, atPoints, pulsed, held};
            var way = Cell.Choice(() => ways.Select((a, i) => new DropItem(a.Text, i)), () => Array.FindIndex(ways, a => a.Checked),
                a => ways[(int) a].Checked = true);
            way.Live = true;
            card.Add("Photos are taken", way);
            void Explain()
            {
                card.About = byDistance.Checked ? "The autopilot fires the camera by itself as it flies."
                    : atPoints.Checked ? "A waypoint at each photo point has the autopilot fire the camera."
                    : held.Checked ? "A servo output is held for as long as a line is flown."
                    : onlyLines.Checked ? "A servo output pulses all along a line."
                    : "A waypoint at each photo point has a servo output pulse once.";
                card.LayOut();
            }

            foreach (var one in ways)
                one.CheckedChanged += (s, e) => Explain();
            onlyLines.CheckedChanged += (s, e) => Explain();
            Explain();

            Tick(card, onlyLines, "Not in the turns").VisibleWhen = () => byDistance.Checked || pulsed.Checked;
        }

        /// <summary>A number the settings come to, under the map.</summary>
        public static ReadingCell Reading(Label name, Label value, Func<bool> has, string toolTip = null)
        {
            return new ReadingCell(name.Text.Trim().TrimEnd(':'), () => has() ? value.Text : "–") {ToolTip = toolTip};
        }

        /// <summary>The corner a survey starts from, in words.</summary>
        public static string StartText(object where)
        {
            switch (where as string)
            {
                case nameof(Utilities.Grid.StartPosition.BottomLeft):
                    return "Bottom left";
                case nameof(Utilities.Grid.StartPosition.TopLeft):
                    return "Top left";
                case nameof(Utilities.Grid.StartPosition.BottomRight):
                    return "Bottom right";
                case nameof(Utilities.Grid.StartPosition.TopRight):
                    return "Top right";
                case nameof(Utilities.Grid.StartPosition.Point):
                    return "Corner by its number";
                default:
                    return null;
            }
        }
    }
}
