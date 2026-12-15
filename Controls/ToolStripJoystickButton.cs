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
    /// A wired game controller drawn as line art in one color, as the toolbar's GPS icon is.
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

        // the outline's width, and the cable's
        private const float Stroke = 6;

        private static void Draw(Graphics g, Color color)
        {
            using (var brush = new SolidBrush(color))
            using (var pen = new Pen(color, Stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                // the outline: the body filled, then its inside cleared, a stroke's width in
                using (var body = Body(0))
                    g.FillPath(brush, body);

                var compositing = g.CompositingMode;
                g.CompositingMode = CompositingMode.SourceCopy;
                using (var clear = new SolidBrush(Color.Transparent))
                using (var inside = Body(Stroke))
                    g.FillPath(clear, inside);
                g.CompositingMode = compositing;

                // the cable out of the top, from a little strain relief
                g.FillRectangle(brush, 44, 31, 12, 9);
                using (var cable = new GraphicsPath())
                {
                    cable.AddBezier(50, 33, 50, 18, 68, 22, 68, 8);
                    g.DrawPath(pen, cable);
                }

                // the d-pad on the left
                g.FillRectangle(brush, 16, 54.5f, 20, 6);
                g.FillRectangle(brush, 23, 47.5f, 6, 20);

                // two buttons on the right
                g.FillEllipse(brush, 64, 49, 11, 11);
                g.FillEllipse(brush, 74, 58, 11, 11);
            }
        }

        /// <summary>
        /// The controller's shape, inset by the given amount: a rounded bar across, and a grip under each end.
        /// </summary>
        private static GraphicsPath Body(float inset)
        {
            var path = new GraphicsPath(FillMode.Winding);

            // the bar across
            var bar = RectangleF.FromLTRB(2 + inset, 37 + inset, 98 - inset, 77 - inset);
            var radius = Math.Max(1, 20 - inset);
            path.AddArc(bar.Left, bar.Top, radius * 2, radius * 2, 180, 90);
            path.AddArc(bar.Right - radius * 2, bar.Top, radius * 2, radius * 2, 270, 90);
            path.AddArc(bar.Right - radius * 2, bar.Bottom - radius * 2, radius * 2, radius * 2, 0, 90);
            path.AddArc(bar.Left, bar.Bottom - radius * 2, radius * 2, radius * 2, 90, 90);
            path.CloseFigure();

            // the grips
            path.AddEllipse(RectangleF.FromLTRB(2 + inset, 56 + inset, 42 - inset, 97 - inset));
            path.AddEllipse(RectangleF.FromLTRB(58 + inset, 56 + inset, 98 - inset, 97 - inset));
            return path;
        }
    }
}
