using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using MissionPlanner.Utilities;
using OSDConfigurator.GUI;
using OSDConfigurator.Models;

namespace MissionPlanner.Controls.Osd
{
    /// <summary>
    /// A screen of the OSD: its settings in a line over how it will look, its items dragged to where they go, beside a search
    /// over a list of them, where each is shown or hidden and placed, with a bar between the two sides that moves where one ends
    /// and the other starts. The preview is at the screen's own resolution. It is made as it is first shown.
    /// </summary>
    internal sealed class OsdScreenView : Panel, IItemPicker
    {
        private const int Gap = 10;
        // the least the list needs beside the screen
        private const int TablesWidth = 380;
        // the search over the items, and the room under it
        private const int SearchHeight = 28, SearchGap = 10;
        // the least the screen's side keeps, and the room either side of the bar, which with it is the gap between the two
        private const int ScreenSideWidth = 200, BarMargin = (Gap - SplitterBar.BarWidth) / 2;
        // the line under the screen
        private const int HintHeight = 22;
        // the most of the width the screen takes before the bar is first moved
        private const double ScreenShare = 0.6;
        // how far a tool bar sets its tools in from its sides, which it goes out by to line up with what is under it
        private const int BarInset = 8;
        // between a setting and the next in the line of them
        private const int SettingGap = 20;

        // the list's width, as the bar was left on any of the screens
        private const string TablesWidthSetting = "OSD_TablesWidth";

        // a vehicle lists a screen's items while it is in use, and otherwise one or two of them
        private const int StrayItems = 4;

        // a character's width in the preview, as large as it has room for
        private const int LeastCharWidth = 6;

        // MSP DisplayPort, the one OSD type that a screen's font is for
        private const int DisplayPort = 5;

        private static readonly Size Analog = new Size(30, 16);

        // the text resolutions by their values, where the documentation doesn't list them
        private static readonly Dictionary<int, Size> Resolutions = new Dictionary<int, Size>
            {{0, new Size(30, 16)}, {1, new Size(50, 18)}, {2, new Size(60, 22)}, {3, new Size(53, 20)}};

        private readonly OSDScreen _screen;
        private readonly OsdScreens _owner;
        private readonly IItemCaptionProvider _captions;
        private readonly bool _inUse;
        private readonly List<CellRow> _settings = new List<CellRow>();

        private ToolBarRow _strip, _actions;
        private CellRow _font, _esc, _names;
        private PlaceholderTextBox _search;
        private SecondaryButton _paste;
        private LayoutControl _preview;
        private SplitContainer _split;
        private OsdItemTable _items;
        private OsdSettingTable _more;
        private IOSDSetting _resolution;
        private IList<KeyValuePair<int, string>> _resolutions = new KeyValuePair<int, string>[0];
        private OSDItem _picked;
        private Size _charSize, _grid;
        // whether the arrow keys move the picked item, from a click on the preview until one in the list or a setting
        private bool _arrowsMove;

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

