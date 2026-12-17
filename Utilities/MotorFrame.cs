using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

namespace MissionPlanner.Utilities
{
    /// <summary>Which way a motor turns, seen from above; either for one whose way doesn't matter.</summary>
    public enum Turning
    {
        Either,
        Clockwise,
        Counterclockwise
    }

    /// <summary>
    /// A multirotor's frame: its arms, and where each motor is, which way it turns, its number and its letter (its place in
    /// the order of a motor test). It is read from ArduPilot's diagram of the frame (<see cref="MotorFrameImages"/>), for the
    /// app to draw in its own look (<see cref="Controls.MotorFrameCard"/>). Places are right and down from the frame's
    /// middle, seen from above with the nose up, in the diagram's units.
    /// </summary>
    public sealed class MotorFrame
    {
        /// <summary>A propeller's radius in the diagrams.</summary>
        public const double Propeller = 101;

        // what is nearer than this to straight ahead, to a side or to behind is there
        private const double Straight = 8;

        public sealed class Motor
        {
            /// <summary>Its number, or L or R on a bicopter.</summary>
            public string Number { get; internal set; }

            /// <summary>A for the first a test in order spins; null on a bicopter.</summary>
            public string Letter { get; internal set; }

            public double X { get; internal set; }

            public double Y { get; internal set; }

            public Turning Turns { get; internal set; }

            /// <summary>The servo that tilts a tricopter's tail, which is tested as a motor is.</summary>
            public bool Servo { get; internal set; }

            /// <summary>Over (1) or under (-1) another motor on the same arm, or 0 for one on its own.</summary>
            public int Level { get; internal set; }

            /// <summary>Where it is, in words: "Front right", "Rear, top".</summary>
            public string Place { get; internal set; }
        }

        private MotorFrame()
        {
        }

        /// <summary>The motors, by letter.</summary>
        public IReadOnlyList<Motor> Motors { get; private set; }

        public IReadOnlyList<(double X1, double Y1, double X2, double Y2)> Arms { get; private set; }

        /// <summary>What the diagram says under it, such as what a bicopter's L and R are.</summary>
        public IReadOnlyList<string> Notes { get; private set; }

        /// <summary>Whether it has motors over one another.</summary>
        public bool Stacked => Motors.Any(a => a.Level != 0);

        /// <summary>The motor with a letter, or null.</summary>
        public Motor Find(string letter)
        {
            return Motors.FirstOrDefault(a => a.Letter == letter);
        }

        /// <summary>
        /// The frame in a diagram, or null for one that isn't as ArduPilot's are: what they are made of is in groups by name
        /// (the motors, their numbers, their letters), each in the same order.
        /// </summary>
        public static MotorFrame Parse(string svg)
        {
            if (string.IsNullOrEmpty(svg))
                return null;

            try
            {
                var groups = XDocument.Parse(svg).Descendants().Where(a => a.Name.LocalName == "g" && a.Attribute("id") != null)
                    .GroupBy(a => a.Attribute("id").Value).ToDictionary(a => a.Key, a => a.First());

                List<XElement> In(string group, string kind)
                {
                    return groups.TryGetValue(group, out var found)
                        ? found.Elements().Where(a => a.Name.LocalName == kind).ToList()
                        : new List<XElement>();
                }

                var motors = new List<Motor>();
                // a frame with motors over one another has its groups once for each level
                foreach (var (level, suffix) in new[] {(0, ""), (1, "-top"), (0, "-middle"), (-1, "-bottom")})
                {
                    var uses = In("layer-motors" + suffix, "use");
                    var numbers = In(suffix.Length == 0 ? "layer-motor-numbers" : "layer-numbers" + suffix, "text");
                    var letters = In(suffix.Length == 0 ? "layer-motor-letters" : "layer-letters" + suffix, "text");
                    if (numbers.Count != uses.Count || letters.Count != 0 && letters.Count != uses.Count)
                        return null;

                    motors.AddRange(uses.Select((use, i) => Read(use, numbers[i], letters.Count == 0 ? null : letters[i], level)));
                }

                if (motors.Count == 0)
                    return null;

                Name(motors);
                return new MotorFrame
                {
                    Motors = motors.OrderBy(a => a.Letter ?? a.Number, StringComparer.Ordinal).ToList(),
                    Arms = In("layer-frame", "line").Concat(In("layer-frame-3d", "line"))
                        .Select(a => (Number(a, "x1"), Number(a, "y1"), Number(a, "x2"), Number(a, "y2"))).Distinct().ToList(),
                    Notes = In("layer-frame-notes", "text").Select(a => a.Value.Trim()).ToList()
                };
            }
            catch (Exception ex) when (ex is XmlException || ex is FormatException || ex is OverflowException)
            {
                return null;
            }
        }

        private static Motor Read(XElement use, XElement number, XElement letter, int level)
        {
            var kind = use.Attributes().FirstOrDefault(a => a.Name.LocalName == "href")?.Value ?? "";
            return new Motor
            {
                Number = number.Value.Trim(), Letter = letter?.Value.Trim(), X = Number(use, "x"), Y = Number(use, "y"), Level = level,
                Servo = kind.Contains("servo"),
                Turns = kind.Contains("CCW") ? Turning.Counterclockwise : kind.Contains("CW") ? Turning.Clockwise : Turning.Either
            };
        }

        private static double Number(XElement element, string name)
        {
            return double.Parse(element.Attribute(name)?.Value ?? "0", NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        // in words. Of two in the same quarter, the one nearer to straight ahead or behind is "Front right", and the other
        // "Right front"
        private static void Name(List<Motor> motors)
        {
            // from the nose (0) to the tail (180), on either side
            double From(Motor motor) => Math.Abs(Math.Atan2(motor.X, -motor.Y)) * 180 / Math.PI;
            (bool, bool) Quarter(Motor motor) => (motor.X > 0, motor.Y < 0);

            foreach (var motor in motors)
            {
                double from = From(motor), along = Math.Min(from, 180 - from);
                string ahead = motor.Y < 0 ? "Front" : "Rear", side = motor.X > 0 ? "Right" : "Left";
                if (motor.Servo)
                    motor.Place = "Tail servo";
                else if (along < Straight)
                    motor.Place = ahead;
                else if (along > 90 - Straight)
                    motor.Place = side;
                else if (motors.Any(a => !a.Servo && Quarter(a) == Quarter(motor) && Math.Min(From(a), 180 - From(a)) < along - 1 &&
                                         Math.Min(From(a), 180 - From(a)) >= Straight))
                    motor.Place = side + " " + ahead.ToLowerInvariant();
                else
                    motor.Place = ahead + " " + side.ToLowerInvariant();

                if (motor.Level != 0)
                    motor.Place += motor.Level > 0 ? ", top" : ", bottom";
            }
        }
    }
}
