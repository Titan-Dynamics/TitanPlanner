using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using MissionPlanner.Controls.Logs;
using OSDConfigurator.Models;

namespace MissionPlanner.Controls.Osd
{
    /// <summary>
    /// What a screen of the OSD can show: whether each is shown, what it is, and where it is, its column and row, which are typed
    /// ("23, 8"). Its tick, or Space, shows or hides an item, and the rest of its row picks it. A search shows only those whose
    /// names or descriptions have the text.
    /// </summary>
    internal sealed class OsdItemTable : OsdTable
    {
        private const int Shown = 0, ItemName = 1, Place = 2;
        // between an item's name and what it shows
        private const int NameGap = 14;

        private readonly List<OSDItem> _all;
        private List<OSDItem> _items;
        private readonly Func<OSDItem, string> _about;
        private readonly Font _nameFont = Look.Strong;
        // while the rows are put in again, none is picked
        private bool _filling;

        /// <summary>Another item was picked.</summary>
        public event Action<OSDItem> Picked;

        /// <summary>An item was shown or hidden, or moved.</summary>
        public event Action Changed;

        public OsdItemTable(IEnumerable<OSDItem> items, Func<OSDItem, string> about) : base(Shown)
        {
            _all = items.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
            _items = _all;
            _about = about;

            Add("Shown", 62, 0);
            Add("Item", 100, 1);
            Add("Place", 78, 0);
            Columns[Shown].ReadOnly = Columns[ItemName].ReadOnly = true;
            RowCount = _items.Count;

            foreach (var item in _all)
            {
                foreach (var setting in new[] {item.Enabled, item.X, item.Y})
                    setting.Updated += Updated;
            }
        }

        public OSDItem PickedItem => CurrentRowIndex >= 0 && CurrentRowIndex < _items.Count ? _items[CurrentRowIndex] : null;

        /// <summary>Makes an item the one picked, and shows its row, where it is listed.</summary>
        public void Pick(OSDItem item)
        {
            int row = _items.IndexOf(item);
            if (row >= 0 && row != CurrentRowIndex)
                CurrentCell = this[Shown, row];
        }

        /// <summary>Shows only the items whose names or descriptions have the text, or all of them for none.</summary>
        public void Search(string text)
        {
            text = text?.Trim() ?? "";
            EndEdit();
            var picked = PickedItem;
            _filling = true;
            try
            {
                _items = text.Length == 0
                    ? _all
                    : _all.Where(a => a.Name.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0 ||
                                      (_about(a) ?? "").IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
                RowCount = 0;
                RowCount = _items.Count;
                if (picked != null && _items.Contains(picked))
                    Pick(picked);
                else
                    CurrentCell = null;
            }
            finally
            {
                _filling = false;
            }

            Invalidate();
        }

        private void Updated(IOSDSetting setting)
        {
            Invalidate();
            Changed?.Invoke();
        }

        private static void Turn(OSDItem item)
        {
            item.Enabled.Value = item.Enabled.Value > 0 ? 0 : 1;
        }

        private static void Set(IOSDSetting setting, double value)
        {
            setting.Value = Math.Round(OsdParameter.Of(setting.Name).Within(value));
        }

        // the place is the current cell where it is gone to, to type in
        protected override bool CanBeCurrent(int column) => column == Place;

        private static string PlaceOf(OSDItem item)
        {
            return item.X.Value.ToString("0", CultureInfo.InvariantCulture) + ", " + item.Y.Value.ToString("0", CultureInfo.InvariantCulture);
        }

        protected override void OnCellValueNeeded(DataGridViewCellValueEventArgs e)
        {
            if (e.RowIndex < 0 || e.RowIndex >= _items.Count)
                return;

            // the rest is drawn here
            e.Value = e.ColumnIndex == Place ? PlaceOf(_items[e.RowIndex]) : "";
        }

        // its column and row, with anything between them: "23, 8", "23 8"
        protected override void OnCellValuePushed(DataGridViewCellValueEventArgs e)
        {
            if (e.RowIndex < 0 || e.RowIndex >= _items.Count || e.ColumnIndex != Place)
                return;

            var numbers = Regex.Matches(e.Value as string ?? "", @"-?\d+").Cast<Match>().Select(a => int.Parse(a.Value, CultureInfo.InvariantCulture))
                .ToList();
            if (numbers.Count != 2)
                return;
            var item = _items[e.RowIndex];
            Set(item.X, numbers[0]);
            Set(item.Y, numbers[1]);
        }

        protected override void OnCellBeginEdit(DataGridViewCellCancelEventArgs e)
        {
            base.OnCellBeginEdit(e);
            e.Cancel |= e.ColumnIndex != Place;
        }

        protected override void OnCellToolTipTextNeeded(DataGridViewCellToolTipTextNeededEventArgs e)
        {
            base.OnCellToolTipTextNeeded(e);
            if (e.RowIndex >= 0 && e.RowIndex < _items.Count)
                e.ToolTipText = e.ColumnIndex == ItemName ? Wrapped(_about(_items[e.RowIndex])) : e.ColumnIndex == Place ? "Column, row" : "";
        }

        protected override void OnCurrentCellChanged(EventArgs e)
        {
            base.OnCurrentCellChanged(e);
            if (PickedItem != null && !_filling)
                Picked?.Invoke(PickedItem);
        }

        protected override void OnCellMouseMove(DataGridViewCellMouseEventArgs e)
        {
            base.OnCellMouseMove(e);
            Cursor = e.ColumnIndex == Place && e.RowIndex >= 0 ? Cursors.IBeam : Cursors.Default;
        }

        protected override void Press(int row, int column, Point at)
        {
            if (column == Shown)
                Turn(_items[row]);
            else if (column == Place)
                LogStyle.Post(this, () => BeginEdit(true));
        }

        protected override bool Key(int row, Keys key)
        {
            if (key == Keys.Enter && CurrentCell?.ColumnIndex == Place)
            {
                BeginEdit(true);
                return true;
            }

            if (key != Keys.Space)
                return false;
            Turn(_items[row]);
            return true;
        }

        // the name, and what it shows after it, dim
        protected override void PaintOver(Graphics g, Rectangle cell, int row, int column)
        {
            var item = _items[row];
            var back = BackOf(row);
            if (column == Shown)
            {
                DrawTick(g, cell, item.Enabled.Value > 0, back);
                return;
            }

            if (column != ItemName)
                return;

            int name = Look.WidthOf(item.Name, _nameFont);
            var room = Rectangle.Inflate(cell, -Look.CellPad, 0);
            Look.DrawText(g, item.Name, _nameFont, Look.Ink, new Rectangle(room.X, cell.Y, Math.Min(name + 2, room.Width), cell.Height), pad: 0);
            int after = room.X + name + NameGap;
            if (after < room.Right)
                Look.DrawText(g, _about(item), Look.Text, Look.Dim(back), Rectangle.FromLTRB(after, cell.Y, room.Right, cell.Bottom), pad: 0);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                foreach (var item in _all)
                {
                    foreach (var setting in new[] {item.Enabled, item.X, item.Y})
                        setting.Updated -= Updated;
                }
            }

            base.Dispose(disposing);
        }
    }
}
