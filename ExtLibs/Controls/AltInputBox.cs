using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    public class AltInputBox
    {
        public delegate void ThemeManager(Control ctl);
        public static event ThemeManager ApplyTheme;

        public static string alt = "";
        public static MAVLink.MAV_FRAME frame = MAVLink.MAV_FRAME.GLOBAL_RELATIVE_ALT; // Holds the altitude frame selection

        public static DialogResult Show(string title, string promptText, ref string alt, ref MAVLink.MAV_FRAME frame)
        {
            DialogResult answer = DialogResult.Cancel;
            AltInputBox.alt = alt;
            AltInputBox.frame = frame;

            // ensure we run this on the right thread - mono - mac
            if (Application.OpenForms.Count > 0 && Application.OpenForms[0].InvokeRequired)
            {
                Application.OpenForms[0].Invoke((MethodInvoker)delegate
                {
                    answer = ShowUI(title, promptText);
                });
            }
            else
            {
                answer = ShowUI(title, promptText);
            }

            alt = AltInputBox.alt;
            frame = AltInputBox.frame;

            return answer;
        }

        static DialogResult ShowUI(string title, string promptText)
        {
            TextBox textBoxAlt = new TextBox();
            ComboBox comboBoxFrame = new ComboBox();

            // ComboBox for altitude frame selection 
            comboBoxFrame.DropDownStyle = ComboBoxStyle.DropDownList;

            // Add KeyValuePair items for each option
            comboBoxFrame.Items.Add(new KeyValuePair<string, MAVLink.MAV_FRAME>("Absolute", MAVLink.MAV_FRAME.GLOBAL));
            comboBoxFrame.Items.Add(new KeyValuePair<string, MAVLink.MAV_FRAME>("Relative", MAVLink.MAV_FRAME.GLOBAL_RELATIVE_ALT));
            comboBoxFrame.Items.Add(new KeyValuePair<string, MAVLink.MAV_FRAME>("Terrain", MAVLink.MAV_FRAME.GLOBAL_TERRAIN_ALT));
            comboBoxFrame.DisplayMember = "Key";
            comboBoxFrame.ValueMember = "Value";

            // Set the initial selected value by matching the frameValue
            comboBoxFrame.SelectedIndex = comboBoxFrame.Items.Cast<KeyValuePair<string, MAVLink.MAV_FRAME>>()
                .ToList().FindIndex(item => item.Value == frame);

            textBoxAlt.Text = alt;

            var form = new DialogForm(title, promptText) {TopMost = true, StartPosition = FormStartPosition.CenterScreen};
            form.AddContent(comboBoxFrame);
            form.AddContent(textBoxAlt);
            form.AddButton("OK", DialogResult.OK, true);
            form.CancelButton = form.AddButton("Cancel", DialogResult.Cancel);
            form.ActiveControl = textBoxAlt;

            // Apply any theme settings
            ApplyTheme?.Invoke(form);
            form.LayOut();

            // Show the form and return the result
            DialogResult dialogResult = form.ShowDialog();

            if (dialogResult == DialogResult.OK)
            {
                alt = textBoxAlt.Text;
                frame = (MAVLink.MAV_FRAME)((dynamic)comboBoxFrame.SelectedItem).Value;
            }

            form.Dispose();
            return dialogResult;
        }
    }
}
