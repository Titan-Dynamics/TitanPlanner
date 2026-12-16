using System;
using System.Collections;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// A list to choose one thing from, dropped from something that draws itself (the PLAN map's type, a
    /// <see cref="FieldBox"/>): in the theme, the one in use in the accent, over or under it, whichever has the room. A
    /// click or Enter chooses, Escape or a click elsewhere leaves it as it was, and typing finds a name.
    /// </summary>
    public static class DropList
    {
        private const int ItemHeight = 22;

        // kept to be let go of when the next one opens: not from its own events
        private static ToolStripDropDown _last;

        /// <param name="owner">The control it drops from.</param>
        /// <param name="at">What it drops from, on that control.</param>
        /// <param name="room">Where it has to stay, on that control.</param>
        public static void Show(Control owner, Rectangle at, Rectangle room, IEnumerable items, object chosen,
            Func<object, string> text, Action<object> choose)
        {
            var list = new ListBox
            {
                IntegralHeight = false, BorderStyle = BorderStyle.None, Font = MapButton.TextFont,
                BackColor = ThemeManager.BGColor, ForeColor = ThemeManager.TextColor,
                // the one picked in the accent, not the system's blue
                DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = ItemHeight, FormattingEnabled = true
            };
            list.Format += (s, e) => e.Value = text(e.ListItem);
            list.DrawItem += (s, e) =>
            {
                if (e.Index < 0)
                    return;
                bool picked = (e.State & DrawItemState.Selected) != 0;
                using (var fill = new SolidBrush(picked ? MapButton.Accent : list.BackColor))
                    e.Graphics.FillRectangle(fill, e.Bounds);
                TextRenderer.DrawText(e.Graphics, list.GetItemText(list.Items[e.Index]), list.Font,
                    Rectangle.Inflate(e.Bounds, -8, 0), picked ? Color.White : list.ForeColor,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis |
                    TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            };
            list.Items.AddRange(items.Cast<object>().ToArray());
            list.SelectedItem = chosen;

            int over = at.Top - room.Top, under = room.Bottom - at.Bottom;
            int high = ItemHeight * list.Items.Count + 2;
            // under it where it fits, as lists open
            bool down = under >= high || under >= over;
            int wide = list.Items.Cast<object>().Select(a => TextRenderer.MeasureText(text(a), list.Font).Width).DefaultIfEmpty(0).Max();
            list.Size = new Size(Math.Max(at.Width, wide + 16 + (high > Math.Max(over, under) ? SystemInformation.VerticalScrollBarWidth : 0)),
                Math.Min(high, Math.Max(ItemHeight * 4, Math.Max(over, under) - 6)));

            _last?.Dispose();
            var drop = _last = new ToolStripDropDown {Padding = new Padding(1), BackColor = list.BackColor};
            drop.Items.Add(new ToolStripControlHost(list)
                {Margin = Padding.Empty, Padding = Padding.Empty, AutoSize = false, Size = list.Size});

            Action done = () =>
            {
                drop.Close();
                if (list.SelectedItem != null)
                    choose(list.SelectedItem);
            };
            list.MouseClick += (s, e) =>
            {
                if (list.IndexFromPoint(e.Location) >= 0)
                    done();
            };
            list.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter)
                    done();
            };
            drop.Opened += (s, e) => list.Focus();
            drop.Show(owner, new Point(Math.Min(at.Left, room.Right - list.Width - 2), down ? at.Bottom + 2 : at.Top - list.Height - 4));
        }

        /// <summary>Whether one is open.</summary>
        public static bool IsOpen => _last != null && !_last.IsDisposed && _last.Visible;
    }
}
