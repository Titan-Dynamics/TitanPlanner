using System;
using System.Drawing;
using System.Windows.Forms;
using System.Text;
using System.Text.RegularExpressions;
using MissionPlanner.Controls;
using System.Threading;
using TextBox = System.Windows.Forms.TextBox;

namespace MissionPlanner.MsgBox
{
    public static class CustomMessageBox
    {
       public delegate void ThemeManager(Control ctl);

        public static event ThemeManager ApplyTheme;

        static DialogResult _state = DialogResult.None;

        public static DialogResult Show(string text)
        {
            return Show(text, string.Empty, MessageBoxButtons.OK, MessageBoxIcon.None);
        }

        public static DialogResult Show(string text, string caption)
        {
            return Show(text, caption, MessageBoxButtons.OK, MessageBoxIcon.None);
        }

        public static DialogResult Show(string text, string caption, MessageBoxButtons buttons)
        {
            return Show(text, caption, buttons, MessageBoxIcon.None);
        }

        public static DialogResult Show(string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon, string YesText = "Yes", string NoText = "No")
        {
            return ShowOnUiThread(text, caption, buttons, icon, YesText, NoText, true, null);
        }

        /// <summary>
        /// Shows the message with a Copy button that puts copyText on the clipboard, so an error can be pasted into a
        /// report.
        /// </summary>
        public static DialogResult ShowWithCopy(string text, string caption, MessageBoxButtons buttons, string copyText)
        {
            return ShowOnUiThread(text, caption, buttons, MessageBoxIcon.None, "Yes", "No", true, copyText);
        }

        static DialogResult ShowOnUiThread(string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon, string YesText, string NoText, bool label, string copyText)
        {
            DialogResult answer = DialogResult.Cancel;

            Console.WriteLine("CustomMessageBox thread calling " + System.Threading.Thread.CurrentThread.Name);

            // ensure we run this on the right thread - mono - mac
            if (Application.OpenForms.Count > 0 && Application.OpenForms[0].InvokeRequired)
            {
                try
                {
                    Application.OpenForms[0].Invoke((Action) delegate
                    {
                        Console.WriteLine("CustomMessageBox thread running invoke " +
                                          System.Threading.Thread.CurrentThread.Name);
                        answer = ShowUI(text, caption, buttons, icon, YesText, NoText, label, copyText);
                    });
                }
                catch (Exception ex)
                {
                    Console.WriteLine(ex);
                    // fall back
                    Console.WriteLine("CustomMessageBox thread running " + System.Threading.Thread.CurrentThread.Name);
                    answer = ShowUI(text, caption, buttons, icon, YesText, NoText, label, copyText);
                }
            }
            else
            {
                Console.WriteLine("CustomMessageBox thread running " + System.Threading.Thread.CurrentThread.Name);
                answer =  ShowUI(text, caption, buttons, icon, YesText, NoText, label, copyText);
            }

            return answer;
        }

