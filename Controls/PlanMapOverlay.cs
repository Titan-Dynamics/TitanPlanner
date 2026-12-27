using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// What the PLAN screen draws over its map, in the DATA map's style (<see cref="DataMapOverlay"/>): in the top-left
    /// corner the app's own buttons for files (<see cref="Files"/>), undo and redo (<see cref="Edits"/>) and round buttons under them
    /// (<see cref="Rounds"/>), in the bottom-left corner how far and how long the mission is (<see cref="Mission"/>), the
    /// zoom down the right edge (<see cref="MapZoom"/>), and beside it the app's buttons for the vehicle (<see cref="Plan"/>) at the
    /// top, home and the map (<see cref="Map"/>, which folds to its first row) at the bottom and, over that while the
    /// pointer is on the map, where it is (<see cref="Pointer"/>). The screen gives the texts and what the tools do; this
    /// only places and draws them and takes their clicks.
    /// </summary>
    public sealed class PlanMapOverlay : IMapPanel, IMapPanelCursor, IDisposable
    {
        /// <summary>How the things on the cards look.</summary>
        public enum Look
        {
            /// <summary>A button, filled in the accent while <see cref="Tool.On"/>.</summary>
            Button,

            /// <summary>One of the app's own buttons (<see cref="Tool.Button"/>), drawn as it draws itself.</summary>
            AppButton,

            /// <summary>The button that folds the card: a chevron.</summary>
            Fold,

            /// <summary>What is chosen, with an arrow for the list it opens.</summary>
            Choice,

            /// <summary>An icon alone.</summary>
            Icon,

            /// <summary>A name in the accent over a value, and a note after the name.</summary>
            Value
        }

        /// <summary>Something on a card, or a round button.</summary>
        public sealed class Tool
        {
            public Look Look;
            public Func<string> Text;

            /// <summary>The name over a value.</summary>
            public Func<string> Name;

            /// <summary>Faded at the right.</summary>
            public Func<string> Note;

            public Func<bool> On;

            /// <summary>The button an <see cref="Look.AppButton"/> stands for, which has its text, colors and state.</summary>
            public MyButton Button;

            /// <summary>The icon of a round button or an <see cref="Look.Icon"/>, drawn about a point in a color.</summary>
            public Action<Graphics, float, float, Color> Icon;

            /// <summary>Whether it takes a click, or null for always; an <see cref="Look.Icon"/> that doesn't is faded.</summary>
            public Func<bool> Enabled;

            /// <summary>The least it takes in a bar, for one whose text changes.</summary>
            public int LeastWidth;

            /// <summary>How far along what the button started is, 0 to 1; filled in the accent that far.</summary>
            public Func<float> Progress;

            /// <summary>A click, with where the tool is on the map, for what opens beside it.</summary>
            public Action<Rectangle> Click;

            public Action RightClick;

            public Func<string> ToolTip;

            internal Rectangle Bounds;

            internal bool IsEnabled => Enabled?.Invoke() != false;

            internal string Label => Look == Look.AppButton ? Button.Text : Text?.Invoke() ?? "";
        }

        /// <summary>Rows of tools on a panel of their own.</summary>
        public sealed class Card
        {
            internal readonly List<Row> Rows = new List<Row>();
            internal Rectangle Bounds;

            internal IEnumerable<Tool> Tools => Rows.SelectMany(a => a.Tools);

            /// <summary>Adds a row, its tools side by side in the widths their texts need.</summary>
            public void AddRow(bool divider, params Tool[] tools)
            {
                Rows.Add(new Row {Divider = divider, Tools = tools});
            }
        }

        internal sealed class Row
        {
            public Tool[] Tools;
            public bool Divider;
        }

        /// <summary>A card of readings.</summary>
        public sealed class Readings
        {
            /// <summary>
            /// A name, a value, and a note faded after it. Ones without a value are left out, and without any there is no card.
            /// </summary>
            public Func<IEnumerable<(string Name, string Value, string Note)>> Rows;

            public Func<string> ToolTip;

            internal Rectangle Bounds;

            /// <summary>Its size when it was last shown: it only grows, until what it shows changes, so it doesn't jump about
            /// as the pointer moves.</summary>
            internal Size Size;

            internal string Names;
        }

        private const int Margin = 8;
        private const int Radius = 10;

        private const int InfoRow = 19;
        private const int InfoPadding = 10;
        private const int InfoGap = 8;

        // the cards beside the zoom, one under the other: as wide as the pointer's needs in any of its systems
        private const int ColumnWidth = 244;
        private const int CardPadding = 8;
        private const int CardGap = 4;
        private const int DividerSpace = 11;
        private const int FoldWidth = 26;
        private const int IconWidth = 28;
        // the app's buttons are 75 by 23 almost everywhere
        private const int AppButtonWidth = 75;
        private const int AppButtonHeight = 23;
        private const int RoundSize = 30;

        private static readonly Color Chip = Color.FromArgb(26, 255, 255, 255);

        // what the app's buttons are on here, as the glass is over most maps, for theirs to be as the chips are
        private static readonly Color ChipBack = Color.FromArgb(46, 46, 48);
        // measured and drawn alike, without GDI+'s padding, so a column starts where it was measured
        private static readonly StringFormat Typographic =
            new StringFormat(StringFormat.GenericTypographic) {FormatFlags = StringFormatFlags.MeasureTrailingSpaces};

        private readonly myGMAP _map;
        private readonly HoverTip _tip;

        // where the pointer's position is on its card
        private Rectangle _position;

        private Tool _hover, _pressed;
        private bool _positionHover, _positionPressed, _missionHover;

        public PlanMapOverlay(myGMAP map)
        {
            _map = map;
            _tip = new HoverTip(map);
            Zoom = new MapZoom(map);
        }

        /// <summary>The zoom, drawn with the rest; the mouse comes to it on its own.</summary>
        public MapZoom Zoom { get; }

        /// <summary>The bar of buttons in the top-left corner.</summary>
        public Card Files { get; } = new Card();

        /// <summary>The bar beside it.</summary>
        public Card Edits { get; } = new Card();

        /// <summary>The round buttons down the left edge under it.</summary>
        public List<Tool> Rounds { get; } = new List<Tool>();

        /// <summary>The bar of buttons at the top right, beside the zoom.</summary>
        public Card Plan { get; } = new Card();

        /// <summary>The card at the bottom right, beside the zoom; it folds to its first row (<see cref="Open"/>).</summary>
        public Card Map { get; } = new Card();

        /// <summary>What there is to say of the plan, in the bottom-left corner.</summary>
        public Readings Mission { get; } = new Readings();

        /// <summary>What there is to say of where the pointer is, over the card at the bottom right.</summary>
        public Readings Pointer { get; } = new Readings();

        /// <summary>Which of the <see cref="Pointer"/>'s rows is its position, by its name: it takes a click.</summary>
        public Func<string> PositionName { get; set; }

        /// <summary>The pointer's position was clicked.</summary>
        public event EventHandler PositionClicked;

        public string PositionToolTip { get; set; }

        /// <summary>
        /// How far down the map is clear (the terrain profile's top), which the cards at the bottom stay above; null for
        /// all of it.
        /// </summary>
        public Func<int> ClearTo { get; set; }

        /// <summary>Where something else is open at the map's left, which the card in the corner there moves beside.</summary>
        public Func<Rectangle> Taken { get; set; }

        /// <summary>Whether the bottom-right card shows more than its first row.</summary>
        public bool Open { get; set; } = true;

        /// <summary>How much of the map's right the zoom takes, with the space beside it.</summary>
        public const int ZoomSpace = Margin + MapZoom.Width;

        /// <summary>How much of the map's right the zoom and the cards beside it take, with the space beside them.</summary>
        public const int ColumnSpace = ZoomSpace + Margin + ColumnWidth;

        /// <summary>Where the bars in the top-left corner were last drawn.</summary>
        public Rectangle FilesBounds => Edits.Bounds.IsEmpty ? Files.Bounds : Rectangle.Union(Files.Bounds, Edits.Bounds);

        /// <summary>
        /// The map between the bars at the top, the zoom and <paramref name="bottom"/>, and what the cards cover of it, as
        /// they are with the map clear down to there.
        /// </summary>
        public Rectangle ClearArea(int bottom, out List<Rectangle> covered)
        {
            int right = _map.ClientSize.Width - ZoomSpace - Margin;
            int top = Math.Max(FilesBounds.Bottom, Plan.Bounds.Bottom) + Margin;
            covered = Rounds.Select(a => a.Bounds).ToList();
            // the pointer's too while it isn't on the map, as it soon is
            covered.AddRange(PlaceReadings(bottom - Margin));
            covered.Add(new Rectangle(Map.Bounds.X, bottom - Margin - Map.Bounds.Height, Map.Bounds.Width, Map.Bounds.Height));
            covered.Add(Taken?.Invoke() ?? Rectangle.Empty);
            covered.RemoveAll(a => a.Width == 0 || a.Height == 0);
            return Rectangle.FromLTRB(Margin, top, Math.Max(Margin, right), Math.Max(top, bottom - Margin));
        }

        private IEnumerable<Card> Cards => new[] {Files, Edits, Plan, Map};

        private IEnumerable<Tool> AllTools => Cards.SelectMany(a => a.Tools).Concat(Rounds);

        public void Draw(Graphics g)
        {
            var smoothing = g.SmoothingMode;
            var text = g.TextRenderingHint;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            // grayscale: ClearType fringes on the translucent fills
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            try
            {
                var size = _map.ClientSize;
                Zoom.Bounds = new Rectangle(size.Width - ZoomSpace, Margin, MapZoom.Width, size.Height - Margin * 2);
                Zoom.Draw(g);

                int bottom = Math.Min(size.Height, ClearTo?.Invoke() ?? size.Height) - Margin;
                Layout(g, bottom);
                DrawReadings(g, bottom);

                // the imagery's attribution between the cards at the bottom
                int left = Mission.Bounds.Right;
                int right = new[] {Map.Bounds, Pointer.Bounds, Zoom.Bounds}.Where(a => a.Bottom >= bottom).Min(a => a.Left);
                MapButton.DrawAttribution(g, _map.MapProvider?.Copyright,
                    RectangleF.FromLTRB(left + Margin, Margin, right - Margin, bottom + Margin / 2));

                foreach (var card in Cards)
                    DrawCard(g, card);
                foreach (var tool in Rounds.Where(a => !a.Bounds.IsEmpty))
                {
                    var icon = MapButton.DrawDisc(g, tool.Bounds, tool == _hover, tool.On?.Invoke() == true);
                    tool.Icon(g, tool.Bounds.X + tool.Bounds.Width / 2f, tool.Bounds.Y + tool.Bounds.Height / 2f, icon);
                }
            }
            finally
            {
                g.SmoothingMode = smoothing;
                g.TextRenderingHint = text;
            }
        }

        #region Layout

        private static float Measure(Graphics g, string text, Font font)
        {
            return string.IsNullOrEmpty(text) ? 0 : g.MeasureString(Translations.Of(text), font, PointF.Empty, Typographic).Width;
        }

        private static int HeightOf(Tool tool)
        {
            switch (tool.Look)
            {
                case Look.Value:
                    return 36;
                case Look.AppButton:
                // level with them in the bar beside it
                case Look.Icon:
                    return AppButtonHeight;
                default:
                    return 26;
            }
        }

        // what is beside the app's buttons is as high as they are
        private static int HeightOf(Row row)
        {
            return row.Tools.Any(a => a.Look == Look.AppButton) ? AppButtonHeight : row.Tools.Max(a => HeightOf(a));
        }

        private static float WidthOf(Graphics g, Tool tool)
        {
            switch (tool.Look)
            {
                case Look.Fold:
                    return FoldWidth;
                case Look.Icon:
                    return IconWidth;
                case Look.AppButton:
                    return Math.Max(AppButtonWidth, Measure(g, tool.Label, tool.Button.Font) + 18);
                case Look.Choice:
                    // the chevron's room too
                    return Math.Max(tool.LeastWidth, Measure(g, tool.Label, MapButton.TextFont) + 34);
                default:
                    return Measure(g, tool.Label, MapButton.TextFont) + 14;
            }
        }

        // the cards and the round buttons, but for the info card, which is as wide as its text
        private void Layout(Graphics g, int bottom)
        {
            foreach (var tool in AllTools)
                tool.Bounds = Rectangle.Empty;
            foreach (var card in Cards)
                card.Bounds = Rectangle.Empty;

            // the bars as wide as their buttons, level, or under each other on a map too narrow for them
            int end = Zoom.Bounds.Left - Margin;
            Place(g, Files, Margin, Margin, BarWidth(g, Files), true);
            int wide = BarWidth(g, Edits), beside = Files.Bounds.Right + Margin;
            bool level = beside + wide <= end;
            Place(g, Edits, level ? beside : Margin, level ? Margin : Files.Bounds.Bottom + Margin, wide, true);

            wide = BarWidth(g, Plan);
            beside = Math.Max(Margin, end - wide);
            var bars = new[] {Files, Edits};
            int down = bars.Where(a => a.Bounds.Right + Margin > beside).Select(a => a.Bounds.Bottom).DefaultIfEmpty(0).Max();
            Place(g, Plan, beside, down + Margin, wide, true);

            int y = bars.Concat(new[] {Plan}).Where(a => a.Bounds.Left < Margin * 2 + RoundSize).Max(a => a.Bounds.Bottom) + Margin;
            foreach (var tool in Rounds)
            {
                // those there is room for
                if (y + RoundSize > bottom)
                    break;
                tool.Bounds = new Rectangle(Margin, y, RoundSize, RoundSize);
                y += RoundSize + Margin;
            }

            int left = Zoom.Bounds.Left - Margin - ColumnWidth;
            if (left < Margin)
                return;

            // folded where there isn't the height for it
            foreach (bool open in new[] {Open, false})
            {
                int top = bottom - Height(Map, open);
                if (top < Plan.Bounds.Bottom + Margin)
                    continue;
                Place(g, Map, left, top, ColumnWidth, open);
                break;
            }
        }

        private static int BarWidth(Graphics g, Card bar)
        {
            var buttons = bar.Rows.FirstOrDefault()?.Tools ?? new Tool[0];
            return (int) Math.Ceiling(buttons.Sum(a => WidthOf(g, a)) + CardGap * (buttons.Length - 1)) + CardPadding * 2;
        }

        // the rows there are to show, and the space over each
        private static IEnumerable<(Row Row, int Space, int Height)> Shown(Card card, bool open)
        {
            bool first = true;
            foreach (var row in open ? card.Rows : card.Rows.Take(1))
            {
                yield return (row, first ? 0 : row.Divider ? DividerSpace : CardGap, HeightOf(row));
                first = false;
            }
        }

        private static int Height(Card card, bool open)
        {
            return Shown(card, open).Sum(a => a.Space + a.Height) + CardPadding * 2;
        }

        private static void Place(Graphics g, Card card, int left, int top, int width, bool open)
        {
            int y = top + CardPadding;
            foreach (var (row, space, height) in Shown(card, open))
            {
                y += space;

                // the widths the texts need, stretched (or squeezed) to the row; the fold's stays
                var widths = row.Tools.Select(a => WidthOf(g, a)).ToArray();
                float folds = row.Tools.Count(a => a.Look == Look.Fold) * FoldWidth;
                float room = width - CardPadding * 2 - CardGap * (row.Tools.Length - 1) - folds;
                float scale = room / Math.Max(1, widths.Sum() - folds);
                float x = left + CardPadding;
                for (int i = 0; i < widths.Length; i++)
                {
                    bool fold = row.Tools[i].Look == Look.Fold;
                    float wide = fold ? FoldWidth : widths[i] * scale;
                    int high = fold ? Math.Min(height, FoldWidth) : height;
                    row.Tools[i].Bounds = Rectangle.FromLTRB((int) Math.Round(x), y + (height - high) / 2,
                        (int) Math.Round(x + wide), y + (height - high) / 2 + high);
                    x += wide + CardGap;
                }

                y += height;
            }

            if (y > top + CardPadding)
                card.Bounds = new Rectangle(left, top, width, y + CardPadding - top);
        }

        #endregion

        #region Drawing

        /// <summary>
        /// Where the cards of readings go for the sizes they have. The mission's is in the left corner, beside the round
        /// buttons where it reaches up to them and beside what else is open there; the pointer's is over the card at the
        /// right, as wide as that at least, or on a map too low for both, beside it.
        /// </summary>
        private Rectangle[] PlaceReadings(int bottom)
        {
            var mission = new Rectangle(new Point(Margin, bottom - Mission.Size.Height), Mission.Size);
            if (Rounds.Any(a => a.Bounds.Bottom + Margin > mission.Top))
                mission.X += RoundSize + Margin;
            var taken = Taken?.Invoke() ?? Rectangle.Empty;
            if (taken.IntersectsWith(Rectangle.Inflate(mission, Margin - 1, Margin - 1)))
                mission.X = taken.Right + Margin;

            int wide = Math.Max(ColumnWidth, Pointer.Size.Width), high = Pointer.Size.Height;
            int over = Map.Bounds.IsEmpty ? 0 : Map.Bounds.Height + Margin;
            var pointer = new Rectangle(Zoom.Bounds.Left - Margin - wide, bottom - over - high, wide, high);
            if (over > 0 && pointer.Top < Plan.Bounds.Bottom + Margin)
                pointer.Location = new Point(Map.Bounds.Left - Margin - wide, bottom - high);
            return new[] {mission, pointer};
        }

        // not those there isn't the room for
        private void DrawReadings(Graphics g, int bottom)
        {
            var before = (Mission.Bounds, Pointer.Bounds);
            _position = Rectangle.Empty;

            var mission = MeasureReadings(g, Mission);
            var pointer = MeasureReadings(g, Pointer);
            // nothing at all without any, where the pointer's is only away until it is back
            if (mission == null)
                Mission.Size = Size.Empty;

            var places = PlaceReadings(bottom);
            var others = Cards.Select(a => a.Bounds).Concat(Rounds.Select(a => a.Bounds)).ToList();
            others.Add(Taken?.Invoke() ?? Rectangle.Empty);
            Rectangle Fit(Rectangle at, object rows)
            {
                var room = Rectangle.Inflate(at, Margin - 1, Margin - 1);
                if (rows == null || at.Left < Margin || at.Top < Margin || at.Right > Zoom.Bounds.Left - Margin ||
                    others.Any(a => a.IntersectsWith(room)))
                    return Rectangle.Empty;
                others.Add(at);
                return at;
            }

            Mission.Bounds = Fit(places[0], mission);
            Pointer.Bounds = Fit(places[1], pointer);
            DrawReadings(g, Mission, mission);
            DrawReadings(g, Pointer, pointer);

            // what asked for this had only where they were drawn again
            if (before != (Mission.Bounds, Pointer.Bounds))
                ((Control) _map).Invalidate();
        }

        private List<(string Name, string Value, string Note)> MeasureReadings(Graphics g, Readings card)
        {
            var rows = card.Rows?.Invoke().Where(a => !string.IsNullOrEmpty(a.Value)).ToList();
            if (rows == null || rows.Count == 0)
                return null;

            float values = rows.Max(a => Measure(g, a.Value, MapButton.TextFont) +
                                         (string.IsNullOrEmpty(a.Note) ? 0 : InfoGap + Measure(g, a.Note, MapButton.TextFont)));
            int width = (int) Math.Ceiling(InfoPadding * 2 + WidestName(g, rows) + InfoGap + values);
            var names = string.Join("|", rows.Select(a => a.Name));
            if (names == card.Names)
                width = Math.Max(width, card.Size.Width);
            card.Names = names;
            card.Size = new Size(width, rows.Count * InfoRow + InfoPadding);
            return rows;
        }

        private static float WidestName(Graphics g, List<(string Name, string Value, string Note)> rows)
        {
            return rows.Max(a => Measure(g, a.Name, MapButton.BoldFont));
        }

        private void DrawReadings(Graphics g, Readings card, List<(string Name, string Value, string Note)> rows)
        {
            if (card.Bounds.IsEmpty)
                return;

            MapButton.DrawPanel(g, card.Bounds, Radius, MapButton.GlassCard, MapButton.Ring);
            var line = new Rectangle(card.Bounds.X + 4, card.Bounds.Y + InfoPadding / 2, card.Bounds.Width - 8, InfoRow);
            float left = card.Bounds.X + InfoPadding, names = WidestName(g, rows);
            using (var accent = new SolidBrush(MapButton.Accent))
            using (var bright = new SolidBrush(MapButton.Text))
            using (var faded = new SolidBrush(Color.FromArgb(180, MapButton.Text)))
            {
                foreach (var row in rows)
                {
                    if (card == Pointer && row.Name == PositionName?.Invoke())
                    {
                        _position = line;
                        if (_positionHover)
                            FillChip(g, _position, Color.FromArgb(60, MapButton.Accent));
                    }

                    float x = left, cy = line.Y + InfoRow / 2f;
                    DrawAt(g, row.Name, MapButton.BoldFont, accent, x, cy);
                    x += names + InfoGap;
                    DrawAt(g, row.Value, MapButton.TextFont, bright, x, cy);
                    if (!string.IsNullOrEmpty(row.Note))
                        DrawAt(g, row.Note, MapButton.TextFont, faded,
                            x + Measure(g, row.Value, MapButton.TextFont) + InfoGap, cy);
                    line.Y += InfoRow;
                }
            }
        }

        private static void DrawAt(Graphics g, string text, Font font, Brush brush, float x, float cy)
        {
            g.DrawString(Translations.Of(text), font, brush, x, cy - font.GetHeight(g) / 2f, Typographic);
        }

        private void DrawCard(Graphics g, Card card)
        {
            if (card.Bounds.IsEmpty)
                return;

            MapButton.DrawPanel(g, card.Bounds, Radius, MapButton.GlassCard, MapButton.Ring);
            foreach (var row in card.Rows.Where(a => a.Tools.Any(t => !t.Bounds.IsEmpty)))
            {
                if (row.Divider)
                {
                    float y = row.Tools.Min(a => a.Bounds.Top) - DividerSpace / 2f;
                    using (var line = new Pen(Color.FromArgb(40, 255, 255, 255), 1f))
                        g.DrawLine(line, card.Bounds.Left + CardPadding, y, card.Bounds.Right - CardPadding, y);
                }

                foreach (var tool in row.Tools)
                    DrawTool(g, tool);
            }
        }

        private void DrawTool(Graphics g, Tool tool)
        {
            var r = tool.Bounds;
            var text = tool.Label;
            bool hover = tool == _hover, on = tool.On?.Invoke() == true;
            var faded = Color.FromArgb(180, MapButton.Text);
            // where all the text along a card's left starts
            const int inset = 4;

            if (tool.Look == Look.AppButton)
            {
                // in a light theme they are light here too, for the text's color
                tool.Button.DrawAt(g, r, hover, tool == _pressed, Utilities.ThemeManager.IsDarkTheme ? ChipBack : (Color?) null);
                return;
            }

            if (tool.Look == Look.Value)
            {
                if (hover)
                    FillChip(g, r, Color.FromArgb(60, MapButton.Accent));
                float half = r.Height / 2f;
                var inside = new RectangleF(r.X + inset, r.Y + 1, r.Width - inset * 2, half);
                MapButton.DrawText(g, tool.Name(), MapButton.BoldFont, MapButton.Accent, inside, true);
                DrawRight(g, tool.Note?.Invoke(), faded, inside);
                MapButton.DrawText(g, text, MapButton.TextFont, MapButton.Text,
                    new RectangleF(inside.X, r.Y + half - 1, inside.Width, half), true);
                return;
            }

            if (tool.Look == Look.Icon)
            {
                bool live = tool.IsEnabled;
                FillChip(g, r, live && hover ? Color.FromArgb(tool == _pressed ? 150 : 80, MapButton.Accent) : Chip);
                tool.Icon(g, r.X + r.Width / 2f, r.Y + r.Height / 2f,
                    !live ? Color.FromArgb(70, MapButton.Text) : hover ? Color.White : MapButton.Text);
                return;
            }

            if (tool.Look == Look.Fold)
            {
                MapButton.DrawFoldArrow(g, r.X + r.Width / 2f, r.Y + r.Height / 2f, Open, hover);
                return;
            }

            // pressed is as under the pointer, only stronger
            FillChip(g, r, on ? Color.FromArgb(hover ? 255 : 225, MapButton.Accent)
                : hover ? Color.FromArgb(tool == _pressed ? 150 : 80, MapButton.Accent) : Chip);

            float progress = Math.Max(0, Math.Min(1, tool.Progress?.Invoke() ?? 0));
            if (progress > 0)
            {
                var clip = g.Save();
                g.SetClip(new RectangleF(r.X, r.Y, r.Width * progress, r.Height), CombineMode.Intersect);
                FillChip(g, r, Color.FromArgb(200, MapButton.Accent));
                g.Restore(clip);
            }

            if (tool.Look == Look.Button)
            {
                MapButton.DrawText(g, text, MapButton.TextFont, on || hover ? Color.White : MapButton.Text, r);
                return;
            }

            // down, for the list it opens
            float cx = r.Right - 14, cy = r.Y + r.Height / 2f;
            const float tip = 2.5f;
            using (var pen = new Pen(hover ? Color.White : MapButton.Text, 1.8f)
                   {StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round})
                g.DrawLines(pen, new[] {new PointF(cx - 4.5f, cy - tip), new PointF(cx, cy + tip), new PointF(cx + 4.5f, cy - tip)});

            var chosen = new RectangleF(r.X + inset, r.Y, r.Width - 28, r.Height);
            var note = tool.Note?.Invoke();
            float noteWidth = Measure(g, note, MapButton.TextFont);
            DrawRight(g, note, faded, chosen);
            MapButton.DrawText(g, text, MapButton.TextFont, hover ? Color.White : MapButton.Text,
                new RectangleF(chosen.X, chosen.Y, chosen.Width - (noteWidth > 0 ? noteWidth + 6 : 0), chosen.Height), true);
        }

        private static void DrawRight(Graphics g, string text, Color color, RectangleF r)
        {
            if (string.IsNullOrEmpty(text))
                return;
            using (var brush = new SolidBrush(color))
                DrawAt(g, text, MapButton.TextFont, brush, r.Right - Measure(g, text, MapButton.TextFont), r.Y + r.Height / 2);
        }

        private static void FillChip(Graphics g, Rectangle r, Color color)
        {
            using (var path = MapButton.RoundedRect(r, 6))
            using (var fill = new SolidBrush(color))
                g.FillPath(fill, path);
        }

        #endregion

        #region Mouse

        private Tool ToolAt(Point p)
        {
            return Rounds.FirstOrDefault(a => InCircle(a.Bounds, p)) ??
                   Cards.SelectMany(a => a.Tools).FirstOrDefault(a => a.Bounds.Contains(p));
        }

        private static bool InCircle(Rectangle r, Point p)
        {
            float dx = p.X - (r.X + r.Width / 2f), dy = p.Y - (r.Y + r.Height / 2f);
            float radius = r.Width / 2f + 2;
            return !r.IsEmpty && dx * dx + dy * dy <= radius * radius;
        }

        private bool OnPosition(Point p)
        {
            return PositionClicked != null && _position.Contains(p);
        }

        public bool HitTest(Point location)
        {
            return Mission.Bounds.Contains(location) || Pointer.Bounds.Contains(location) || Cards.Any(a => a.Bounds.Contains(location)) || ToolAt(location) != null;
        }

        public bool IsClickable(Point location)
        {
            return OnPosition(location) || ToolAt(location)?.IsEnabled == true;
        }

        public void OnMouseMove(MouseEventArgs e)
        {
            SetHover(ToolAt(e.Location), OnPosition(e.Location), Mission.Bounds.Contains(e.Location));
        }

        public void OnMouseDown(MouseEventArgs e)
        {
            _tip.Hide();
            bool left = e.Button == MouseButtons.Left;
            var tool = ToolAt(e.Location);
            _pressed = left || (e.Button == MouseButtons.Right && tool?.RightClick != null) ? tool : null;
            _positionPressed = left && OnPosition(e.Location);
            Repaint();
        }

        public void OnMouseUp(MouseEventArgs e)
        {
            var pressed = _pressed;
            bool position = _positionPressed;
            _pressed = null;
            _positionPressed = false;
            Repaint();

            if (position && OnPosition(e.Location))
            {
                PositionClicked?.Invoke(this, EventArgs.Empty);
            }
            else if (pressed != null && pressed.IsEnabled && ToolAt(e.Location) == pressed)
            {
                // what it opens takes the pointer without the map hearing of it
                SetHover(null, false, false);
                if (e.Button == MouseButtons.Right)
                    pressed.RightClick?.Invoke();
                else
                    pressed.Click?.Invoke(pressed.Bounds);
            }
        }

        public void OnMouseWheel(MouseEventArgs e)
        {
            // nothing, where over the map and the zoom it zooms
        }

        public void OnMouseLeave()
        {
            SetHover(null, false, false);
        }

        private void SetHover(Tool tool, bool position, bool mission)
        {
            if (tool == _hover && position == _positionHover && mission == _missionHover)
                return;

            _hover = tool;
            _positionHover = position;
            _missionHover = mission;
            _tip.Set(tool != null ? tool.ToolTip?.Invoke()
                : position ? PositionToolTip
                : mission ? Mission.ToolTip?.Invoke() : null,
                tool?.Bounds ?? (position ? _position : mission ? Mission.Bounds : Rectangle.Empty));
            Repaint();
        }

        /// <summary>
        /// Draws the cards again, only them: the map under them is drawn once more but not the rest of it, as the
        /// pointer's position changes with every move.
        /// </summary>
        public void Repaint()
        {
            // a little more than they were, where what they show now may make them larger
            var map = (Control) _map;
            foreach (var bounds in Cards.Select(a => a.Bounds).Concat(new[] {Mission.Bounds, Pointer.Bounds}).Where(a => !a.IsEmpty))
                map.Invalidate(Rectangle.Inflate(bounds, 2, InfoRow * 2));
            foreach (var tool in Rounds.Where(a => !a.Bounds.IsEmpty))
                map.Invalidate(Rectangle.Inflate(tool.Bounds, 1, InfoRow * 2));
        }

        #endregion

        public void Dispose()
        {
            _tip.Dispose();
        }
    }
}
