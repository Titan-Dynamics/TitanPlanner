using System.Windows.Forms;
namespace MissionPlanner.Controls
{

    public class VerticalProgressBar2 : HorizontalProgressBar2
    {
        protected override bool Upright => true;

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
        }
    }
}
