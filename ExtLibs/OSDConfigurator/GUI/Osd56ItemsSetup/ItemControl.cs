using OSDConfigurator.Models;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace OSDConfigurator.GUI.Osd56ItemsSetup
{
    public partial class ItemControl : UserControl
    {
        private string InitialMin => item.OSDItem.EndsWith("_MIN").Value.ToString("0.#####");
        private string InitialMax => item.OSDItem.EndsWith("_MAX").Value.ToString("0.#####");
        private int InitialType => (int)item.OSDItem.EndsWith("_TYPE").Value;
        private string InitialIncrement => item.OSDItem.EndsWith("_INCR").Value.ToString("0.#####");

        // see MAVLink.OSD_PARAM_CONFIG_TYPE
        public static string[] ItemTypes = new[]
        {
            "None",
            "Serial Protocol",
            "Servo Function",
            "Aux Function",
            "Flight Mode",
            "Failsafe Action 1",
            "Failsafe Action 2"
        };

        private readonly SetupDialog.OsdItemWrapper item;

        public ItemControl(SetupDialog.OsdItemWrapper item, string[] allParamNames)
            : this()
        {
            this.item = item;

            // all of them once it is gone to: there are some two thousand, in each of the rows
            if (item.AssignedFunction != null)
                cbParamName.Items.Add(item.AssignedFunction);
            cbParamName.SelectedItem = item.AssignedFunction;
            EventHandler fill = (s, e) =>
            {
                if (cbParamName.Items.Count >= allParamNames.Length)
                    return;
                var now = cbParamName.SelectedItem;
                cbParamName.Items.Clear();
                cbParamName.Items.AddRange(allParamNames);
                cbParamName.SelectedItem = now;
            };
            cbParamName.Enter += fill;
            cbParamName.DropDown += fill;

            cbType.Items.AddRange(ItemTypes);
            cbType.SelectedIndex = InitialType;

            tbMin.Text = InitialMin;
            tbMax.Text = InitialMax;
            tbIncrement.Text = InitialIncrement;
        }

        public ItemControl()
        {
            InitializeComponent();
        }

        private void TextBoxKeyPress(object sender, KeyPressEventArgs e)
        {
            if (!char.IsControl(e.KeyChar) && !char.IsDigit(e.KeyChar) &&
                e.KeyChar != '.' && e.KeyChar != '-')
            {
                e.Handled = true;
            }

            if ((e.KeyChar == '.') && ((sender as TextBox).Text.IndexOf('.') > -1))
            {
                e.Handled = true;
            }

            if (e.KeyChar == '-' && ((TextBox)sender).Text.Length > 0)
            {
                e.Handled = true;
            }
        }

        private void cbType_SelectedIndexChanged(object sender, EventArgs e)
        {
            tbMin.Enabled = cbType.SelectedIndex == 0;
            tbMax.Enabled = cbType.SelectedIndex == 0;
            tbIncrement.Enabled = cbType.SelectedIndex == 0;
        }

        // what is typed, or what it was where that is no number
        private static double Number(TextBox box, string initial)
        {
            return double.TryParse(box.Text, out var typed) ? typed : double.Parse(initial);
        }

        public bool IsDirty(out SetupDialog.Change change)
        {
            change = new SetupDialog.Change
            {
                ParamName = cbParamName.SelectedItem as string,
                Screen = item.Screen,
                Index = item.Index,
                Type = (byte)cbType.SelectedIndex
            };

            // nothing to show
            if (change.ParamName == null)
                return false;

            bool another = change.ParamName != item.AssignedFunction;

            // Preset by Type
            if (change.Type != 0)
            {
                return another
                    || cbType.SelectedIndex != InitialType;
            }
            // Manual 
            else
            {
                change.Min = Number(tbMin, InitialMin);
                change.Max = Number(tbMax, InitialMax);
                change.Increment = Number(tbIncrement, InitialIncrement);

                return tbMin.Text != InitialMin
                    || tbMax.Text != InitialMax
                    || tbIncrement.Text != InitialIncrement
                    || another
                    || cbType.SelectedIndex != InitialType;
            }
        }
    }
}
