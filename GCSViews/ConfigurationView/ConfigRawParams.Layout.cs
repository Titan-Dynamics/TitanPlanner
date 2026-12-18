using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using MissionPlanner.Controls;
using MissionPlanner.Controls.Logs;
using MissionPlanner.Utilities;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    /// <summary>
    /// How the Parameters page looks: the designer's buttons, search and filters in a bar over the groups and the table, and
    /// the table in the app's look (<see cref="TableLook"/>). Its Options column has what a value stands for over what else
    /// it can be, and in the current row what changes it: a list of the options, the bits to tick, or steps in its range.
    /// </summary>
    public partial class ConfigRawParams
    {
        // how wide a number to step is in the Options column, with its range after it
        private const int NumberWidth = 112;

        // how much of the current row's Options cell what changes its value takes, and whether that is changing it
        private int _optionsWidth;
        private bool _fromOptions;

        // the columns' widths as they are here, where the user hasn't changed them
        private readonly Dictionary<DataGridViewColumn, int> _given = new Dictionary<DataGridViewColumn, int>();

        private void InitLayout()
        {
            // out of where they were first, as it would be laid out again for each change to them
            SuspendLayout();
            tableLayoutPanel1.SuspendLayout();
            tableLayoutPanel1.Controls.Clear();
            tableLayoutPanel1.Visible = false;
            splitContainer1.Panel2.Controls.Remove(but_collapse);

            ((SecondaryButton) BUT_reset_params).Danger = true;

            // the groups are shown and hidden by a menu's three lines at the bar's left, as a pane of places to go is; the
            // designer's button, which upstream's code points one way or the other, stays off the page
            var groups = new SecondaryButton {Arrow = ButtonArrow.Menu, Name = "but_groups"};
            var tips = new ToolTip(components);
            void Tell() => tips.SetToolTip(groups, splitContainer1.Panel1Collapsed ? "Show the groups" : "Hide the groups");
            groups.Click += (s, e) =>
            {
                but_collapse_Click(but_collapse, e);
                Tell();
            };
            // shown and hidden as the page opens, too
            groups.MouseEnter += (s, e) => Tell();
            Tell();

            txt_search.Font = Look.Text;
            txt_search.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            txt_search.MinimumSize = Size.Empty;
            txt_search.Size = new Size(180, Look.FieldHeight);
            txt_search.Margin = new Padding(6, (FieldBox.FieldHeight - Look.FieldHeight) / 2, 12, (FieldBox.FieldHeight - Look.FieldHeight) / 2);

            var bar = new ToolBarRow {Dock = DockStyle.Top, Name = "paramsBar"};
            bar.AddSettings(ToolBarRow.Button(groups, Look.FieldHeight), ToolBarRow.Button(BUT_refreshTable),
                ToolBarRow.Button(BUT_load), ToolBarRow.Button(BUT_save), ToolBarRow.Button(BUT_rerequestparams),
                ToolBarRow.Button(BUT_compare), txt_search, ToolBarRow.Tick(chk_modified), ToolBarRow.Tick(chk_none_default));
            bar.AddButtons(BUT_writePIDS, BUT_commitToFlash, BUT_reboot, BUT_reset_params);
            Controls.Add(bar);
            splitContainer1.BringToFront();
            ResumeLayout();

            // Tab goes along the bar, then to the groups and the table
            int tab = 0;
            foreach (Control control in bar.Controls.Cast<Control>().SelectMany(a => a.Controls.Cast<Control>()))
                control.TabIndex = tab++;
            bar.TabIndex = 0;
            splitContainer1.TabIndex = 1;

            InitColumns();
        }

        private void InitColumns()
        {
            var table = TableLook.Of(Params);
            table.EmptyText = () => Params.RowCount > 0
                ? "No parameters match."
                : "No parameters yet. Connect to a vehicle, or load a file.";

            foreach (var column in new[] {Command, Value, Default_value, Units})
                column.DefaultCellStyle.WrapMode = DataGridViewTriState.False;
            Command.DefaultCellStyle.Font = Look.RowName;
            foreach (var column in new[] {Default_value, Units, Desc})
                table.Column(column).Dim = true;
            table.Column(Options).Draw = DrawOptions;
            table.Column(Fav).Icon = CellIcon.Star;
            // a default the vehicle hasn't said
            Params.CellFormatting += (s, e) =>
            {
                if (e.ColumnIndex != Default_value.Index || !"NaN".Equals(e.Value))
                    return;
                e.Value = "";
                e.FormattingApplied = true;
            };
            Fav.HeaderCell.ToolTipText = "Favorites, which are listed first";

            // as wide as the longest name there can be
            Give(Command, Command.MinimumWidth = 154);
            Give(Value, 84);
            Give(Default_value, 84);
            Give(Units, 64);
            Give(Fav, 36);
            Give(Options, 150);
            // a share of the table's width
            Params.SizeChanged += (s, e) => Give(Options, Math.Max(150, Math.Min(280, (Params.Width - 360) * 3 / 10)));
        }

        // a column's width, unless the user has given it another
        private void Give(DataGridViewColumn column, int width)
        {
            if (!_given.TryGetValue(column, out int was) || column.Width == was)
                column.Width = width;
            _given[column] = width;
        }

        private static string WidthKey(DataGridViewColumn column)
        {
            return "rawparam_" + column.Name + "_width";
        }

        // as the user left it, or null where they haven't changed it. One can be saved as the designer has it, too narrow
        // for the text it has now, without anyone having chosen that
        private int? WidthLeft(DataGridViewColumn column)
        {
            int width = Settings.Instance.GetInt32(WidthKey(column));
            int designed = column == Command ? 130
                : column == Value || column == Default_value ? 70
                : column == Units ? 60
                : column == Options ? 150
                : 30;
            return width > 0 && width != designed ? width : (int?) null;
        }

        private void SaveWidth(DataGridViewColumn column)
        {
            if (_given.TryGetValue(column, out int given) && column.Width == given)
                Settings.Instance.Remove(WidthKey(column));
            else
                Settings.Instance[WidthKey(column)] = column.Width.ToString(CultureInfo.InvariantCulture);
        }

        #region Options

        // what the value stands for over what else it can be, or the range it has to be in
        private void DrawOptions(TableCell cell)
        {
            var r = cell.Bounds;
            if (optionsControl != null && cell.Row == Params.CurrentCellAddress.Y)
            {
                // what changes it is over it, wherever it has gone, and made again where it was another row's
                if (!optionsControl.Visible || optionsControl.Location != r.Location || _optionsRow != Params.Rows[cell.Row])
                    LogStyle.Post(this, optionsControlUpateBounds);
                if (_optionsWidth >= r.Width)
                    return;
                r = Rectangle.FromLTRB(r.X + _optionsWidth - Look.CellPad, r.Y, r.Right, r.Bottom);
            }

            var row = Params.Rows[cell.Row];
            DrawOptions(cell, r, row.Cells[Options.Index].Tag as ParamChoices, row.Cells[Value.Index].Value?.ToString());
        }

        /// <summary>Draws what a parameter's value stands for over what else it can be, or its range, the cell's text.</summary>
        internal static void DrawOptions(TableCell cell, Rectangle r, ParamChoices choices, string value)
        {
            var dim = Look.Dim(cell.Back);
            var name = choices?.NameOf(ParamChoices.Number(value));
            if (name == null)
            {
                Look.DrawLines(cell.Graphics, choices?.Listed ?? RangeText(cell.Text), Look.Text, dim, r);
                return;
            }

            const int first = 16, second = 14;
            int top = r.Y + (r.Height - first - second) / 2;
            Look.DrawText(cell.Graphics, name, Look.Text, cell.Ink, new Rectangle(r.X, top, r.Width, first));
            Look.DrawText(cell.Graphics, choices.Listed, Look.Small, dim, new Rectangle(r.X, top + first, r.Width, second));
        }

        // the documentation has "10 500"
        private static string RangeText(string range)
        {
            var ends = range.Split(' ');
            return ends.Length == 2 ? ends[0] + " to " + ends[1] : range.Replace("\n", ", ");
        }

        // puts what changes the current row's value in its Options cell, on its color, in the middle of its height
        private void ShowOptions(Control field, DataGridViewRow row, int widest = int.MaxValue)
        {
            var panel = new Panel {Tag = "IgnoreTheme"};
            field.Font = Look.Text;
            field.Dock = DockStyle.None;
            panel.Controls.Add(field);
            panel.Layout += (s, e) => field.SetBounds(4, (panel.Height - field.Height) / 2, Math.Max(0, panel.Width - 8), field.Height);
            ThemeManager.ApplyThemeTo(panel);
            panel.BackColor = Look.Row(Look.Page, false, true);

            _optionsWidth = widest;
            optionsControl = panel;
            _optionsRow = row;
            PlaceOptions(row.Index);
            Params.Controls.Add(panel);
        }

        // what changes the current row's value, where the table didn't enter it: the rows put in again, or another current
        private void ShowCurrentOptions()
        {
            var current = Params.CurrentRow;
            if (current == null || !current.Visible)
                return;

            try
            {
                Params_RowEnter(Params, new DataGridViewCellEventArgs(Math.Max(0, Params.CurrentCellAddress.X), current.Index));
            }
            catch (Exception ex)
            {
                // the table is filled all the same
                log.Error(ex);
            }
        }

        private void SetFromOptions(DataGridViewRow row, string value)
        {
            var cell = row.Cells[Value.Index];
            // what it is put back to if it is out of range and not wanted, as when it is typed
            cellEditValue = cell.Value?.ToString();
            _fromOptions = true;
            try
            {
                cell.Value = value;
            }
            finally
            {
                _fromOptions = false;
            }

            Params.Invalidate();
            // and so is this, once it is done
            if (ParamChoices.Number(cell.Value?.ToString()) != ParamChoices.Number(value))
                LogStyle.Post(this, () => FollowValue(new DataGridViewCellEventArgs(Value.Index, row.Index)));
        }

        // what changes the current row's value shows one that came from elsewhere, such as typed in its cell
        private void FollowValue(DataGridViewCellEventArgs e)
        {
            if (optionsControl == null || e.RowIndex != Params.CurrentCellAddress.Y)
                return;
            // the lists read the value as they draw
            if (optionsControl.Controls[0] is BitsBox || optionsControl.Controls[0] is OptionsBox)
                optionsControl.Controls[0].Invalidate();
            else
                Params_RowEnter(Params, e);
        }

        private void PlaceOptions(int row)
        {
            var bounds = Params.GetCellDisplayRectangle(Options.Index, row, false);
            // but for the line under the row
            optionsControl.Bounds = new Rectangle(bounds.X, bounds.Y, Math.Min(bounds.Width, _optionsWidth), Math.Max(0, bounds.Height - 1));
            optionsControl.Visible = bounds.Height > 0;
        }

        /// <summary>A value's bits as one field: the names of those that are set, and a list to tick them in.</summary>
        private sealed class BitsBox : ChoiceBox
        {
            private readonly ParamChoices _bits;
            private readonly Func<double> _value;
            private readonly Action<int> _toggle;

            public BitsBox(ParamChoices bits, Func<double> value, Action<int> toggle)
            {
                _bits = bits;
                _value = value;
                _toggle = toggle;
                Height = Look.FieldHeight;
            }

            public override string Text
            {
                get { return _bits?.NameOf(_value()) ?? ""; }
                set { }
            }

            protected override void Open()
            {
                DropList list = null;
                list = DropList.Open(this, ClientRectangle, Items(), null, a =>
                {
                    _toggle((int) a.Value);
                    // as the page has taken it, or not
                    list.SetItems(Items(), null);
                    Invalidate();
                });

                // each with what it adds to the value
                DropItem[] Items() => _bits.All.Select(a => new DropItem(a.Value, (int) a.Key)
                    {Ticked = ParamChoices.IsSet(_value(), (int) a.Key), Detail = _bits.NumberText(a.Key)}).ToArray();
            }
        }

        /// <summary>A value that is one of some options: the option it is, or its number where it is none, and a list to pick one.</summary>
        private sealed class OptionsBox : ChoiceBox
        {
            private readonly ParamChoices _options;
            private readonly Func<string> _value;
            private readonly Action<double> _pick;

            public OptionsBox(ParamChoices options, Func<string> value, Action<double> pick)
            {
                _options = options;
                _value = value;
                _pick = pick;
                Height = Look.FieldHeight;
            }

            public override string Text
            {
                get { return _options.NameOf(ParamChoices.Number(_value())) ?? _value() ?? ""; }
                set { }
            }

            protected override void Open()
            {
                // each with its value, the one it is chosen
                var number = ParamChoices.Number(_value());
                DropList.Open(this, ClientRectangle,
                    _options.All.Select(a => new DropItem(a.Value, a.Key) {Detail = _options.NumberText(a.Key)}),
                    _options.NameOf(number) != null ? (object) number : null, a =>
                    {
                        _pick((double) a.Value);
                        Invalidate();
                    });
            }

            protected override void OnKeyDown(KeyEventArgs e)
            {
                // the option before or after, as a closed list steps
                if (!e.Alt && (e.KeyCode == Keys.Up || e.KeyCode == Keys.Down))
                {
                    var keys = _options.All.Select(a => a.Key).ToList();
                    int index = keys.IndexOf(ParamChoices.Number(_value())) + (e.KeyCode == Keys.Down ? 1 : -1);
                    if (index >= 0 && index < keys.Count)
                    {
                        _pick(keys[index]);
                        Invalidate();
                    }

                    e.Handled = true;
                    return;
                }

                base.OnKeyDown(e);
            }
        }

        #endregion
    }
}
