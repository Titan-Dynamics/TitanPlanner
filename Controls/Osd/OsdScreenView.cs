using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using MissionPlanner.Utilities;
using OSDConfigurator.GUI;
using OSDConfigurator.Models;

namespace MissionPlanner.Controls.Osd
{
    /// <summary>
    /// A screen of the OSD: as it will look, with its items dragged to where they go, beside a table of the items and the settings
    /// of the one picked and of the screen. It is made as it is first shown.
    /// </summary>
    internal sealed class OsdScreenView : Panel, IItemPicker
    {
        private const int Gap = 10;
        // the least the tables need beside the screen, and the list of items over its settings
        private const int TablesWidth = 380, ItemsHeight = 144;

        // a vehicle lists a screen's items while it is in use, and otherwise one or two of them
        private const int StrayItems = 4;

        // a character's size in the preview, largest first; the OSD's own are 12 by 18
        private static readonly Size[] CharSizes = {new Size(24, 36), new Size(18, 27), new Size(12, 18)};

        private static readonly Size Analog = new Size(30, 16), Digital = new Size(60, 22);

        private readonly OSDScreen _screen;
        private readonly OsdScreens _owner;
        private readonly IItemCaptionProvider _captions;
        private readonly bool _inUse;

        private ToolBarRow _bar;
        private CheckBox _small, _names, _digital;
        private SecondaryButton _paste;
        private LayoutControl _preview;
        private OsdItemTable _items;
        private OsdSettingTable _itemSettings, _screenSettings;
        private OSDItem _picked;
        private Size _charSize, _grid;

        public OsdScreenView(OsdScreens owner, OSDScreen screen, IItemCaptionProvider captions)
        {
            _owner = owner;
            _screen = screen;
            _captions = captions;
            _inUse = screen.Items.Count > StrayItems || screen.Options.Any(a => a.Name.EndsWith("_ENABLE") && a.Value > 0);
            DoubleBuffered = true;
            ResizeRedraw = true;
        }

        /// <summary>Whether its items are the vehicle's parameters, to change in flight.</summary>
        public bool OfParameters => _screen.Items.Any(OsdScreens.IsParameter);

        /// <summary>The item whose settings are shown, outlined in the preview.</summary>
        public OSDItem SelectedItem
        {
            get { return _picked; }
            set
            {
                if (_picked == value || value == null)
                    return;
                _picked = value;
                _items.Pick(value);
                _itemSettings.Fill(value.Name, Ordered(value));
                PerformLayout();
                Redraw();
            }
        }

        /// <summary>Draws it again, with what its items are called now.</summary>
        public void Redraw()
        {
            _preview?.ReDraw();
            _items?.Invalidate();
        }

        protected override void OnCreateControl()
        {
            base.OnCreateControl();
            if (_bar == null)
                Make();
        }

