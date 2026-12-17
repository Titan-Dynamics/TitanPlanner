using System.Drawing;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    // the window as a card with the style, the rules in their lists beside what the one picked has, and OK and Cancel under them
    public partial class MissionStyleEditor
    {
        private const int ListWidth = 330, Edge = 8;

        private void BuildPage()
        {
            SuspendLayout();
            Controls.Clear();
            Font = Look.Text;

            var style = new SettingsCard {Tight = true};
            style.Add("Style", Cell.Of(styleBox, 220), Cell.Of(saveButton, 0, "Keeps the changes in this style's file"),
                Cell.Of(saveAsButton, 0, "Keeps it as another style, in a file of its own"),
                Cell.Of(previewButton, 0, "Draws the mission on the map as it is now"));
            var head = new CardPage {Tight = true, Dock = DockStyle.Top};
            head.Add(style, 0);
            head.Height = style.HeightFor(ListWidth * 3) + Edge * 2;

            foreach (var list in new[] {markerRuleListBox, segmentRuleListBox})
            {
                list.BorderStyle = BorderStyle.None;
                list.IntegralHeight = false;
                // rows as high as a drop-down list's
                list.DrawMode = DrawMode.OwnerDrawFixed;
                list.ItemHeight = Look.MenuRowHeight;
            }

            var edit = new SettingsCard {Tight = true};
            edit.AddAcross(Cell.Of(ruleAddButton), Cell.Of(ruleDuplicateButton), Cell.Of(ruleDeleteButton),
                Cell.IconButton(RowIcon.Up, () => MoveSelectedItem(-1), "Move it up"),
                Cell.IconButton(RowIcon.Down, () => MoveSelectedItem(1), "Move it down: the rules are applied in order, so a later one wins"));

            // the gaps between them are the window's
            var rules = new Panel {Dock = DockStyle.Left, Width = ListWidth + Edge, Padding = new Padding(Edge, 0, 0, Edge)};
            rules.Controls.Add(ruleTabs);
            var under = new Panel {Dock = DockStyle.Bottom, Height = edit.HeightFor(ListWidth) + Edge, Padding = new Padding(0, Edge, 0, 0)};
            edit.Dock = DockStyle.Fill;
            under.Controls.Add(edit);
            rules.Controls.Add(under);

            var rule = new Panel {Dock = DockStyle.Fill, Padding = new Padding(Edge, 0, Edge, Edge)};
            rule.Controls.Add(rulePropertyEditor);

            var ok = (ButtonCell) Cell.Of(okButton);
            ok.Tone = ButtonTone.Main;
            var foot = new CellBar(head, ok, Cell.Of(cancelButton, 0, "Puts back the style there was"))
                {Height = 44, Text = "The rules are applied in order, so a later one wins."};

            Controls.Add(rule);
            Controls.Add(rules);
            Controls.Add(head);
            Controls.Add(foot);
            Text = "Mission Style";
            ClientSize = new Size(940, 600);
            MinimumSize = new Size(720, 420);
            ResumeLayout(true);
        }
    }
}
