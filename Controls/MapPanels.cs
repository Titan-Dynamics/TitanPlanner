using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// The panels a screen draws on its map, as the map's one <see cref="myGMAP.OverlayPanel"/>: the mouse goes to the
    /// first of them it is over (give the ones drawn on top first), and a press keeps it with its panel until the release.
    /// Over an <see cref="IMapPanelCursor"/> the pointer is a hand on what takes a click and an arrow elsewhere, and off
    /// it the map's own again (<see cref="MapCursor"/>); a panel without that sets its own.
    /// </summary>
    public sealed class MapPanels : IMapPanel
    {
        private readonly myGMAP _map;
        private readonly IMapPanel[] _panels;
        private IMapPanel _hovered;
        private IMapPanel _pressed;
        private bool _cursorSet;

        public MapPanels(myGMAP map, params IMapPanel[] panels)
        {
            _map = map;
            _panels = panels.Where(a => a != null).ToArray();
        }

        /// <summary>The map's cursor off the panels, where the screen has one of its own; the arrow without.</summary>
        public Func<Cursor> MapCursor { get; set; }

        private IMapPanel At(Point location)
        {
            return _panels.FirstOrDefault(a => a.HitTest(location));
        }

        public bool HitTest(Point location)
        {
            return At(location) != null;
        }

        public void OnMouseMove(MouseEventArgs e)
        {
            var panel = _pressed ?? At(e.Location);
            Hover(panel);
            // put back before a panel with cursors of its own takes over
            var ours = panel as IMapPanelCursor;
            if (ours == null)
                SetCursor(null);
            panel?.OnMouseMove(e);
            if (ours != null)
                SetCursor(ours.IsClickable(e.Location) ? Cursors.Hand : Cursors.Default);
        }

        public void OnMouseDown(MouseEventArgs e)
        {
            // another button pressed meanwhile is the same panel's
            _pressed = _pressed ?? At(e.Location);
            _pressed?.OnMouseDown(e);
        }

        public void OnMouseUp(MouseEventArgs e)
        {
            var panel = _pressed;
            _pressed = null;
            panel?.OnMouseUp(e);
        }

        public void OnMouseWheel(MouseEventArgs e)
        {
            At(e.Location)?.OnMouseWheel(e);
        }

        public void OnMouseLeave()
        {
            if (_pressed != null)
                return;
            Hover(null);
            SetCursor(null);
        }

        private void Hover(IMapPanel panel)
        {
            if (panel == _hovered)
                return;
            var left = _hovered;
            _hovered = panel;
            left?.OnMouseLeave();
        }

        // null for the map's
        private void SetCursor(Cursor cursor)
        {
            if (cursor == null && !_cursorSet)
                return;

            _cursorSet = cursor != null;
            cursor = cursor ?? MapCursor?.Invoke() ?? Cursors.Default;
            if (_map.Cursor != cursor)
                _map.Cursor = cursor;
        }
    }

    /// <summary>A map panel that leaves its cursor to <see cref="MapPanels"/>.</summary>
    public interface IMapPanelCursor
    {
        /// <summary>Whether a click there does something, which the pointer shows as a hand.</summary>
        bool IsClickable(Point location);
    }
}
