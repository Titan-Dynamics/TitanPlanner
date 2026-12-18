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
    /// of the one picked and of the screen, with a bar between them that moves where one ends and the other starts. It is made as
    /// it is first shown.
    /// </summary>
    internal sealed class OsdScreenView : Panel, IItemPicker
    {
        private const int Gap = 10;
        // the least the tables need beside the screen, and the list of items over its settings
        private const int TablesWidth = 380, ItemsHeight = 144;
        // the least the screen's side keeps, and the room either side of the bar, which with it is the gap between the two
        private const int ScreenSideWidth = 200, BarMargin = (Gap - SplitterBar.BarWidth) / 2;
        // the line under the screen
        private const int HintHeight = 22;
        // the most of the width the screen takes before the bar is first moved
        private const double ScreenShare = 0.6;

        // the tables' width, as the bar was left on any of the screens
        private const string TablesWidthSetting = "OSD_TablesWidth";

        // a vehicle lists a screen's items while it is in use, and otherwise one or two of them
        private const int StrayItems = 4;

        // a character's width in the preview, as large as it has room for; the OSD's own are 12 by 18
        private const int OwnCharWidth = 12, LeastCharWidth = 6;

        private static readonly Size Analog = new Size(30, 16), Digital = new Size(60, 22);

        private readonly OSDScreen _screen;
        private readonly OsdScreens _owner;
        private readonly IItemCaptionProvider _captions;
        private readonly bool _inUse;

        private ToolBarRow _bar;
        private CheckBox _small, _names, _digital;
        private SecondaryButton _paste;
        private LayoutControl _preview;
        private SplitContainer _split;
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

            // the screen's side and the tables', which keep their width as the window's changes
            _split = new SplitContainer {FixedPanel = FixedPanel.Panel2};
            _split.Panel1.Controls.Add(_preview);
            _split.Panel2.Controls.AddRange(new Control[] {_items, _itemSettings, _screenSettings});
            _split.Panel1.Paint += PaintHint;
            _split.SplitterMoved += (s, e) => LayOutSides();
            SplitterBar.Apply(_split);
            SplitterBar.OnDragEnded(_split, () => Settings.Instance[TablesWidthSetting] = _split.Panel2.Width.ToString());

            // nothing to look at or to lay out
            if (!_inUse)
            {
                _bar.Visible = _preview.Visible = _itemSettings.Visible = false;
                _split.Panel1Collapsed = true;
            }

            Controls.AddRange(new Control[] {_bar, _split});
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

            // changed on another screen meanwhile, as the bar may have been
            _names.Checked = _captions.CaptionMode == CaptionModes.Names;
            _paste.Enabled = _owner.Copied != null;
            PerformLayout();
        }

        // whether it is shown, where it is, and then the rest of it
        private static IOrderedEnumerable<IOSDSetting> Ordered(OSDItem item)
        {
            return item.Options.OrderBy(a => a == item.Enabled ? 0 : a == item.X ? 1 : a == item.Y ? 2 : 3);
        }

        private Size Grid => _digital.Checked ? Digital : Analog;

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (_bar == null || _split == null || Width <= Gap * 2)
                return;

            int top = Gap;
            if (_inUse)
            {
                _bar.SetBounds(0, 0, Width, _bar.Height);
                top = _bar.Bottom;
            }

            _split.SetBounds(Gap, top, Width - Gap * 2, Math.Max(0, Height - top - Gap));
            if (_inUse)
                PlaceBar();
            LayOutSides();
        }

        /// <summary>
        /// The bar where it was left, or, before it is first moved, where the screen as tall as its side has room for leaves the
        /// tables the rest, the screen taking no more than <see cref="ScreenShare"/> of the width.
        /// </summary>
        private void PlaceBar()
        {
            int width = _split.Width - _split.SplitterWidth;
            // no room for both: left as it is
            if (width < ScreenSideWidth + TablesWidth)
                return;

            int tables = Settings.Instance.GetInt32(TablesWidthSetting);
            if (tables <= 0)
            {
                var grid = Grid;
                int tall = Math.Max(LeastCharWidth, (_split.Height - HintHeight) * 2 / (3 * grid.Height));
                tables = width - Math.Min(tall * grid.Width + BarMargin, (int) (width * ScreenShare));
            }

            int distance = width - Math.Max(TablesWidth, Math.Min(width - ScreenSideWidth, tables));
            try
            {
                _split.Panel1MinSize = ScreenSideWidth;
                _split.Panel2MinSize = TablesWidth;
                if (_split.SplitterDistance != distance)
                    _split.SplitterDistance = distance;
            }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException)
            {
                // no room for it: left as it was
            }
        }

        // the screen as large as its side has room for, and the items over the settings of the one picked and of the screen
        private void LayOutSides()
        {
            if (_split == null)
                return;

            var side = _split.Panel2.ClientSize;
            if (!_inUse)
            {
                _screenSettings.SetBounds(0, 0, side.Width, Math.Min(side.Height, _screenSettings.FullHeight));
                _items.SetBounds(0, _screenSettings.Bottom + Gap, side.Width, Math.Max(0, side.Height - _screenSettings.Bottom - Gap));
                return;
            }

            LayOutScreen(new Size(_split.Panel1.ClientSize.Width - BarMargin, _split.Panel1.ClientSize.Height - HintHeight));

            // the items, with the settings of the one picked and of the screen under them, in full where there is room
            int wide = Math.Max(0, side.Width - BarMargin);
            int under = Math.Max(0, side.Height - ItemsHeight - Gap * 2);
            int item = _itemSettings.FullHeight, screen = _screenSettings.FullHeight;
            if (item + screen > under)
            {
                screen = Math.Min(screen, Math.Max(under / 2, under - item));
                item = Math.Min(item, under - screen);
            }

            _screenSettings.SetBounds(BarMargin, side.Height - screen, wide, screen);
            _itemSettings.SetBounds(BarMargin, _screenSettings.Top - Gap - item, wide, item);
            _items.SetBounds(BarMargin, 0, wide, Math.Max(0, _itemSettings.Top - Gap));
        }

        // the screen in the largest characters that fit the room, 2 by 3 as the OSD's own; no larger than those for Small preview
        private void LayOutScreen(Size room)
        {
            var grid = Grid;
            int wide = Math.Max(LeastCharWidth, Math.Min(room.Width / grid.Width, room.Height * 2 / (3 * grid.Height)));
            if (_small.Checked)
                wide = Math.Min(wide, OwnCharWidth);

            var size = new Size(wide, wide * 3 / 2);
            if (size != _charSize || grid != _grid)
            {
                _charSize = size;
                _grid = grid;
                _preview.IsHighDef = _digital.Checked;
                _preview.ScreenSize = grid;
                _preview.CharSize = size;
                // the line under it
                _split.Panel1.Invalidate();
            }

            _preview.Location = Point.Empty;
        }

        private void PaintHint(object sender, PaintEventArgs e)
        {
            if (_preview?.Visible == true)
                Look.DrawText(e.Graphics, "Drag an item to where it goes", Look.Small, Look.Dim(_split.Panel1.BackColor),
                    new Rectangle(_preview.Left, _preview.Bottom + 4, _preview.Width, 18), pad: 0);
        }
    }
}
