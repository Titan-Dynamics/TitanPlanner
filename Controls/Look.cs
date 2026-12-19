using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.CompilerServices;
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
        Danger,

        /// <summary>What stops something that moves: filled in red, to be found at once.</summary>
        Stop,

        /// <summary>What starts something that Stop then stops: filled in green.</summary>
        Go
    }

    /// <summary>What a small button at the end of a table's row does, which is what it shows.</summary>
    public enum RowIcon
    {
        Delete,
        Up,
        Down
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

        /// <summary>What a table's row is of: a waypoint's command, a parameter's name.</summary>
        public static readonly Font RowName = new Font("Segoe UI Semibold", 9.75F);

        /// <summary>A reading, to be seen from a step away.</summary>
        public static readonly Font Large = new Font("Segoe UI Semibold", 17F);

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

        /// <summary>A page's.</summary>
        public static Color Page => ThemeManager.BGColor;

        /// <summary>
        /// A card's, and a bar's or a heading's on the page: halfway from the page's to the theme's for controls, which is too
        /// light for text of less weight to read well on.
        /// </summary>
        public static Color Surface => Blend(Page, ThemeManager.ControlBGColor, 0.5);

        /// <summary>Text.</summary>
        public static Color Ink => ThemeManager.TextColor;

        public static Color Accent => MapButton.Accent;

        /// <summary>Text on the accent: white, or dark on a light one.</summary>
        public static Color OnAccent => LogStyle.OnAccent;

        public static Color Warning => LogStyle.Warning;

        public static Color Error => LogStyle.Error;

        /// <summary>The green of what starts something, as the red of Stop stops it.</summary>
        public static readonly Color Go = Color.FromArgb(46, 160, 87);

        /// <summary>The green of what is well, as <see cref="Error"/> is the red of what is wrong: a status light, a link.</summary>
        public static readonly Color Good = Color.FromArgb(70, 190, 110);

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

        /// <summary>What a control is on, as at its corners: the color of its nearest parent that isn't see-through.</summary>
        public static Color Behind(Control control)
        {
            return Flat.Behind(control);
        }

        /// <summary>What a control in a window is on: the page, or the card that a group box round it is drawn as.</summary>
        public static Color PageOf(Control control)
        {
            for (var on = control; on != null; on = on.Parent)
            {
                if (on is GroupBox)
                    return Surface;
            }

            return Page;
        }

        /// <summary>A field's color on another: the theme's for text boxes, or a darker one where the two are alike.</summary>
        public static Color FieldOn(Color back)
        {
            var field = ThemeManager.BGColorTextBox;
            return Math.Abs(field.R - back.R) + Math.Abs(field.G - back.G) + Math.Abs(field.B - back.B) < 20 ? Blend(back, Page, 0.45) : field;
        }

        /// <summary>A bar's, and what it is filled in.</summary>
        public static Color BarTrack(Color back)
        {
            return Blend(back, Ink, 0.08);
        }

        public static Color BarFill(Color back)
        {
            return Blend(back, Accent, 0.75);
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

        /// <summary>What a table's cell is typed in: a little lighter than its row.</summary>
        public static Color Editor => Blend(Page, Ink, 0.1);

        #endregion

        #region Parts

        /// <summary>Text on one line, between a cell's sides.</summary>
        public static void DrawText(Graphics g, string text, Font font, Color color, Rectangle cell,
            TextFormatFlags side = TextFormatFlags.Left, int pad = CellPad)
        {
            TextRenderer.DrawText(g, text, font, new Rectangle(cell.X + pad, cell.Y, Math.Max(0, cell.Width - pad * 2), cell.Height),
                color, side | OneLine);
        }

        /// <summary>Text over as many lines as there is room for, in the middle of a cell's height, the last cut short with dots.</summary>
        public static void DrawLines(Graphics g, string text, Font font, Color color, Rectangle cell,
            TextFormatFlags side = TextFormatFlags.Left, int pad = CellPad)
        {
            const TextFormatFlags wrap = TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.EndEllipsis |
                                         TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
            int wide = Math.Max(0, cell.Width - pad * 2), room = cell.Height - 1;
            // on what it is drawn on, where its letters can be a little narrower than on the screen
            int line = TextRenderer.MeasureText(g, "X", font, Size.Empty, TextFormatFlags.NoPadding).Height;
            // whole lines only
            int high = Math.Min(TextRenderer.MeasureText(g, text, font, new Size(wide, int.MaxValue), wrap).Height,
                Math.Max(1, room / line) * line);
            TextRenderer.DrawText(g, text, font, new Rectangle(cell.X + pad, cell.Y + (room - high + 1) / 2, wide, high), color, side | wrap);
        }

        public static int WidthOf(string text, Font font)
        {
            return TextRenderer.MeasureText(text ?? "", font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width;
        }

        /// <summary>
        /// Fills a table's, list's or tree's row in its color (<see cref="Row"/>), with a bar at the start of the current one.
        /// </summary>
        /// <returns>The color, to draw what is in the row on.</returns>
        public static Color FillRow(Graphics g, Rectangle r, Color back, bool hover, bool current)
        {
            var color = Row(back, hover, current);
            using (var fill = new SolidBrush(color))
                g.FillRectangle(fill, r);
            if (current)
            {
                using (var bar = new SolidBrush(Accent))
                    g.FillRectangle(bar, r.X, r.Y, 3, r.Height);
            }

            return color;
        }

        /// <summary>The picture with this index in an image list, if it has one, in the middle of a rectangle.</summary>
        public static void DrawImage(Graphics g, Rectangle r, ImageList images, int index)
        {
            if (index >= 0 && index < images.Images.Count)
                images.Draw(g, r.X + (r.Width - images.ImageSize.Width) / 2, r.Y + (r.Height - images.ImageSize.Height) / 2, index);
        }

        /// <summary>A folder, 16 px wide, in the middle of a rectangle.</summary>
        public static void DrawFolder(Graphics g, Rectangle r, Color back)
        {
            float x = r.X + (r.Width - 16) / 2f, y = r.Y + (r.Height - 16) / 2f;
            var color = AccentOn(back);
            Smoothly(g, () =>
            {
                // its back, with the tab, and its front
                using (var behind = new SolidBrush(Blend(back, color, 0.55)))
                    g.FillPolygon(behind, new[] {new PointF(x + 1, y + 2.5f), new PointF(x + 6, y + 2.5f), new PointF(x + 8, y + 4.5f),
                        new PointF(x + 15, y + 4.5f), new PointF(x + 15, y + 12), new PointF(x + 1, y + 12)});
                using (var path = LogStyle.Rounded(new RectangleF(x + 1, y + 6, 14, 7.5f), 1))
                using (var front = new SolidBrush(Blend(back, color, 0.9)))
                    g.FillPath(front, path);
            });
        }

        /// <summary>A file, as a sheet with its corner turned, 16 px high, in the middle of a rectangle.</summary>
        public static void DrawFile(Graphics g, Rectangle r, Color back)
        {
            float x = r.X + (r.Width - 16) / 2f, y = r.Y + (r.Height - 16) / 2f;
            var color = Blend(back, Ink, 0.6);
            DrawStroke(g, color, 1.2f, new PointF(x + 9.5f, y + 1.5f), new PointF(x + 3.5f, y + 1.5f), new PointF(x + 3.5f, y + 14.5f),
                new PointF(x + 12.5f, y + 14.5f), new PointF(x + 12.5f, y + 4.5f), new PointF(x + 9.5f, y + 1.5f),
                new PointF(x + 9.5f, y + 4.5f), new PointF(x + 12.5f, y + 4.5f));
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
            Flat.DrawArrow(g, color, x, y, way == Pointing.Up ? ButtonArrow.Up : way == Pointing.Down ? ButtonArrow.Down
                : way == Pointing.Left ? ButtonArrow.Left : ButtonArrow.Right, size);
        }

        /// <summary>The two arrows that step a number, one over the other, in the room at its field's right.</summary>
        public static void DrawSteppers(Graphics g, Rectangle room, Color back, bool overUp, bool overDown, bool enabled = true)
        {
            float x = room.X + room.Width / 2f, y = room.Y + room.Height / 2f;
            var dim = Blend(back, Ink, enabled ? 0.6 : 0.2);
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
            const float size = 14;
            var box = new RectangleF(cell.X + (cell.Width - size) / 2f, cell.Y + (cell.Height - size) / 2f, size, size);
            Color Shade(Color color) => enabled ? color : Blend(back, color, 0.3);
            Smoothly(g, () =>
            {
                if (state == false)
                {
                    using (var path = LogStyle.Rounded(new RectangleF(box.X + 0.75f, box.Y + 0.75f, size - 1.5f, size - 1.5f), 3))
                    using (var pen = new Pen(Shade(Blend(back, Ink, 0.5)), 1.5f))
                        g.DrawPath(pen, path);
                    return;
                }

                using (var path = LogStyle.Rounded(box, 3))
                using (var fill = new SolidBrush(Shade(Accent)))
                    g.FillPath(fill, path);
            });

            if (state == true)
                DrawStroke(g, Shade(OnAccent), 2, new PointF(box.X + 3.5f, box.Y + 7.2f), new PointF(box.X + 6, box.Y + 9.8f),
                    new PointF(box.X + 10.5f, box.Y + 4.6f));
            else if (state == null)
                DrawStroke(g, Shade(OnAccent), 2, new PointF(box.X + 4, box.Y + size / 2), new PointF(box.Right - 4, box.Y + size / 2));
        }

        /// <summary>A pin or a star, filled while it is on and half so while it is lit.</summary>
        public static void DrawMark(Graphics g, DropMark.Shape shape, Color color, float x, float y, bool on, bool lit = false)
        {
            PointF[] points;
            if (shape == DropMark.Shape.Pin)
            {
                const float s = 5.2f;
                points = new[] {new PointF(x, y - s), new PointF(x + s, y), new PointF(x, y + s), new PointF(x - s, y)};
            }
            else
            {
                points = new PointF[10];
                for (int i = 0; i < 10; i++)
                {
                    double angle = -Math.PI / 2 + i * Math.PI / 5, far = i % 2 == 0 ? 7 : 3;
                    points[i] = new PointF(x + (float) (far * Math.Cos(angle)), y + 0.5f + (float) (far * Math.Sin(angle)));
                }
            }

            Smoothly(g, () =>
            {
                if (on || lit)
                {
                    using (var fill = new SolidBrush(on ? color : Color.FromArgb(90, color)))
                        g.FillPolygon(fill, points);
                }

                using (var pen = new Pen(color, 1.3f) {LineJoin = LineJoin.Round})
                    g.DrawPolygon(pen, points);
            });
        }

        /// <summary>The check mark of a menu's item.</summary>
        public static void DrawCheck(Graphics g, Color color, float x, float y)
        {
            DrawStroke(g, color, 1.8f, new PointF(x - 4.5f, y + 0.3f), new PointF(x - 1.3f, y + 3.4f), new PointF(x + 4.8f, y - 3.2f));
        }

        /// <summary>A round dot, as a status light is.</summary>
        public static void DrawDot(Graphics g, Color color, float x, float y, float radius)
        {
            Smoothly(g, () =>
            {
                using (var brush = new SolidBrush(color))
                    g.FillEllipse(brush, x - radius, y - radius, radius * 2, radius * 2);
            });
        }

        /// <summary>The patch behind a small picture that is pressed as a button is, while the pointer is on it.</summary>
        public static void DrawChip(Graphics g, RectangleF r, Color color)
        {
            Smoothly(g, () =>
            {
                using (var path = LogStyle.Rounded(r, 4))
                using (var brush = new SolidBrush(color))
                    g.FillPath(brush, path);
            });
        }

        /// <summary>The line round what has the keyboard, where the keyboard was used to get there.</summary>
        public static void DrawFocus(Graphics g, Rectangle r, Color back)
        {
            Flat.DrawEdge(g, r, AccentOn(back));
        }

        /// <summary>A button, on a color. Returns the color its text is in, for what else goes on it.</summary>
        public static Color DrawButton(Graphics g, Rectangle r, string text, Color back, ButtonTone tone = ButtonTone.Quiet,
            bool hover = false, bool pressed = false, bool enabled = true, Font font = null)
        {
            // as every MyButton is, in the theme's own colors for them
            bool stop = tone == ButtonTone.Stop, go = tone == ButtonTone.Go;
            if (tone == ButtonTone.Main || stop || go || !enabled)
                return Flat.DrawButton(g, r, text, font ?? (stop || go ? Title : Text), stop ? Error : go ? Go : Accent,
                    stop || go ? Color.White : ThemeManager.ButtonTextColor, back, hover, pressed, enabled);

            var color = tone == ButtonTone.Danger ? Error : Accent;
            var fill = pressed ? color : hover ? Blend(back, color, 0.22) : Blend(back, Ink, 0.09);
            var ink = pressed ? tone == ButtonTone.Danger ? Color.White : OnAccent
                : tone == ButtonTone.Danger ? Error
                : hover ? AccentOn(fill) : Blend(back, Ink, 0.92);
            Flat.FillFace(g, r, fill);
            Flat.DrawText(g, text, font ?? Text, ink, r, pad: 3);
            return ink;
        }

        /// <summary>How wide a button is for its text.</summary>
        public static int ButtonWidth(string text)
        {
            return Math.Max(56, WidthOf(text, Text) + 24);
        }

        /// <summary>
        /// A small button at the end of a table's row: delete it, or move it up or down. It is bolder on a lit row, with a chip
        /// behind it while the pointer is on it.
        /// </summary>
        public static void DrawRowIcon(Graphics g, Rectangle r, RowIcon icon, Color back, bool rowLit, bool lit, bool enabled = true)
        {
            float x = r.X + r.Width / 2f, y = r.Y + (r.Height - 1) / 2f;
            var color = !enabled ? Blend(back, Ink, 0.15)
                : lit ? icon == RowIcon.Delete ? Error : Accent
                : Blend(back, Ink, rowLit ? 0.85 : 0.45);
            if (lit && enabled)
            {
                DrawChip(g, new RectangleF(x - 11, y - 11, 22, 22), Blend(back, color, 0.22));
            }

            if (icon == RowIcon.Delete)
            {
                DrawStroke(g, color, 1.6f, new PointF(x - 4, y - 4), new PointF(x + 4, y + 4));
                DrawStroke(g, color, 1.6f, new PointF(x + 4, y - 4), new PointF(x - 4, y + 4));
                return;
            }

            float up = icon == RowIcon.Up ? 1 : -1;
            DrawStroke(g, color, 1.6f, new PointF(x, y + 5 * up), new PointF(x, y - 4.5f * up));
            DrawStroke(g, color, 1.6f, new PointF(x - 4, y - 0.8f * up), new PointF(x, y - 5 * up), new PointF(x + 4, y - 0.8f * up));
        }

        /// <summary>How wide and high a step's number is.</summary>
        public const int StepSize = 26;

        /// <summary>The number of a step to take, on a disc of the accent.</summary>
        public static void DrawStep(Graphics g, Point at, int step, Color back, bool enabled = true)
        {
            var disc = new Rectangle(at, new Size(StepSize, StepSize));
            Smoothly(g, () =>
            {
                using (var fill = new SolidBrush(enabled ? Accent : Blend(back, Ink, 0.14)))
                    g.FillEllipse(fill, disc);
            });
            TextRenderer.DrawText(g, step.ToString(), Title, disc, enabled ? OnAccent : back,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }

        /// <summary>A bar of how far something is, from none (0) to all (1) of it, with its text over it.</summary>
        /// <param name="tint">What it is filled in, such as a warning's color; null for the accent.</param>
        public static void DrawBar(Graphics g, Rectangle r, double part, string text, Color back, bool live = true, Color? tint = null)
        {
            Flat.DrawBar(g, r, 0, live ? part : 0, BarTrack(back), tint == null ? BarFill(back) : Blend(back, tint.Value, 0.75));
            if (!string.IsNullOrEmpty(text))
                TextRenderer.DrawText(g, text, Text, r, live ? Ink : Off(back), OneLine | TextFormatFlags.HorizontalCenter);
        }

        /// <summary>
        /// A slider: its track, with what it can be between marked on it in the accent, and its thumb. All are parts of the
        /// track, from its start (0) to its end (1).
        /// </summary>
        /// <param name="from">Where what it can be starts and ends, or NaN for a plain track.</param>
        /// <param name="ticks">How many marks there are along it, or 0.</param>
        /// <param name="upright">Whether it stands, its start at its foot.</param>
        public static void DrawSlider(Graphics g, Rectangle r, double at, Color back, bool lit, bool enabled = true,
            double from = double.NaN, double to = double.NaN, int ticks = 0, bool upright = false)
        {
            var track = SliderTrack(r, upright);
            int length = upright ? track.Height : track.Width, middle = upright ? r.X + r.Width / 2 : r.Y + r.Height / 2;
            int Along(double part) => (int) Math.Round(length * Math.Max(0, Math.Min(1, part)));

            // from so far along it, and so far across from its middle
            void Fill(Brush brush, int start, int across, int run, int thick)
            {
                g.FillRectangle(brush, upright ? new Rectangle(middle + across, track.Bottom - start - run + 1, thick, run)
                    : new Rectangle(track.X + start, middle + across, run, thick));
            }

            using (var line = new SolidBrush(Blend(back, Ink, enabled ? 0.22 : 0.1)))
            {
                Fill(line, 0, 0, length + 1, 2);
                for (int i = 0; i < ticks; i++)
                    Fill(line, Along(i / (double) Math.Max(1, ticks - 1)), -3, 1, 8);
            }

            if (!enabled)
                return;

            if (!double.IsNaN(from) && !double.IsNaN(to))
            {
                using (var range = new SolidBrush(Blend(back, Accent, 0.6)))
                    Fill(range, Along(Math.Min(from, to)), -1, Along(Math.Max(from, to)) - Along(Math.Min(from, to)) + 1, 4);
            }

            using (var thumb = new SolidBrush(lit ? Accent : Ink))
                Fill(thumb, Along(at) - 3, -8, 7, 18);
        }

        /// <summary>The part of a slider's room its thumb's middle goes along.</summary>
        public static Rectangle SliderTrack(Rectangle r, bool upright = false)
        {
            return Rectangle.Inflate(r, upright ? 0 : -CellPad - 6, upright ? -CellPad - 6 : 0);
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

        /// <summary>A key of the keyboard, for a shortcut.</summary>
        public static void DrawKey(Graphics g, Rectangle r, string text, Color back)
        {
            Smoothly(g, () =>
            {
                using (var path = LogStyle.Rounded(new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1), 3))
                using (var brush = new SolidBrush(Blend(back, Ink, 0.07)))
                using (var pen = new Pen(Blend(back, Ink, 0.25)))
                {
                    g.FillPath(brush, path);
                    g.DrawPath(pen, path);
                }
            });
            TextRenderer.DrawText(g, text, Small, r, Blend(back, Ink, 0.9), OneLine | TextFormatFlags.HorizontalCenter);
        }

        /// <summary>How wide a key is for what is on it.</summary>
        public static int KeyWidth(string text)
        {
            return Math.Max(20, WidthOf(text, Small) + 6);
        }

        /// <summary>A card: rounded, in the cards' color, with a faint edge, unless given others.</summary>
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

        /// <summary>A group of controls as a card, its name at the top of it.</summary>
        public static void DrawGroupCard(Graphics g, Rectangle r, string name, Color back, bool enabled = true)
        {
            Smoothly(g, () =>
            {
                using (var path = LogStyle.Rounded(new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1), 6))
                using (var fill = new SolidBrush(back))
                using (var edge = new Pen(Blend(back, Ink, 0.12)))
                {
                    g.FillPath(fill, path);
                    g.DrawPath(edge, path);
                }
            });
            TextRenderer.DrawText(g, name, Strong, new Rectangle(r.X + 9, r.Y + 2, r.Width - 12, Strong.Height), enabled ? Ink : Off(back),
                OneLine | TextFormatFlags.PreserveGraphicsTranslateTransform | TextFormatFlags.PreserveGraphicsClipping);
        }

        /// <summary>A group of controls: a faint rounded edge, with its name on it. One with room for no more is a line.</summary>
        /// <param name="top">How far down the rectangle the edge starts: halfway down the name.</param>
        public static void DrawGroup(Graphics g, Rectangle r, int top, string name, Color back, bool enabled = true)
        {
            var edge = Rectangle.FromLTRB(r.X, r.Y + top, r.Right, r.Bottom);
            if (edge.Height < 8)
            {
                using (var line = new SolidBrush(Line(back)))
                    g.FillRectangle(line, r.X, Math.Min(edge.Y, r.Bottom - 1), r.Width, 1);
                return;
            }

            Smoothly(g, () =>
            {
                using (var path = LogStyle.Rounded(new RectangleF(edge.X + 0.5f, edge.Y + 0.5f, edge.Width - 1, edge.Height - 1), 4))
                using (var pen = new Pen(Line(back)))
                    g.DrawPath(pen, path);
            });
            if (string.IsNullOrEmpty(name))
                return;

            const int left = 8, gap = 4;
            int wide = Math.Min(TextRenderer.MeasureText(g, name, Strong, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width,
                r.Width - left);
            if (wide <= 0)
                return;
            using (var clear = new SolidBrush(back))
                g.FillRectangle(clear, r.X + left - gap, edge.Y, wide + gap * 2, 1);
            // the letters' middle on it, and none of them cut off at the top
            int y = Math.Max(r.Y - 1, edge.Y - Strong.Height / 2);
            // moved and clipped as the rest is, where a see-through control has it drawn behind it
            TextRenderer.DrawText(g, name, Strong, new Rectangle(r.X + left, y, wide, Strong.Height), enabled ? Ink : Off(back),
                OneLine | TextFormatFlags.PreserveGraphicsTranslateTransform | TextFormatFlags.PreserveGraphicsClipping);
        }

        /// <summary>A picture in the middle of a box, whole and as large as fits in it.</summary>
        public static void DrawPicture(Graphics g, Image picture, Rectangle box)
        {
            float scale = Math.Min(box.Width / (float) picture.Width, box.Height / (float) picture.Height);
            int wide = (int) (picture.Width * scale), high = (int) (picture.Height * scale);
            if (wide <= 0 || high <= 0)
                return;

            // pixel for pixel: it is that size already
            var was = g.Save();
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(SizedOf(picture, new Size(wide, high)),
                new Rectangle(box.X + (box.Width - wide) / 2, box.Y + (box.Height - high) / 2, wide, high), 0, 0, wide, high, GraphicsUnit.Pixel);
            g.Restore(was);
        }

        // a picture at the sizes it is drawn at, made once: shrunk in one step from far larger, its edges would be jagged
        private static readonly ConditionalWeakTable<Image, Dictionary<Size, Bitmap>> Sized =
            new ConditionalWeakTable<Image, Dictionary<Size, Bitmap>>();

        private static Bitmap SizedOf(Image picture, Size size)
        {
            var sizes = Sized.GetOrCreateValue(picture);
            lock (sizes)
            {
                if (sizes.TryGetValue(size, out var made))
                    return made;
                // only a few kept, as a window being resized goes through many
                if (sizes.Count >= 8)
                {
                    foreach (var old in sizes.Values)
                        old.Dispose();
                    sizes.Clear();
                }

                return sizes[size] = Resample(picture, size);
            }
        }

        // halved while it is twice the size or more, then to the size
        private static Bitmap Resample(Image picture, Size size)
        {
            var from = picture;
            try
            {
                while (from.Width >= size.Width * 2 && from.Height >= size.Height * 2)
                {
                    var half = ResampleOnce(from, new Size(from.Width / 2, from.Height / 2));
                    if (from != picture)
                        from.Dispose();
                    from = half;
                }

                return ResampleOnce(from, size);
            }
            finally
            {
                if (from != picture)
                    from.Dispose();
            }
        }

        private static Bitmap ResampleOnce(Image from, Size size)
        {
            var to = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(to))
            using (var attributes = new ImageAttributes())
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.CompositingQuality = CompositingQuality.HighQuality;
                // its edges from inside it, not faded into what is round it, which cut a pixel off the right and the foot
                attributes.SetWrapMode(WrapMode.TileFlipXY);
                g.DrawImage(from, new Rectangle(Point.Empty, size), 0, 0, from.Width, from.Height, GraphicsUnit.Pixel, attributes);
            }

            return to;
        }

        // without the offset, an edge on a line of pixels is drawn over two, half as strong
        private static void Smoothly(Graphics g, Action draw)
        {
            var smoothing = g.SmoothingMode;
            var offset = g.PixelOffsetMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            draw();
            g.SmoothingMode = smoothing;
            g.PixelOffsetMode = offset;
        }

        #endregion
    }
}
