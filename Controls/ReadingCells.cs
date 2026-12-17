using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// Cells for a condition on one of the vehicle's readings, as a warning and a preflight check have: which reading, how it is
    /// compared, and with what.
    /// </summary>
    internal static class ReadingCells
    {
        // by their numbers in CustomWarning.Conditional and CheckListItem.Conditional, in the order they are listed
        private static readonly (int Is, string Text)[] Comparisons =
            {(1, "is below"), (2, "is at most"), (3, "is"), (5, "is at least"), (4, "is above"), (6, "is not")};

        /// <summary>Readings by what they are called, with their names in the code beside that, as a message has them.</summary>
        public static List<DropItem> List(IEnumerable<string> names)
        {
            var state = MainV2.comPort.MAV.cs;
            return names.Select(a => (Name: a, Text: state.GetNameandUnit(a))).OrderBy(a => a.Text, StringComparer.CurrentCultureIgnoreCase)
                .Select(a => new DropItem(a.Text, a.Name) {Detail = a.Text == a.Name ? null : a.Name}).ToList();
        }

        public static ChoiceCell Reading(List<DropItem> readings, Func<string> get, Action<string> set)
        {
            return Cell.Choice(() => readings, get, a => set((string) a));
        }

        /// <param name="none">What it is called when nothing is compared.</param>
        public static ChoiceCell Comparison(string none, Func<int> get, Action<int> set)
        {
            var items = Comparisons.Select(a => new DropItem(a.Text, a.Is)).Concat(new[] {new DropItem(none, 0) {Apart = true}}).ToList();
            var cell = Cell.Choice(() => items, () => get(), a => set((int) a));
            cell.FaintWhen = () => get() == 0;
            return cell;
        }

        public static NumberCell Limit(Func<double> get, Action<double> set, Func<bool> enabled)
        {
            var cell = Cell.Number(get, set, -99999, 99999, 1, 2);
            cell.Trimmed = true;
            cell.EnabledWhen = enabled;
            return cell;
        }

        /// <summary>Colors by their names, each with a patch of it in the list.</summary>
        public static List<DropItem> Colors(IEnumerable<string> names)
        {
            return names.Select(name => new DropItem(name, name)
            {
                Draw = (g, r, back, ink) =>
                {
                    using (var patch = new SolidBrush(Color.FromName(name)))
                        g.FillRectangle(patch, r.X, r.Y + (r.Height - 12) / 2, 20, 12);
                    Look.DrawText(g, name, Look.Text, ink, new Rectangle(r.X + 20, r.Y, r.Width - 20, r.Height));
                }
            }).ToList();
        }
    }
}