        private void Make()
        {
            SuspendLayout();
            _small = ToolBarRow.Tick(new CheckBox {Text = "Small preview"});
            _names = ToolBarRow.Tick(new CheckBox {Text = "Item names", Checked = _captions.CaptionMode == CaptionModes.Names});
            // what a digital link draws is finer than analog video
            var resolution = _screen.Options.FirstOrDefault(a => a.Name.EndsWith("_TXT_RES"));
            _digital = ToolBarRow.Tick(new CheckBox {Text = "Digital (60 by 22)", Checked = resolution?.Value > 0});
            _small.CheckedChanged += (s, e) => PerformLayout();
            _digital.CheckedChanged += (s, e) => PerformLayout();
            _names.CheckedChanged += (s, e) =>
            {
                _captions.CaptionMode = _names.Checked ? CaptionModes.Names : CaptionModes.Realistic;
                Redraw();
            };

            var copy = new SecondaryButton {Text = "Copy Layout"};
            copy.Click += (s, e) =>
            {
                _owner.Copied = _screen;
                _paste.Enabled = true;
            };
            _paste = new SecondaryButton {Text = "Paste Layout"};
            _paste.Click += (s, e) => _owner.Copied?.CopyTo(_screen);
            var hide = new SecondaryButton {Text = "Hide All Items"};
            hide.Click += (s, e) =>
            {
                foreach (var item in _screen.Items)
                    item.Enabled.Value = 0;
            };

            _bar = new ToolBarRow();
            _bar.AddSettings(_small, _names, _digital);
            _bar.AddButtons(copy, _paste, hide);
            // its height is what its width needs
            _bar.SizeChanged += (s, e) => PerformLayout();

            _preview = new LayoutControl
            {
                AutoScaleMode = AutoScaleMode.None, ScreenControl = this, Items = _screen.Items,
                Visualizer = new Visualizer(_captions) {SelectionColor = Look.Accent}
            };
            _items = new OsdItemTable(_inUse ? _screen.Items : new OSDItem[0], _owner.AboutItem)
                {EmptyText = "Its items are here once it is in use. Tick Use this screen, then press Write and Refresh."};
            _items.Picked += a => SelectedItem = a;
            _screenSettings = new OsdSettingTable(_screen.Name, _screen.Options);
            _itemSettings = new OsdSettingTable("Item", new IOSDSetting[0]);

            // nothing to look at or to lay out
            if (!_inUse)
                _bar.Visible = _preview.Visible = _itemSettings.Visible = false;

            Controls.AddRange(new Control[] {_bar, _preview, _items, _itemSettings, _screenSettings});
            ThemeManager.ApplyThemeTo((Control) this);
            // one there is to see in the preview
            if (_inUse)
                SelectedItem = _screen.Items.OrderBy(a => a.Enabled.Value > 0 ? 0 : 1).ThenBy(a => a.Name).FirstOrDefault();
            ResumeLayout(true);
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (!Visible || _bar == null)
                return;

            // changed on another screen meanwhile
            _names.Checked = _captions.CaptionMode == CaptionModes.Names;
            _paste.Enabled = _owner.Copied != null;
        }

        // whether it is shown, where it is, and then the rest of it
        private static IOrderedEnumerable<IOSDSetting> Ordered(OSDItem item)
        {
            return item.Options.OrderBy(a => a == item.Enabled ? 0 : a == item.X ? 1 : a == item.Y ? 2 : 3);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (_bar == null || _screenSettings == null || Width <= Gap * 2)
                return;

            if (!_inUse)
            {
                _screenSettings.SetBounds(Gap, Gap, Width - Gap * 2, Math.Min(Height - Gap, _screenSettings.FullHeight));
                _items.SetBounds(Gap, _screenSettings.Bottom + Gap, Width - Gap * 2, Math.Max(0, Height - _screenSettings.Bottom - Gap * 2));
                return;
            }

            _bar.SetBounds(0, 0, Width, _bar.Height);
            var room = Rectangle.FromLTRB(Gap, _bar.Bottom, Width - Gap, Math.Max(_bar.Bottom, Height - Gap));

            // the screen as large as it can be beside the tables
            var grid = _digital.Checked ? Digital : Analog;
            var fits = CharSizes.Where(a => a.Width * grid.Width + Gap + TablesWidth <= room.Width && a.Height * grid.Height <= room.Height);
            var size = _small.Checked ? CharSizes.Last() : fits.Concat(new[] {CharSizes.Last()}).First();
            if (size != _charSize || grid != _grid)
            {
                _charSize = size;
                _grid = grid;
                _preview.IsHighDef = _digital.Checked;
                _preview.ScreenSize = grid;
                _preview.CharSize = size;
            }

            _preview.Location = room.Location;

            // the items, with the settings of the one picked and of the screen under them, in full where there is room
            int left = _preview.Right + Gap, wide = Math.Max(TablesWidth, room.Right - left);
            int under = Math.Max(0, room.Height - ItemsHeight - Gap * 2);
            int item = _itemSettings.FullHeight, screen = _screenSettings.FullHeight;
            if (item + screen > under)
            {
                screen = Math.Min(screen, Math.Max(under / 2, under - item));
                item = Math.Min(item, under - screen);
            }

            _screenSettings.SetBounds(left, room.Bottom - screen, wide, screen);
            _itemSettings.SetBounds(left, _screenSettings.Top - Gap - item, wide, item);
            _items.SetBounds(left, room.Top, wide, Math.Max(0, _itemSettings.Top - Gap - room.Top));
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (_preview?.Visible == true)
                Look.DrawText(e.Graphics, "Drag an item to where it goes", Look.Small, Look.Dim(BackColor),
                    new Rectangle(_preview.Left, _preview.Bottom + 4, _preview.Width, 18), pad: 0);
        }
    }
}
