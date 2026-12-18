using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using MissionPlanner.Controls.Logs;

namespace MissionPlanner.Controls
{
    /// <summary>A row of a <see cref="SettingsCard"/>: what a setting is, and its cells at the right.</summary>
    public sealed class SettingsRow
    {
        internal SettingsCard Card;
        internal int Top, Height, NameWidth, TextHeight, Number;

        private readonly Func<string> _name;
        private string _hint;
        private StatusTone _tone;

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

        /// <summary>What its hint is: one that warns, or says that something failed or went well, is in the color for that.</summary>
        public StatusTone Tone
        {
            get { return _tone; }
            set
            {
                if (_tone == value)
                    return;
                _tone = value;
                Card?.Invalidate();
            }
        }

        /// <summary>One of the steps to take on the card: numbered, with what to do in its hint (<see cref="SettingsCard.AddStep"/>).</summary>
        public bool Step { get; internal set; }

        /// <summary>Whether it is there, besides its cells: one with cells goes when they are all gone.</summary>
        public Func<bool> VisibleWhen { get; set; }

        /// <summary>Set in under the row before it, as it goes with it.</summary>
        public bool Indented { get; set; }

        /// <summary>Its name is in the titles' font, for a row that is all of its card.</summary>
        public bool Titled { get; set; }

        /// <summary>For a row across: a line over it, as a row with a name has, for readings with their names side by side.</summary>
        public bool Ruled { get; set; }

        // without a name, its cells from side to side
        internal bool IsAcross;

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
        private const int CellGap = 8, StepPad = 10, Indent = 22, StepRoom = Look.StepSize + 14, PictureHeight = 64;

        private readonly List<SettingsRow> _rows = new List<SettingsRow>();
        private string _title, _about;

        /// <param name="title">What the settings are about, or null for a card without a title.</param>
        /// <param name="about">A line or more under the title, or null.</param>
        public SettingsCard(string title = null, string about = null)
        {
            _title = title;
            _about = about;
        }

        /// <summary>For a pane beside others, not a page: its title as a table's headings, and less space around all of it.</summary>
        public bool Tight { get; set; }

        /// <summary>Its fields' and buttons' height: more for ones to be hit in a hurry.</summary>
        public int CellHeight { get; set; } = Look.FieldHeight;

        private int Pad => Tight ? 10 : 16;

        private int RowPad => Tight ? 3 : 5;

        private Font TitleFont => Tight ? Look.Strong : Look.Title;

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

        /// <summary>A picture of what it is about, at the right of its title; null for none.</summary>
        public Image Picture { get; set; }

        private Size PictureSize => Picture == null ? Size.Empty : new Size(Picture.Width * PictureHeight / Picture.Height, PictureHeight);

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

        /// <summary>A step to take: what it is, and what to do. The steps that show are numbered from the top; rows Indented under one are its.</summary>
        public SettingsRow AddStep(string name, string what, params Cell[] cells)
        {
            var row = Add(() => name, cells);
            row.Step = true;
            return row.WithHint(what);
        }

        /// <summary>
        /// A row without a name, its cells from side to side: fields in what the buttons beside them leave, and buttons alone
        /// in all of it.
        /// </summary>
        public SettingsRow AddAcross(params Cell[] cells)
        {
            var row = Add(() => "", cells);
            row.IsAcross = true;
            return row;
        }

        /// <summary>A row whose name can change.</summary>
        public SettingsRow Add(Func<string> name, params Cell[] cells)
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

        // what the title and the line under it have, beside the picture
        private int HeadWidth(int width) => width - Pad * 2 - (Picture == null ? 0 : PictureSize.Width + Pad);

        private int HeadHeight(int width)
        {
            int high = 0;
            if (!string.IsNullOrEmpty(_title))
                high += TitleFont.Height + 3;
            if (!string.IsNullOrEmpty(_about))
                high += CardText.Measure(_about, Look.Text, HeadWidth(width)) + 3;
            high = Math.Max(high, PictureSize.Height);
            return high == 0 ? RowPad : Pad + high + (Tight ? 2 : 4);
        }

        private static int WidthOf(Cell cell)
        {
            return cell.Width > 0 ? cell.Width : cell.Wanted;
        }

        private int LeftOf(SettingsRow row)
        {
            return Pad + (row.Step ? StepRoom : !row.Indented ? 0 : _rows.Any(a => a.Step) ? StepRoom : Indent);
        }

        private static Font NameFont(SettingsRow row) => row.Titled ? Look.Title : row.Step ? Look.Strong : Look.Text;

        private static Font HintFont(SettingsRow row) => row.Step ? Look.Text : Look.Small;

        // where each starts and ends from one side to the other: fields share what the buttons leave; buttons alone share all of
        // it, and are of one width unless a text needs more
        private static IEnumerable<(int Left, int Right)> Across(List<Cell> cells, int left, int right)
        {
            double room = right - left - CellGap * (cells.Count - 1);
            var own = cells.Select(a => a is ButtonCell || a is TickCell || a.Width > 0 ? WidthOf(a) : 0).ToArray();
            bool alone = own.All(a => a > 0);
            if (alone && own.Max() - 14 <= room / cells.Count)
                own = new int[cells.Count];

            double share = (room - own.Sum()) / (alone ? cells.Count : own.Count(a => a == 0)), x = left;
            foreach (int wide in own)
            {
                double to = x + Math.Max(22, wide + (alone || wide == 0 ? share : 0));
                yield return ((int) Math.Round(x), (int) Math.Round(to));
                x = to + CellGap;
            }
        }

