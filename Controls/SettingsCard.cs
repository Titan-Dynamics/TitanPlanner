using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    /// <summary>A row of a <see cref="SettingsCard"/>: what a setting is, and its cells at the right.</summary>
    public sealed class SettingsRow
    {
        internal SettingsCard Card;
        internal int Top, Height, NameWidth, TextHeight;

        private readonly Func<string> _name;
        private string _hint;

        internal SettingsRow(Func<string> name, Cell[] cells)
        {
            _name = name;
            Cells = cells;
        }

        public string Name => _name();

        public Cell[] Cells { get; }

        /// <summary>A line or more under its name, in small type: what it does, where its name doesn't say it.</summary>
        public string Hint
        {
            get { return _hint; }
            set
            {
                if (_hint == value)
                    return;
                _hint = value;
                Card?.LayOut();
            }
        }

        /// <summary>Whether it is there, besides its cells: one with cells goes when they are all gone.</summary>
        public Func<bool> VisibleWhen { get; set; }

        /// <summary>Set in under the row before it, as it goes with it.</summary>
        public bool Indented { get; set; }

        internal bool Visible => (VisibleWhen == null || VisibleWhen()) && (Cells.Length == 0 || Cells.Any(a => a.Visible));

        /// <summary>Sets <see cref="Hint"/>, for a row as it is added.</summary>
        public SettingsRow WithHint(string hint)
        {
            Hint = hint;
            return this;
        }
    }

    /// <summary>
    /// A card of settings on a <see cref="CardPage"/>: a title, and a row for each setting, its name at the left and its
    /// <see cref="Cell"/>s at the right. Rows come and go with their cells. <see cref="CellSurface"/> has how they are used.
    /// </summary>
    public sealed class SettingsCard : CellSurface, ICardRow
    {
        private const int Pad = 16, CellGap = 8, RowPad = 5, Indent = 22;

        private readonly List<SettingsRow> _rows = new List<SettingsRow>();
        private string _title, _about;

        /// <param name="title">What the settings are about, or null for a card without a title.</param>
        /// <param name="about">A line or more under the title, or null.</param>
        public SettingsCard(string title = null, string about = null)
        {
            _title = title;
            _about = about;
        }

        public string Title
        {
            get { return _title; }
            set
            {
                _title = value;
                LayOut();
            }
        }

        public string About
        {
            get { return _about; }
            set
            {
                if (_about == value)
                    return;
                _about = value;
                LayOut();
            }
        }

        public SettingsRow Add(string name, params Cell[] cells)
        {
            return Add(() => name, cells);
        }

        /// <summary>A row named by a label the page has, which keeps its text (and translations); the label is taken off the page.</summary>
        public SettingsRow Add(Control label, params Cell[] cells)
        {
            label.Parent = null;
            label.TextChanged += (s, e) => LayOut();
            return Add(() => label.Text.Trim().TrimEnd(':'), cells);
        }

        private SettingsRow Add(Func<string> name, Cell[] cells)
        {
            var row = new SettingsRow(name, cells) {Card = this};
            foreach (var cell in cells)
                cell.Surface = this;
            _rows.Add(row);
            return row;
        }

        protected override IEnumerable<Cell> AllCells => _rows.SelectMany(a => a.Cells);

        protected override bool Boxed => true;

        // what is in it is drawn on the card
        public override Color BackColor
        {
            get { return Look.Surface; }
            set { }
        }

        protected override Color BackOf(Place place) => Look.Surface;

        private int HeadHeight(int width)
        {
            int high = 0;
            if (!string.IsNullOrEmpty(_title))
                high += Look.Title.Height + 3;
            if (!string.IsNullOrEmpty(_about))
                high += CardText.Measure(_about, Look.Text, width - Pad * 2) + 3;
            return high == 0 ? RowPad : Pad + high + 4;
        }

        private static int WidthOf(Cell cell)
        {
            return cell.Width > 0 ? cell.Width : cell.Wanted;
        }

        // the rows' tops and heights, and their cells from the right edge
        private IEnumerable<Place> Arrange(int width)
        {
            var places = new List<Place>();
            int y = HeadHeight(width);
            for (int i = 0; i < _rows.Count; i++)
            {
                var row = _rows[i];
                row.Top = y;
                row.Height = 0;
                if (!row.Visible)
                    continue;

                int right = width - Pad, left = Pad + (row.Indented ? Indent : 0);
                var shown = row.Cells.Where(a => a.Visible).Reverse().ToList();
                // no wider than leaves half the row to its name
                int wide = shown.Sum(a => WidthOf(a) + CellGap), most = Math.Max(120, (width - Pad * 2) * 2 / 3);
                double fit = wide > most ? most / (double) wide : 1;
                foreach (var cell in shown)
                {
                    int cellWide = Math.Max(22, (int) (WidthOf(cell) * fit));
                    places.Add(new Place {Cell = cell, At = new Rectangle(right - cellWide, 0, cellWide, Look.FieldHeight), Row = i});
                    right -= cellWide + CellGap;
                }

                row.NameWidth = Math.Max(40, right - CellGap - left);
                int text = string.IsNullOrEmpty(row.Name) ? 0 : CardText.Measure(row.Name, Look.Text, row.NameWidth);
                if (!string.IsNullOrEmpty(row.Hint))
                    text += CardText.Measure(row.Hint, Look.Small, row.NameWidth) + 2;
                row.TextHeight = text;
                row.Height = Math.Max(shown.Count > 0 ? Look.FieldHeight : 0, text) + RowPad * 2;
                for (int j = places.Count - shown.Count; j < places.Count; j++)
                {
                    var place = places[j];
                    place.At.Y = y + (row.Height - Look.FieldHeight) / 2;
                    places[j] = place;
                }

                y += row.Height;
            }

            _height = y + Pad / 2;
            // in the order they are read
            return places.OrderBy(a => a.Row).ThenBy(a => a.At.X);
        }

        private int _height;

        protected override IEnumerable<Place> PlacesFor(int width) => Arrange(width);

        public int HeightFor(int width)
        {
            Arrange(width).Count();
            return _rows.Any(a => a.Visible) || !string.IsNullOrEmpty(_title) ? _height : 0;
        }

        protected override int Shape()
        {
            return _rows.Aggregate(base.Shape(), (a, b) => a * 31 + (b.Visible ? 1 : 0));
        }

        protected override int RowAt(int y)
        {
            return _rows.FindIndex(a => a.Height > 0 && y >= a.Top && y < a.Top + a.Height);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var back = Look.Surface;
            g.Clear(Parent?.BackColor ?? Look.Page);
            Look.DrawCard(g, ClientRectangle);

            int y = Pad, wide = Width - Pad * 2;
            if (!string.IsNullOrEmpty(_title))
            {
                TextRenderer.DrawText(g, _title, Look.Title, new Rectangle(Pad, y, wide, Look.Title.Height), Look.Ink, CardText.Wrapped);
                y += Look.Title.Height + 3;
            }

            if (!string.IsNullOrEmpty(_about))
                TextRenderer.DrawText(g, _about, Look.Text, new Rectangle(Pad, y, wide, CardText.Measure(_about, Look.Text, wide)), Look.Dim(back),
                    CardText.Wrapped);

            bool first = true;
            foreach (var row in _rows.Where(a => a.Height > 0))
            {
                int left = Pad + (row.Indented ? Indent : 0);
                if (!first && !row.Indented)
                {
                    using (var line = new Pen(Look.Line(back)))
                        g.DrawLine(line, Pad, row.Top, Width - Pad, row.Top);
                }

                first = false;
                bool off = row.Cells.Length > 0 && row.Cells.Where(a => a.Visible).All(a => !a.Enabled);
                int top = row.Top + (row.Height - row.TextHeight) / 2;
                var name = row.Name;
                int high = string.IsNullOrEmpty(name) ? 0 : CardText.Measure(name, Look.Text, row.NameWidth);
                TextRenderer.DrawText(g, name, Look.Text, new Rectangle(left, top, row.NameWidth, high), off ? Look.Off(back) : Look.Ink, CardText.Wrapped);
                if (!string.IsNullOrEmpty(row.Hint))
                    TextRenderer.DrawText(g, row.Hint, Look.Small, new Rectangle(left, top + high + 2, row.NameWidth, row.TextHeight - high),
                        Look.Blend(back, Look.Ink, off ? 0.35 : 0.6), CardText.Wrapped);
            }

            PaintCells(g, e.ClipRectangle);
        }

        // a press on the name of a row that is only a tick ticks it
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            int index = RowAt(e.Y);
            if (e.Button != MouseButtons.Left || index < 0 || e.X > Pad + _rows[index].NameWidth)
                return;
            var cells = _rows[index].Cells.Where(a => a.Visible).ToList();
            if (cells.Count == 1 && cells[0] is TickCell tick && tick.CanUse)
                tick.Activate(Rectangle.Empty);
        }

        protected override (string Text, Rectangle At) TipAt(Point at)
        {
            int index = RowAt(at.Y);
            if (index < 0)
                return (null, Rectangle.Empty);
            // the name has its setting's
            var row = _rows[index];
            return (row.Cells.FirstOrDefault(a => a.Visible)?.Tip, new Rectangle(Pad, row.Top, row.NameWidth, row.Height));
        }
    }
}
