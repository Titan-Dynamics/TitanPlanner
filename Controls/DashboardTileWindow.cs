using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using MissionPlanner.Controls.Logs;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// A tile of the dashboard: the value it shows, its label, unit, decimals and color, its trend and bar, and the levels it
    /// warns at. The tile shows each change as it is made; Cancel, or Escape, puts it back as it was.
    /// </summary>
    public sealed class DashboardTileWindow : CardWindow
    {
        // the most a level or a bar's end can be typed as
        private const double Most = 1e7;

        private static readonly DropItem[] Alerts =
        {
            new DropItem("Never", AlertWhen.Never),
            new DropItem("When below", AlertWhen.Below),
            new DropItem("When above", AlertWhen.Above)
        };

        private readonly DashboardData _data;
        private readonly int _index;
        private readonly DashboardTile _was, _tile;
        private readonly TextCell _label;
        private readonly List<NumberCell> _numbers = new List<NumberCell>();
        private List<DropItem> _values;

        // the fields' width, and the window's, which leaves the names what they need; and the gap a card leaves between cells
        private const int FieldWidth = 200, WindowWidth = 360, RangeGap = 8;

        public DashboardTileWindow(DashboardData data, int index)
        {
            _data = data;
            _index = index;
            _was = data.Tiles[index].Copy();
            _tile = _was.Copy();
            Text = "Dashboard Tile";

            var card = new SettingsCard();
            var value = Cell.Choice(() => _values ?? (_values = ValueItems()), () => _tile.Value, a => Pick((string) a));
            value.SearchesSections = true;
            card.Add("Value", value);

            _label = new TextCell(() => _tile.Label, a => Change(() => _tile.Label = (a ?? "").Trim())) {Placeholder = Value?.Label ?? ""};
            card.Add("Label", _label);

            var units = Cell.Choice(() => UnitItems(Value), () => _tile.Unit, a => Change(() => _tile.Unit = (string) a));
            units.VisibleWhen = () => Value?.HasUnits == true;
            card.Add("Units", units);

            var decimals = Cell.Choice(DecimalItems, () => _tile.Decimals, a => Change(() => _tile.Decimals = (int) a));
            decimals.VisibleWhen = () => Value?.IsMeasure == true && Unit?.IsClock != true;
            card.Add("Decimals", decimals);

            var color = new ColorCell(() => _tile.Color, a => Change(() => _tile.Color = a));
            card.Add("Color", color);

            var trend = Cell.Tick(() => _tile.Trend, a => Change(() => _tile.Trend = a));
            trend.VisibleWhen = () => Value?.IsMeasure == true;
            card.Add("Trend", trend);

            var bar = Cell.Tick(() => _tile.Bar, a => Change(() => _tile.Bar = a));
            bar.VisibleWhen = () => Value?.IsMeasure == true;
            card.Add("Bar", bar);
            Func<bool> hasBar = () => _tile.Bar && Value?.IsMeasure == true;
            // from and to side by side, together as wide as a field
            var barFrom = Number(() => _tile.BarFrom, a => _tile.BarFrom = a, hasBar);
            var barTo = Number(() => _tile.BarTo, a => _tile.BarTo = a, hasBar);
            barFrom.Width = barTo.Width = (FieldWidth - RangeGap) / 2;
            card.Add("Range", barFrom, barTo).Indented = true;

            var alert = Cell.Choice(() => Alerts, () => _tile.Alert, a => Change(() =>
            {
                // its levels start empty, as one can be left so
                if (_tile.Alert == AlertWhen.Never && _tile.Caution == 0 && _tile.Warning == 0)
                    _tile.Caution = _tile.Warning = double.NaN;
                _tile.Alert = (AlertWhen) a;
            }));
            alert.VisibleWhen = () => Value?.IsMeasure == true;
            card.Add("Alert", alert);
            Func<bool> alerts = () => _tile.Alert != AlertWhen.Never && Value?.IsMeasure == true;
            card.Add("Caution at", Number(() => _tile.Caution, a => _tile.Caution = a, alerts)).Indented = true;
            card.Add("Warning at", Number(() => _tile.Warning, a => _tile.Warning = a, alerts)).Indented = true;
            ShowUnits();

            // the fields narrower than their kind's, for a slim window
            foreach (var cell in new Cell[] {value, _label, units, decimals, color, alert})
                cell.Width = FieldWidth;

            Page.Add(card, 0);
            SetUp(WindowWidth, Cell.Button("Remove", Remove, ButtonTone.Danger), Cell.Button("Cancel", () => DialogResult = DialogResult.Cancel),
                Cell.Button("Done", Done, ButtonTone.Main));
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
        }

        private DashboardValue Value => DashboardValues.Of(_tile.Value);

        private DashboardUnit Unit => Value?.UnitFor(_tile.Unit, PlannerUnits.Current);

        // the unit levels and a bar's ends are typed in: the tile's, or minutes for a clock
        private DashboardUnit TypedUnit
        {
            get
            {
                var unit = Unit;
                return unit != null && unit.IsClock ? DashboardUnits.Find(Quantity.Time, "min", PlannerUnits.Current) : unit;
            }
        }

        // a number in the value's base unit, typed in the unit it is shown in
        private NumberCell Number(Func<double> get, Action<double> set, Func<bool> shows)
        {
            var number = new NumberCell(() => TypedUnit?.FromBase(get()) ?? get(), a => Change(() => set(TypedUnit?.ToBase(a) ?? a)),
                () => -Most, () => Most, 1, 3) {Trimmed = true, VisibleWhen = shows};
            _numbers.Add(number);
            return number;
        }

        private void ShowUnits()
        {
            var symbol = TypedUnit?.Symbol ?? Value?.Symbol ?? "";
            foreach (var number in _numbers)
                number.Units = symbol;
        }

        #region Choices

        /// <summary>Every value a tile can show, in sections by what they are about, with the unit each is in.</summary>
        public static List<DropItem> ValueItems()
        {
            var planner = PlannerUnits.Current;
            var items = new List<DropItem>();
            string group = null;
            foreach (var value in DashboardValues.All())
            {
                if (value.Group != group)
                {
                    group = value.Group;
                    items.Add(new DropItem(group) {Heading = true});
                }

                var symbol = value.SymbolIn(value.UnitFor("", planner));
                items.Add(new DropItem(value.Label, value.Name) {Detail = symbol.Length > 0 ? symbol : null});
            }

            return items;
        }

        /// <summary>The units a value can be shown in, starting with the default.</summary>
        public static IEnumerable<DropItem> UnitItems(DashboardValue value)
        {
            if (value == null || !value.HasUnits)
                return new DropItem[0];

            var planner = PlannerUnits.Current;
            var items = new List<DropItem> {new DropItem("Default (" + value.UnitFor("", planner).Name + ")", "")};
            items.AddRange(DashboardUnits.Of(value.Quantity).Select((a, i) => new DropItem(a.Name, a.Key) {Apart = i == 0}));
            return items;
        }

        private IEnumerable<DropItem> DecimalItems()
        {
            var value = Value;
            var items = new List<DropItem> {new DropItem("Default (" + (value?.DecimalsIn(Unit) ?? 2) + ")", -1)};
            items.AddRange(Enumerable.Range(0, 6).Select(a => new DropItem(a.ToString(), a) {Apart = a == 0}));
            return items;
        }

        // a color: a swatch and its name, picked in Windows' color picker, which has the dashboard's colors before as its own
        private sealed class ColorCell : Cell
        {
            private readonly Func<string> _get;
            private readonly Action<string> _set;

            public ColorCell(Func<string> get, Action<string> set)
            {
                _get = get;
                _set = set;
            }

            protected internal override string Shows => _get();

            protected internal override int Wanted => 220;

            protected internal override bool Fills => true;

            protected internal override void Paint(Graphics g, Rectangle r, CellLook look)
            {
                var back = PaintField(g, r, look);
                var color = DashboardTiles.ColorOf(_get());
                var ink = InkOn(back);
                var swatch = new RectangleF(r.X + Look.CellPad, r.Y + (r.Height - 14) / 2f, 28, 14);
                var smoothing = g.SmoothingMode;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var patch = LogStyle.Rounded(swatch, 3))
                {
                    if (color != null)
                    {
                        using (var brush = new SolidBrush(color.Value))
                            g.FillPath(brush, patch);
                    }

                    using (var edge = new Pen(Look.Blend(back, ink, color == null ? 0.5 : 0.25)))
                        g.DrawPath(edge, patch);
                }

                g.SmoothingMode = smoothing;
                int x = (int) swatch.Right + 8;
                TextRenderer.DrawText(g, NameOf(_get()), Look.Text, new Rectangle(x, r.Y, Math.Max(0, r.Right - Look.CellPad - x), r.Height), ink,
                    Look.OneLine);
            }

            protected internal override void Activate(Rectangle r)
            {
                var surface = Surface;
                var colors = DashboardTiles.Colors.Select(a => DashboardTiles.ColorOf(a) ?? Color.White).Select(a => a.R | a.G << 8 | a.B << 16);
                using (var picker = new ColorDialog
                       {
                           FullOpen = true, AnyColor = true, Color = DashboardTiles.ColorOf(_get()) ?? Color.White, CustomColors = colors.ToArray()
                       })
                {
                    if (picker.ShowDialog(surface?.FindForm()) == DialogResult.OK)
                        _set(ColorTranslator.ToHtml(Color.FromArgb(255, picker.Color)));
                }

                surface?.Redraw(this);
            }

            // its name in words, as Light Steel Blue, or its #rrggbb; None for none
            private static string NameOf(string html)
            {
                if (DashboardTiles.ColorOf(html) == null)
                    return "None";
                var text = html.Trim();
                return text.StartsWith("#") ? text.ToUpperInvariant() : Regex.Replace(text, "(?<=[a-z])(?=[A-Z])", " ");
            }
        }

        #endregion

        #region Changes

        // another value starts as that value is shown
        private void Pick(string name)
        {
            if (name == _tile.Value)
                return;
            Change(() =>
            {
                _tile.Value = name;
                _tile.Label = "";
                _tile.Unit = "";
                _tile.Decimals = -1;
                _tile.Bar = false;
                _tile.BarFrom = 0;
                _tile.BarTo = 100;
                _tile.Alert = AlertWhen.Never;
                _tile.Caution = _tile.Warning = double.NaN;
            });
            _label.Placeholder = Value?.Label ?? "";
        }

        private void Change(Action change)
        {
            change();
            ShowUnits();
            _data.Replace(_index, _tile.Copy());
        }

        private void Done()
        {
            _data.Replace(_index, _tile.Copy());
            _data.Save();
            DialogResult = DialogResult.OK;
        }

        private void Remove()
        {
            _data.Remove(_index);
            _data.Save();
            DialogResult = DialogResult.OK;
        }

        protected override bool ProcessDialogKey(Keys keyData)
        {
            if (keyData != Keys.Enter)
                return base.ProcessDialogKey(keyData);

            // what is being typed is taken first
            (ActiveControl?.Parent as CellSurface)?.Focus();
            Done();
            return true;
        }

        // closed any other way, it is as it was
        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (DialogResult != DialogResult.OK)
                _data.Replace(_index, _was);
            base.OnFormClosed(e);
        }

        #endregion
    }
}