        // the rows' tops and heights, and their cells from the right edge
        private IEnumerable<Place> Arrange(int width)
        {
            var places = new List<Place>();
            int y = HeadHeight(width), step = 0;
            for (int i = 0; i < _rows.Count; i++)
            {
                var row = _rows[i];
                row.Top = y;
                row.Height = 0;
                if (!row.Visible)
                    continue;

                row.Number = row.Step ? ++step : 0;
                int right = width - Pad, left = LeftOf(row);
                if (row.IsAcross)
                {
                    // readings stay where they are, whether the others show or not
                    var across = row.Cells.Where(a => a.Visible || a is ReadingCell).ToList();
                    var spans = Across(across, left, right).ToList();
                    int high = across.Select((a, j) => a.HighFor(spans[j].Right - spans[j].Left))
                        .Max(a => a > Look.FieldHeight ? a : CellHeight);
                    places.AddRange(spans.Select((a, j) => new Place
                        {Cell = across[j], At = new Rectangle(a.Left, y + RowPad, a.Right - a.Left, high), Row = i}).Where(a => a.Cell.Visible));
                    row.NameWidth = row.TextHeight = 0;
                    row.Height = high + RowPad * 2;
                    y += row.Height;
                    continue;
                }

                var shown = row.Cells.Where(a => a.Visible).Reverse().ToList();
                // no wider than leaves half the row to its name
                int wide = shown.Sum(a => WidthOf(a) + CellGap), most = Math.Max(120, (width - Pad * 2) * 2 / 3);
                double fit = wide > most ? most / (double) wide : 1;
                foreach (var cell in shown)
                {
                    int cellWide = Math.Max(22, (int) (WidthOf(cell) * fit));
                    places.Add(new Place {Cell = cell, At = new Rectangle(right - cellWide, 0, cellWide, CellHeight), Row = i});
                    right -= cellWide + CellGap;
                }

                row.NameWidth = Math.Max(40, right - CellGap - left);
                int text = string.IsNullOrEmpty(row.Name) ? 0 : CardText.Measure(row.Name, NameFont(row), row.NameWidth);
                if (!string.IsNullOrEmpty(row.Hint))
                    text += CardText.Measure(row.Hint, HintFont(row), row.NameWidth) + 2;
                row.TextHeight = text;
                row.Height = Math.Max(shown.Count > 0 ? CellHeight : 0, text) + (row.Step ? StepPad : RowPad) * 2;
                for (int j = places.Count - shown.Count; j < places.Count; j++)
                {
                    var place = places[j];
                    place.At.Y = y + (row.Height - CellHeight) / 2;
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

            int y = Pad, wide = HeadWidth(Width);
            if (Picture != null)
                Look.DrawPicture(g, Picture, new Rectangle(new Point(Width - Pad - PictureSize.Width, Pad), PictureSize));
            if (!string.IsNullOrEmpty(_title))
            {
                TextRenderer.DrawText(g, _title, TitleFont, new Rectangle(Pad, y, wide, TitleFont.Height),
                    Tight ? Look.Blend(back, Look.Ink, 0.72) : Look.Ink, CardText.Wrapped);
                y += TitleFont.Height + 3;
            }

            if (!string.IsNullOrEmpty(_about))
                TextRenderer.DrawText(g, _about, Look.Text, new Rectangle(Pad, y, wide, CardText.Measure(_about, Look.Text, wide)), Look.Dim(back),
                    CardText.Wrapped);

            bool first = true;
            foreach (var row in _rows.Where(a => a.Height > 0))
            {
                int left = LeftOf(row);
                if (!first && !row.Indented && (!row.IsAcross || row.Ruled))
                {
                    using (var line = new Pen(Look.Line(back)))
                        g.DrawLine(line, Pad, row.Top, Width - Pad, row.Top);
                }

                first = false;
                bool off = row.Cells.Length > 0 && row.Cells.Where(a => a.Visible).All(a => !a.Enabled);
                int top = row.Top + (row.Height - row.TextHeight) / 2;
                var name = row.Name;
                int high = string.IsNullOrEmpty(name) ? 0 : CardText.Measure(name, NameFont(row), row.NameWidth);
                if (row.Step)
                    Look.DrawStep(g, new Point(Pad, top + (NameFont(row).Height - Look.StepSize) / 2), row.Number, back, !off);
                TextRenderer.DrawText(g, name, NameFont(row), new Rectangle(left, top, row.NameWidth, high), off ? Look.Off(back) : Look.Ink, CardText.Wrapped);
                if (!string.IsNullOrEmpty(row.Hint))
                    TextRenderer.DrawText(g, row.Hint, HintFont(row), new Rectangle(left, top + high + 2, row.NameWidth, row.TextHeight - high),
                        HintColor(row, back, off), CardText.Wrapped);
            }

            PaintCells(g, e.ClipRectangle);
        }

        private static Color HintColor(SettingsRow row, Color back, bool off)
        {
            switch (row.Tone)
            {
                case StatusTone.Error:
                    return Look.Error;
                case StatusTone.Warning:
                    return Look.Warning;
                case StatusTone.Done:
                    return Look.AccentOn(back);
                default:
                    return off ? Look.Blend(back, Look.Ink, 0.35) : Look.Dim(back);
            }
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
