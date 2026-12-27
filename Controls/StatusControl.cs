using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows.Forms;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// The vehicle's values (CurrentState's) in their groups, down columns and across, kept up to date and searched by
    /// name or group: the FLY screen's Status tab, which has every one, and the Display This window, which has the
    /// numbers, each with a box, to pick some of them for the HUD and the graphs.
    /// </summary>
    public class StatusControl : UserControl
    {
        private const int RowHeight = 18;
        private const int Pad = 10;
        private const int BoxSize = 14;
        private const int BoxMargin = 4;
        private const int NameWidth = 140;
        private const int ValueWidth = 80;
        private const int ColumnGap = 20;

        private static readonly IComparer<string> NameOrder = Comparer<string>.Create(CompareNames);

        private readonly Func<string, bool> _isChecked;
        private readonly EventHandler _checkChangedHandler;
        private readonly MouseEventHandler _mouseDownHandler;

        private readonly PlaceholderTextBox _searchBox;

        /// <summary>Round a search box over a list: off the sides and the top, the list's own room under it.</summary>
        internal static readonly Padding SearchPad = new Padding(8, 6, 8, 0);

        /// <summary>The same over a list that starts at its edge, as a tree does: as far over it as the Status tab's.</summary>
        internal static readonly Padding SearchPadOverEdge = new Padding(8, 6, 8, 10);
        private readonly DoubleBufferedPanel _contentPanel;
        private readonly Timer _updateTimer;
        private List<StatusItem> _allItems = new List<StatusItem>();
        private List<StatusItem> _filteredItems = new List<StatusItem>();
        private StatusItem _hoveredItem;

        private Font _fontFrom;
        private Font _normalFont;
        private Font _headerFont;

        // Each column's room for names and values: at least NameWidth and ValueWidth, wider for a longer one, and never
        // narrower while the columns hold the same rows, so they don't move as the values change
        private readonly List<int> _nameWidths = new List<int>();
        private readonly List<int> _valueWidths = new List<int>();
        private readonly List<int> _columnX = new List<int>();
        private int _rowsPerColumn;

        /// <summary>The Status tab's: every value, with no boxes.</summary>
        public StatusControl() : this(null, null)
        {
        }

        /// <summary>
        /// The Display This window's: the numbers, which are what the HUD and the graphs show, and of the custom fields
        /// those the vehicle has named, each with a box, ticked where <paramref name="isChecked"/> says, which a click on
        /// its row ticks or unticks. That is told to <paramref name="checkChangedHandler"/> as a CheckBox named for the
        /// value, and a right click to <paramref name="mouseDownHandler"/> first.
        /// </summary>
        public StatusControl(Func<string, bool> isChecked, EventHandler checkChangedHandler,
            MouseEventHandler mouseDownHandler = null)
        {
            _isChecked = isChecked;
            _checkChangedHandler = checkChangedHandler;
            _mouseDownHandler = mouseDownHandler;

            SuspendLayout();

            _searchBox = new PlaceholderTextBox();
            _searchBox.Dock = DockStyle.Fill;
            _searchBox.Font = new Font(Font.FontFamily, 10);
            _searchBox.PlaceholderText = "Search";
            _searchBox.PlaceholderColor = Color.Gray;
            _searchBox.TextChanged += SearchBox_TextChanged;
            _searchBox.MinimumSize = new Size(0, 28);
            _searchBox.Height = 28;

            // scrolled sideways only, the columns filling its height
            _contentPanel = new DoubleBufferedPanel();
            _contentPanel.Dock = DockStyle.Fill;
            _contentPanel.AutoScroll = true;
            _contentPanel.Paint += ContentPanel_Paint;
            _contentPanel.ClientSizeChanged += (sender, e) => Arrange();
            if (Checkable)
            {
                _contentPanel.MouseClick += ContentPanel_MouseClick;
                _contentPanel.MouseMove += ContentPanel_MouseMove;
                _contentPanel.MouseLeave += ContentPanel_MouseLeave;
            }

            // clear of the sides and the top, as the inspectors' searches are
            var searchBar = new Panel {Dock = DockStyle.Top, Padding = SearchPad, Height = 28 + SearchPad.Top};
            searchBar.Controls.Add(_searchBox);

            // order matters for docking
            Controls.Add(_contentPanel);
            Controls.Add(searchBar);

            ResumeLayout(false);

            _updateTimer = new Timer();
            _updateTimer.Interval = 100;
            _updateTimer.Tick += UpdateTimer_Tick;
        }

        private bool Checkable
        {
            get { return _isChecked != null; }
        }

        /// <summary>Lists the values again (the vehicle's custom fields may have names now) and keeps them up to date.</summary>
        public void Start()
        {
            BuildItemList();
            _updateTimer.Start();
        }

        public void Stop()
        {
            _updateTimer.Stop();
        }

        private void BuildItemList()
        {
            var items = new List<StatusItem>();
            object cs = MainV2.comPort.MAV.cs;

            foreach (var property in cs.GetType().GetProperties())
            {
                if (property.GetIndexParameters().Length > 0)
                    continue;

                object value = null;
                var read = true;
                try
                {
                    value = property.GetValue(cs, null);
                }
                catch
                {
                    // listed all the same, read again as it updates
                    read = false;
                }

                var name = property.Name;
                // a custom field goes by the name the vehicle gives it, once it has
                string customName = null;
                var customField = name.Contains("customfield");
                if (customField)
                    CurrentState.custom_field_names.TryGetValue(name, out customName);

                if (Checkable && (!read || value == null || !value.IsNumber() || (customField && customName == null)))
                    continue;

                var group = CurrentState.GetGroupText(name);
                items.Add(new StatusItem
                {
                    Property = property,
                    Name = name,
                    DisplayName = customName ?? name,
                    Group = string.IsNullOrEmpty(group) ? "Other" : group,
                    Value = Format(value),
                    IsChecked = Checkable && _isChecked(name)
                });
            }

            _allItems = items.OrderBy(f => f.Group).ThenBy(f => f.DisplayName, NameOrder).ToList();
            _hoveredItem = null;
            Filter();

            _searchBox.SetAutoCompleteSource(_allItems.Select(x => x.DisplayName).ToList());
        }

        /// <summary>
        /// A value as text, as it prints itself, but a position as its latitude, longitude and altitude, rounded, and
        /// what prints only its type's name as what it holds: a list as how many it has, bytes as the text they spell (a
        /// transponder's flight ID), or hex where they aren't text.
        /// </summary>
        private static string Format(object value)
        {
            switch (value)
            {
                case null:
                    return "";
                case string text:
                    return text;
                case PointLatLngAlt point:
                    return point.Lat.ToString("0.#######") + ", " + point.Lng.ToString("0.#######") + ", " +
                           point.Alt.ToString("0.##");
                case byte[] bytes:
                    return BytesText(bytes);
                case System.Collections.ICollection collection:
                    return collection.Count.ToString();
                default:
                    return value.ToString();
            }
        }

        /// <summary>Names in the order they are read, whatever the case: ch2in before ch10in.</summary>
        private static int CompareNames(string a, string b)
        {
            int i = 0, j = 0;
            while (i < a.Length && j < b.Length)
            {
                if (IsDigit(a[i]) && IsDigit(b[j]))
                {
                    // a number with a number, by its value: without leading zeros, the one with more digits is larger
                    var startA = i;
                    while (i < a.Length && IsDigit(a[i]))
                        i++;
                    var startB = j;
                    while (j < b.Length && IsDigit(b[j]))
                        j++;

                    var digitsA = a.Substring(startA, i - startA).TrimStart('0');
                    var digitsB = b.Substring(startB, j - startB).TrimStart('0');
                    var order = digitsA.Length != digitsB.Length
                        ? digitsA.Length.CompareTo(digitsB.Length)
                        : string.CompareOrdinal(digitsA, digitsB);
                    if (order != 0)
                        return order;
                }
                else
                {
                    var order = char.ToLowerInvariant(a[i]).CompareTo(char.ToLowerInvariant(b[j]));
                    if (order != 0)
                        return order;
                    i++;
                    j++;
                }
            }

            return (a.Length - i).CompareTo(b.Length - j);
        }

        private static bool IsDigit(char c)
        {
            return c >= '0' && c <= '9';
        }

        private static string BytesText(byte[] bytes)
        {
            var length = Array.IndexOf(bytes, (byte) 0);
            if (length < 0)
                length = bytes.Length;

            for (var i = 0; i < length; i++)
            {
                if (bytes[i] < 32 || bytes[i] > 126)
                    return BitConverter.ToString(bytes);
            }

            return Encoding.ASCII.GetString(bytes, 0, length).Trim();
        }

        private void Filter()
        {
            var searchText = _searchBox.Text.Trim();
            _filteredItems = string.IsNullOrEmpty(searchText)
                ? _allItems
                : _allItems.Where(x =>
                    Translations.Has(x.DisplayName, searchText) ||
                    x.Name.IndexOf(searchText, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    Translations.Has(x.Group, searchText)).ToList();

            // other rows in the columns: their widths start again
            _nameWidths.Clear();
            _valueWidths.Clear();
            Arrange();
        }

        private int RowsPerColumn
        {
            get { return Math.Max(1, (_contentPanel.ClientSize.Height - Pad * 2) / RowHeight); }
        }

        /// <summary>
        /// Puts each row in its place: down a column and on to the next, a group's heading over its first row and never
        /// last in a column; then the columns side by side, each as wide as its names and values need.
        /// </summary>
        private void Arrange()
        {
            if (_contentPanel == null || _filteredItems == null)
                return;

            var rows = RowsPerColumn;
            if (rows != _rowsPerColumn)
            {
                _rowsPerColumn = rows;
                _nameWidths.Clear();
                _valueWidths.Clear();
            }

            var column = 0;
            var row = 0;
            string group = null;
            foreach (var item in _filteredItems)
            {
                item.HeaderRow = -1;
                if (item.Group != group)
                {
                    group = item.Group;
                    if (row > 0 && row >= rows - 1)
                    {
                        column++;
                        row = 0;
                    }

                    item.HeaderColumn = column;
                    item.HeaderRow = row;
                    row++;
                    if (row >= rows)
                    {
                        column++;
                        row = 0;
                    }
                }

                item.Column = column;
                item.Row = row;
                row++;
                if (row >= rows)
                {
                    column++;
                    row = 0;
                }
            }

            var columns = _filteredItems.Count == 0 ? 0 : _filteredItems[_filteredItems.Count - 1].Column + 1;
            while (_nameWidths.Count < columns)
                _nameWidths.Add(NameWidth);
            while (_valueWidths.Count < columns)
                _valueWidths.Add(ValueWidth);

            if (columns > 0 && _contentPanel.IsHandleCreated)
            {
                EnsureFonts();
                using (var g = _contentPanel.CreateGraphics())
                {
                    foreach (var item in _filteredItems)
                    {
                        if (item.NameWidth == 0)
                            item.NameWidth = Measure(g, Translations.Of(item.DisplayName));
                        if (item.MeasuredValue != item.Value)
                        {
                            item.MeasuredValue = item.Value;
                            item.ValueWidth = Measure(g, item.Value);
                        }

                        _nameWidths[item.Column] = Math.Max(_nameWidths[item.Column], item.NameWidth);
                        _valueWidths[item.Column] = Math.Max(_valueWidths[item.Column], item.ValueWidth);
                    }
                }
            }

            _columnX.Clear();
            var x = Pad;
            for (var c = 0; c < columns; c++)
            {
                _columnX.Add(x);
                x += ColumnWidth(c);
            }

            foreach (var item in _filteredItems)
                item.Bounds = new Rectangle(_columnX[item.Column], Pad + item.Row * RowHeight,
                    ColumnWidth(item.Column) - ColumnGap, RowHeight);

            var size = columns == 0 ? Size.Empty : new Size(x + Pad, 0);
            if (_contentPanel.AutoScrollMinSize != size)
                _contentPanel.AutoScrollMinSize = size;

            _contentPanel.Invalidate();
        }

        private int BoxWidth
        {
            get { return Checkable ? BoxSize + BoxMargin : 0; }
        }

        private int ColumnWidth(int column)
        {
            return BoxWidth + _nameWidths[column] + _valueWidths[column] + ColumnGap;
        }

        private int Measure(Graphics g, string text)
        {
            return string.IsNullOrEmpty(text) ? 0 : (int) Math.Ceiling(g.MeasureString(text, _normalFont).Width);
        }

        private void EnsureFonts()
        {
            if (_fontFrom == Font && _normalFont != null)
                return;

            _normalFont?.Dispose();
            _headerFont?.Dispose();
            _fontFrom = Font;
            _normalFont = new Font(Font.FontFamily, Font.Size, FontStyle.Regular);
            _headerFont = new Font(Font.FontFamily, Font.Size + 1, FontStyle.Bold);
            foreach (var item in _allItems)
            {
                item.NameWidth = 0;
                item.MeasuredValue = null;
            }
        }

        protected override void OnFontChanged(EventArgs e)
        {
            base.OnFontChanged(e);
            _nameWidths.Clear();
            _valueWidths.Clear();
            Arrange();
        }

        private void ContentPanel_Paint(object sender, PaintEventArgs e)
        {
            if (_filteredItems.Count == 0 || _columnX.Count == 0)
                return;

            EnsureFonts();
            var g = e.Graphics;
            g.TranslateTransform(_contentPanel.AutoScrollPosition.X, _contentPanel.AutoScrollPosition.Y);
            g.Clear(_contentPanel.BackColor);

            using (var headerBrush = new SolidBrush(ThemeManager.BannerColor2))
            using (var nameBrush = new SolidBrush(_contentPanel.ForeColor))
            using (var valueBrush = new SolidBrush(Color.Gray))
            using (var checkPen = new Pen(_contentPanel.ForeColor, 1))
            using (var checkFillBrush = new SolidBrush(Color.Green))
            using (var hoverBrush = new SolidBrush(Color.FromArgb(40, 128, 128, 128)))
            {
                foreach (var item in _filteredItems)
                {
                    if (item.HeaderRow >= 0)
                        g.DrawString(Translations.Of(item.Group), _headerFont, headerBrush, _columnX[item.HeaderColumn],
                            Pad + item.HeaderRow * RowHeight);

                    var x = item.Bounds.X;
                    var y = item.Bounds.Y;
                    if (item == _hoveredItem)
                        g.FillRectangle(hoverBrush, item.Bounds);

                    if (Checkable)
                    {
                        var checkRect = new Rectangle(x, y + (RowHeight - BoxSize) / 2, BoxSize, BoxSize);
                        g.DrawRectangle(checkPen, checkRect);
                        if (item.IsChecked)
                            g.FillRectangle(checkFillBrush, checkRect.X + 2, checkRect.Y + 2, checkRect.Width - 4,
                                checkRect.Height - 4);
                    }

                    var textX = x + BoxWidth;
                    g.DrawString(Translations.Of(item.DisplayName), _normalFont, nameBrush, textX, y);
                    g.DrawString(item.Value, _normalFont, valueBrush, textX + _nameWidths[item.Column], y);
                }
            }
        }

        private void ContentPanel_MouseClick(object sender, MouseEventArgs e)
        {
            var item = GetItemAtPoint(e.Location);
            if (item == null)
                return;

            item.IsChecked = !item.IsChecked;

            // told as a box of its own, as the handlers were written for one
            var fakeCheckbox = new CheckBox
            {
                Name = item.Name,
                Text = item.DisplayName,
                Checked = item.IsChecked,
                Tag = "custom"
            };

            if (e.Button == MouseButtons.Right && _mouseDownHandler != null)
                _mouseDownHandler(fakeCheckbox, e);

            _checkChangedHandler?.Invoke(fakeCheckbox, EventArgs.Empty);
            fakeCheckbox.Dispose();

            _contentPanel.Invalidate();
        }

        private void ContentPanel_MouseMove(object sender, MouseEventArgs e)
        {
            var item = GetItemAtPoint(e.Location);
            if (item == _hoveredItem)
                return;

            _hoveredItem = item;
            _contentPanel.Cursor = item != null ? Cursors.Hand : Cursors.Default;
            _contentPanel.Invalidate();
        }

        private void ContentPanel_MouseLeave(object sender, EventArgs e)
        {
            if (_hoveredItem == null)
                return;

            _hoveredItem = null;
            _contentPanel.Invalidate();
        }

        private StatusItem GetItemAtPoint(Point pt)
        {
            pt.X -= _contentPanel.AutoScrollPosition.X;
            pt.Y -= _contentPanel.AutoScrollPosition.Y;

            foreach (var item in _filteredItems)
            {
                if (item.Bounds.Contains(pt))
                    return item;
            }

            return null;
        }

        private void UpdateTimer_Tick(object sender, EventArgs e)
        {
            if (!Visible)
                return;

            var cs = MainV2.comPort.MAV.cs;
            var changed = false;
            foreach (var item in _filteredItems)
            {
                string value;
                try
                {
                    value = Format(item.Property.GetValue(cs, null));
                }
                catch
                {
                    // read while the link changes it
                    continue;
                }

                if (item.Value != value)
                {
                    item.Value = value;
                    changed = true;
                }
            }

            if (changed || RowsPerColumn != _rowsPerColumn)
                Arrange();
        }

        private void SearchBox_TextChanged(object sender, EventArgs e)
        {
            _hoveredItem = null;
            Filter();
        }

        public void ApplyTheme()
        {
            BackColor = ThemeManager.BGColor;
            _searchBox.ApplyTheme();

            _contentPanel.BackColor = ThemeManager.BGColor;
            _contentPanel.ForeColor = ThemeManager.TextColor;
            _contentPanel.Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _updateTimer.Stop();
                _updateTimer.Dispose();
                _normalFont?.Dispose();
                _headerFont?.Dispose();
            }

            base.Dispose(disposing);
        }

        private class StatusItem
        {
            public PropertyInfo Property;
            public string Name;
            public string DisplayName;
            public string Group;
            public string Value;
            public bool IsChecked;

            // where it goes: its column and row, and its group's heading's where it is the group's first
            public int Column;
            public int Row;
            public int HeaderColumn;
            public int HeaderRow;
            public Rectangle Bounds;

            // the widths of its name and its value as last measured
            public int NameWidth;
            public string MeasuredValue;
            public int ValueWidth;
        }

        /// <summary>A Panel drawn double-buffered, so it doesn't flicker.</summary>
        private class DoubleBufferedPanel : Panel
        {
            public DoubleBufferedPanel()
            {
                DoubleBuffered = true;
                SetStyle(ControlStyles.AllPaintingInWmPaint |
                         ControlStyles.UserPaint |
                         ControlStyles.OptimizedDoubleBuffer, true);
                UpdateStyles();
            }
        }
    }
}
