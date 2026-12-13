using MissionPlanner.Utilities;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// The Command Center's Add Data: the Status values and the MAVLink fields of the messages heard on the link, in
    /// one list with a search (every word typed must match). Those chosen, several with Ctrl or Shift, are in
    /// <see cref="Chosen"/> once it closes with OK; a double-click adds one at once.
    /// </summary>
    public class CommandCenterPicker : Form
    {
        // a line of the list and the graph it adds
        private sealed class Entry
        {
            public CommandCenterGraph Graph;
            public string Text;
            public string Search;

            public override string ToString()
            {
                return Text;
            }
        }

        private readonly List<Entry> _all;
        private readonly PlaceholderTextBox _search;
        private readonly ListBox _list;
        private readonly MyButton _add;

        /// <summary>The graphs to add, in the list's order.</summary>
        public List<CommandCenterGraph> Chosen { get; } = new List<CommandCenterGraph>();

        public CommandCenterPicker()
        {
            Text = "Add Data";
            ClientSize = new Size(620, 620);
            MinimumSize = new Size(360, 300);
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            MinimizeBox = false;
            Icon = MainV2.instance?.Icon;

            _search = new PlaceholderTextBox
            {
                Dock = DockStyle.Top,
                Font = new Font(Font.FontFamily, 10),
                PlaceholderText = "Search Status values and MAVLink fields",
                PlaceholderColor = Color.Gray,
                MinimumSize = new Size(0, 28),
                Height = 28
            };
            _search.TextChanged += (s, e) => Filter();

            _list = new ListBox
            {
                Dock = DockStyle.Fill,
                SelectionMode = SelectionMode.MultiExtended,
                IntegralHeight = false,
                BorderStyle = BorderStyle.None,
                HorizontalScrollbar = true
            };
            _list.SelectedIndexChanged += (s, e) => _add.Enabled = _list.SelectedItems.Count > 0;
            _list.DoubleClick += (s, e) =>
            {
                if (_list.SelectedItem != null)
                    Add(new[] {(Entry) _list.SelectedItem});
            };

            _add = new MyButton {Text = "Add", Width = 90, Height = 26, Enabled = false, Margin = new Padding(8, 0, 0, 0)};
            _add.Click += (s, e) => Add(_list.SelectedItems.Cast<Entry>());
            var cancel = new MyButton
            {
                Text = "Cancel", Width = 90, Height = 26, DialogResult = DialogResult.Cancel, Margin = new Padding(8, 0, 0, 0)
            };
            CancelButton = cancel;

            var hint = new Label
            {
                AutoSize = true,
                Text = "Ctrl or Shift to choose several",
                Margin = new Padding(0, 6, 0, 0)
            };

            var buttons = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom,
                Height = 40,
                FlowDirection = FlowDirection.RightToLeft,
                WrapContents = false,
                Padding = new Padding(8, 7, 8, 7)
            };
            buttons.Controls.Add(cancel);
            buttons.Controls.Add(_add);
            buttons.Controls.Add(hint);

            // a little room between the search and the list
            var gap = new Panel {Dock = DockStyle.Top, Height = 6};

            Controls.Add(_list);
            Controls.Add(gap);
            Controls.Add(_search);
            Controls.Add(buttons);
            Padding = new Padding(8, 8, 8, 0);

            _all = Entries();
            Filter();

            ThemeManager.ApplyThemeTo(this);
            _search.ApplyTheme();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            _search.Focus();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            // from the search, Down goes into the list and Enter adds what is chosen (or the first line)
            if (_search.Focused && keyData == Keys.Down && _list.Items.Count > 0)
            {
                _list.ClearSelected();
                _list.SelectedIndex = 0;
                _list.Focus();
                return true;
            }

            if (keyData == Keys.Enter && (_search.Focused || _list.Focused))
            {
                if (_list.SelectedItems.Count > 0)
                    Add(_list.SelectedItems.Cast<Entry>());
                else if (_list.Items.Count > 0)
                    Add(new[] {(Entry) _list.Items[0]});
                return true;
            }

            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void Add(IEnumerable<Entry> entries)
        {
            Chosen.AddRange(entries.Select(a => a.Graph));
            if (Chosen.Count == 0)
                return;
            DialogResult = DialogResult.OK;
            Close();
        }

        // the lines whose text has every word of the search
        private void Filter()
        {
            var words = _search.Text.ToLowerInvariant()
                .Split(new[] {' '}, StringSplitOptions.RemoveEmptyEntries);
            var shown = _all.Where(a => words.All(w => a.Search.Contains(w))).Cast<object>().ToArray();

            _list.BeginUpdate();
            _list.Items.Clear();
            _list.Items.AddRange(shown);
            _list.EndUpdate();
            _add.Enabled = false;
        }

        /// <summary>
        /// The Status values (of the vehicle selected), then the MAVLink fields that can be graphed of each message
        /// heard from each system and component, by system, component and message.
        /// </summary>
        private static List<Entry> Entries()
        {
            var entries = new List<Entry>();

            var cs = MainV2.comPort?.MAV?.cs;
            foreach (var name in StatusValues.Graphable())
            {
                string description;
                try
                {
                    description = cs?.GetNameandUnit(name) ?? name;
                }
                catch
                {
                    description = name;
                }

                var text = "Status: " + name + (description != name ? "  (" + description + ")" : "");
                entries.Add(new Entry
                {
                    Graph = CommandCenterGraph.ForStatus(name), Text = text, Search = text.ToLowerInvariant()
                });
            }

            var fields = new List<Entry>();
            MAVState[] mavs;
            try
            {
                mavs = MainV2.comPort?.MAVlist?.ToArray() ?? new MAVState[0];
            }
            catch
            {
                mavs = new MAVState[0];
            }

            foreach (var mav in mavs.OrderBy(a => a.sysid).ThenBy(a => a.compid))
            {
                uint[] heard;
                try
                {
                    // the link's thread adds to it
                    heard = mav.packetspersecond.Keys.ToArray();
                }
                catch
                {
                    continue;
                }

                var messages = heard
                    .Select(a => MAVLink.MAVLINK_MESSAGE_INFOS.GetMessageInfo(a))
                    .Where(a => a.type != null)
                    .OrderBy(a => a.name, StringComparer.Ordinal);
                foreach (var info in messages)
                {
                    foreach (var field in MAVLinkFields.Of(info.type))
                    {
                        if (!MAVLinkFields.IsGraphable(field))
                            continue;

                        var key = new MAVLinkFieldKey(mav.sysid, mav.compid, info.msgid, info.name, field);
                        var units = MAVLinkFields.Units(field);
                        var text = key.Title + (units.Length > 0 ? "  [" + units + "]" : "");
                        fields.Add(new Entry
                        {
                            Graph = CommandCenterGraph.ForField(mav.sysid, mav.compid, info.msgid, field.Name),
                            Text = text,
                            Search = text.ToLowerInvariant()
                        });
                    }
                }
            }

            entries.AddRange(fields);
            return entries;
        }
    }
}
