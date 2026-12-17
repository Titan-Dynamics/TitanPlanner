using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using System.Xml.Linq;
using log4net;
using MissionPlanner.Utilities;
using Matrix = System.Drawing.Drawing2D.Matrix;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// A small drawing of a multirotor seen from above, its front at the top: its arms, and each motor's number and which way
    /// it turns. Where they are is read from ArduPilot's diagram of the frame (<see cref="MotorFrameImages"/>), which has too
    /// much in it to be small; the look is that of the app's pictures of vehicles.
    /// </summary>
    public sealed class FrameDiagram
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        // a motor turning clockwise, one turning counterclockwise and one that can turn either way
        private static readonly Color Clockwise = Color.FromArgb(0x92, 0xC0, 0x3E), Counterclockwise = Color.FromArgb(0x26, 0xAA, 0xE1),
            Either = Color.FromArgb(0x9A, 0x9A, 0x9A);

        // a prop's radius and the lines' width in the diagram's units, and the body's outline about the middle
        private const float Prop = 92, Stroke = 13;

        private static readonly PointF[] Body =
            {new PointF(-30, 44), new PointF(-30, -22), new PointF(0, -54), new PointF(30, -22), new PointF(30, 44)};

        private static readonly Dictionary<(int, int), FrameDiagram> Known = new Dictionary<(int, int), FrameDiagram>();

        private sealed class Motor
        {
            public PointF At;
            public Matrix View;
            public Color Color;
            public string Number;
            public bool Under, Over;
        }

        private readonly List<(PointF From, PointF To)> _arms;
        private readonly List<Motor> _motors = new List<Motor>();
        private readonly Matrix _view = new Matrix();

        /// <summary>The frame's, by its class and type as the vehicle's parameters have them, or null where there is none.</summary>
        public static FrameDiagram Of(int frameClass, int frameType)
        {
            if (Known.TryGetValue((frameClass, frameType), out var known))
                return known;

            FrameDiagram diagram = null;
            try
            {
                // the copy that comes with the app: a newer one from the documentation can be made in another way
                if (MotorFrameImages.TryGetFileName(frameClass, frameType, out var name))
                {
                    var path = Path.Combine(MotorFrameImages.ShippedDirectory, name);
                    if (File.Exists(path))
                        diagram = new FrameDiagram(XDocument.Load(path));
                }
            }
            catch (Exception ex)
            {
                log.Error(ex);
            }

            return Known[(frameClass, frameType)] = diagram;
        }

        private FrameDiagram(XDocument svg)
        {
            var numbers = Layer(svg, "layer-motor-numbers").Where(a => a.Name.LocalName == "text").ToList();
            foreach (var motor in Layer(svg, "layer-motors").Where(a => a.Name.LocalName == "use"))
            {
                // what turns, not the tail's servo or the body
                var what = motor.Attributes().First(a => a.Name.LocalName == "href").Value;
                if (!Regex.IsMatch(what, "^#(CW|CCW|NYT)"))
                    continue;

                string level = Level(motor);
                _motors.Add(new Motor
                {
                    At = new PointF(Number(motor, "x"), Number(motor, "y")), View = ViewOf(motor), Under = level == "bottom", Over = level == "top",
                    Color = what.StartsWith("#CW") ? Clockwise : what.StartsWith("#CCW") ? Counterclockwise : Either,
                    Number = numbers.FirstOrDefault(a => Level(a) == level && (string) a.Attribute("x") == (string) motor.Attribute("x") &&
                                                         (string) a.Attribute("y") == (string) motor.Attribute("y"))?.Value ?? ""
                });
            }

            var lines = Layer(svg, "layer-frame").Concat(Layer(svg, "layer-frame-3d")).Where(a => a.Name.LocalName == "line").ToList();
            if (lines.Count > 0)
                _view = ViewOf(lines[0]);
            _arms = lines.Select(a => (new PointF(Number(a, "x1"), Number(a, "y1")), new PointF(Number(a, "x2"), Number(a, "y2")))).ToList();
        }

        private static IEnumerable<XElement> Layer(XDocument svg, string id)
        {
            return svg.Descendants().Where(a => (string) a.Attribute("id") == id).Descendants();
        }

        private static float Number(XElement element, string name)
        {
            return float.Parse((string) element.Attribute(name), NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        // of two on one arm, whether it is the top or the bottom one
        private static string Level(XElement element)
        {
            return Regex.Match((string) element.Parent?.Attribute("id") ?? "", "-(bottom|middle|top)$").Groups[1].Value;
        }

        // the diagram has what isn't flat turned about a line through the middle, and raised or lowered, as a style of its own or
        // of its layer
        private static Matrix ViewOf(XElement element)
        {
            var turn = element.AncestorsAndSelf().Select(a => Regex.Match((string) a.Attribute("style") ?? "",
                    @"rotate3d\(([-\d.]+), ([-\d.]+), 0, ([-\d.]+)deg\)(?: translateZ\(([-\d.]+)px\))?"))
                .FirstOrDefault(a => a.Success);
            if (turn == null)
                return new Matrix();

            double Part(int i) => turn.Groups[i].Success ? double.Parse(turn.Groups[i].Value, CultureInfo.InvariantCulture) : 0;
            double x = Part(1), y = Part(2), length = Math.Sqrt(x * x + y * y), angle = Part(3) * Math.PI / 180, up = Part(4);
            x /= length;
            y /= length;
            double c = Math.Cos(angle), s = Math.Sin(angle);
            return new Matrix((float) (c + x * x * (1 - c)), (float) (x * y * (1 - c)), (float) (x * y * (1 - c)),
                (float) (c + y * y * (1 - c)), (float) (y * s * up), (float) (-x * s * up));
        }

        private static PointF Seen(Matrix view, PointF at)
        {
            var points = new[] {at};
            view.TransformPoints(points);
            return points[0];
        }

        /// <summary>Draws it as large as fits in a rectangle, on a color, with the motors' numbers in another, or without them.</summary>
        public void Draw(Graphics g, Rectangle box, Color back, Color? ink = null)
        {
            // what it takes up: the props, each an ellipse where it is turned
            float left = 0, right = 0, top = 0, bottom = 0;
            foreach (var motor in _motors)
            {
                var at = Seen(motor.View, motor.At);
                var m = motor.View.Elements;
                float wide = Prop * (float) Math.Sqrt(m[0] * m[0] + m[2] * m[2]), high = Prop * (float) Math.Sqrt(m[1] * m[1] + m[3] * m[3]);
                left = Math.Min(left, at.X - wide);
                right = Math.Max(right, at.X + wide);
                top = Math.Min(top, at.Y - high);
                bottom = Math.Max(bottom, at.Y + high);
            }

            if (_motors.Count == 0)
                return;

            float scale = Math.Min(box.Width / (right - left), box.Height / (bottom - top));
            var place = new Matrix(scale, 0, 0, scale, box.X + box.Width / 2f - (left + right) / 2 * scale,
                box.Y + box.Height / 2f - (top + bottom) / 2 * scale);

            var was = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            foreach (var motor in _motors.Where(a => a.Under))
                DrawProp(g, motor, place, back);
            g.Transform = place;
            g.MultiplyTransform(_view);
            using (var arm = new Pen(Clockwise, Stroke))
            using (var body = new SolidBrush(Clockwise))
            {
                foreach (var (from, to) in _arms)
                    g.DrawLine(arm, from, to);
                g.FillPolygon(body, Body);
            }

            foreach (var motor in _motors.Where(a => !a.Under))
                DrawProp(g, motor, place, back);
            g.Restore(was);
            if (ink != null)
                DrawNumbers(g, place, scale, ink.Value);
        }

        // a ring in the color of the way it turns, with an arrow head at either side, over what is behind it
        private static void DrawProp(Graphics g, Motor motor, Matrix place, Color back)
        {
            g.Transform = place;
            g.MultiplyTransform(motor.View);
            g.TranslateTransform(motor.At.X, motor.At.Y);
            const float r = Prop - Stroke / 2, head = 20;
            using (var clear = new SolidBrush(back))
            using (var ring = new Pen(motor.Color, Stroke))
            using (var fill = new SolidBrush(motor.Color))
            {
                g.FillEllipse(clear, -r, -r, r * 2, r * 2);
                g.DrawEllipse(ring, -r, -r, r * 2, r * 2);
                if (motor.Color == Either)
                    return;
                int down = motor.Color == Clockwise ? 1 : -1;
                foreach (int side in new[] {-1, 1})
                    g.FillPolygon(fill, new[]
                    {
                        new PointF(side * r - head, -side * down * head / 2), new PointF(side * r + head, -side * down * head / 2),
                        new PointF(side * r, side * down * head)
                    });
            }
        }

        // in the props: of two on one arm both, the top one's first, where there is room for all of them
        private void DrawNumbers(Graphics g, Matrix place, float scale, Color ink)
        {
            Font FontOf(float high) => new Font("Segoe UI Semibold", Math.Max(8, Prop * high * scale), GraphicsUnit.Pixel);
            string Both(Motor motor)
            {
                var under = motor.Over ? _motors.FirstOrDefault(a => a.Under && a.At == motor.At) : null;
                return under == null ? motor.Number : motor.Number + "/" + under.Number;
            }

            var shown = _motors.Where(a => !a.Under).ToList();
            using (Font one = FontOf(0.95f), two = FontOf(0.7f))
            {
                bool both = shown.Count < _motors.Count && shown.All(a => Look.WidthOf(Both(a), two) <= (Prop - Stroke) * 2 * scale);
                foreach (var motor in shown)
                {
                    var at = Point.Round(Seen(place, Seen(motor.View, motor.At)));
                    TextRenderer.DrawText(g, both ? Both(motor) : motor.Number, both ? two : one, new Rectangle(at.X - 30, at.Y - 15, 60, 30), ink,
                        Look.OneLine & ~TextFormatFlags.EndEllipsis | TextFormatFlags.HorizontalCenter);
                }
            }
        }
    }
}
