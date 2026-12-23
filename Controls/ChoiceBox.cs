using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// A field that holds one of some items and opens the app's drop-down list of them, as a themed combo box does
    /// (<see cref="ComboLook"/>), without a combo box's native windows: the Parameters page puts one over its table's row. On a
    /// card or a table of settings it is a <see cref="ChoiceCell"/>.
    /// </summary>
    public class ChoiceBox : Control
    {
        private object[] items = new object[0];
        private object selectedItem;
        private bool hover;

        /// <summary>Raised when the choice changes, by the user or in code, as a ComboBox's SelectedIndexChanged.</summary>
        public event EventHandler SelectedItemChanged;

        public ChoiceBox()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                     ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            TabStop = true;
            Size = new Size(70, 21);
        }

        public object[] Items
        {
            get { return items; }
            set
            {
                items = value ?? new object[0];
                Invalidate();
            }
        }

        public object SelectedItem
        {
            get { return selectedItem; }
            set
            {
                if (Equals(selectedItem, value))
                    return;

                selectedItem = value;
                Invalidate();
                SelectedItemChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        /// <summary>The chosen item's text; setting it chooses the item with that text, if there is one.</summary>
        public override string Text
        {
            get { return selectedItem?.ToString() ?? ""; }
            set
            {
                var match = items.FirstOrDefault(item =>
                    string.Equals(item?.ToString(), value, StringComparison.OrdinalIgnoreCase));
                if (match != null)
                    SelectedItem = match;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var back = ThemeManager.BGColorTextBox;
            g.Clear(Parent?.BackColor ?? Look.Page);
            Look.DrawField(g, ClientRectangle, back, hover, Focused, Enabled);
            TextRenderer.DrawText(g, Text, Font, new Rectangle(6, 0, Width - Look.ArrowRoom - 6, Height),
                Enabled ? Look.Ink : Look.Off(back), Look.OneLine);
            Look.DrawListArrow(g, ClientRectangle, back, hover || Focused, Enabled);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            hover = true;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hover = false;
            Invalidate();
        }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            Invalidate();
        }

        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left)
                return;
            Focus();
            // taking the focus can have what it is on make it again (a table entering its row), this one gone
            if (IsDisposed)
                return;
            Open();
        }

        protected override bool IsInputKey(Keys keyData)
        {
            switch (keyData & Keys.KeyCode)
            {
                case Keys.Up:
                case Keys.Down:
                    return true;
            }

            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);

            if (e.KeyCode == Keys.F4 || e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter ||
                e.Alt && e.KeyCode == Keys.Down)
            {
                Open();
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.Up || e.KeyCode == Keys.Down)
            {
                // the previous or next item, as a closed ComboBox steps
                var index = Array.IndexOf(items, selectedItem) + (e.KeyCode == Keys.Down ? 1 : -1);
                if (index >= 0 && index < items.Length)
                    SelectedItem = items[index];
                e.Handled = true;
            }
        }

        protected virtual void Open()
        {
            if (items.Length > 0 && Enabled)
                DropList.Open(this, ClientRectangle, items.Select(a => new DropItem(a?.ToString(), a)), selectedItem,
                    a => SelectedItem = a.Value);
        }
    }
}
