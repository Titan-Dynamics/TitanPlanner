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
    /// The joystick on the main toolbar, beside the GPS: a round button shown while a joystick is plugged in, its controller
    /// gray, or in the theme's accent while it is enabled. Clicked or right-clicked, a menu to enable or disable it and to
    /// open its settings (the joystick window), through the same ToolbarIconMenu as the GPS.
    /// </summary>
    public class ToolStripJoystickButton : ToolStripControlHost
    {
        // round, so a little larger than the screen buttons' square 32 px pictures to look as large
        private const int Diameter = 36;
        private const int IconSize = 24;

        // how far over the middle of the bar the middle of those pictures is, for their names under them. The bar puts each
        // item in its middle, whatever its margins, so the button has the room to be drawn this much higher in
        private const int Raise = 8;
        private static readonly Size Box = new Size(Diameter, Diameter + 2 * Raise);

        private readonly Circle circle;
        private readonly ToolbarIconMenu menu;

        public ToolStripJoystickButton() : base(new Circle())
        {
            circle = (Circle)Control;
            circle.Size = Box;
            menu = new ToolbarIconMenu(circle, FillMenu);

            AutoSize = false;
            Size = Box;
            Margin = new Padding(8, 0, 0, 0);
            Padding = Padding.Empty;
            Name = "toolStripJoystick";
            Available = false;

            JoystickDevices.Listed += devices => ShowState();
            JoystickBase.EnabledChanged += joystick => ShowStateFromAnyThread();
        }

        public override Size GetPreferredSize(Size constrainingSize)
        {
            return Box;
        }

        /// <summary>
        /// Whether it is beside the screen buttons, level with their pictures; else it is in the middle of the bar, as the
        /// vehicle's controls are.
        /// </summary>
        public bool BesideScreens
        {
            get => circle.Raised;
            set
            {
                if (circle.Raised == value)
                    return;

                circle.Raised = value;
                circle.Invalidate();
            }
        }

        /// <summary>
        /// Whether the joystick is enabled (sending to the vehicle).
        /// </summary>
        private static bool JoystickEnabled => MainV2.joystick != null && MainV2.joystick.enabled;

        private void ShowStateFromAnyThread()
        {
            // through the bar: the button has no window until it is first shown
            Control target = Owner ?? (Control)circle;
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
            if (circle.On != enabled)
            {
                circle.On = enabled;
                circle.Invalidate();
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
            if (circle.IsHandleCreated && !circle.IsDisposed)
                circle.BeginInvoke(action);
            else
                action();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                menu.Dispose();

            base.Dispose(disposing);
        }

        /// <summary>
        /// The button, drawn on the bar: the controller on a faint disc in a gray ring, in the accent while the joystick is
        /// enabled and gray while it isn't. Lighter under the pointer.
        /// </summary>
        private sealed class Circle : Control
        {
            // the ring's width
            private const float Ring = 1.5f;

            // the controller in each color it has been drawn in
            private readonly Dictionary<Color, Bitmap> icons = new Dictionary<Color, Bitmap>();
            private bool hover;

            /// <summary>Whether the joystick is enabled.</summary>
            public bool On;

            /// <summary>Whether it is drawn at the top of its box, not in the middle.</summary>
            public bool Raised;

            public Circle()
            {
                SetStyle(ControlStyles.SupportsTransparentBackColor | ControlStyles.UserPaint | ControlStyles.ResizeRedraw |
                         ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
                SetStyle(ControlStyles.Selectable, false);
                // the bar's color round it
                BackColor = Color.Transparent;
            }

            protected override void OnMouseEnter(EventArgs e)
            {
                base.OnMouseEnter(e);
                hover = true;
                Invalidate();
            }

            protected override void OnMouseLeave(EventArgs e)
            {
                base.OnMouseLeave(e);
                hover = false;
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);

                var back = Look.Behind(this);
                var fill = Look.Blend(back, Look.Ink, hover ? 0.16 : 0.08);
                var glyph = On ? Look.Accent : Look.Blend(back, Look.Ink, hover ? 0.9 : 0.7);

                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                int top = Raised ? 0 : Raise;
                var circle = new RectangleF(Ring / 2, top + Ring / 2, Diameter - Ring, Diameter - Ring);
                using (var brush = new SolidBrush(fill))
                    g.FillEllipse(brush, circle);
                using (var pen = new Pen(Look.Blend(back, Look.Ink, hover ? 0.55 : 0.35), Ring))
                    g.DrawEllipse(pen, circle);

                if (!icons.TryGetValue(glyph, out var icon))
                    icons[glyph] = icon = JoystickIcon.Create(IconSize, glyph);
                g.PixelOffsetMode = PixelOffsetMode.None;
                g.DrawImageUnscaled(icon, (Diameter - IconSize) / 2, top + (Diameter - IconSize) / 2);
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    foreach (var icon in icons.Values)
                        icon.Dispose();
                    icons.Clear();
                }

                base.Dispose(disposing);
            }
        }
    }

    /// <summary>
    /// A game controller drawn filled in one color, as the toolbar's GPS icon is.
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

        // the controller in the icon's 100 by 100 box: across it, in the middle of its height
        private const float Left = 2, Scale = 0.96f, Top = (100 - 65.5f * Scale) / 2;

        // the plus's width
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
            {
                // the body, filled, as the GPS's satellite is
                using (var body = new GraphicsPath())
                {
                    body.AddClosedCurve(outline.ToArray(), 0.5f);
                    g.FillPath(brush, body);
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
