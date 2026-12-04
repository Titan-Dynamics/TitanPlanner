using MissionPlanner.Utilities;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// One dialog for a list of parameters (a file's read-only, out-of-range and missing ones, a write's results): a
    /// message, the list in a box that scrolls once it would take more than part of the screen, checkboxes for what to
    /// do with them, and OK with an optional second button.
    /// </summary>
    public class ParamReportDialog : Form
    {
        public class Option
        {
            public string Text;
            public bool Checked;
        }

        private const int Gap = 12;
        private const int ContentWidth = 560;
        // room the checkbox's box takes before its text
        private const int CheckIndent = 20;
        // the list takes at most this share of the screen's height, and scrolls past it
        private const double ListShareOfScreen = 0.4;

        private DialogResult _result = DialogResult.Cancel;

        private ParamReportDialog(string caption, string message, string list, IList<Option> options,
            string otherButton)
        {
            Text = caption;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            AutoScaleMode = AutoScaleMode.None;

            var top = Gap;

            var label = new Label
            {
                AutoSize = false,
                Location = new Point(Gap, top),
                Text = message
            };
            label.Size = new Size(ContentWidth, TextHeight(message, label.Font, ContentWidth));
            Controls.Add(label);
            top = label.Bottom + Gap;

            if (!string.IsNullOrEmpty(list))
            {
                var box = new TextBox
                {
                    Multiline = true,
                    ReadOnly = true,
                    WordWrap = true,
                    ScrollBars = ScrollBars.Vertical,
                    Font = new Font(FontFamily.GenericMonospace, 9F),
                    Location = new Point(Gap, top),
                    Width = ContentWidth,
                    Text = list.Replace("\r\n", "\n").Replace("\n", Environment.NewLine)
                };
                var lineHeight = TextRenderer.MeasureText("X", box.Font).Height;
                var screen = Screen.FromPoint(Cursor.Position).WorkingArea;
                box.Height = Math.Max(lineHeight * 3,
                    Math.Min(lineHeight * box.Lines.Length + 8, (int)(screen.Height * ListShareOfScreen)));
                Controls.Add(box);
                top = box.Bottom + Gap;
            }

            var boxes = new List<KeyValuePair<Option, CheckBox>>();
            foreach (var option in options ?? new Option[0])
            {
                var check = new CheckBox
                {
                    AutoSize = false,
                    CheckAlign = ContentAlignment.TopLeft,
                    TextAlign = ContentAlignment.TopLeft,
                    Location = new Point(Gap, top),
                    Text = option.Text,
                    Checked = option.Checked
                };
                check.Size = new Size(ContentWidth,
                    TextHeight(option.Text, check.Font, ContentWidth - CheckIndent) + 4);
                Controls.Add(check);
                boxes.Add(new KeyValuePair<Option, CheckBox>(option, check));
                top = check.Bottom + 6;
            }

            if (boxes.Count > 0)
                top += Gap - 6;

            var ok = new MyButton { Text = "OK", Size = new Size(90, 26) };
            ok.Location = new Point(Gap + ContentWidth - ok.Width, top);
            ok.Click += (s, e) => Finish(DialogResult.OK, boxes);
            Controls.Add(ok);
            AcceptButton = ok;

            if (otherButton != null)
            {
                var other = new MyButton { Text = otherButton, Size = new Size(110, 26) };
                other.Location = new Point(ok.Left - Gap / 2 - other.Width, top);
                other.Click += (s, e) => Finish(DialogResult.Retry, boxes);
                Controls.Add(other);
            }

            ClientSize = new Size(ContentWidth + Gap * 2, ok.Bottom + Gap);

            ThemeManager.ApplyThemeTo(this);
        }

        private static int TextHeight(string text, Font font, int width)
        {
            return TextRenderer.MeasureText(text ?? "", font, new Size(width, 0),
                TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl).Height;
        }

        private void Finish(DialogResult result, List<KeyValuePair<Option, CheckBox>> boxes)
        {
            foreach (var item in boxes)
                item.Key.Checked = item.Value.Checked;
            _result = result;
            Close();
        }

        /// <summary>
        /// Shows the dialog. Returns OK, Retry for the second button, or Cancel when closed; the options then hold
        /// what was ticked when a button was pressed.
        /// </summary>
        public static DialogResult ShowReport(IWin32Window owner, string caption, string message, string list,
            IList<Option> options = null, string otherButton = null)
        {
            using (var dialog = new ParamReportDialog(caption, message, list, options, otherButton))
            {
                dialog.ShowDialog(owner);
                return dialog._result;
            }
        }
    }
}
