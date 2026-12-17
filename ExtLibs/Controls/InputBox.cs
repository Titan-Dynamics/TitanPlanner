using MissionPlanner.Utilities;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    public class InputBox
    {
        public delegate void ThemeManager(Control ctl);

        public static event ThemeManager ApplyTheme;

        public static string value = "";

        public static event EventHandler TextChanged;

        public static DialogResult Show(string title, string promptText, ref int value, bool password = false)
        {
            string answer = value.ToString();
            var dialog = Show(title, promptText, ref answer, password);
            value = int.Parse(answer);
            return dialog;
        }

        public static DialogResult Show(string title, string promptText, ref double value, bool password = false)
        {
            string answer = value.ToString();
            var dialog = Show(title, promptText, ref answer, password);
            value = double.Parse(answer);
            return dialog;
        }
        //from http://www.csharp-examples.net/inputbox/
        public static DialogResult Show(string title, string promptText, ref string value, bool password = false, bool multiline = false)
        {
            DialogResult answer = DialogResult.Cancel;

            InputBox.value = value;
            string passin = value;

            // ensure we run this on the right thread - mono - mac
            if (Application.OpenForms.Count > 0 && Application.OpenForms[0].InvokeRequired)
            {
                Application.OpenForms[0].Invoke((MethodInvoker)delegate
                {
                    answer = ShowUI(title, promptText, passin, password, multiline);
                });
            }
            else
            {
                answer = ShowUI(title, promptText, passin, password, multiline);
            }

            value = InputBox.value;

            return answer;
        }

        static DialogResult ShowUI(string title, string promptText, string value, bool password = false, bool multiline = false)
        {
            TextBox textBox = new TextBox();
            if (password)
            {
                textBox.UseSystemPasswordChar = true;
            }            
            else 
            {
                if (title != "")
                {
                    var oldlist = Settings.Instance.GetList("InputBox" + title.CleanString() + promptText.CleanString()).Where(a => a == null || a == "").ToArray();
                    try
                    {
                        textBox.AutoCompleteMode = AutoCompleteMode.SuggestAppend;
                        textBox.AutoCompleteSource = AutoCompleteSource.CustomSource;
                        textBox.AutoCompleteCustomSource = new AutoCompleteStringCollection();
                        textBox.AutoCompleteCustomSource.AddRange(oldlist);
                    } catch (Exception ex) { Console.WriteLine(ex); }
                }
            }

            if (multiline)
            {
                textBox.Multiline = true;
                textBox.ScrollBars = ScrollBars.Vertical;
                textBox.AcceptsReturn = true;
                textBox.AcceptsTab = true;
                textBox.WordWrap = true;
            }
            textBox.Text = value;
            textBox.TextChanged += TextBox_TextChanged;
            if (multiline)
                textBox.Height = 400;

            var form = new DialogForm(title, promptText) {TopMost = true, StartPosition = FormStartPosition.CenterScreen};
            form.AddContent(textBox);
            form.AddButton("OK", DialogResult.OK, true);
            form.CancelButton = form.AddButton("Cancel", DialogResult.Cancel);
            // Enter is a new line in one of many
            if (multiline)
                form.AcceptButton = null;
            form.ActiveControl = textBox;

            ApplyTheme?.Invoke(form);
            form.LayOut();

            Console.WriteLine("Input Box " + System.Threading.Thread.CurrentThread.Name);

            form.ShowDialog();

            Console.WriteLine("Input Box 2 " + System.Threading.Thread.CurrentThread.Name);

            DialogResult dialogResult = form.DialogResult;

            if (dialogResult == DialogResult.OK)
            {
                if (textBox.AutoCompleteCustomSource != null)
                {
                    textBox.AutoCompleteCustomSource.Add(textBox.Text);
                    Settings.Instance.SetList("InputBox" + title.CleanString() + promptText.CleanString(), textBox.AutoCompleteCustomSource.OfType<string>());
                }
                Console.WriteLine("Input Box 3 " + System.Threading.Thread.CurrentThread.Name);
                value = textBox.Text;
                InputBox.value = value;
            }

            Console.WriteLine("Input Box 4 " + System.Threading.Thread.CurrentThread.Name);
            form.Dispose();

            TextChanged = null;

            form = null;

            Console.WriteLine("Input Box 5 " + System.Threading.Thread.CurrentThread.Name);
            return dialogResult;
        }

        static void TextBox_TextChanged(object sender, EventArgs e)
        {
            TextChanged?.Invoke(sender, e);
        }
    }
}
