using System;
using System.Collections.Generic;
using System.Drawing;
using System.Data;
using System.Linq;
using System.Windows.Forms;
using OSDConfigurator.Models;

namespace OSDConfigurator.GUI
{
    public partial class LayoutControl : UserControl
    {
        private ICollection<OSDItem> items;
        private bool itemMoving;
        private Point moveShift;

        public IItemPicker ScreenControl { get; set; }

        public Visualizer Visualizer { get; set; }

        public ICollection<OSDItem> Items
        {
            set
            {
                if (items != null)
                    foreach (var item in items)
                        foreach (var option in item.Options)
                            option.Updated -= OptionUpdated;

                items = value;

                if (items != null)
                    foreach (var item in items)
                        foreach (var option in item.Options)
                            option.Updated += OptionUpdated;
            }
        }
        
        public Size CharSize
        {
            set
            {
                this.Size = Visualizer.GetCanvasSize(value);
                ReDraw();
            }
        }
        
        public bool IsHighDef = false;
        
        public Size ScreenSize
        {
            set
            {
                Visualizer?.SetScreenSizeChar(value);
                ReDraw();
            }
        }

        public LayoutControl()
        {
            InitializeComponent();
            
            this.Paint += Draw;
            
            Disposed += LayoutControlDisposed;

            this.MouseDown += LayoutControlMouseDown;
            this.MouseMove += LayoutControlMouseMove;
            this.MouseUp += LayoutControlMouseUp;
        }
        
        private void LayoutControlMouseUp(object sender, MouseEventArgs e)
        {
            itemMoving = false;
        }

        private void LayoutControlMouseMove(object sender, MouseEventArgs e)
        {
            if (!itemMoving || ScreenControl == null || ScreenControl.SelectedItem == null)
            {
                Cursor = ItemAt(e.Location) != null ? Cursors.SizeAll : Cursors.Default;
                return;
            }

            var loc = e.Location;
            loc.Offset(moveShift);

            var newLocation = Visualizer.ToOSDLocation(loc);
            
            if (newLocation.X != ScreenControl.SelectedItem.X.Value 
                || newLocation.Y != ScreenControl.SelectedItem.Y.Value)
            {
                ScreenControl.SelectedItem.X.Value = newLocation.X;
                ScreenControl.SelectedItem.Y.Value = newLocation.Y;
                
                ReDraw();
            }
        }

        // the items shown, the one picked last: over the others where they overlap
        private IEnumerable<OSDItem> ShownItems
        {
            get
            {
                return (items ?? new OSDItem[0]).Where(i => i.Enabled.Value > 0)
                    .OrderBy(i => i == ScreenControl?.SelectedItem ? 1 : 0);
            }
        }

        private OSDItem ItemAt(Point point)
        {
            return ShownItems.LastOrDefault(i => Visualizer.Contains(i, point));
        }

        private void LayoutControlMouseDown(object sender, MouseEventArgs e)
        {
            var hitItem = ItemAt(e.Location);
            
            if (hitItem != null && ScreenControl != null)
            {
                ScreenControl.SelectedItem = hitItem;
                itemMoving = true;

                var currentLoc = Visualizer.ToScreenPoint(hitItem, 0);
                moveShift.X = currentLoc.X - e.X;
                moveShift.Y = currentLoc.Y - e.Y;

                ReDraw();
            }
        }

        public void ReDraw()
        {
            this.Invalidate();
        }

        private void LayoutControlDisposed(object sender, EventArgs e)
        {
            Items = null;
        }
        
        private void OptionUpdated(IOSDSetting obj)
        {
            ReDraw();
        }

        private void Draw(object sender, PaintEventArgs e)
        {
            if (DesignMode)
                return;

            // with what it is on in its corners
            Visualizer.DrawSky(e.Graphics, Parent?.BackColor ?? BackColor);
            if(IsHighDef)
            {
                Visualizer.DrawHDBackground(e.Graphics);
            }
            else
            {
                Visualizer.DrawSDBackground(e.Graphics);
            }

            if (items != null)
            {
                foreach (var i in ShownItems)
                    Visualizer.Draw(i, e.Graphics);

                Visualizer.DrawSelection(ScreenControl?.SelectedItem, e.Graphics);
            }
        }
    }
}