        /// <summary>The item picked, outlined in the preview, with its other settings under the list where it has some.</summary>
        public OSDItem SelectedItem
        {
            get { return _picked; }
            set
            {
                if (_picked == value || value == null)
                    return;
                _picked = value;
                _items.Pick(value);
                var more = value.Options.Where(a => a != value.Enabled && a != value.X && a != value.Y).ToList();
                if (more.Count > 0)
                    _more.Fill(value.Name, more);
                if (_more.Visible != more.Count > 0)
                {
                    _more.Visible = more.Count > 0;
                    PerformLayout();
                }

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
            if (_split == null)
                Make();
        }

        private void Make()
        {
            SuspendLayout();
            _preview = new LayoutControl
            {
                AutoScaleMode = AutoScaleMode.None, ScreenControl = this, Items = _screen.Items,
                Visualizer = new Visualizer(_captions) {SelectionColor = Look.Accent}
            };
            _items = new OsdItemTable(_inUse ? _screen.Items : new OSDItem[0], _owner.AboutItem)
                {EmptyText = _inUse ? "Nothing is shown on this screen" : "Its items are here once it is in use. Tick Use this screen, then press Write and Refresh."};
            _items.Picked += a => SelectedItem = a;
            _items.Changed += ItemsChanged;
            _preview.MouseDown += (s, e) =>
            {
                _arrowsMove = true;
                // the keys come to this, through what has the focus in it
                if (!_preview.Focus())
                    _items.Focus();
            };
            _items.MouseDown += (s, e) => _arrowsMove = false;
            _more = new OsdSettingTable("", new IOSDSetting[0]) {Visible = false};

            MakeSettings();
            MakeList();

            // the screen's side and the list's, which keeps its width as the window's changes
            _split = new SplitContainer {FixedPanel = FixedPanel.Panel2};
            _split.Panel1.Controls.AddRange(new Control[] {_strip, _preview});
            _split.Panel2.Controls.AddRange(new Control[] {_search, _items, _more, _actions});
            _split.Panel1.Paint += PaintHint;
            _split.SplitterMoved += (s, e) => LayOutSides();
            SplitterBar.Apply(_split);
            SplitterBar.OnDragEnded(_split, () =>
            {
                Settings.Instance[TablesWidthSetting] = _split.Panel2.Width.ToString();
                // up to the preview's edge again
                PerformLayout();
            });

            // nothing to look at or to lay out: its settings over the list, to put it in use
            if (!_inUse)
            {
                _split.Panel2.Controls.Add(_strip);
                _preview.Visible = _search.Visible = _actions.Visible = _names.Visible = false;
                _split.Panel1Collapsed = true;
            }

            Controls.Add(_split);
            ThemeManager.ApplyThemeTo((Control) this);
            // one there is to see in the preview
            if (_inUse)
                SelectedItem = _screen.Items.OrderBy(a => a.Enabled.Value > 0 ? 0 : 1).ThenBy(a => a.Name).FirstOrDefault();
            ResumeLayout(true);
        }

        #region Its settings, in a line over the preview

        // known ones as few words, any others by their names
        private void MakeSettings()
        {
            var options = _screen.Options.ToList();
            IOSDSetting Take(string suffix)
            {
                var found = options.FirstOrDefault(a => a.Name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
                options.Remove(found);
                return found;
            }

            var enable = Take("_ENABLE");
            IOSDSetting least = Take("_CHAN_MIN"), most = Take("_CHAN_MAX");
            _resolution = Take("_TXT_RES");
            IOSDSetting font = Take("_FONT"), esc = Take("_ESC_IDX"), saveX = Take("_SAVE_X"), saveY = Take("_SAVE_Y");

            if (enable != null)
                Group(Tipped(Cell.Tick(() => enable.Value > 0, a => enable.Value = a ? 1 : 0, "Use this screen"), enable));
            if (least != null && most != null)
                Group(Label("Channel", least), Number(least, 64), Label("\u2013"), Number(most, 64));
            if (_resolution != null)
            {
                _resolutions = OsdParameter.Of(_resolution.Name).Choices;
                Group(Label("Resolution", _resolution), Choice(_resolution));
                _resolution.Updated += a => Later(() =>
                {
                    PerformLayout();
                    Redraw();
                });
            }

            if (font != null)
                _font = Group(Label("Font", font), Number(font, 56));
            if (esc != null)
                _esc = Group(Label("ESC", esc), Number(esc, 56));
            if (saveX != null && saveY != null)
                Group(Label("Save button", saveX), Number(saveX, 56), Label(","), Number(saveY, 56));
            foreach (var other in options)
            {
                var info = OsdParameter.Of(other.Name);
                Group(info.IsTick
                    ? new[] {Tipped(Cell.Tick(() => other.Value > 0, a => other.Value = a ? 1 : 0, info.Name), other)}
                    : new[] {Label(info.Name, other), info.Choices.Count > 0 ? Choice(other) : Number(other, 64)});
            }

            _names = Group(Cell.Tick(() => _captions.CaptionMode == CaptionModes.Names, a =>
            {
                _captions.CaptionMode = a ? CaptionModes.Names : CaptionModes.Realistic;
                Redraw();
            }, "Item names"));
            ShowOptional();

            foreach (var setting in _screen.Options)
                setting.Updated += a => Later(() => _settings.ForEach(b => b.Invalidate()));

            _strip = new ToolBarRow();
            _strip.AddSettings(_settings.Cast<Control>().ToArray());
            foreach (var setting in _settings)
                setting.MouseDown += (s, e) => _arrowsMove = false;
            // the preview under it as high as it comes to need, as it wraps
            int height = 0;
            _strip.SizeChanged += (s, e) =>
            {
                if (_strip.Height == height)
                    return;
                height = _strip.Height;
                PerformLayout();
            };
        }

        // a setting's cells side by side, as wide as they are
        private CellRow Group(params Cell[] cells)
        {
            var row = new CellRow(cells) {Margin = new Padding(0, 0, SettingGap, 0)};
            row.Size = new Size(cells.Sum(a => a.Width > 0 ? a.Width : a.Wanted) + 8 * (cells.Length - 1), Look.FieldHeight);
            _settings.Add(row);
            return row;
        }

        private static string Tip(IOSDSetting setting) => OsdParameter.Of(setting.Name).About;

        private static Cell Tipped(Cell cell, IOSDSetting setting)
        {
            cell.ToolTip = Tip(setting);
            return cell;
        }

        private static Cell Label(string text, IOSDSetting about = null)
        {
            var label = Cell.Value(() => text);
            label.Left = true;
            label.Dim = true;
            label.Width = Look.WidthOf(text, Look.Text) + 4;
            label.ToolTip = about == null ? null : Tip(about);
            return label;
        }

        private static Cell Number(IOSDSetting setting, int width)
        {
            var info = OsdParameter.Of(setting.Name);
            var cell = Cell.Number(() => setting.Value, a => setting.Value = info.Within(a), info.Least, info.Most, info.Step ?? 1);
            cell.Width = width;
            cell.ToolTip = info.About;
            return cell;
        }

        private static Cell Choice(IOSDSetting setting)
        {
            var info = OsdParameter.Of(setting.Name);
            var items = info.Choices.Select(a => new DropItem(a.Value, a.Key)).ToList();
            var cell = Cell.Choice(() => items, () => (int) setting.Value, a => setting.Value = (int) a);
            cell.Width = info.Choices.Select(a => Look.WidthOf(a.Value, Look.Text)).DefaultIfEmpty(40).Max() + Look.ArrowRoom + 12;
            cell.ToolTip = info.About;
            return cell;
        }

        // a screen's font is MSP DisplayPort's, and its ESC for the ESC's items: shown where they are, or set
        private void ShowOptional()
        {
            var param = MainV2.comPort.MAV.param;
            bool displayPort = new[] {"OSD_TYPE", "OSD_TYPE2"}.Any(a => param.ContainsKey(a) && (int) param[a].Value == DisplayPort);
            var font = _screen.Options.FirstOrDefault(a => a.Name.EndsWith("_FONT"));
            var esc = _screen.Options.FirstOrDefault(a => a.Name.EndsWith("_ESC_IDX"));
            if (_font != null)
                _font.Visible = displayPort || font?.Value > 0;
            if (_esc != null)
                _esc.Visible = esc?.Value > 0 || _screen.Items.Any(a => a.Name.StartsWith("ESC") && a.Enabled.Value > 0);
        }

        #endregion

        #region The list

        private void MakeList()
        {
            // as the Status tab's and the Inspector's
            _search = new PlaceholderTextBox {Font = new Font(Font.FontFamily, 10), PlaceholderText = "Search", Height = SearchHeight};
            _search.TextChanged += (s, e) => _items.Search(_search.Text);
            _search.Enter += (s, e) => _arrowsMove = false;

            var copy = new SecondaryButton {Text = "Copy Layout"};
            copy.Click += (s, e) =>
            {
                _owner.Copied = _screen;
                _paste.Enabled = true;
            };
            _paste = new SecondaryButton {Text = "Paste Layout", Enabled = _owner.Copied != null};
            _paste.Click += (s, e) => _owner.Copied?.CopyTo(_screen);
            var hide = new SecondaryButton {Text = "Hide All Items"};
            hide.Click += (s, e) =>
            {
                foreach (var item in _screen.Items)
                    item.Enabled.Value = 0;
            };

            _actions = new ToolBarRow();
            _actions.AddButtons(copy, _paste, hide);
        }

        // the settings for what is shown, as an item is shown or hidden
        private void ItemsChanged()
        {
            Later(() =>
            {
                ShowOptional();
                _strip?.PerformLayout();
            });
        }

        #endregion

        // the arrow keys move the picked item a character at a time, on the screen, once the preview has been clicked
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (_arrowsMove && _inUse && _picked != null)
            {
                int across = keyData == Keys.Left ? -1 : keyData == Keys.Right ? 1 : 0;
                int down = keyData == Keys.Up ? -1 : keyData == Keys.Down ? 1 : 0;
                if (across != 0 || down != 0)
                {
                    var grid = Grid;
                    Move(_picked.X, across, grid.Width - 1);
                    Move(_picked.Y, down, grid.Height - 1);
                    return true;
                }
            }

            return base.ProcessCmdKey(ref msg, keyData);
        }

        private static void Move(IOSDSetting setting, int by, int most)
        {
            if (by == 0)
                return;
            double to = Math.Round(OsdParameter.Of(setting.Name).Within(Math.Max(0, Math.Min(most, setting.Value + by))));
            if (to != setting.Value)
                setting.Value = to;
        }

        // on the window's thread, once it is there
        private void Later(Action action)
        {
            if (!IsHandleCreated || IsDisposed)
                return;
            if (InvokeRequired)
                BeginInvoke(action);
            else
                action();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (!Visible || _split == null)
                return;

            // changed on another screen meanwhile
            _paste.Enabled = _owner.Copied != null;
            ShowOptional();
            _settings.ForEach(a => a.Invalidate());
            PerformLayout();
        }

        // the screen's own resolution, as its setting chooses it: 30 by 16 for analog video, finer for a digital link
        private Size Grid
        {
            get
            {
                if (_resolution == null)
                    return Analog;
                int value = (int) _resolution.Value;
                var text = _resolutions.FirstOrDefault(a => a.Key == value).Value ?? "";
                var size = Regex.Match(text, @"(\d+)\s*[xX\u00D7]\s*(\d+)");
                if (size.Success)
                    return new Size(int.Parse(size.Groups[1].Value), int.Parse(size.Groups[2].Value));
                return Resolutions.TryGetValue(value, out var known) ? known : Analog;
            }
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (_split == null || Width <= Gap * 2)
                return;

            // the list out to the right edge, its scroll bar there
            _split.SetBounds(Gap, Gap, Math.Max(0, Width - Gap), Math.Max(0, Height - Gap * 2));
            if (_inUse)
                PlaceBar();
            LayOutSides();
        }

        /// <summary>
        /// The bar where it was left, or, before it is first moved, where the screen as tall as its side has room for leaves the
        /// list the rest, the screen taking no more than <see cref="ScreenShare"/> of the width.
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
                // the settings in one line, as they are where the screen has this room: how high they are now goes by how
                // narrow its side is, which this sets
                var grid = Grid;
                int line = Look.FieldHeight + BarInset * 2;
                int tall = Math.Max(LeastCharWidth, (_split.Height - line - HintHeight) * 2 / (3 * grid.Height));
                tables = width - Math.Min(tall * grid.Width + BarMargin, (int) (width * ScreenShare));
            }

