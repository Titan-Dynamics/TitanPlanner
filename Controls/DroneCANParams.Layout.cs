using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using MissionPlanner.Controls.Logs;
using MissionPlanner.GCSViews.ConfigurationView;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// How a node's parameters look: as the Parameters page has the vehicle's (<see cref="ConfigRawParams"/>). A bar is over the
    /// groups and the table, which says what each value stands for and, in the current row, has the list of what it can be.
    /// </summary>
    public partial class DroneCANParams
    {
        // the documentation of the parameters of nodes that run ArduPilot
        private const string Documented = "AP_Periph";

        private const string GroupsSetting = "nodeparams_groups_hidden";

        private readonly SplitContainer _split = new SplitContainer
            {Size = new Size(1120, 600), Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1, SplitterDistance = 170};

        private readonly TreeView _groups = new TreeView {Dock = DockStyle.Fill};
        // as the Parameters page's: a menu's lines, which show and hide the groups as a pane of places to go is
        private readonly SecondaryButton _showGroups = new SecondaryButton {Text = "", Arrow = ButtonArrow.Menu};
        private readonly SecondaryButton _restart = new SecondaryButton {Text = "Restart Node"};
        private readonly CheckBox _notDefault = new CheckBox {Text = "Not Default"};

        private readonly DataGridViewTextBoxColumn Units = new DataGridViewTextBoxColumn {Name = "Units", HeaderText = "Units", ReadOnly = true};
        private readonly DataGridViewTextBoxColumn Options = new DataGridViewTextBoxColumn {Name = "Options", HeaderText = "Options", ReadOnly = true};
        private readonly DataGridViewTextBoxColumn Desc = new DataGridViewTextBoxColumn {Name = "Desc", HeaderText = "Description", ReadOnly = true};

        // the group picked, or "" for all of them
        private string _group = "";

        private void InitLayout()
        {
            Size = new Size(1200, 680);
            MinimumSize = new Size(600, 320);

            // as the Parameters page has it
            BUT_writePIDS.IgnoreTheme = true;
            BUT_writePIDS.BGGradTop = Color.FromArgb(170, 45, 45);
            BUT_writePIDS.BGGradBot = Color.FromArgb(220, 90, 90);
            BUT_writePIDS.Outline = Color.FromArgb(140, 30, 30);
            BUT_writePIDS.TextColor = BUT_writePIDS.ForeColor = Color.White;
            BUT_compare.Visible = true;

            txt_search.PlaceholderText = label2.Text;
            txt_search.Font = Look.Text;
            txt_search.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            txt_search.Size = new Size(180, Look.FieldHeight);
            txt_search.Margin = new Padding(6, (FieldBox.FieldHeight - Look.FieldHeight) / 2, 12, (FieldBox.FieldHeight - Look.FieldHeight) / 2);

            toolTip1.SetToolTip(BUT_commitToFlash, Translations.Of("Has the node keep its parameters as they are now. Writing them does that too."));
            toolTip1.SetToolTip(_restart, Translations.Of("Some changes apply once the node has started again"));
            _showGroups.Click += (s, e) => ShowGroups(_split.Panel1Collapsed);
            _restart.Click += (s, e) => RestartNode();
            _notDefault.CheckedChanged += chk_modified_CheckedChanged;
            _groups.AfterSelect += (s, e) =>
            {
                // not the first one, which the tree picks itself as it is given the keyboard
                if (e.Action == TreeViewAction.Unknown)
                    return;
                _group = e.Node.Parent == null ? "" : e.Node.Text;
                filterList(txt_search.Text);
            };

            var bar = new ToolBarRow {Dock = DockStyle.Top, Name = "paramsBar"};
            bar.AddSettings(ToolBarRow.Button(_showGroups, Look.FieldHeight), ToolBarRow.Button(BUT_load), ToolBarRow.Button(BUT_save),
                ToolBarRow.Button(BUT_rerequestparams), ToolBarRow.Button(BUT_compare), txt_search, ToolBarRow.Tick(chk_modified),
                ToolBarRow.Tick(_notDefault));
            bar.AddButtons(BUT_writePIDS, BUT_commitToFlash, _restart);

            Params.Dock = DockStyle.Fill;
            _split.Panel1.Controls.Add(_groups);
            _split.Panel2.Controls.Add(Params);
            SplitterBar.Apply(_split);

            Controls.Clear();
            Controls.Add(_split);
            Controls.Add(bar);
            InitColumns();
        }

        private void ShowGroups(bool show)
        {
            _split.Panel1Collapsed = !show;
            toolTip1.SetToolTip(_showGroups, Translations.Of(show ? "Hide the groups" : "Show the groups"));
            Settings.Instance[GroupsSetting] = (!show).ToString();
            if (!show && _group.Length > 0)
            {
                _group = "";
                _groups.SelectedNode = null;
                filterList(txt_search.Text);
            }
        }

        private void InitColumns()
        {
            // after the designer's, which the rest goes by the places of
            Params.Columns.AddRange(Units, Options, Desc);
            var order = new DataGridViewColumn[] {Command, Value, Default, Min, Max, Units, Options, Desc, Fav};
            for (int i = 0; i < order.Length; i++)
                order[i].DisplayIndex = i;

            Params.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.None;
            Params.AllowUserToResizeRows = false;
            var table = TableLook.Of(Params);
            table.EmptyText = () => Params.RowCount > 0 ? "No parameters match." : "The node has no parameters.";
            foreach (var column in new[] {Command, Value, Default, Min, Max, Units})
                column.DefaultCellStyle = new DataGridViewCellStyle {WrapMode = DataGridViewTriState.False};
            Desc.DefaultCellStyle = new DataGridViewCellStyle {WrapMode = DataGridViewTriState.True};
            Command.DefaultCellStyle.Font = Look.RowName;
            foreach (var column in new[] {Default, Min, Max, Units, Desc})
                table.Column(column).Dim = true;
            table.Column(Options).Draw = DrawOptions;
            table.Column(Fav).Icon = CellIcon.Star;
            Fav.HeaderCell.ToolTipText = "Favorites, which are listed first";

            void Give(DataGridViewColumn column, int width)
            {
                column.AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
                column.Width = width;
            }

            Give(Command, 170);
            Give(Value, 84);
            Give(Default, 84);
            Give(Min, 64);
            Give(Max, 64);
            Give(Units, 56);
            Give(Options, 210);
            Give(Fav, 36);
            Desc.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;

            Params.CellMouseUp += (s, e) =>
            {
                if (e.Button == MouseButtons.Left && e.RowIndex >= 0 && e.ColumnIndex == Options.Index)
                    OpenOptions(Params.Rows[e.RowIndex]);
            };
            Params.KeyDown += (s, e) =>
            {
                if (e.KeyCode != Keys.F4 || Params.CurrentRow == null)
                    return;
                OpenOptions(Params.CurrentRow);
                e.Handled = true;
            };
        }

        private static string WidthKey(DataGridViewColumn column)
        {
            return "nodeparams_" + column.Name + "_width";
        }

        #region Options

        private static Rectangle FieldIn(Rectangle cell)
        {
            return new Rectangle(cell.X + 4, cell.Y + (cell.Height - 1 - Look.FieldHeight) / 2, cell.Width - 8, Look.FieldHeight);
        }

        private void DrawOptions(TableCell cell)
        {
            var row = Params.Rows[cell.Row];
            var choices = row.Cells[Options.Index].Tag as ParamChoices;
            var value = row.Cells[Value.Index].Value?.ToString();
            if (choices == null || cell.Row != Params.CurrentCellAddress.Y)
            {
                ConfigRawParams.DrawOptions(cell, cell.Bounds, choices, value);
                return;
            }

            var field = FieldIn(cell.Bounds);
            var fill = Look.FieldOn(cell.Back);
            Look.DrawField(cell.Graphics, field, fill, false, false);
            Look.DrawText(cell.Graphics, choices.NameOf(ParamChoices.Number(value)) ?? value, Look.Text, Look.Ink,
                new Rectangle(field.X, field.Y, field.Width - Look.ArrowRoom + Look.CellPad, field.Height));
            Look.DrawListArrow(cell.Graphics, field, fill, true);
        }

        // the options to pick one of, or the bits to tick
        private void OpenOptions(DataGridViewRow row)
        {
            if (!(row.Cells[Options.Index].Tag is ParamChoices choices))
                return;

            double Now() => ParamChoices.Number(row.Cells[Value.Index].Value?.ToString());
            IEnumerable<DropItem> Items() => choices.All.Select(a => new DropItem(a.Value, a.Key)
            {
                Detail = choices.NumberText(a.Key), Ticked = choices.AreBits ? ParamChoices.IsSet(Now(), (int) a.Key) : (bool?) null
            });

            // where typing goes
            Params.CurrentCell = row.Cells[Value.Index];
            DropList list = null;
            list = DropList.Open(Params, FieldIn(Params.GetCellDisplayRectangle(Options.Index, row.Index, false)), Items(), choices.AreBits ? (object) null : Now(),
                picked =>
                {
                    var key = (double) picked.Value;
                    row.Cells[Value.Index].Value = ParamFileLoad.Format(
                        choices.AreBits ? ParamChoices.Toggle(Now(), (int) key, MAVLink.MAV_PARAM_TYPE.INT32) : key);
                    if (choices.AreBits)
                        list.SetItems(Items(), null);
                    Params.InvalidateRow(row.Index);
                });
        }

        #endregion

        // what the documentation says of them, once it has been looked up
        private void Document()
        {
            var rows = Params.Rows.Cast<DataGridViewRow>().Select(a => (Row: a, Name: NameOf(a))).ToList();
            Task.Run(() =>
            {
                string Of(string name, string what) => ParameterMetaDataRepository.GetParameterMetaData(name, what, Documented);
                var found = rows.Select(a => (a.Row, Desc: Of(a.Name, ParameterMetaDataConstants.Description), Units: Of(a.Name, ParameterMetaDataConstants.Units),
                    Range: Of(a.Name, ParameterMetaDataConstants.Range), Choices: ParamChoices.Of(a.Name, Documented))).Where(a => a.Desc.Length > 0).ToList();

                LogStyle.Post(this, () =>
                {
                    foreach (var (row, desc, units, range, choices) in found)
                    {
                        // replaced meanwhile
                        if (row.DataGridView == null)
                            continue;
                        row.Cells[Desc.Index].Value = desc;
                        row.Cells[Units.Index].Value = units;
                        row.Cells[Options.Index].Value = range;
                        row.Cells[Options.Index].Tag = choices;
                        var tip = AddNewLinesForTooltip(desc);
                        foreach (var cell in new[] {row.Cells[Command.Index], row.Cells[Desc.Index]})
                            cell.ToolTipText = tip;
                        if (choices != null)
                            row.Cells[Options.Index].ToolTipText = choices.Listed.Replace(", ", "\n");
                    }

                    // not where the node isn't one it is about
                    Units.Visible = found.Any(a => a.Units.Length > 0);
                    Options.Visible = found.Any(a => a.Range.Length > 0 || a.Choices != null);
                });
            });
        }
    }
}
