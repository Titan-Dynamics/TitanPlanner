using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Data;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using TimeSpan = System.TimeSpan;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// The parameters' download, a bar under the top bar: shown as it moves on, gone soon after it is done, or once it hasn't
    /// moved for a while, as a download that stopped short, or a vehicle that later reports more than were read, never ends.
    /// </summary>
    public partial class Status : UserControl
    {
        private static readonly TimeSpan GoneWhenDone = TimeSpan.FromMilliseconds(600), GoneWhenStill = TimeSpan.FromSeconds(3);

        private System.Threading.Timer _hidetimer;
        private double _percent = -1;
        public double Percent
        {
            get { return _percent;}
            set
            {
                if (value < 0 || value > 100)
                    return;
                // the same again, from a loop asking as it goes round: going as it was set to
                if (value == _percent)
                    return;

                _percent = value;
                this.BeginInvoke((Action) delegate { this.Visible = true; });
                _hidetimer.Change(value >= 100 ? GoneWhenDone : GoneWhenStill, Timeout.InfiniteTimeSpan);
                this.Invalidate();
            }
        }
        public Status()
        {
            InitializeComponent();

            CreateHandle();

            _hidetimer = new System.Threading.Timer(state =>
            {
                this.BeginInvoke((Action) delegate { this.Visible = false; });
            }, null, 1, -1);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x00000020; // WS_EX_TRANSPARENT
                return cp;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (_percent < 0 || _percent > 100)
                return;

            try
            {
                e.Graphics.FillRectangle(Brushes.Green, 0, 0, (float) (Width * (_percent / 100.0)), Height);
            }
            catch (OverflowException)
            {

            }
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            
        }
    }
}
