using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using MissionPlanner.Controls;
using MissionPlanner.Controls.Logs;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    // the page as a card for each calibration, under the designer's titles; the full one has the six positions in a grid,
    // the one the vehicle asks for lit
    public partial class ConfigAccelerometerCalibration
    {
        // in the order the vehicle asks for them (its numbers, from 1), with their pictures in Resources
        private static readonly Dictionary<MAVLink.ACCELCAL_VEHICLE_POS, (string Name, string Picture)> Positions =
            new Dictionary<MAVLink.ACCELCAL_VEHICLE_POS, (string, string)>
            {
                {MAVLink.ACCELCAL_VEHICLE_POS.LEVEL, ("Level", "acc_flat.png")},
                {MAVLink.ACCELCAL_VEHICLE_POS.LEFT, ("Left side", "acc_left.png")},
                {MAVLink.ACCELCAL_VEHICLE_POS.RIGHT, ("Right side", "acc_right.png")},
                {MAVLink.ACCELCAL_VEHICLE_POS.NOSEDOWN, ("Nose down", "acc_nose_down.png")},
                {MAVLink.ACCELCAL_VEHICLE_POS.NOSEUP, ("Nose up", "acc_nose_up.png")},
                {MAVLink.ACCELCAL_VEHICLE_POS.BACK, ("Upside down", "acc_upside_down.png")}
            };

        // the words the vehicle names them by, in the same order, where it doesn't ask for them by number
        private static readonly string[] Said = {"level", "left", "right", "nose down", "nose up", "back"};

        private ActionCard _full, _level, _simple;
        private PositionGrid _grid;
        private string _start;

        private void BuildPage()
        {
            // as wide as either of its texts
            _start = BUT_calib_accell.Text;
            BUT_calib_accell.Size = new Size(Math.Max(120, Math.Max(Look.ButtonWidth(_start), Look.ButtonWidth(Strings.Click_when_Done))), 28);
            // of less weight than the full one's
            BUT_level = Second(BUT_level, BUT_level_Click);
            BUT_simpleAccelCal = Second(BUT_simpleAccelCal, BUT_simpleAccelCal_Click);

            _full = new ActionCard(groupBoxAccelCal.Text, "Hold the vehicle in six positions", 0, BUT_calib_accell);
            _level = new ActionCard(groupBoxLevel.Text, "Set the vehicle's level attitude", 0, BUT_level);
            _simple = new ActionCard(groupBoxSimple.Text, "For a vehicle too large to turn over", 0, BUT_simpleAccelCal);

            var positions = Positions.OrderBy(a => (int) a.Key).Select(a => a.Value).ToArray();
            var pictures = positions.Select(a => Load(a.Picture)).ToArray();
            _grid = new PositionGrid(pictures, positions.Select(a => a.Name).ToArray());
            _full.Body = _grid;

            var page = new CardPage(label5.Text, "Calibrate the accelerometers and level");
            page.Add(_full, 20);
            page.Add(_level);
            page.Add(_simple);
            Controls.Clear();
            Controls.Add(page);

            _watch.Tick += (s, e) => Watch();
            Disposed += (s, e) =>
            {
                _watch.Dispose();
                foreach (var picture in pictures)
                    picture?.Dispose();
            };
        }

        private static Image Load(string file)
        {
            var path = Path.Combine(Application.StartupPath, "Resources", file);
            try
            {
                return File.Exists(path) ? Image.FromFile(path) : null;
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                return null;
            }
        }

        private static SecondaryButton Second(MyButton button, EventHandler click)
        {
            var second = ActionCard.Button<SecondaryButton>(button.Text, () => click(button, EventArgs.Empty));
            second.Width = Math.Max(second.Width, Look.ButtonWidth(button.Text));
            return second;
        }

        // one at a time: the others are off while one runs
        private void ShowRunning(ActionCard running)
        {
            foreach (var card in new[] {_full, _level, _simple})
                card.Enabled = running == null || card == running;
            BUT_calib_accell.Enabled = BUT_level.Enabled = BUT_simpleAccelCal.Enabled = running == null;
        }

        // the position the vehicle asks for, lit, and what is going on with it
        private void ShowPosition(MAVLink.ACCELCAL_VEHICLE_POS position, string how = null)
        {
            _grid.Lit = (int) position - 1;
            _full.SetResult(how, StatusTone.Info);
        }

        // what is going on, with no position asked for by number: the one the vehicle names in its own words is lit
        private void ShowStep(string text)
        {
            var said = text?.ToLowerInvariant() ?? "";
            _grid.Lit = Array.FindIndex(Said, a => said.Contains(a));
            _full.SetResult(text, StatusTone.Info);
        }

        /// <summary>
        /// The six positions, three to a row, each its picture over its name: the one the vehicle asks for lit, the rest
        /// faint, as they all are while none is asked for.
        /// </summary>
        private sealed class PositionGrid : Control, ICardRow
        {
            private const int Gap = 12, Pad = 18, PictureHeight = 150, NameGap = 8;

            // gray, and faint
            private static readonly ColorMatrix Faint = new ColorMatrix(new[]
            {
                new[] {0.3f, 0.3f, 0.3f, 0, 0},
                new[] {0.59f, 0.59f, 0.59f, 0, 0},
                new[] {0.11f, 0.11f, 0.11f, 0, 0},
                new[] {0, 0, 0, 0.3f, 0},
                new[] {0, 0, 0, 0, 1f}
            });

            private readonly Image[] _pictures;
            private readonly Rectangle[] _content;
            private readonly string[] _names;
            private int _lit = -1;

            public PositionGrid(Image[] pictures, string[] names)
            {
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                         ControlStyles.ResizeRedraw, true);
                SetStyle(ControlStyles.Selectable, false);
                _pictures = pictures;
                _names = names;
                // the pictures have room round them: without it, they fill their tiles
                _content = pictures.Select(ContentOf).ToArray();
            }

            /// <summary>The one lit, from 0; -1 for none.</summary>
            public int Lit
            {
                get { return _lit; }
                set
                {
                    if (_lit == value)
                        return;
                    _lit = value;
                    Invalidate();
                }
            }

            private static int TileHeight => Pad + PictureHeight + NameGap + Look.Text.Height + Pad;

            public int HeightFor(int width)
            {
                return TileHeight * 2 + Gap;
            }

            protected override void OnEnabledChanged(EventArgs e)
            {
                base.OnEnabledChanged(e);
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                var back = Parent?.BackColor ?? Look.Surface;
                g.Clear(back);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                int wide = (Width - Gap * 2) / 3;
                for (int i = 0; i < _names.Length; i++)
                {
                    bool lit = i == _lit && Enabled;
                    var tile = new Rectangle(i % 3 * (wide + Gap), i / 3 * (TileHeight + Gap), wide, TileHeight);
                    Flat.FillFace(g, tile, lit ? Look.Blend(back, Look.Accent, 0.14) : Look.Blend(back, Look.Ink, 0.04));
                    if (lit)
                        Flat.DrawEdge(g, tile, Look.Accent, 2);
                    var box = new Rectangle(tile.X + Pad, tile.Y + Pad, Math.Max(1, tile.Width - Pad * 2), PictureHeight);
                    if (_pictures[i] != null)
                        DrawPicture(g, _pictures[i], _content[i], box, lit);
                    TextRenderer.DrawText(g, _names[i], lit ? Look.Strong : Look.Text,
                        new Rectangle(tile.X, box.Bottom + NameGap, tile.Width, Look.Text.Height),
                        lit ? Look.Ink : Look.Blend(back, Look.Ink, 0.45),
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
                }
            }

            // the part of the picture with something in it, as large as fits the box
            private static void DrawPicture(Graphics g, Image picture, Rectangle content, Rectangle box, bool lit)
            {
                float scale = Math.Min((float) box.Width / content.Width, (float) box.Height / content.Height);
                int wide = (int) (content.Width * scale), high = (int) (content.Height * scale);
                var to = new Rectangle(box.X + (box.Width - wide) / 2, box.Y + (box.Height - high) / 2, wide, high);
                using (var attributes = new ImageAttributes())
                {
                    if (!lit)
                        attributes.SetColorMatrix(Faint);
                    g.DrawImage(picture, to, content.X, content.Y, content.Width, content.Height, GraphicsUnit.Pixel, attributes);
                }
            }

            // where a picture isn't see-through
            private static Rectangle ContentOf(Image picture)
            {
                if (picture == null)
                    return Rectangle.Empty;
                var all = new Rectangle(Point.Empty, picture.Size);
                if (!(picture is Bitmap bitmap))
                    return all;

                var data = bitmap.LockBits(all, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                try
                {
                    var row = new byte[all.Width * 4];
                    int left = all.Width, top = all.Height, right = -1, bottom = -1;
                    for (int y = 0; y < all.Height; y++)
                    {
                        Marshal.Copy(data.Scan0 + y * data.Stride, row, 0, row.Length);
                        for (int x = 0; x < all.Width; x++)
                        {
                            if (row[x * 4 + 3] < 24)
                                continue;
                            left = Math.Min(left, x);
                            right = Math.Max(right, x);
                            top = Math.Min(top, y);
                            bottom = Math.Max(bottom, y);
                        }
                    }

                    return right < 0 ? all : Rectangle.FromLTRB(left, top, right + 1, bottom + 1);
                }
                finally
                {
                    bitmap.UnlockBits(data);
                }
            }
        }
    }
}