            int distance = width - Math.Max(TablesWidth, Math.Min(width - ScreenSideWidth, tables));

            // the bar at the preview's edge: the preview is whole characters wide, and the rest of its room goes to the list
            {
                var grid = Grid;
                int high = _split.Height - (_strip.Height - BarInset / 2 + 2) - HintHeight;
                int wide = Math.Max(LeastCharWidth, Math.Min((distance - BarMargin) / grid.Width, high * 2 / (3 * grid.Height)));
                distance = Math.Max(ScreenSideWidth, Math.Min(distance, wide * grid.Width + BarMargin));
            }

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

        // the settings over the screen, as large as the rest of its side has room for, and the search over the list
        private void LayOutSides()
        {
            if (_split == null)
                return;

            var side = _split.Panel2.ClientSize;
            if (!_inUse)
            {
                _strip.SetBounds(-BarInset, 0, side.Width + BarInset * 2, _strip.Height);
                _items.SetBounds(0, _strip.Bottom + Gap, side.Width, Math.Max(0, side.Height - _strip.Bottom - Gap));
                return;
            }

            // its tools going out by their inset, to line up with the screen
            var screenSide = _split.Panel1.ClientSize;
            int across = Math.Max(0, screenSide.Width - BarMargin);
            _strip.SetBounds(-BarInset, -BarInset / 2, across + BarInset * 2, _strip.Height);
            int top = _strip.Bottom + 2;
            LayOutScreen(new Size(across, screenSide.Height - top - HintHeight), top);

            // the search, clear of the sides and the top as the Status tab's
            var pad = StatusControl.SearchPad;
            int left = BarMargin, wide = Math.Max(0, side.Width - left);
            _search.SetBounds(left + pad.Left, pad.Top, Math.Max(0, wide - pad.Horizontal), SearchHeight);
            int y = pad.Top + SearchHeight + SearchGap;

            // the tools for the layout at the foot, going out by their inset at the left, in from the edge as the search is
            _actions.Width = wide + BarInset;
            int foot = side.Height - _actions.Height;
            _actions.SetBounds(left - BarInset, foot, wide + BarInset, _actions.Height);

            // the picked item's other settings over them, where it has some
            int bottom = foot;
            if (_more.Visible)
            {
                int more = Math.Min(_more.FullHeight, Math.Max(0, (foot - y) / 2));
                _more.SetBounds(left, foot - more, wide, more);
                bottom = _more.Top - Gap;
            }

            _items.SetBounds(left, y, wide, Math.Max(0, bottom - y));
        }

        // the screen in the largest characters that fit the room, 2 by 3 as the OSD's own
        private void LayOutScreen(Size room, int top)
        {
            var grid = Grid;
            int wide = Math.Max(LeastCharWidth, Math.Min(room.Width / grid.Width, room.Height * 2 / (3 * grid.Height)));
            var size = new Size(wide, wide * 3 / 2);
            if (size != _charSize || grid != _grid)
            {
                _charSize = size;
                _grid = grid;
                _preview.IsHighDef = grid != Analog;
                _preview.ScreenSize = grid;
                _preview.CharSize = size;
                // the line under it
                _split.Panel1.Invalidate();
            }

            _preview.Location = new Point(0, top);
        }

        private void PaintHint(object sender, PaintEventArgs e)
        {
            if (_preview?.Visible == true)
                Look.DrawText(e.Graphics, "Drag and drop elements to their desired location, or move the selected one with the arrow keys",
                    Look.Small, Look.Dim(_split.Panel1.BackColor),
                    new Rectangle(_preview.Left, _preview.Bottom + 4, _preview.Width, 18), pad: 0);
        }
    }
}
