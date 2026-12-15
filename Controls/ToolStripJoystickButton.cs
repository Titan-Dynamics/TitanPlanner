using MissionPlanner.Joystick;
using MissionPlanner.Utilities;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// The joystick on the main toolbar, beside the GPS: shown while a joystick is plugged in, white (the theme's text
    /// color on a light theme), orange while enabled. Clicked or right-clicked, a menu to enable or disable it and to open
    /// its settings (the joystick window), through the same ToolbarIconMenu as the GPS.
    /// </summary>
    public class ToolStripJoystickButton : ToolStripControlHost
    {
        // the GPS icon's box beside it, and the controller in it as large as the satellite in that one (the satellite
        // fills 95 of its picture's 128 pixels, the controller its whole square)
        private const int BoxSize = 28;
        private const int IconSize = 22;

        // Titan's orange, the theme's accent
        private static readonly Color EnabledColor = Color.FromArgb(0xFF, 0x91, 0x1B);

        private readonly PictureBox picture;
        private readonly ToolbarIconMenu menu;
        private Color iconColor = Color.Empty;

        // the icon in each color it has been shown in
        private readonly Dictionary<Color, Bitmap> icons = new Dictionary<Color, Bitmap>();

        public ToolStripJoystickButton() : base(new PictureBox())
        {
            picture = (PictureBox)Control;
            picture.Size = new Size(BoxSize, BoxSize);
            picture.SizeMode = PictureBoxSizeMode.CenterImage;
            picture.BackColor = Color.Transparent;
            menu = new ToolbarIconMenu(picture, FillMenu);

            AutoSize = false;
            Size = new Size(BoxSize, BoxSize);
            Margin = new Padding(6, 0, 0, 0);
            Padding = Padding.Empty;
            Name = "toolStripJoystick";
            Available = false;

            JoystickDevices.Listed += devices => ShowState();
            JoystickBase.EnabledChanged += joystick => ShowStateFromAnyThread();
        }

        public override Size GetPreferredSize(Size constrainingSize)
        {
            return new Size(BoxSize, BoxSize);
        }

        /// <summary>
        /// Whether the joystick is enabled (sending to the vehicle).
        /// </summary>
        private static bool JoystickEnabled => MainV2.joystick != null && MainV2.joystick.enabled;

        private void ShowStateFromAnyThread()
        {
            // through the bar: the picture has no window until it is first shown
            Control target = Owner ?? (Control)picture;
            try
            {
                if (target.IsHandleCreated && !target.IsDisposed)
                {
                    if (target.InvokeRequired)
                        target.BeginInvoke((Action)ShowState);
                    else
                        ShowState();
                }
            }
            catch (InvalidOperationException)
            {
                // closing
            }
        }

        /// <summary>
        /// Shown while a joystick is plugged in (or enabled), in the color of its state.
        /// </summary>
        public void ShowState()
        {
            var enabled = JoystickEnabled;

            var color = enabled ? EnabledColor : ThemeManager.IsDarkTheme ? Color.White : ThemeManager.TextColor;
            if (color != iconColor || picture.Image == null)
            {
                iconColor = color;
                if (!icons.TryGetValue(color, out var icon))
                    icons[color] = icon = JoystickIcon.Create(IconSize, color);
                picture.Image = icon;
            }

            // Available, the item's own: Visible reads false while the bar is hidden
            var show = enabled || JoystickDevices.Current.Count > 0;
            if (Available != show)
                Available = show;
        }

        /// <summary>
        /// The menu: Enable (Disable while enabled) and Settings.
        /// </summary>
        private void FillMenu(ContextMenuStrip strip)
        {
            strip.Items.Add(new ToolStripMenuItem(JoystickEnabled ? "Disable" : "Enable", null,
                (s, e) => RunLater(() =>
                {
                    JoystickSetup.ToggleEnabled();
                    ShowState();
                })));
            strip.Items.Add(new ToolStripMenuItem("Settings", null, (s, e) => RunLater(JoystickSetup.Open)));
        }

        // after the menu has closed, so a message box or window it opens isn't under it
        private void RunLater(Action action)
        {
            if (picture.IsHandleCreated && !picture.IsDisposed)
                picture.BeginInvoke(action);
            else
                action();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                menu.Dispose();

                picture.Image = null;
                foreach (var icon in icons.Values)
                    icon.Dispose();
                icons.Clear();
            }

            base.Dispose(disposing);
        }
    }

    /// <summary>
    /// A wired game controller drawn filled in one color, as the toolbar's GPS icon is.
    /// </summary>
    public static class JoystickIcon
    {
        // drawn this many times larger, then scaled down, for smooth edges
        private const int Supersample = 4;

        public static Bitmap Create(int size, Color color)
        {
            var big = size * Supersample;
            using (var large = new Bitmap(big, big))
            {
                using (var g = Graphics.FromImage(large))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);
                    // laid out in a 100 by 100 box
                    g.ScaleTransform(big / 100f, big / 100f);
                    Draw(g, color);
                }

                var icon = new Bitmap(size, size);
                using (var g = Graphics.FromImage(icon))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.CompositingQuality = CompositingQuality.HighQuality;
                    g.Clear(Color.Transparent);
                    g.DrawImage(large, new Rectangle(0, 0, size, size));
                }

                return icon;
            }
        }

        // the outline's left half, in a controller 100 wide and 65.5 tall, from the middle of its top round to the
        // middle of its bottom (the right half is its mirror): a gamepad's shoulders, its grips and the arch between them
        private static readonly PointF[] LeftHalf =
        {
            new PointF(42, 5.8f), new PointF(34, 1.7f), new PointF(26, 0), new PointF(18, 1.4f), new PointF(11, 5.8f),
            new PointF(5.6f, 13.1f), new PointF(2.8f, 22.9f), new PointF(0.9f, 32.8f), new PointF(0, 44),
            new PointF(1.6f, 55.7f), new PointF(5, 62.2f), new PointF(11, 65.5f), new PointF(18, 64.1f),
            new PointF(26, 58.8f), new PointF(32, 52.7f), new PointF(38, 47.4f), new PointF(44, 45.8f),
        };

        // the controller in the icon's 100 by 100 box: across it, at its bottom, under the cable
        private const float Left = 2, Top = 35, Scale = 0.96f;

        // the cable's width, and the plus's
        private const float Stroke = 6;

        // the buttons, smaller than a gamepad's so that four stay apart at the toolbar's size
        private const float ButtonSize = 7;

        private static PointF At(float x, float y)
        {
            return new PointF(Left + x * Scale, Top + y * Scale);
        }

        private static void Draw(Graphics g, Color color)
        {
            var outline = new List<PointF> { At(50, 7.5f) };
            foreach (var point in LeftHalf)
                outline.Add(At(point.X, point.Y));
            outline.Add(At(50, 45.8f));
            for (var i = LeftHalf.Length - 1; i >= 0; i--)
                outline.Add(At(100 - LeftHalf[i].X, LeftHalf[i].Y));

            using (var brush = new SolidBrush(color))
            using (var pen = new Pen(color, Stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                // the body, filled, as the GPS's satellite is
                using (var body = new GraphicsPath())
                {
                    body.AddClosedCurve(outline.ToArray(), 0.5f);
                    g.FillPath(brush, body);
                }

                // the cable, out of the middle of the top
                var start = At(50, 12);
                var end = new PointF(68, 5);
                using (var cable = new GraphicsPath())
                {
                    cable.AddBezier(start, new PointF(start.X, 22), new PointF(end.X, 20), end);
                    g.DrawPath(pen, cable);
                }

                // the plus on the left and four buttons on the right, cut out of it
                var compositing = g.CompositingMode;
                g.CompositingMode = CompositingMode.SourceCopy;
                using (var clear = new SolidBrush(Color.Transparent))
                using (var clearPen = new Pen(Color.Transparent, Stroke * Scale)
                           { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    // 23.5 across, round-ended
                    var arm = (23.5f - Stroke) / 2;
                    g.DrawLine(clearPen, At(25 - arm, 24.3f), At(25 + arm, 24.3f));
                    g.DrawLine(clearPen, At(25, 24.3f - arm), At(25, 24.3f + arm));

                    var radius = ButtonSize * Scale / 2;
                    foreach (var button in new[] { At(74, 15.5f), At(65.3f, 24.3f), At(82.7f, 24.3f), At(74, 33.1f) })
                        g.FillEllipse(clear, button.X - radius, button.Y - radius, radius * 2, radius * 2);
                }

                g.CompositingMode = compositing;
            }
        }
    }
}
