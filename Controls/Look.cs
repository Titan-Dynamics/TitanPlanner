using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using MissionPlanner.Controls.Logs;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls
{
    /// <summary>Which way an arrow points.</summary>
    public enum Pointing
    {
        Up,
        Down,
        Left,
        Right
    }

    /// <summary>How much a button stands out.</summary>
    public enum ButtonTone
    {
        /// <summary>As most are: a chip a little off what it is on.</summary>
        Quiet,

        /// <summary>The one thing to do: filled in the accent.</summary>
        Main,

        /// <summary>What can't be undone: in red.</summary>
        Danger
    }

    /// <summary>
    /// The one look of what the app draws itself: its fonts, measures and colors, and the parts everything is made of (a
    /// field, its arrow, a tick box, a button, a bar, a card). Draw with these, and not with another of your own, so each
    /// part is the same wherever it is. The theme's colors are read as it draws, so a new theme shows.
    /// </summary>
    public static class Look
    {
        /// <summary>What nearly all is written in, and the strong and small ones of it.</summary>
        public static readonly Font Text = new Font("Segoe UI", 9F);

        public static readonly Font Strong = new Font("Segoe UI Semibold", 9F);
        public static readonly Font Small = new Font("Segoe UI", 8.25F);

        /// <summary>A card's title.</summary>
        public static readonly Font Title = new Font("Segoe UI", 10F, FontStyle.Bold);

        /// <summary>A heading bar's, a table's row's and a drop-down list's or menu's row's height.</summary>
        public const int HeaderHeight = 32, RowHeight = 28, MenuRowHeight = 26;

        /// <summary>The space at a cell's, a field's and a menu row's sides.</summary>
        public const int CellPad = 8, MenuPad = 12;

        /// <summary>The height of a field, and of a button beside it, where there is room for one to be its own.</summary>
        public const int FieldHeight = 26;

        /// <summary>One line of text in the middle of its height, cut short with dots.</summary>
        public const TextFormatFlags OneLine = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                                               TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;

        #region Colors

        /// <summary>A page's, and a card's, a bar's or a heading's on it.</summary>
        public static Color Page => ThemeManager.BGColor;

        public static Color Surface => ThemeManager.ControlBGColor;

        /// <summary>Text.</summary>
        public static Color Ink => ThemeManager.TextColor;

        public static Color Accent => MapButton.Accent;

        /// <summary>Text on the accent: white, or dark on a light one.</summary>
        public static Color OnAccent => LogStyle.OnAccent;

        public static Color Warning => LogStyle.Warning;

        public static Color Error => LogStyle.Error;

        public static Color Blend(Color from, Color to, double amount)
        {
            return LogStyle.Blend(from, to, amount);
        }

        /// <summary>Text of less weight on a color.</summary>
        public static Color Dim(Color back)
        {
            return Blend(back, Ink, 0.66);
        }

        /// <summary>Text of what can't be used.</summary>
        public static Color Off(Color back)
        {
            return Blend(back, Ink, 0.38);
        }

        /// <summary>A line between rows.</summary>
        public static Color Line(Color back)
        {
            return Blend(back, Ink, 0.1);
        }

        /// <summary>The accent for text on a color, or the text's own where the accent is too near it to read.</summary>
        public static Color AccentOn(Color back)
        {
            return LogStyle.AccentOn(back);
        }

        /// <summary>A table's or list's row: under the pointer, or the current one.</summary>
        public static Color Row(Color back, bool hover, bool current)
        {
            return current ? Blend(back, Accent, 0.16) : hover ? Blend(back, Ink, 0.04) : back;
        }

        #endregion

        #region Parts

        /// <summary>Text on one line, between a cell's sides.</summary>
        public static void DrawText(Graphics g, string text, Font font, Color color, Rectangle cell,
            TextFormatFlags side = TextFormatFlags.Left, int pad = CellPad)
        {
            TextRenderer.DrawText(g, text, font, new Rectangle(cell.X + pad, cell.Y, Math.Max(0, cell.Width - pad * 2), cell.Height),
                color, side | OneLine);
        }

        public static int WidthOf(string text, Font font)
        {
            return TextRenderer.MeasureText(text ?? "", font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width;
        }

        /// <summary>The box a value is typed or chosen in. Outlined in the accent while it has the keyboard.</summary>
        public static void DrawField(Graphics g, Rectangle r, Color fill, bool hover, bool focused, bool enabled = true)
        {
            var edge = focused ? Accent : Blend(fill, Ink, !enabled ? 0.08 : hover ? 0.35 : 0.16);
            Smoothly(g, () =>
            {
                using (var path = LogStyle.Rounded(new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1), 4))
                using (var brush = new SolidBrush(fill))
                using (var pen = new Pen(edge))
                {
                    g.FillPath(brush, path);
                    g.DrawPath(pen, path);
                }
            });
        }

        /// <summary>The room a field's arrow takes at its right.</summary>
        public const int ArrowRoom = 20;

        /// <summary>The arrow at the right of what opens a list.</summary>
        public static void DrawListArrow(Graphics g, Rectangle field, Color back, bool lit, bool enabled = true)
        {
            DrawArrow(g, Blend(back, Ink, !enabled ? 0.2 : lit ? 0.9 : 0.55), field.Right - ArrowRoom / 2f - 1,
                field.Y + field.Height / 2f, Pointing.Down);
        }

        public static void DrawArrow(Graphics g, Color color, float x, float y, Pointing way, float size = 3.5f)
        {
            float tip = size * 0.55f;
            PointF[] points;
            switch (way)
            {
                case Pointing.Up:
                    points = new[] {new PointF(x - size, y + tip), new PointF(x, y - tip), new PointF(x + size, y + tip)};
                    break;
                case Pointing.Down:
                    points = new[] {new PointF(x - size, y - tip), new PointF(x, y + tip), new PointF(x + size, y - tip)};
                    break;
                case Pointing.Left:
                    points = new[] {new PointF(x + tip, y - size), new PointF(x - tip, y), new PointF(x + tip, y + size)};
                    break;
                default:
                    points = new[] {new PointF(x - tip, y - size), new PointF(x + tip, y), new PointF(x - tip, y + size)};
                    break;
            }

            DrawStroke(g, color, 1.6f, points);
        }

        /// <summary>The two arrows that step a number, one over the other, in the room at its field's right.</summary>
        public static void DrawSteppers(Graphics g, Rectangle room, Color back, bool overUp, bool overDown)
        {
            float x = room.X + room.Width / 2f, y = room.Y + room.Height / 2f;
            var dim = Blend(back, Ink, 0.6);
            DrawArrow(g, overUp ? AccentOn(back) : dim, x, y - 5, Pointing.Up, 3.2f);
            DrawArrow(g, overDown ? AccentOn(back) : dim, x, y + 5, Pointing.Down, 3.2f);
        }

        public static void DrawStroke(Graphics g, Color color, float width, params PointF[] points)
        {
            Smoothly(g, () =>
            {
                using (var pen = new Pen(color, width) {StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round})
                    g.DrawLines(pen, points);
            });
        }

        /// <summary>A tick box in the middle of a cell: ticked, not, or (null) some of what it is for ticked.</summary>
        public static void DrawTick(Graphics g, Rectangle cell, bool? state, Color back, bool enabled = true)
        {
            LogGrid.DrawBox(g, cell, state, back);
            if (enabled)
                return;
            using (var veil = new SolidBrush(Color.FromArgb(180, back)))
                g.FillRectangle(veil, cell);
        }

        /// <summary>The check mark of a menu's item.</summary>
        public static void DrawCheck(Graphics g, Color color, float x, float y)
        {
            DrawStroke(g, color, 1.8f, new PointF(x - 4.5f, y + 0.3f), new PointF(x - 1.3f, y + 3.4f), new PointF(x + 4.8f, y - 3.2f));
        }

        /// <summary>A button, on a color.</summary>
        public static void DrawButton(Graphics g, Rectangle r, string text, Color back, ButtonTone tone = ButtonTone.Quiet,
            bool hover = false, bool pressed = false, bool enabled = true)
        {
            Color fill, ink;
            if (!enabled)
            {
                fill = Blend(back, Ink, 0.05);
                ink = Blend(back, Ink, 0.3);
            }
            else if (tone == ButtonTone.Main)
            {
                fill = pressed ? Blend(Accent, Color.Black, 0.2) : hover ? Blend(Accent, Color.White, 0.18) : Accent;
                ink = OnAccent;
            }
            else
            {
                var color = tone == ButtonTone.Danger ? Error : Accent;
                fill = pressed ? color : hover ? Blend(back, color, 0.22) : Blend(back, Ink, 0.09);
                ink = pressed ? tone == ButtonTone.Danger ? Color.White : OnAccent
                    : tone == ButtonTone.Danger ? Error
                    : hover ? AccentOn(fill) : Blend(back, Ink, 0.92);
            }

            Smoothly(g, () =>
            {
                using (var path = LogStyle.Rounded(r, 4))
                using (var brush = new SolidBrush(fill))
                    g.FillPath(brush, path);
            });
            TextRenderer.DrawText(g, text, Text, r, ink, OneLine | TextFormatFlags.HorizontalCenter);
        }

        /// <summary>How wide a button is for its text.</summary>
        public static int ButtonWidth(string text)
        {
            return Math.Max(56, WidthOf(text, Text) + 24);
        }

        /// <summary>A bar of how far something is, from none (0) to all (1) of it, with its text over it.</summary>
        public static void DrawBar(Graphics g, Rectangle r, double part, string text, Color back, bool live = true)
        {
            using (var track = new SolidBrush(Blend(back, Ink, 0.08)))
                g.FillRectangle(track, r);

            int wide = (int) Math.Round(r.Width * Math.Max(0, Math.Min(1, part)));
            if (wide > 0 && live)
            {
                using (var fill = new SolidBrush(Blend(back, Accent, 0.75)))
                    g.FillRectangle(fill, r.X, r.Y, wide, r.Height);
            }

            if (!string.IsNullOrEmpty(text))
                TextRenderer.DrawText(g, text, Text, r, live ? Ink : Off(back), OneLine | TextFormatFlags.HorizontalCenter);
        }

        /// <summary>
        /// A slider: its track, with what it can be between marked on it in the accent, and its thumb. All are parts of the
        /// track, from its start (0) to its end (1).
        /// </summary>
        /// <param name="from">Where what it can be starts and ends, or NaN for a plain track.</param>
        /// <param name="ticks">How many marks there are along it, or 0.</param>
        public static void DrawSlider(Graphics g, Rectangle r, double at, Color back, bool lit, bool enabled = true,
            double from = double.NaN, double to = double.NaN, int ticks = 0)
        {
            var track = SliderTrack(r);
            int y = r.Y + r.Height / 2;
            int X(double part) => track.X + (int) Math.Round(track.Width * Math.Max(0, Math.Min(1, part)));

            using (var line = new SolidBrush(Blend(back, Ink, enabled ? 0.22 : 0.1)))
            {
                g.FillRectangle(line, track.X, y, track.Width + 1, 2);
                for (int i = 0; i < ticks; i++)
                    g.FillRectangle(line, X(i / (double) Math.Max(1, ticks - 1)), y - 3, 1, 8);
            }

            if (!enabled)
                return;

            if (!double.IsNaN(from) && !double.IsNaN(to))
            {
                using (var range = new SolidBrush(Blend(back, Accent, 0.6)))
                    g.FillRectangle(range, X(Math.Min(from, to)), y - 1, X(Math.Max(from, to)) - X(Math.Min(from, to)) + 1, 4);
            }

            using (var thumb = new SolidBrush(lit ? Accent : Ink))
                g.FillRectangle(thumb, X(at) - 3, y - 8, 7, 18);
        }

        /// <summary>The part of a slider's room its thumb's middle goes along.</summary>
        public static Rectangle SliderTrack(Rectangle r)
        {
            return Rectangle.Inflate(r, -CellPad - 6, 0);
        }

        /// <summary>One of a choice of which only one can be on, as a round tick box.</summary>
        public static void DrawRadio(Graphics g, Rectangle cell, bool on, Color back, bool enabled = true)
        {
            const float size = 14;
            var r = new RectangleF(cell.X + (cell.Width - size) / 2f, cell.Y + (cell.Height - size) / 2f, size, size);
            var color = !enabled ? Blend(back, Ink, 0.2) : on ? Accent : Blend(back, Ink, 0.5);
            Smoothly(g, () =>
            {
                using (var pen = new Pen(color, on ? 2 : 1.5f))
                    g.DrawEllipse(pen, r.X + 1, r.Y + 1, r.Width - 2, r.Height - 2);
                if (!on)
                    return;
                using (var dot = new SolidBrush(color))
                    g.FillEllipse(dot, r.X + 4, r.Y + 4, r.Width - 8, r.Height - 8);
            });
        }

        /// <summary>A card: rounded, in the controls' color, with a faint edge, unless given others.</summary>
        public static void DrawCard(Graphics g, Rectangle r, Color? fill = null, Color? edge = null)
        {
            var color = fill ?? Surface;
            Smoothly(g, () =>
            {
                using (var path = LogStyle.Rounded(new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1), 8))
                using (var brush = new SolidBrush(color))
                using (var pen = new Pen(edge ?? Blend(color, Ink, 0.12)))
                {
                    g.FillPath(brush, path);
                    g.DrawPath(pen, path);
                }
            });
        }

        private static void Smoothly(Graphics g, Action draw)
        {
            var was = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            draw();
            g.SmoothingMode = was;
        }

        #endregion
    }
}
