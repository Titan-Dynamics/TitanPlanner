using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// A window or screen made round a map of its own, such as a survey's: the map, what the DATA map has on it too, and a
    /// pane of settings beside it (<see cref="LayOut"/>).
    /// </summary>
    public static class WindowMap
    {
        private const int Edge = 8, PaneWidth = 364;

        /// <summary>
        /// Puts the map at the left and a pane at the right, such as a tight <see cref="CardPage"/> or tabs of them, in place of
        /// what the window had.
        /// </summary>
        /// <param name="foot">A bar that stays under the pane, with what the window is for, or null.</param>
        /// <param name="numbers">A card under the map, with what the settings come to, or null.</param>
        public static void LayOut(Control window, myGMAP map, Control pane, CellBar foot = null, SettingsCard numbers = null)
        {
            Dress(map);
            window.SuspendLayout();
            window.Controls.Clear();
            var side = new Panel {Dock = DockStyle.Right, Width = PaneWidth};
            pane.Dock = DockStyle.Fill;
            side.Controls.Add(pane);
            if (foot != null)
                side.Controls.Add(foot);
            window.Controls.Add(new MapColumn(map, numbers) {Dock = DockStyle.Fill});
            window.Controls.Add(side);
            window.ResumeLayout(true);
        }

        /// <summary>Opens a window at a size, or at what the screen has room for, over the one it is opened from.</summary>
        public static void Fit(Form window, int width, int height)
        {
            var screen = Screen.FromPoint(Control.MousePosition).WorkingArea;
            window.Size = new Size(Math.Min(width, screen.Width), Math.Min(height, screen.Height));
            window.MinimumSize = new Size(Math.Min(1080, window.Width), Math.Min(560, window.Height));
            window.StartPosition = FormStartPosition.CenterParent;
        }

        // the zoom down its right edge, the scale in its corner and the imagery's attribution between them
        private static void Dress(myGMAP map)
        {
            var zoom = new MapZoom(map);
            var scale = new MapScaleBar {DrawX = Edge + 4, DrawY = Edge};
            scale.SetMapControl(map);
            map.ShowCenter = map.ShowCopyright = map.MapScaleInfoEnabled = false;
            map.OverlayPanel = new MapPanels(map, zoom);
            map.Paint += (s, e) =>
            {
                var g = e.Graphics;
                var smoothing = g.SmoothingMode;
                var text = g.TextRenderingHint;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                // grayscale: ClearType fringes on the translucent fills
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

                var size = map.ClientSize;
                zoom.Bounds = new Rectangle(size.Width - Edge - MapZoom.Width, Edge, MapZoom.Width, size.Height - Edge * 2);
                zoom.Draw(g);
                MapButton.DrawAttribution(g, map.MapProvider?.Copyright,
                    RectangleF.FromLTRB(size.Width / 2f, Edge, zoom.Bounds.Left - Edge, size.Height - Edge / 2f));
                scale.DoPaintRemote(e, map);

                g.SmoothingMode = smoothing;
                g.TextRenderingHint = text;
            };
        }

        // the map, and the numbers under it as high as they are. As a row of a page is, it is laid out again as they change
        private sealed class MapColumn : Panel, ICardRow
        {
            private readonly Control _map;
            private readonly SettingsCard _numbers;

            public MapColumn(Control map, SettingsCard numbers)
            {
                _map = map;
                _numbers = numbers;
                map.Dock = DockStyle.None;
                map.Anchor = AnchorStyles.Top | AnchorStyles.Left;
                Controls.Add(map);
                if (numbers != null)
                    Controls.Add(numbers);
            }

            public int HeightFor(int width) => Height;

            protected override void OnLayout(LayoutEventArgs e)
            {
                base.OnLayout(e);
                int wide = ClientSize.Width, high = ClientSize.Height;
                if (_numbers != null)
                {
                    int room = _numbers.HeightFor(wide - Edge * 2);
                    _numbers.SetBounds(Edge, high - Edge - room, wide - Edge * 2, room);
                    high -= room + Edge * 2;
                }

                _map.SetBounds(0, 0, wide, Math.Max(1, high));
            }
        }
    }
}
