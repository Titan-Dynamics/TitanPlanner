using System.Drawing;
using System.Windows.Forms;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls.Logs
{
    /// <summary>What a line of status says: something under way, something done, a warning or an error.</summary>
    public enum StatusTone
    {
        Info,
        Done,
        Warning,
        Error
    }

    /// <summary>
    /// One line of status, cut short with an ellipsis: dim for something under way, in the text's color for something
    /// done, amber for a warning and red for an error. Its colors are found as it paints, so the theme pass the window
    /// gets as it activates leaves them alone.
    /// </summary>
    public sealed class StatusLine : Control
    {
        private StatusTone _tone;

        public StatusLine()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
        }

        public StatusTone Tone => _tone;

        public void Set(string text, StatusTone tone)
        {
            text = text ?? "";
            if (text == Text && tone == _tone)
                return;
            Text = text;
            _tone = tone;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            using (var back = new SolidBrush(BackColor))
                e.Graphics.FillRectangle(back, ClientRectangle);

            Color color;
            switch (_tone)
            {
                case StatusTone.Warning:
                    color = LogStyle.Warning;
                    break;
                case StatusTone.Error:
                    color = LogStyle.Error;
                    break;
                case StatusTone.Done:
                    color = ThemeManager.TextColor;
                    break;
                default:
                    color = LogStyle.Blend(BackColor, ThemeManager.TextColor, 0.7);
                    break;
            }

            TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, color,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        }
    }
}
