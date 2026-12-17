using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using OSDConfigurator.Models;

namespace MissionPlanner.Controls.Osd
{
    /// <summary>
    /// What a screen of the OSD can show, by name: whether it is shown, what it is and where it is. Its tick, or Space, shows or
    /// hides an item, and the rest of its row picks it.
    /// </summary>
    internal sealed class OsdItemTable : OsdTable
    {
        private const int Shown = 0, ItemName = 1, About = 2, Place = 3;

        private readonly List<OSDItem> _items;
        private readonly Func<OSDItem, string> _about;

        /// <summary>Another item was picked.</summary>
        public event Action<OSDItem> Picked;

        public OsdItemTable(IEnumerable<OSDItem> items, Func<OSDItem, string> about) : base(Shown)
        {
            _items = items.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
            _about = about;
            ReadOnly = true;

            Add("Shown", 62, 0);
            Add("Item", 100, 0);
            Add("What it shows", 100, 1);
            Add("Place", 64, 0, WaypointTable.Kind.Result);
            RowCount = _items.Count;

            foreach (var item in _items)
            {
                foreach (var setting in new[] {item.Enabled, item.X, item.Y})
                    setting.Updated += Updated;
            }
        }

        public OSDItem PickedItem => CurrentRowIndex >= 0 && CurrentRowIndex < _items.Count ? _items[CurrentRowIndex] : null;

        /// <summary>Makes an item the one picked, and shows its row.</summary>
        public void Pick(OSDItem item)
        {
            int row = _items.IndexOf(item);
            if (row >= 0 && row != CurrentRowIndex)
                CurrentCell = this[Shown, row];
        }

        private void Updated(IOSDSetting setting)
        {
            Invalidate();
        }

        private static void Turn(OSDItem item)
        {
            item.Enabled.Value = item.Enabled.Value > 0 ? 0 : 1;
        }

        protected override void OnCellValueNeeded(DataGridViewCellValueEventArgs e)
        {
            if (e.RowIndex < 0 || e.RowIndex >= _items.Count)
                return;

            var item = _items[e.RowIndex];
            // the rest is drawn here
            e.Value = e.ColumnIndex == ItemName ? item.Name : e.ColumnIndex == Place ? item.X.Value + ", " + item.Y.Value : "";
        }

        protected override void OnCellToolTipTextNeeded(DataGridViewCellToolTipTextNeededEventArgs e)
        {
            base.OnCellToolTipTextNeeded(e);
            if (e.RowIndex >= 0 && e.RowIndex < _items.Count)
                e.ToolTipText = e.ColumnIndex == About ? Wrapped(_about(_items[e.RowIndex])) : e.ColumnIndex == Place ? "Column and row" : "";
        }

        protected override void OnCurrentCellChanged(EventArgs e)
        {
            base.OnCurrentCellChanged(e);
            if (PickedItem != null)
                Picked?.Invoke(PickedItem);
        }

        protected override void Press(int row, int column, Point at)
        {
            if (column == Shown)
                Turn(_items[row]);
        }

        protected override bool Key(int row, Keys key)
        {
            if (key != Keys.Space)
                return false;
            Turn(_items[row]);
            return true;
        }

        protected override void PaintOver(Graphics g, Rectangle cell, int row, int column)
        {
            if (column == Shown)
                DrawTick(g, cell, _items[row].Enabled.Value > 0, BackOf(row));
            else if (column == About)
                Look.DrawText(g, _about(_items[row]), Look.Text, Look.Dim(BackOf(row)), cell);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                foreach (var item in _items)
                {
                    foreach (var setting in new[] {item.Enabled, item.X, item.Y})
                        setting.Updated -= Updated;
                }
            }

            base.Dispose(disposing);
        }
    }
}
