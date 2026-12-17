using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using log4net;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls.Logs
{
    /// <summary>The Logs tab's colors, shapes, buttons and rows, and its way back onto the window's thread.</summary>
    internal static class LogStyle
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        /// <summary>The buttons' height, as the FLY screen's tool rows have them.</summary>
        public const int ButtonHeight = 26;

        /// <summary>Amber for a warning, and red for an error as the update's window has its failure.</summary>
        public static readonly Color Warning = Color.FromArgb(0xE8, 0x9A, 0x1C);

        public static readonly Color Error = Color.FromArgb(0xF0, 0x34, 0x4E);

        public static Color Blend(Color from, Color to, double amount)
        {
            return Color.FromArgb(
                (int) (from.R + (to.R - from.R) * amount),
                (int) (from.G + (to.G - from.G) * amount),
                (int) (from.B + (to.B - from.B) * amount));
        }

        private static double Brightness(Color color)
        {
            return 0.299 * color.R + 0.587 * color.G + 0.114 * color.B;
        }

        /// <summary>The theme's accent for text on a color, or the text's own where the accent is too near it to read.</summary>
        public static Color AccentOn(Color back)
        {
            return Math.Abs(Brightness(MapButton.Accent) - Brightness(back)) > 60 ? MapButton.Accent : ThemeManager.TextColor;
        }

        /// <summary>Dark or white, for text on the accent.</summary>
        public static Color OnAccent => Brightness(MapButton.Accent) > 170 ? Color.FromArgb(25, 25, 25) : Color.White;

        /// <summary>A button as wide as its text needs and the room asked for, spaced for a row that wraps.</summary>
        public static T Button<T>(string text, Font font, int extra = 0) where T : MyButton, new()
        {
            var button = new T {Text = text, Margin = new Padding(0, 0, 6, 6)};
            button.Size = new Size(Math.Max(64, TextRenderer.MeasureText(text, font).Width + 24 + extra),
                ButtonHeight);
            return button;
        }

        /// <summary>Buttons in a row that wraps onto more lines as it narrows.</summary>
        public static FlowLayoutPanel Flow()
        {
            return new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = true,
                Margin = new Padding(0),
                Padding = new Padding(0)
            };
        }

        /// <summary>A row of controls: those on the left, then space, then those on the right.</summary>
        public static TableLayoutPanel Row(Control[] left, Control[] right)
        {
            var row = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                RowCount = 1,
                ColumnCount = left.Length + 1 + right.Length,
                Margin = new Padding(0)
            };
            for (int i = 0; i < left.Length; i++)
                row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            for (int i = 0; i < right.Length; i++)
                row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            for (int i = 0; i < left.Length; i++)
                row.Controls.Add(left[i], i, 0);
            for (int i = 0; i < right.Length; i++)
                row.Controls.Add(right[i], left.Length + 1 + i, 0);
            return row;
        }

        /// <summary>A page's title, left of its row.</summary>
        public static Label Title(string text, Font font)
        {
            return new Label
            {
                AutoSize = true,
                Font = font,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0),
                Text = text
            };
        }

        public static GraphicsPath Rounded(RectangleF r, float radius)
        {
            var d = radius * 2;
            var path = new GraphicsPath();
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        /// <summary>A rectangle with round ends.</summary>
        public static GraphicsPath Pill(Rectangle r)
        {
            var path = new GraphicsPath();
            int d = r.Height;
            if (r.Width <= d)
            {
                path.AddEllipse(r);
                return path;
            }

            path.AddArc(r.X, r.Y, d, d, 90, 180);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 180);
            path.CloseFigure();
            return path;
        }

        /// <summary>Explorer at a log, picked out in its folder; the log folder when there is none.</summary>
        public static void ShowInFolder(string file)
        {
            if (!string.IsNullOrEmpty(file) && File.Exists(file))
            {
                try
                {
                    Process.Start("explorer.exe", "/select,\"" + file + "\"");
                    return;
                }
                catch (Exception ex)
                {
                    log.Error(ex);
                }
            }

            LogFolder.Open();
        }

        /// <summary>Runs on the control's thread, later; not once it is gone.</summary>
        public static void Post(Control control, Action action)
        {
            if (control.IsDisposed || !control.IsHandleCreated)
                return;

            try
            {
                control.BeginInvoke((Action) (() =>
                {
                    if (control.IsDisposed)
                        return;
                    try
                    {
                        action();
                    }
                    catch (Exception ex)
                    {
                        log.Error(ex);
                    }
                }));
            }
            catch (InvalidOperationException)
            {
                // its window went meanwhile
            }
        }
    }
}
