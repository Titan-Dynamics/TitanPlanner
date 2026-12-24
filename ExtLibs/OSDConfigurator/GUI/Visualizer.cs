using OSDConfigurator.Models;
using OSDConfigurator.Properties;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace OSDConfigurator.GUI
{
    public class Visualizer
    {
        private Size charSizePix= new Size(24, 36);
        private readonly Size fontCharSizePix = new Size(12, 18); 
        private Size screenSizeChar = new Size(30, 16); 
        private readonly int NtscRows = 13;
        private readonly int DJICols = 50;
        private readonly int DJIRows = 18;
        private readonly IItemCaptionProvider captionProvider;
        private static Font sdNoteFont = new Font("Arial", 6, FontStyle.Regular);
        private static Font hdNoteFont = new Font("Arial", 8, FontStyle.Regular);

        // the sky and the ground the screen is shown over, the horizon at 55% of its height
        private static readonly Color SkyTop = Color.FromArgb(0x2D, 0x5A, 0x8C);
        private static readonly Color SkyBottom = Color.FromArgb(0xA3, 0xB8, 0xC6);
        private static readonly Color GroundTop = Color.FromArgb(0x5D, 0x6B, 0x3A);
        private static readonly Color GroundBottom = Color.FromArgb(0x2C, 0x3A, 0x20);
        private const float Horizon = 0.55f;
        private const int CornerRadius = 6;

        // the dashed lines where fewer rows or columns end, and their names
        private static readonly Color MarkColor = Color.FromArgb(115, 255, 255, 255);
        private static readonly Brush NoteBrush = new SolidBrush(Color.FromArgb(200, 255, 255, 255));

        private static List<Bitmap> font;

        /// <summary>The outline of the item picked.</summary>
        public Color SelectionColor { get; set; } = Color.Yellow;
        
        public Visualizer(IItemCaptionProvider captionProvider)
        {
            if (font == null)
            {
                using (var sheet = SeeThrough(Resources.clarity))
                    font = MakeFont(sheet, 16, 16, 1);
            }
            this.captionProvider = captionProvider;
        }

        /// <summary>
        /// The font's sheet with only its black and white drawn: the gray round the characters, which the vehicle's OSD
        /// leaves as the video, and the lines between them are seen through.
        /// </summary>
        private static Bitmap SeeThrough(Bitmap source)
        {
            var sheet = new Bitmap(source.Width, source.Height, PixelFormat.Format32bppArgb);
            using (source)
            using (var g = Graphics.FromImage(sheet))
                g.DrawImage(source, new Rectangle(0, 0, sheet.Width, sheet.Height));

            var data = sheet.LockBits(new Rectangle(0, 0, sheet.Width, sheet.Height), ImageLockMode.ReadWrite,
                PixelFormat.Format32bppArgb);
            try
            {
                var pixels = new int[Math.Abs(data.Stride) / 4 * data.Height];
                Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
                for (int i = 0; i < pixels.Length; i++)
                {
                    int color = pixels[i] & 0xFFFFFF;
                    if (color != 0 && color != 0xFFFFFF)
                        pixels[i] = 0;
                }

                Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
            }
            finally
            {
                sheet.UnlockBits(data);
            }

            return sheet;
        }
        
        public Size GetCanvasSize(Size charSizePix)
        {
            this.charSizePix = charSizePix;
            return new Size(charSizePix.Width * screenSizeChar.Width, charSizePix.Height * screenSizeChar.Height);
        }

        public void SetScreenSizeChar(Size screenSize)
        {
            screenSizeChar = screenSize;
        }
        
        public Point ToOSDLocation(Point screenPoint)
        {
            // on the screen, also while it is dragged past its edge
            return new Point(
                Math.Max(0, Math.Min(screenSizeChar.Width - 1, screenPoint.X / charSizePix.Width)),
                Math.Max(0, Math.Min(screenSizeChar.Height - 1, screenPoint.Y / charSizePix.Height)));
        }

        public Point ToScreenPoint(OSDItem item, int xOffset)
        {
            return new Point(((int)item.X.Value - xOffset) * charSizePix.Width, (int)item.Y.Value * charSizePix.Height);
        }

        private Rectangle ToScreenRectangle(OSDItem item)
        {
            var size = new Size(captionProvider.GetItemCaption(item, out int xOffset).Length * charSizePix.Width, charSizePix.Height);
            var loc = ToScreenPoint(item, xOffset);
            return new Rectangle(loc, size);
        }

        public void Draw(OSDItem item, Graphics graphics)
        {
            var caption = captionProvider.GetItemCaption(item, out int xOffset); // ItemCaptions.GetCaption(item, out int xOffset);
            Point loc = ToScreenPoint(item, xOffset);
            
            foreach (var c in caption)
            {
                graphics.DrawImage(font[c], loc.X, loc.Y, charSizePix.Width, charSizePix.Height);
                loc.X += charSizePix.Width;
            }
        }

        public void DrawSelection(OSDItem item, Graphics graphics)
        {
            if (item == null)
                return;

            var rect = ToScreenRectangle(item);
            rect.Inflate(5, 5);

            using (var pen = new Pen(SelectionColor, 2))
                graphics.DrawRectangle(pen, rect);
        }

        private List<Bitmap> MakeFont(Bitmap source, int horCount, int vertCount, int margin)
        {
            List<Bitmap> font = new List<Bitmap>();
            
            Rectangle chRect = new Rectangle(0, 0, fontCharSizePix.Width, fontCharSizePix.Height);
            Rectangle srcRect = new Rectangle(0, 0, fontCharSizePix.Width, fontCharSizePix.Height);

            for (int h = 0; h< horCount; ++h)
            {
                srcRect.X = 0;

                for (int v = 0; v < vertCount; ++v)
                {
                    var ch = new Bitmap(fontCharSizePix.Width, fontCharSizePix.Height);

                    using (Graphics grD = Graphics.FromImage(ch))
                    {
                        grD.DrawImage(source, chRect, srcRect, GraphicsUnit.Pixel);
                    }

                    font.Add(ch);

                    srcRect.X += fontCharSizePix.Width + margin;
                }

                srcRect.Y += fontCharSizePix.Height + margin;
            }

            return font;
        }

        public bool Contains(OSDItem item, Point point)
        {
            return ToScreenRectangle(item).Contains(point);
        }

        /// <summary>
        /// The sky and the ground the screen is shown over, its corners rounded on <paramref name="around"/>, what is
        /// round it.
        /// </summary>
        internal void DrawSky(Graphics g, Color around)
        {
            int width = charSizePix.Width * screenSizeChar.Width, height = charSizePix.Height * screenSizeChar.Height;
            int horizon = (int) Math.Round(height * Horizon);
            using (var behind = new SolidBrush(around))
                g.FillRectangle(behind, 0, 0, width, height);

            using (var shape = Rounded(new Rectangle(0, 0, width, height), CornerRadius))
            using (var sky = new LinearGradientBrush(new Rectangle(0, -1, width, horizon + 2), SkyTop, SkyBottom,
                       LinearGradientMode.Vertical))
            using (var ground = new LinearGradientBrush(new Rectangle(0, horizon - 1, width, height - horizon + 2),
                       GroundTop, GroundBottom, LinearGradientMode.Vertical))
            {
                void Fill(Brush brush, Rectangle band)
                {
                    var state = g.Save();
                    try
                    {
                        // the straight sides on the pixels' edges, the corners smoothed
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        g.PixelOffsetMode = PixelOffsetMode.Half;
                        g.SetClip(band, CombineMode.Intersect);
                        g.FillPath(brush, shape);
                    }
                    finally
                    {
                        g.Restore(state);
                    }
                }

                Fill(sky, new Rectangle(0, 0, width, horizon));
                Fill(ground, new Rectangle(0, horizon, width, height - horizon));
            }
        }

        private static GraphicsPath Rounded(Rectangle r, int radius)
        {
            int d = radius * 2;
            var path = new GraphicsPath();
            path.AddArc(r.Left, r.Top, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        // across or down the screen from a row's or column's start, as thick as a pixel of the characters and in dashes
        // six of them long
        private void DrawMark(Graphics g, float x1, float y1, float x2, float y2)
        {
            var offset = g.PixelOffsetMode;
            float pixel = Math.Max(1f, (float) charSizePix.Width / fontCharSizePix.Width);
            try
            {
                g.PixelOffsetMode = PixelOffsetMode.Half;
                using (var pen = new Pen(MarkColor, pixel) {DashPattern = new[] {6f, 6f}})
                {
                    float x = x1 == x2 ? pixel / 2 : 0, y = y1 == y2 ? pixel / 2 : 0;
                    g.DrawLine(pen, x1 + x, y1 + y, x2 + x, y2 + y);
                }
            }
            finally
            {
                g.PixelOffsetMode = offset;
            }
        }

        internal void DrawSDBackground(Graphics g)
        {
            DrawMark(g, 0, charSizePix.Height * NtscRows, charSizePix.Width * screenSizeChar.Width, charSizePix.Height * NtscRows);
            g.DrawString("NTSC", sdNoteFont, NoteBrush, sdNoteFont.Size, charSizePix.Height * NtscRows - sdNoteFont.Size * 2);
            g.DrawString("PAL", sdNoteFont, NoteBrush, sdNoteFont.Size, charSizePix.Height * NtscRows + sdNoteFont.Size * 1.5f);
        }
        internal void DrawHDBackground(Graphics g)
        {
            DrawMark(g, 0, charSizePix.Height * DJIRows, charSizePix.Width * DJICols, charSizePix.Height * DJIRows);
            DrawMark(g, charSizePix.Width * DJICols, charSizePix.Height * DJIRows, charSizePix.Width * DJICols, 0);
            g.DrawString("50x18", hdNoteFont, NoteBrush, charSizePix.Width * DJICols - 4.5f * hdNoteFont.Size, charSizePix.Height * DJIRows - hdNoteFont.Size * 2);
            g.DrawString("60x22", hdNoteFont, NoteBrush, charSizePix.Width * screenSizeChar.Width - 4.5f * hdNoteFont.Size, charSizePix.Height * screenSizeChar.Height - hdNoteFont.Size * 2);
        }
    }
}