        static DialogResult ShowUI(string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon, string YesText = "Yes", string NoText = "No", bool label = true, string copyText = null)
        {
            DialogResult answer = DialogResult.Abort;

            if (text == null)
                text = "";

            if (caption == null)
                caption = "";

            string link = "";
            string linktext = "";


            Regex linkregex = new Regex(@"(\[link;([^\]]+);([^\]]+)\])", RegexOptions.IgnoreCase);
            Match match = linkregex.Match(text);
            if (match.Success)
            {
                link = match.Groups[2].Value;
                linktext = match.Groups[3].Value;
                text = text.Replace(match.Groups[1].Value, "");
            }

            // ensure we are always in a known state
            _state = DialogResult.None;

            using (var dialog = new DialogForm(caption, text, icon, !label) {ShowInTaskbar = true, TopMost = true})
            {
                if (link != "" && linktext != "")
                {
                    var linklbl = new LinkLabel {Text = LinkDisplayText(link, linktext), Tag = link, AutoSize = true};
                    linklbl.Click += (sender, args) =>
                    {
                        var target = ((LinkLabel)sender).Tag.ToString();
                        // The [link;...] markup can arrive from the wire: a failed arm renders the
                        // vehicle's STATUSTEXT as this dialog's body. Process.Start() defaults to
                        // UseShellExecute, which also resolves UNC paths, local executables and any
                        // registered protocol handler, so only allow what the markup is for.
                        if (!target.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                            !target.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                        {
                            Show("Refusing to open link " + target);
                            return;
                        }

                        try
                        {
                            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(target) { UseShellExecute = true });
                        }
                        catch (Exception)
                        {
                            Show("Failed to open link " + ((LinkLabel)sender).Tag.ToString());
                        }
                    };
                    dialog.AddContent(linklbl);
                }

                AddButtons(dialog, buttons, YesText, NoText);
                if (copyText != null)
                    AddCopyButton(dialog, copyText);

                // display even if theme fails
                try
                {
                    if (ApplyTheme != null)
                        ApplyTheme(dialog);
                }
                catch
                {
                }

                dialog.LayOut();
                dialog.ShowDialog();

                answer = _state;
            }

            return answer;
        }

        // Copy of System.CustomMessageBox.LinkDisplayText (ExtLibs/Utilities): SikRadio compiles this
        // file without that one.
        private static string LinkDisplayText(string link, string label)
        {
            Uri uri;
            if (link == null || !Uri.TryCreate(link, UriKind.Absolute, out uri) || string.IsNullOrEmpty(uri.Host))
                return label;

            if (string.Equals(label, link, StringComparison.OrdinalIgnoreCase))
                return label;

            return label + " (" + uri.Host + ")";
        }

        private static void AddButtons(DialogForm dialog, MessageBoxButtons buttons, string YesText, string NoText)
        {
            MyButton Add(string text, DialogResult result, bool main)
            {
                var button = dialog.AddButton(text, result, main);
                // none where it is closed by its corner
                button.Click += delegate { _state = result; };
                return button;
            }

            switch (buttons)
            {
                case MessageBoxButtons.OK:
                    // Escape closes it too
                    dialog.CancelButton = Add("OK", DialogResult.OK, true);
                    break;

                case MessageBoxButtons.YesNo:
                    Add(YesText, DialogResult.Yes, true);
                    dialog.CancelButton = Add(NoText, DialogResult.No, false);
                    break;

                case MessageBoxButtons.OKCancel:
                    Add("OK", DialogResult.OK, true);
                    dialog.CancelButton = Add("Cancel", DialogResult.Cancel, false);
                    break;

                case MessageBoxButtons.YesNoCancel:
                    Add(YesText, DialogResult.Yes, true);
                    Add(NoText, DialogResult.No, false);
                    dialog.CancelButton = Add("Cancel", DialogResult.Cancel, false);
                    // closed by its corner, it is canceled
                    _state = DialogResult.Cancel;
                    break;

                default:
                    throw new NotImplementedException(
                        "Only MessageBoxButtons.OK, OKCancel, YesNo and YesNoCancel are supported at this time");
            }
        }

        // a Copy button at the left end of the button row; the dialog stays open
        private static void AddCopyButton(DialogForm dialog, string copyText)
        {
            var butcopy = new MyButton {Text = "Copy", Quiet = true};
            butcopy.Click += delegate
            {
                try
                {
                    Clipboard.SetText(copyText);
                    butcopy.Text = "Copied";
                }
                catch (Exception ex)
                {
                    // another program can be holding the clipboard open
                    Console.WriteLine(ex);
                }
            };
            dialog.AddAtLeft(butcopy);
        }

        public static DialogResult ShowTextBox(string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon, string YesText = "Yes", string NoText = "No")
        {
            return ShowOnUiThread(text, caption, buttons, icon, YesText, NoText, false, null);
        }
    }
}