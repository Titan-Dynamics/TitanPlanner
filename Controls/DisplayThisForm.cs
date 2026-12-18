using System;
using System.Windows.Forms;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls
{
    /// <summary>A window of the Status tab's values, each with a box, for picking some of them.</summary>
    public partial class DisplayThisForm : Form
    {
        private readonly StatusControl _values;

        public DisplayThisForm(
            Func<string, bool> isChecked,
            EventHandler checkChangedHandler,
            MouseEventHandler mouseDownHandler = null)
        {
            InitializeComponent();

            _values = new StatusControl(isChecked, checkChangedHandler, mouseDownHandler);
            _values.Dock = DockStyle.Fill;
            Controls.Add(_values);
        }

        private void DisplayThisForm_Load(object sender, EventArgs e)
        {
            // 70% of the screen
            var screen = Screen.FromControl(this);
            Width = (int) (screen.WorkingArea.Width * 0.7);
            Height = (int) (screen.WorkingArea.Height * 0.7);
            CenterToScreen();

            _values.Start();

            ThemeManager.ApplyThemeTo(this);
            BackColor = ThemeManager.BGColor;
            _values.ApplyTheme();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            _values.Stop();
            base.OnFormClosing(e);
        }
    }
}
