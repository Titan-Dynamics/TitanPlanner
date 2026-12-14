using System;
using System.Drawing;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// A tooltip for one part of a control that draws its own buttons (the DATA map's overlay, the tabs under it): shown
    /// once the pointer rests on the part, under it or, near the bottom of the screen, over it, and hidden when the
    /// pointer leaves the part or presses it.
    /// </summary>
    public sealed class HoverTip : IDisposable
    {
        private readonly Control _owner;
        private readonly ToolTip _tip = new ToolTip();
        private readonly Timer _delay = new Timer {Interval = 500};
        private string _text;
        private Rectangle _area;

        public HoverTip(Control owner)
        {
            _owner = owner;
            _delay.Tick += (s, e) => ShowNow();
        }

        /// <summary>The part under the pointer, in the owner's client space, and its text; null for none.</summary>
        public void Set(string text, Rectangle area)
        {
            if (text == _text && area == _area)
                return;

            Hide();
            _text = text;
            _area = area;
            if (!string.IsNullOrEmpty(text))
                _delay.Start();
        }

        public void Hide()
        {
            _delay.Stop();
            _text = null;
            if (!_owner.IsDisposed && _owner.IsHandleCreated)
                _tip.Hide(_owner);
        }

        private void ShowNow()
        {
            _delay.Stop();
            if (string.IsNullOrEmpty(_text) || _owner.IsDisposed || !_owner.Visible)
                return;

            int height = TextRenderer.MeasureText(_text, SystemFonts.StatusFont).Height + 8;
            int y = _area.Bottom + 4;
            var screen = Screen.FromControl(_owner).WorkingArea;
            if (_owner.PointToScreen(new Point(0, y + height)).Y > screen.Bottom)
                y = _area.Top - height - 4;

            _tip.Show(_text, _owner, _area.Left, y, 6000);
        }

        public void Dispose()
        {
            _delay.Dispose();
            _tip.Dispose();
        }
    }
}
