using MissionPlanner.Utilities;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// One dialog for sets of parameters (a file's calibration, out-of-range and missing values, a write's results): an
    /// optional line at the top, then a table per set under its title, with its choice or note, and OK with an optional
    /// second button. The tables share part of the screen's height and scroll past their share.
    /// </summary>
    public class ParamReportDialog : Form
    {
        private const int Gap = 12;
        private const int SectionGap = 18;
        private const int ContentWidth = 520;
        // room the checkbox's box takes before its text
        private const int CheckIndent = 20;
        // the tables together take at most this share of the screen's height
        private const double TablesShareOfScreen = 0.5;
        private const int MinRows = 4;

        private DialogResult _result = DialogResult.Cancel;
        private readonly List<KeyValuePair<ParamReportSection, CheckBox>> _choices =
            new List<KeyValuePair<ParamReportSection, CheckBox>>();

        private ParamReportDialog(string caption, string message, IList<ParamReportSection> sections,
            string otherButton)
        {
            Text = caption;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            AutoScaleMode = AutoScaleMode.None;

            var bold = new Font(Font, FontStyle.Bold);
            Disposed += (s, e) => bold.Dispose();

            var top = Gap;

            if (!string.IsNullOrEmpty(message))
            {
                var label = new Label { AutoSize = false, Location = new Point(Gap, top), Text = message };
                label.Size = new Size(ContentWidth, TextHeight(message, label.Font, ContentWidth));
                Controls.Add(label);
                top = label.Bottom + Gap;
            }

            var shown = (sections ?? new ParamReportSection[0]).Where(a => a.Rows.Count > 0).ToList();
            var grids = new List<DataGridView>();

            // each table's share of the height, but never fewer than a few rows
            int rowHeight;
            using (var probe = new DataGridView())
                rowHeight = probe.RowTemplate.Height;
            var screen = Screen.FromPoint(Cursor.Position).WorkingArea;
            var share = Math.Max(rowHeight * (MinRows + 1),
                (int)(screen.Height * TablesShareOfScreen) / Math.Max(1, shown.Count));

            foreach (var section in shown)
            {
                var title = new Label
                {
                    AutoSize = false,
                    Font = bold,
                    Location = new Point(Gap, top),
                    Size = new Size(ContentWidth, bold.Height + 4),
                    Text = section.Title + " (" + section.Rows.Count + ")"
                };
                Controls.Add(title);
                top = title.Bottom + 2;

                if (section.Choice != null)
                {
                    var check = new CheckBox
                    {
                        AutoSize = false,
                        CheckAlign = ContentAlignment.TopLeft,
                        TextAlign = ContentAlignment.TopLeft,
                        Location = new Point(Gap, top),
                        Text = section.Choice,
                        Checked = section.Chosen
                    };
                    check.Size = new Size(ContentWidth,
                        TextHeight(section.Choice, check.Font, ContentWidth - CheckIndent) + 4);
                    Controls.Add(check);
                    _choices.Add(new KeyValuePair<ParamReportSection, CheckBox>(section, check));
                    top = check.Bottom + 4;
                }

                if (section.Note != null)
                {
                    var note = new Label { AutoSize = false, Location = new Point(Gap, top), Text = section.Note };
                    note.Size = new Size(ContentWidth, TextHeight(section.Note, note.Font, ContentWidth));
                    Controls.Add(note);
                    top = note.Bottom + 4;
                }

                var grid = Grid(section, share);
                grid.Location = new Point(Gap, top);
                grid.Width = ContentWidth;
                Controls.Add(grid);
                grids.Add(grid);
                top = grid.Bottom + SectionGap;
            }

            if (shown.Count > 0)
                top += Gap - SectionGap;

            var ok = new MyButton { Text = "OK", Size = new Size(90, 26) };
            ok.Location = new Point(Gap + ContentWidth - ok.Width, top);
            ok.Click += (s, e) => Finish(DialogResult.OK);
            Controls.Add(ok);
            AcceptButton = ok;

            if (otherButton != null)
            {
                var other = new MyButton { Text = otherButton, Size = new Size(110, 26) };
                other.Location = new Point(ok.Left - Gap / 2 - other.Width, top);
                other.Click += (s, e) => Finish(DialogResult.Retry);
                Controls.Add(other);
            }

            ClientSize = new Size(ContentWidth + Gap * 2, ok.Bottom + Gap);
            ActiveControl = ok;

            ThemeManager.ApplyThemeTo(this);

            foreach (var grid in grids)
                grid.GridColor = ThemeManager.BGColor;
        }

        /// <summary>A section's table: read-only, as tall as its rows up to the given height.</summary>
        private static DataGridView Grid(ParamReportSection section, int maxHeight)
        {
            var grid = new DataGridView
            {
                ReadOnly = true,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false,
                AllowUserToOrderColumns = false,
                RowHeadersVisible = false,
                MultiSelect = true,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                ClipboardCopyMode = DataGridViewClipboardCopyMode.EnableWithoutHeaderText,
                ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
                CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
                ScrollBars = ScrollBars.Vertical,
                TabStop = false
            };

            for (var i = 0; i < section.Columns.Length; i++)
            {
                grid.Columns.Add(new DataGridViewTextBoxColumn
                {
                    HeaderText = section.Columns[i],
                    SortMode = DataGridViewColumnSortMode.NotSortable,
                    // the name as wide as it needs, the values sharing the rest
                    AutoSizeMode = i == 0 ? DataGridViewAutoSizeColumnMode.AllCells : DataGridViewAutoSizeColumnMode.Fill,
                    MinimumWidth = i == 0 ? 160 : 60
                });
            }

            foreach (var row in section.Rows)
                grid.Rows.Add(row.Cast<object>().ToArray());

            // nothing here is for selecting: a selected row or header looks like the rest, with no focus box. Done as
            // the cells paint, as the main window themes the dialog again (replacing its styles) when it activates
            grid.CellPainting += (s, e) =>
            {
                e.CellStyle.SelectionBackColor = e.CellStyle.BackColor;
                e.CellStyle.SelectionForeColor = e.CellStyle.ForeColor;
                e.Paint(e.CellBounds, e.PaintParts & ~DataGridViewPaintParts.Focus);
                e.Handled = true;
            };

            grid.Height = Math.Min(grid.ColumnHeadersHeight + grid.Rows.Count * grid.RowTemplate.Height + 2, maxHeight);
            return grid;
        }

        private static int TextHeight(string text, Font font, int width)
        {
            return TextRenderer.MeasureText(text ?? "", font, new Size(width, 0),
                TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl).Height;
        }

        private void Finish(DialogResult result)
        {
            foreach (var item in _choices)
                item.Key.Chosen = item.Value.Checked;
            _result = result;
            Close();
        }

        /// <summary>
        /// Shows the dialog. Returns OK, Retry for the second button, or Cancel when closed; the sections' choices then
        /// hold what was ticked when a button was pressed.
        /// </summary>
        public static DialogResult ShowReport(IWin32Window owner, string caption, string message,
            IList<ParamReportSection> sections, string otherButton = null)
        {
            using (var dialog = new ParamReportDialog(caption, message, sections, otherButton))
            {
                dialog.ShowDialog(owner);
                return dialog._result;
            }
        }
    }
}
