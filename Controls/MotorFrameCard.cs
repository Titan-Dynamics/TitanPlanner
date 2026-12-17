using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// A card with a multirotor's frame seen from above: its arms, and each motor with its number, its letter and the way it
    /// turns. Those that spin are lit, and turn. While <see cref="Pick"/> is set, a click on a motor picks it.
    /// </summary>
    public sealed class MotorFrameCard : Control, ICardRow
    {
        private const int Pad = 16;

        // the letters' room around the motors, and how far from a propeller's edge one is: more over or under the way it turns
        private const int LetterRoom = 26, LetterGap = 13, LetterApart = 17;

        // no larger than this of the diagram's units; larger where motors are over one another, as that is wide and low
        private const double MostScale = 0.47, MostStacked = 0.6;

        // a frame with motors over one another is seen from behind it, this much lower than it is long, with each motor this far
        // over or under its arm: none covers another
        private const double Tilt = 0.6, Lift = 48;

        // a motor's turns a second as it is drawn: slow enough to see which way
        private const double Speed = 0.55;

        private readonly Timer _timer = new Timer {Interval = 33};
        private readonly Stopwatch _clock = new Stopwatch();
        private readonly HashSet<string> _spinning = new HashSet<string>();
        private MotorFrame _frame;
        private MotorFrame.Motor _hover;
        private string _title = "", _about = "";
        private Action<string> _pick;

        public MotorFrameCard()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            _timer.Tick += (s, e) => Invalidate();
        }

        /// <summary>The frame, or null for one there is no drawing of.</summary>
        public MotorFrame Frame
        {
            get { return _frame; }
            set
            {
                _frame = value;
                _hover = null;
                Fit();
            }
        }

        public string Title
        {
            get { return _title; }
            set
            {
                _title = value;
                Invalidate();
            }
        }

        /// <summary>A line or two under the title.</summary>
        public string About
        {
            get { return _about; }
            set
            {
                if (_about == value)
                    return;
                _about = value;
                Fit();
            }
        }

        /// <summary>Has the letter of a motor that is clicked, or null while they aren't to be.</summary>
        public Action<string> Pick
        {
            get { return _pick; }
            set
            {
                _pick = value;
                _hover = null;
                Cursor = Cursors.Default;
                Invalidate();
            }
        }

        /// <summary>The letters of the motors that spin now.</summary>
        public void Spin(IEnumerable<string> letters)
        {
            var now = letters.ToList();
            if (_spinning.SetEquals(now))
                return;

            _spinning.Clear();
            _spinning.UnionWith(now);
            _timer.Enabled = now.Count > 0;
            if (now.Count > 0)
                _clock.Start();
            else
                _clock.Reset();
            Invalidate();
        }

        // it can be another height now
        private void Fit()
        {
            for (var parent = Parent; parent is ICardRow || parent is CardPage; parent = parent.Parent)
                parent.PerformLayout();
            Invalidate();
        }

        #region Where everything is

        private int HeadHeight(int width)
        {
            // two lines for any text, so what is under it stays where it is
            return Pad + Look.Title.Height + 3 + Math.Max(Look.Text.Height * 2, CardText.Measure(_about, Look.Text, width - Pad * 2)) + 6;
        }

        private int NotesHeight => _frame == null || _frame.Notes.Count == 0 ? 0 : _frame.Notes.Count * Look.Small.Height + 8;

        private double Flat => _frame.Stacked ? Tilt : 1;

        private double Apart => _frame.Stacked ? Lift : 0;

        // how wide and high the propellers are together, in the diagram's units; flat motors have their letters all around
        private (double Width, double Height, double X, double Y, int Over) Extent()
        {
            double left = _frame.Motors.Min(a => a.X), right = _frame.Motors.Max(a => a.X);
            double top = _frame.Motors.Min(a => a.Y) * Flat, bottom = _frame.Motors.Max(a => a.Y) * Flat;
            return (right - left + MotorFrame.Propeller * 2, bottom - top + (MotorFrame.Propeller * Flat + Apart) * 2, (left + right) / 2,
                (top + bottom) / 2, _frame.Stacked ? 10 : LetterRoom);
        }

        private double ScaleFor(int width)
        {
            return Math.Min(_frame.Stacked ? MostStacked : MostScale, (width - Pad * 2 - LetterRoom * 2) / Extent().Width);
        }

        public int HeightFor(int width)
        {
            if (_frame == null)
                return Pad * 2 + Look.Title.Height + 3 + Look.Text.Height;
            var extent = Extent();
            return HeadHeight(width) + (int) (extent.Height * ScaleFor(width)) + extent.Over * 2 + NotesHeight + Pad;
        }

        // the middle of the frame, and how large it is drawn: in the middle of the room under the text
        private (PointF Middle, double Scale) Place()
        {
            var extent = Extent();
            int top = HeadHeight(Width), bottom = Height - Pad - NotesHeight;
            double scale = Math.Max(0.1, Math.Min(ScaleFor(Width), (bottom - top - extent.Over * 2) / extent.Height));
            return (new PointF((float) (Width / 2.0 - extent.X * scale), (float) ((top + bottom) / 2.0 - extent.Y * scale)), scale);
        }

        private PointF At(MotorFrame.Motor motor, PointF middle, double scale)
        {
            return new PointF((float) (middle.X + motor.X * scale), (float) (middle.Y + (motor.Y * Flat - motor.Level * Apart) * scale));
        }

        private MotorFrame.Motor MotorAt(Point point)
        {
            if (_frame == null)
                return null;

            var (middle, scale) = Place();
            double far = MotorFrame.Propeller * scale;
            return _frame.Motors.Where(a => a.Letter != null).Select(a => (Motor: a, At: At(a, middle, scale)))
                .Select(a => (a.Motor, Off: Math.Sqrt(Math.Pow(point.X - a.At.X, 2) + Math.Pow((point.Y - a.At.Y) / Flat, 2))))
                .Where(a => a.Off <= (a.Motor.Servo ? 16 : far)).OrderBy(a => a.Off).FirstOrDefault().Motor;
        }

        #endregion

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_pick == null)
                return;
            var hover = MotorAt(e.Location);
            if (hover == _hover)
                return;
            _hover = hover;
            Cursor = hover == null ? Cursors.Default : Cursors.Hand;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hover = null;
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            var motor = _pick == null || e.Button != MouseButtons.Left ? null : MotorAt(e.Location);
            if (motor != null)
                _pick(motor.Letter);
        }

        #region Drawing

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var back = Look.Surface;
            g.Clear(Parent?.BackColor ?? Look.Page);
            Look.DrawCard(g, ClientRectangle);

            int wide = Width - Pad * 2, y = Pad;
            TextRenderer.DrawText(g, _title, Look.Title, new Rectangle(Pad, y, wide, Look.Title.Height), Look.Ink, Look.OneLine);
            y += Look.Title.Height + 3;
            TextRenderer.DrawText(g, _frame == null ? "There is no drawing of this frame." : _about, Look.Text,
                new Rectangle(Pad, y, wide, HeadHeight(Width) - y), _frame != null && _pick != null ? Look.AccentOn(back) : Look.Dim(back),
                CardText.Wrapped);
            if (_frame == null)
                return;

            var (middle, scale) = Place();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            foreach (var motor in _frame.Motors.Where(a => a.Level < 0))
                DrawMotor(g, motor, At(motor, middle, scale), scale, back);
            DrawFrame(g, middle, (float) scale, back);
            foreach (var motor in _frame.Motors.Where(a => a.Level >= 0))
                DrawMotor(g, motor, At(motor, middle, scale), scale, back);

            for (int i = 0; i < _frame.Notes.Count; i++)
                Look.DrawText(g, _frame.Notes[i], Look.Small, Look.Dim(back),
                    new Rectangle(0, Height - Pad - (_frame.Notes.Count - i) * Look.Small.Height, Width, Look.Small.Height),
                    TextFormatFlags.HorizontalCenter);
        }

        // its arms, and its body with the nose
        private void DrawFrame(Graphics g, PointF middle, float scale, Color back)
        {
            var line = Look.Blend(back, Look.Ink, 0.3);
            PointF On(double x, double y) => new PointF((float) (middle.X + x * scale), (float) (middle.Y + y * Flat * scale));

            using (var arm = new Pen(line, Math.Max(3, 11 * scale)) {StartCap = LineCap.Round, EndCap = LineCap.Round})
            {
                foreach (var (x1, y1, x2, y2) in _frame.Arms)
                    g.DrawLine(arm, On(x1, y1), On(x2, y2));
                // from the motor over an arm to the one under it
                foreach (var motor in _frame.Motors.Where(a => a.Level > 0))
                {
                    var end = On(motor.X, motor.Y);
                    float far = (float) (Apart * scale);
                    g.DrawLine(arm, end.X, end.Y - far, end.X, end.Y + far - HubFor(scale) - arm.Width / 2);
                }
            }

            var body = new[] {On(-42, 60), On(-42, -36), On(0, -70), On(42, -36), On(42, 60)};
            using (var fill = new SolidBrush(Look.Blend(back, Look.Ink, 0.1)))
            using (var edge = new Pen(line, 2) {LineJoin = LineJoin.Round})
            {
                g.FillPolygon(fill, body);
                g.DrawPolygon(edge, body);
                g.DrawLine(edge, On(-16, -30), On(16, -30));
            }
        }

        // the disc with a motor's number
        private static float HubFor(double scale)
        {
            return Math.Max(10, (float) (MotorFrame.Propeller * scale * 0.32));
        }

        private void DrawMotor(Graphics g, MotorFrame.Motor motor, PointF at, double scale, Color back)
        {
            bool spins = motor.Letter != null && _spinning.Contains(motor.Letter), lit = spins || motor == _hover;
            var color = lit ? Look.AccentOn(back) : Look.Blend(back, Look.Ink, 0.5);
            float hub = HubFor(scale);
            if (!motor.Servo)
                DrawPropeller(g, motor, at, (float) (MotorFrame.Propeller * scale), spins, color, back);

            using (var fill = new SolidBrush(spins ? Look.Accent : Look.Blend(back, Look.Ink, 0.2)))
            using (var edge = new Pen(color, 1.5f))
            {
                var r = new RectangleF(at.X - hub, at.Y - hub, hub * 2, hub * 2);
                if (motor.Servo)
                    g.FillRectangle(fill, r.X, r.Y, r.Width, r.Height);
                else
                    g.FillEllipse(fill, r);
                if (motor.Servo)
                    g.DrawRectangle(edge, r.X, r.Y, r.Width, r.Height);
                else if (lit)
                    g.DrawEllipse(edge, r);
            }

            Centered(g, motor.Number, Look.Strong, at, spins ? Look.OnAccent : Look.Ink);
            if (motor.Letter != null)
                Centered(g, motor.Letter, Look.Title, LetterAt(motor, at, scale), lit ? color : Look.Ink);
        }

        // away from the frame's middle, or beside it where motors are over one another: at the side clear of the others
        private PointF LetterAt(MotorFrame.Motor motor, PointF at, double scale)
        {
            double far = MotorFrame.Propeller * scale;
            if (motor.Servo)
                return new PointF(at.X + HubFor(scale) + LetterGap, at.Y);
            if (!_frame.Stacked)
            {
                double off = Math.Max(1, Math.Sqrt(motor.X * motor.X + motor.Y * motor.Y));
                double gap = far + (Math.Abs(motor.X) < off / 4 && motor.Turns != Turning.Either ? LetterApart : LetterGap);
                return new PointF((float) (at.X + motor.X / off * gap), (float) (at.Y + motor.Y / off * gap));
            }

            // one between two is nearer to its own
            float way = motor.X >= -1 ? 1 : -1, side = way * (float) (far + LetterGap), other = -way * (float) (far + LetterGap - 4);
            bool taken = _frame.Motors.Any(a =>
            {
                double across = (a.X - motor.X) * scale - side, down = ((a.Y - motor.Y) * Flat - (a.Level - motor.Level) * Apart) * scale;
                return a.X != motor.X && Math.Abs(across) < far + 8 && Math.Abs(down) < far * Flat + 14;
            });
            return new PointF(at.X + (taken ? other : side), at.Y);
        }

        // the circle it goes round in, in two arrows the way it turns
        private void DrawPropeller(Graphics g, MotorFrame.Motor motor, PointF at, float far, bool spins, Color color, Color back)
        {
            var name = motor.Turns == Turning.Clockwise ? "CW" : motor.Turns == Turning.Counterclockwise ? "CCW" : "";
            // written in it, at the top of one in front and the bottom of one behind, and not while it goes round
            bool under = _frame.Stacked ? motor.Level < 0 || motor.Level == 0 && motor.Y > 0 : motor.Y > 0;
            bool named = name.Length > 0 && !spins;
            double gap = named ? Math.Asin(Math.Min(0.9, (Look.WidthOf(name, Look.Small) / 2.0 + 4) / far)) * 180 / Math.PI : 0;
            float way = motor.Turns == Turning.Counterclockwise ? -1 : 1;
            float turned = spins ? (float) (_clock.Elapsed.TotalSeconds * Speed * 360 % 360) * way : 0;

            var was = g.Save();
            g.TranslateTransform(at.X, at.Y);
            g.ScaleTransform(1, (float) Flat);
            using (var disc = new SolidBrush(spins ? Look.Blend(back, Look.Accent, 0.28) : Look.Blend(back, Look.Ink, 0.06)))
                g.FillEllipse(disc, -far * 0.8f, -far * 0.8f, far * 1.6f, far * 1.6f);

            using (var pen = new Pen(color, 2.2f))
            using (var head = new SolidBrush(color))
            {
                var circle = new RectangleF(-far, -far, far * 2, far * 2);
                if (motor.Turns == Turning.Either)
                    g.DrawEllipse(pen, circle);

                for (int half = 0; half < (motor.Turns == Turning.Either ? 0 : 2); half++)
                {
                    // over the top and under the bottom, from 6 degrees past one side to 14 before the other
                    const float length = 160;
                    float start = (way > 0 ? 186 : 354) + half * 180 + turned, end = start + way * length;
                    if (named && half == 1 == under)
                    {
                        float before = length / 2 + 4 - (float) gap, after = length / 2 - 4 - (float) gap;
                        g.DrawArc(pen, circle, start, way * before);
                        g.DrawArc(pen, circle, end, -way * after);
                    }
                    else
                    {
                        g.DrawArc(pen, circle, start, way * length);
                    }

                    // the arrow's head, at its end
                    float point = Math.Max(7, far * 0.2f), wide = point * 0.55f;
                    double tip = (end + way * point / far * 180 / Math.PI) * Math.PI / 180, foot = end * Math.PI / 180;
                    g.FillPolygon(head, new[]
                    {
                        new PointF((float) (Math.Cos(tip) * far), (float) (Math.Sin(tip) * far)),
                        new PointF((float) (Math.Cos(foot) * (far + wide)), (float) (Math.Sin(foot) * (far + wide))),
                        new PointF((float) (Math.Cos(foot) * (far - wide)), (float) (Math.Sin(foot) * (far - wide)))
                    });
                }
            }

            g.Restore(was);
            if (named)
                Centered(g, name, Look.Small, new PointF(at.X, at.Y + (under ? far : -far) * (float) Flat), color);
        }

        private static void Centered(Graphics g, string text, Font font, PointF at, Color color)
        {
            TextRenderer.DrawText(g, text, font, new Rectangle((int) Math.Round(at.X) - 30, (int) Math.Round(at.Y) - 10, 60, 20), color,
                Look.OneLine | TextFormatFlags.HorizontalCenter);
        }

        #endregion

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _timer.Dispose();
            base.Dispose(disposing);
        }
    }
}
