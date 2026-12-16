using System.Drawing;
using System.Windows.Forms;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// A button of less weight beside a <see cref="MyButton"/> (Live Data's Choose Values beside its Multi Plot): flat
    /// in the controls' color with a faint outline, where a MyButton is filled in the theme's button color. It takes its
    /// colors from the theme as it draws, as the theme pass styles only buttons of the type MyButton, so a new theme
    /// shows. <see cref="Danger"/> puts its text in red, for what can't be undone.
    /// </summary>
    public class SecondaryButton : MyButton
    {
        private static readonly Color DangerText = Color.FromArgb(0xF0, 0x34, 0x4E);

        private bool _danger, _on;

        /// <summary>Its text in red, for an action that can't be undone (Erase All Logs).</summary>
        public bool Danger
        {
            get { return _danger; }
            set
            {
                _danger = value;
                Invalidate();
            }
        }

        /// <summary>Filled in the theme's accent, for one that is chosen.</summary>
        public bool On
        {
            get { return _on; }
            set
            {
                if (_on == value)
                    return;
                _on = value;
                Invalidate();
            }
        }

        protected override void UpdateColors()
        {
            var fill = _on ? MapButton.Accent : ThemeManager.ControlBGColor;
            var text = _on ? Color.White : ThemeManager.TextColor;
            var outline = Blend(fill, text, 0.35);
            var hover = Color.FromArgb(40, text);
            var label = _danger ? DangerText : text;

            // only when they differ: each setter draws the button again
            if (BGGradTop != fill)
                BGGradTop = fill;
            if (BGGradBot != fill)
                BGGradBot = fill;
            if (TextColor != label)
                TextColor = label;
            if (Outline != outline)
                Outline = outline;
            if (ColorMouseOver != hover)
                ColorMouseOver = hover;
            // disabled, its text fades; a MyButton's is tinted over in the green it started out in
            var faded = Blend(fill, label, 0.4);
            if (TextColorNotEnabled != faded)
                TextColorNotEnabled = faded;
            if (ColorNotEnabled != Color.Transparent)
                ColorNotEnabled = Color.Transparent;
        }

        private static Color Blend(Color from, Color to, double amount)
        {
            return Color.FromArgb(
                (int) (from.R + (to.R - from.R) * amount),
                (int) (from.G + (to.G - from.G) * amount),
                (int) (from.B + (to.B - from.B) * amount));
        }
    }
}
