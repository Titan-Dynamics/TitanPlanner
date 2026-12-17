using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace MissionPlanner.Controls.PreFlight
{
    /// <summary>
    /// Edits the preflight checklist: what each check is called and shows, and when it is ticked by itself. One can have more
    /// conditions, all of which have to hold. The list changes as it is edited, and is saved as the window is closed.
    /// </summary>
    public class CheckListEditor : CardWindow
    {
        private readonly CheckListControl _parent;
        private readonly SettingsTable _table = new SettingsTable {EmptyText = "No checks yet."};
        private readonly List<DropItem> _readings;

        private readonly List<DropItem> _colors = ReadingCells.Colors(Enum.GetValues(typeof(KnownColor)).Cast<KnownColor>()
            .Where(a => !Color.FromKnownColor(a).IsSystemColor && a != KnownColor.Transparent).Select(a => a.ToString()));

        public CheckListEditor(CheckListControl parent)
        {
            _parent = parent;
            Text = "Preflight Checklist";
            CheckListItem.defaultsrc = MainV2.comPort.MAV.cs;
            _readings = ReadingCells.List(new CheckListItem().GetOptions().Where(a => a != "PARAM"));
            _readings.Insert(0, new DropItem("A parameter", "PARAM")
                {ToolTip = "The one whose name is in the check's name, in braces: Battery {BATT_CAPACITY}"});

            _table.AddColumn("Check", 170, 3).AddColumn("What it shows", 110, 2).AddColumn("Ticked when", 170, 3).AddColumn("", 104)
                .AddColumn("Limit", 92, 0, TextFormatFlags.Right).AddColumn("Ticked", 96).AddColumn("Not ticked", 96).AddColumn("", 64)
                .AddColumn("", 100);
            Page.Add(new CardText("The checks of the FLY screen's PreFlight tab. {value} in what one shows is the reading, and {trigger} the limit.", 9.5F,
                dim: true), 0);
            Page.Add(_table, 10);
            Page.FillsDown = true;
            SetUp(1100, Cell.Button("Add a check", Add, ButtonTone.Main));
            Reload();
            FormClosing += (s, e) => Save();
        }

        private void Reload()
        {
            _table.ClearRows();
            lock (_parent.CheckListItems)
            {
                foreach (var check in _parent.CheckListItems)
                {
                    for (CheckListItem part = check, above = null; part != null; above = part, part = part.Child)
                        AddRow(check, above, part);
                }

                int count = _parent.CheckListItems.Count;
                Say(count == 1 ? "1 check" : count + " checks");
            }

            _table.LayOut();
            _parent.Redraw();
        }

        // a check with its first condition, or one that has to hold too
        private void AddRow(CheckListItem check, CheckListItem above, CheckListItem part)
        {
            bool first = above == null;
            SetReading(part, part.Name);
            var reading = ReadingCells.Reading(_readings, () => part.Name, a => SetReading(part, a));
            var comparison = ReadingCells.Comparison("by hand", () => (int) part.ConditionType, a => part.ConditionType = (CheckListItem.Conditional) a);
            var limit = ReadingCells.Limit(() => part.TriggerValue, a => part.TriggerValue = a,
                () => part.ConditionType != CheckListItem.Conditional.NONE);
            var and = Cell.Button("And", () => Change(() => part.Child = new CheckListItem {Name = part.Name, Description = "", Text = ""}));
            and.VisibleWhen = () => part.Child == null && part.ConditionType != CheckListItem.Conditional.NONE;
            and.ToolTip = "Only when another reading is past a limit too";
            if (!first)
            {
                _table.AddRow(null, null, new Cell[] {new ValueCell(() => "and") {Dim = true, Width = 44}, reading}, comparison, limit, null, null, and,
                    Cell.IconButton(RowIcon.Delete, () => Change(() => above.Child = part.Child), "Delete the condition"));
                return;
            }

            Cell ColorOf(Func<string> get, Action<string> set) => Cell.Choice(() => _colors, get, a => set((string) a));
            void Move(int by)
            {
                var checks = _parent.CheckListItems;
                int from = checks.IndexOf(check), to = from + by;
                if (to >= 0 && to < checks.Count)
                    Change(() =>
                    {
                        checks[from] = checks[to];
                        checks[to] = check;
                    });
            }

            _table.AddRow(new TextCell(() => check.Description, a => check.Description = a) {Placeholder = "What to check"},
                new TextCell(() => check.Text, a => check.Text = a), reading, comparison, limit, ColorOf(() => check.TrueColor, a => check.TrueColor = a),
                ColorOf(() => check.FalseColor, a => check.FalseColor = a), and, new Cell[]
                {
                    Cell.IconButton(RowIcon.Up, () => Move(-1), "Move it up"), Cell.IconButton(RowIcon.Down, () => Move(1), "Move it down"),
                    Cell.IconButton(RowIcon.Delete, () => Change(() => _parent.CheckListItems.Remove(check)), "Delete the check")
                });
        }

        private void Change(Action change)
        {
            lock (_parent.CheckListItems)
                change();
            Reload();
        }

        // one of an older version that isn't there any more stays until another is picked
        private static void SetReading(CheckListItem part, string name)
        {
            try
            {
                part.SetField(name);
            }
            catch (MissingFieldException)
            {
            }
        }

        private void Save()
        {
            try
            {
                _parent.SaveConfig();
            }
            catch (Exception ex)
            {
                CustomMessageBox.Show("The checklist couldn't be saved: " + ex.Message, Strings.ERROR);
            }
        }

        private void Add()
        {
            Change(() => _parent.CheckListItems.Add(new CheckListItem
                {Description = "", Text = "", Name = nameof(CurrentState.gpsstatus), TrueColor = "Green", FalseColor = "Red"}));
        }
    }
}
