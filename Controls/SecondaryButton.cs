using System;
using System.Drawing;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// A button of less weight beside a <see cref="MyButton"/> (Live Data's Choose Values beside its Multi Plot): a chip a
    /// little off what it is on, where a MyButton is filled in the theme's button color. It is drawn by
    /// <see cref="Look.DrawButton"/>. <see cref="Danger"/> puts its text in red, for what can't be undone.
    /// </summary>
    public class SecondaryButton : MyButton
    {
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

        private ButtonTone Tone => _on ? ButtonTone.Main : _danger ? ButtonTone.Danger : ButtonTone.Quiet;

        protected override Color FocusColor => _on ? TextColor : Look.AccentOn(Flat.Behind(this));

        protected override void PaintButton(Graphics gr, Rectangle bounds, Color back, bool mouseover, bool mousedown)
        {
            var ink = PaintButton(gr, bounds, Arrow == ButtonArrow.None ? Flat.Caption(Text) : null, back, mouseover, mousedown);
            Flat.DrawArrow(gr, ink, bounds, Arrow);
        }

        /// <summary>Draws it with another text, or none. Returns the color its text is in.</summary>
        protected Color PaintButton(Graphics gr, Rectangle bounds, string text, Color back, bool mouseover, bool mousedown)
        {
            return Look.DrawButton(gr, bounds, text, back, Tone, mouseover, mousedown, Enabled, Font);
        }
    }
}
