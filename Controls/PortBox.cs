using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// The connection corner's port box: picked from, never typed in. A name it is given that its list doesn't have (the last
    /// port, not plugged in yet, or a command line's) goes into the list after the ports and is picked, so it shows; the list
    /// keeps it while it is picked (<c>MainV2.ShowSerialports</c>).
    /// </summary>
    public class PortBox : ComboBox
    {
        public PortBox()
        {
            DropDownStyle = ComboBoxStyle.DropDownList;
        }

        public override string Text
        {
            get => base.Text;
            set
            {
                if (!string.IsNullOrEmpty(value) && FindStringExact(value) < 0)
                {
                    int network = Items.IndexOf("TCP");
                    Items.Insert(network < 0 ? Items.Count : network, value);
                }

                base.Text = value;
            }
        }
    }
}
