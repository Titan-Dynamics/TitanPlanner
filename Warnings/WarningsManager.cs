using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using MissionPlanner.Controls;

namespace MissionPlanner.Warnings
{
    /// <summary>
    /// The warnings the planner gives as a reading goes past a limit: what it says and how often, or the color it gives the
    /// reading on the Quick tab. One can have more conditions, all of which have to hold. They count as they are changed, and
    /// are saved as the window is closed.
    /// </summary>
    public class WarningsManager : CardWindow
    {
        private readonly SettingsTable _table = new SettingsTable
            {EmptyText = "No warnings yet. Add one to hear, say, that the battery is low or the vehicle is far away."};

        private readonly List<DropItem> _readings;
        private readonly List<DropItem> _colors;

        public WarningsManager()
        {
            Text = "Warning Manager";
            CustomWarning.defaultsrc = MainV2.comPort.MAV.cs;
            // one whose reading isn't a number stops those after it from being looked at
            _readings = ReadingCells.List(typeof(CurrentState).GetProperties()
                .Where(a => Type.GetTypeCode(a.PropertyType) >= TypeCode.SByte && Type.GetTypeCode(a.PropertyType) <= TypeCode.Decimal ||
                            a.PropertyType == typeof(bool)).Select(a => a.Name));
            _colors = ReadingCells.Colors(Enum.GetNames(typeof(CustomWarning.WarningColors)).Skip(1));

            _table.AddColumn("When", 190, 3).AddColumn("", 104).AddColumn("Limit", 96, 0, TextFormatFlags.Right).AddColumn("Then", 124)
                .AddColumn("What it says, or the color", 180, 4).AddColumn("Again after", 92, 0, TextFormatFlags.Right).AddColumn("", 64)
                .AddColumn("", 36);
            Page.Add(new CardText("Has the planner say something, or color a reading on the Quick tab, when a value goes past a limit.", 9.5F, dim: true), 0);
            Page.Add(_table, 10);
            Page.FillsDown = true;
            SetUp(960, Cell.Button("Add a warning", Add, ButtonTone.Main));
            ClientSize = new System.Drawing.Size(960, 360);
            Reload();
            FormClosing += (s, e) => Save();
        }

        private void Reload()
        {
            _table.ClearRows();
            lock (WarningEngine.warnings)
            {
                foreach (var warning in WarningEngine.warnings)
                {
                    for (CustomWarning part = warning, above = null; part != null; above = part, part = part.Child)
                        AddRow(warning, above, part);
                }

                int count = WarningEngine.warnings.Count;
                Say(count == 0 ? "" : count == 1 ? "1 warning" : count + " warnings");
            }

            _table.LayOut();
        }

        // a warning's first condition, with what it does, or one that has to hold too
        private void AddRow(CustomWarning warning, CustomWarning above, CustomWarning part)
        {
            bool first = above == null;
            bool Speaks() => warning.type == CustomWarning.WarningType.SpeakAndText;
            SetReading(part, part.Name);
            // the warning's own counts for all of it
            if (!first)
                part.RepeatTime = 0;

            var reading = ReadingCells.Reading(_readings, () => part.Name, a => SetReading(part, a));
            reading.Strong = first;
            var comparison = ReadingCells.Comparison("never", () => (int) part.ConditionType, a => part.ConditionType = (CustomWarning.Conditional) a);
            var limit = ReadingCells.Limit(() => part.Warning, a => part.Warning = a, () => part.ConditionType != CustomWarning.Conditional.NONE);
            var and = Cell.Button("And", () =>
            {
                lock (WarningEngine.warnings)
                    part.Child = new CustomWarning {Name = part.Name, RepeatTime = 0};
                Reload();
            });
            and.VisibleWhen = () => part.Child == null && Speaks();
            and.ToolTip = "Only when another reading is past a limit too";
            var remove = Cell.IconButton(RowIcon.Delete, () =>
            {
                lock (WarningEngine.warnings)
                {
                    if (first)
                        WarningEngine.warnings.Remove(part);
                    else
                        above.Child = part.Child;
                }

                Reload();
            }, first ? "Delete the warning" : "Delete the condition");
            if (!first)
            {
                _table.AddRow(new Cell[] {new ValueCell(() => "and") {Dim = true, Width = 44}, reading}, comparison, limit, null, null, null, and, remove);
                return;
            }

            var does = Cell.Choice(() => new[] {new DropItem("say it", CustomWarning.WarningType.SpeakAndText),
                new DropItem("color the reading", CustomWarning.WarningType.Coloring)}, () => warning.type, a =>
            {
                warning.type = (CustomWarning.WarningType) a;
                warning.Text = Speaks() ? new CustomWarning().Text : "";
                warning.RepeatTime = Speaks() ? 10 : 0;
                if (!Speaks() && _colors.All(b => !Equals(b.Value, warning.color)))
                    warning.color = nameof(CustomWarning.WarningColors.Red);
            });
            var says = new TextCell(() => warning.Text, a => warning.Text = a)
            {
                VisibleWhen = Speaks,
                ToolTip = "{name} is what the reading is called in the code, {value} what it is, and {warning} the limit"
            };
            var color = Cell.Choice(() => _colors, () => warning.color, a => warning.color = (string) a);
            color.VisibleWhen = () => !Speaks();
            var again = Cell.Number(() => warning.RepeatTime, a => warning.RepeatTime = (int) a, 0, 3600, 1, 0, "s");
            again.VisibleWhen = Speaks;
            _table.AddRow(reading, comparison, limit, does, new Cell[] {says, color}, again, and, remove);
        }

        // one of an older version that isn't there any more stays until another is picked
        private static void SetReading(CustomWarning part, string name)
        {
            try
            {
                part.SetField(name);
            }
            catch (MissingFieldException)
            {
            }
        }

        private void Add()
        {
            var warning = new CustomWarning {Name = nameof(CurrentState.battery_remaining)};
            lock (WarningEngine.warnings)
                WarningEngine.warnings.Add(warning);
            Reload();
        }

        private static void Save()
        {
            try
            {
                WarningEngine.SaveConfig();
            }
            catch (Exception ex)
            {
                CustomMessageBox.Show("The warnings couldn't be saved: " + ex.Message, Strings.ERROR);
            }
        }
    }
}
