using System;
using System.Collections.Generic;
using System.Globalization;
using SkiaSharp;

namespace MissionPlanner.Controls.TitanHud
{
    /// <summary>
    /// Paints the Titan HUD on a Skia canvas: fighter-style symbology in the theme's HUD color, outlined in dark as the
    /// legacy HUD's text is, so it reads over any sky or video, with orange and red kept for cautions and warnings, over
    /// the theme's sky and ground. Its layout is ported from TitanGroundControl's HudPainter. It keeps its paints, paths
    /// and a cache of drawn characters, so a painter belongs to one HUD, and one thread at a time.
    /// </summary>
    /// <remarks>
    /// Only SkiaSharp calls that are in both 2.80 (which the shared libraries build against, for the mobile apps) and
    /// 3.x (which the desktop app runs) are used.
    /// </remarks>
    public sealed class HudPainter : IDisposable
    {
        /// <summary>How long a flashing warning is on, and then off.</summary>
        public const int BlinkMs = 400;

        // The legacy HUD's colors, where the theme has none: orange and red, light gray for the symbology without a
        // link, and the dark outline around its text, which keeps the symbology sharp on any sky or video
        private static readonly SKColor Caution = new SKColor(0xFF, 0xA5, 0x00);
        private static readonly SKColor Warning = new SKColor(0xFF, 0x00, 0x00);
        private static readonly SKColor NoLink = new SKColor(0xD3, 0xD3, 0xD3);
        private static readonly SKColor Outline = new SKColor(0x26, 0x27, 0x28);

        // and its accents: red for the nose, the bank pointer and the flight path marker, green for home and what is well, blue for
        // where a value is heading (made brighter, to read over the sky and the ground)
        private static readonly SKColor Reference = new SKColor(0xFF, 0x00, 0x00);
        private static readonly SKColor Good = new SKColor(0x2E, 0xD8, 0x5A);
        private static readonly SKColor Trend = new SKColor(0x3D, 0x7B, 0xFF);

        /// <summary>The outline's opacity around lines; around text it is opaque.</summary>
        private const double LineOutline = 0.75;

        // The legacy HUD's backings: under its tapes, heading and mode, and darker under the speed and altitude readouts
        private static readonly SKColor PlateColor = new SKColor(0, 0, 0, 40);
        private static readonly SKColor ReadoutPlateColor = new SKColor(0, 0, 0, 150);

        // A paint's alpha, with a shader: the shader's colors are drawn as they are
        private static readonly SKColor Opaque = new SKColor(0, 0, 0, 255);

        private const double HeadingHalfRange = 30.0;
        private const double TurnTrendSeconds = 6.0;
        private const double XtrackMetersPerDot = 20.0;
        private const double VibrationCaution = 30.0;
        private const double VibrationWarning = 60.0;
        private const double EkfCaution = 0.5;
        private const double EkfWarning = 0.8;
        private const double MaxReadout = 1e9;

        /// <summary>Share of a unit over which a rolling digit turns to the next, centered on the half.</summary>
        private const double RollBand = 0.2;

        private const int MaxCachedGlyphs = 4096;
        private const string Ellipsis = "\u2026";

        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
        private static readonly string[] Cardinals = {"N", "E", "S", "W"};

        private static readonly string[] Digits = {"0", "1", "2", "3", "4", "5", "6", "7", "8", "9"};
        private static readonly string[] PitchLabels = MakeLabels(-90, 90, "0");
        private static readonly string[] HeadingLabels = MakeLabels(0, 35, "00");
        private static readonly int[] BankMarks = {-60, -45, -30, -20, -10, 10, 20, 30, 45, 60};
        private static readonly double[] MinorDivisors = {5.0, 2.0};
        private static readonly double[] SignalBars = {20.0, 50.0, 80.0};
        private static readonly double[] StepFactors = {1.0, 2.0, 5.0};

        private enum Align
        {
            Left,
            Center,
            Right
        }

        /// <summary>How much a HUD of this size shows: text keeps a readable size, so a smaller HUD shows less.</summary>
        private enum Detail
        {
            /// <summary>Picture in picture: attitude, the readouts and alerts.</summary>
            Minimal,

            /// <summary>Secondary readouts left out.</summary>
            Compact,

            Full
        }

        private enum FadeKind
        {
            None,
            Radial,
            Vertical,
            Horizontal
        }

        /// <summary>Fades symbology out toward the edge of its area.</summary>
        private struct Fade
        {
            public Fade(FadeKind kind, float centerX, float centerY, float inner, float outer)
            {
                Kind = kind;
                CenterX = centerX;
                CenterY = centerY;
                Inner = inner;
                Outer = outer;
            }

            public readonly FadeKind Kind;
            public readonly float CenterX;
            public readonly float CenterY;

            /// <summary>Opaque within this distance of the center.</summary>
            public readonly float Inner;

            /// <summary>Clear from this distance.</summary>
            public readonly float Outer;

            public float AlphaAt(float x, float y)
            {
                double distance;
                switch (Kind)
                {
                    case FadeKind.Radial:
                        distance = Hypot(x - CenterX, y - CenterY);
                        break;
                    case FadeKind.Vertical:
                        distance = Math.Abs(y - CenterY);
                        break;
                    case FadeKind.Horizontal:
                        distance = Math.Abs(x - CenterX);
                        break;
                    default:
                        return 1f;
                }

                if (distance <= Inner)
                    return 1f;
                if (distance >= Outer)
                    return 0f;
                return (float) ((Outer - distance) / (Outer - Inner));
            }
        }

        private struct Tape
        {
            public bool RightSide;
            public double Value;

            /// <summary>Shown each side of the value.</summary>
            public double Range;

            public double Trend;
            public double Target;

            /// <summary>Hatched below zero.</summary>
            public bool Ground;

            /// <summary>Nothing below zero.</summary>
            public bool PositiveOnly;

            /// <summary>The readout in the warning color.</summary>
            public bool Alert;

            public string Caption;
            public int Digits;
        }

        private struct Label
        {
            public Label(float x, float y, string text, Align align)
            {
                X = x;
                Y = y;
                Text = text;
                Align = align;
            }

            public readonly float X;
            public readonly float Y;
            public readonly string Text;
            public readonly Align Align;
        }

        private struct Row
        {
            public Row(string label, string value, int level, int hit = 0, bool custom = false,
                double signal = double.NaN)
            {
                Label = label;
                Value = value;
                Level = level;
                Hit = hit;
                Custom = custom;
                Signal = signal;
            }

            public readonly string Label;
            public readonly string Value;

            /// <summary>0 nominal, 1 caution, 2 warning.</summary>
            public readonly int Level;

            /// <summary>1 the EKF's row, 2 the vibration's, 0 neither.</summary>
            public readonly int Hit;

            /// <summary>A plugin draws it: its place is kept and reported, nothing drawn.</summary>
            public readonly bool Custom;

            /// <summary>The link's quality, shown by bars after the value; NaN for none.</summary>
            public readonly double Signal;
        }

        private struct GlyphKey : IEquatable<GlyphKey>
        {
            public GlyphKey(char character, int pixelSize, uint color, bool bold)
            {
                Character = character;
                PixelSize = pixelSize;
                Color = color;
                Bold = bold;
            }

            private readonly char Character;
            private readonly int PixelSize;
            private readonly uint Color;
            private readonly bool Bold;

            public bool Equals(GlyphKey other)
            {
                return Character == other.Character && PixelSize == other.PixelSize && Color == other.Color &&
                       Bold == other.Bold;
            }

            public override bool Equals(object obj)
            {
                return obj is GlyphKey && Equals((GlyphKey) obj);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    var hash = (int) Color;
                    hash = hash * 397 ^ Character;
                    hash = hash * 397 ^ PixelSize;
                    return Bold ? ~hash : hash;
                }
            }
        }

        /// <summary>A character with its outline, drawn once and copied from then on: outlining text every frame is slow.</summary>
        private sealed class Glyph
        {
            /// <summary>Null for blanks.</summary>
            public SKImage Image;

            /// <summary>Of the image, from the pen position on the baseline.</summary>
            public float OriginX;

            public float OriginY;
        }

        // Layout, worked out each frame from the HUD's size
        private Detail _detail = Detail.Full;
        private float _cx;
        private float _cy;

        /// <summary>1% of the HUD's height, or of its 4:3 width when narrower.</summary>
        private float _unit = 1f;

        private float _lineWidth = 1.5f;
        private float _outlineWidth = 1f;
        private float _textSize = 9f;
        private float _smallTextSize = 8f;
        private float _largeTextSize = 11f;

        /// <summary>The pitch ladder's and flight path's scale.</summary>
        private float _pxPerDegree = 4f;

        /// <summary>From the center to each tape's spine.</summary>
        private float _tapeOffset = 100f;

        private float _tapeHalfHeight = 60f;

        /// <summary>Where the pitch ladder fades out, and the bank scale's radius.</summary>
        private float _fieldRadius = 80f;

        private float _margin = 3f;

        // This frame's colors: the symbology, the autopilot's targets, what is well and the trend arrows, each light
        // gray without a link
        private SKColor _symbol = SKColors.White;
        private SKColor _target = SKColors.White;
        private SKColor _good = SKColors.White;
        private SKColor _trend = SKColors.White;

        // The left column the user's readouts go in: under the system rows, over the pre-arm state
        private float _leftTop;
        private float _leftBottom;

        // What the user's readouts keep clear of at the speed tape: how far out from its spine its labels and readout
        // reach, and its caption over it
        private float _speedReach;
        private SKRect _speedCaption;

        // The rows in the top corners, as wide as their values can make them, which the heading tape and the tapes'
        // captions keep clear of
        private SKRect _leftHead;
        private SKRect _rightHead;

        // What a message keeps clear of at the foot: the rows in each corner and the lines under the tapes; empty where
        // nothing is drawn
        private SKRect _leftFoot;
        private SKRect _rightFoot;
        private SKRect _speedFoot;
        private SKRect _altitudeFoot;

        /// <summary>Where a message over the flight mode stands.</summary>
        private float _messageBottom;

        private SKCanvas _canvas;
        private HudHits _hits;
        private long _clockMs;
        private readonly HudHits _scratchHits = new HudHits();

        private readonly SKPaint _line = new SKPaint {IsAntialias = true, Style = SKPaintStyle.Stroke};
        private readonly SKPaint _area = new SKPaint {IsAntialias = true, Style = SKPaintStyle.Fill};

        private readonly SKPaint _image = new SKPaint {IsAntialias = true, FilterQuality = SKFilterQuality.Low};

        // the HUD's typeface, for drawing and measuring characters, and its bold
        private readonly SKPaint _text = new SKPaint {IsAntialias = true, Typeface = HudTypeface};
        private readonly SKPaint _boldText = new SKPaint {IsAntialias = true, Typeface = HudBoldTypeface};

        private readonly SKPaint _glyphOutline = new SKPaint
        {
            IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Round,
            StrokeJoin = SKStrokeJoin.Round
        };

        private readonly SKPaint _glyphFill = new SKPaint {IsAntialias = true, Style = SKPaintStyle.Fill};

        // reused each frame
        private readonly List<SKPath> _paths = new List<SKPath>();
        private int _pathsUsed;
        private readonly List<Label> _labels = new List<Label>();
        private readonly List<Row> _rows = new List<Row>();

        private readonly Dictionary<GlyphKey, Glyph> _glyphs = new Dictionary<GlyphKey, Glyph>();
        private readonly Dictionary<long, float> _advances = new Dictionary<long, float>();

        // gradient stops, copied by Skia as a shader is made
        private readonly SKColor[] _colors3 = new SKColor[3];
        private readonly SKColor[] _colors4 = new SKColor[4];
        private readonly float[] _stops3 = new float[3];
        private readonly float[] _stops4 = new float[4];

        private bool _disposed;

        // ---------------------------------------------------------------------------
        // Typeface

        private static readonly object TypefaceLock = new object();
        private static SKTypeface _hudTypeface;
        private static SKTypeface _hudBoldTypeface;

        /// <summary>
        /// The legacy HUD's font (<see cref="HUDT.Font"/>: Arial, or one with the language's characters), regular; the
        /// system's default where it isn't there.
        /// </summary>
        private static SKTypeface HudTypeface
        {
            get
            {
                lock (TypefaceLock)
                {
                    return _hudTypeface ?? (_hudTypeface = LoadTypeface(SKFontStyle.Normal) ?? SKTypeface.Default);
                }
            }
        }

        /// <summary>The same font in bold, for what has to stand out; the regular one where there is no bold.</summary>
        private static SKTypeface HudBoldTypeface
        {
            get
            {
                lock (TypefaceLock)
                {
                    return _hudBoldTypeface ?? (_hudBoldTypeface = LoadTypeface(SKFontStyle.Bold) ?? HudTypeface);
                }
            }
        }

        private static SKTypeface LoadTypeface(SKFontStyle style)
        {
            try
            {
                return SKTypeface.FromFamilyName(HUDT.Font, style);
            }
            catch
            {
                return null;
            }
        }

        // ---------------------------------------------------------------------------
        // Frame

        /// <summary>
        /// Paints a frame over what is on the canvas, and puts in <paramref name="hits"/> where the clickable rows went.
        /// </summary>
        public void Paint(SKCanvas canvas, HudFrame frame, HudHits hits)
        {
            if (hits != null)
                hits.Clear();

            if (_disposed || canvas == null || frame == null || !IsFinite(frame.Width) || !IsFinite(frame.Height) ||
                frame.Width < 1f || frame.Height < 1f)
                return;

            // Anything the vehicle hasn't reported is drawn as zero, and anything absurd held in range, rather than
            // reaching Skia as NaN or infinity
            var f = Normalize(frame);

            _canvas = canvas;
            _hits = hits ?? _scratchHits;
            _clockMs = f.ClockMs;
            _pathsUsed = 0;
            Layout(f);
            _hits.FontSize = (int) Math.Round(_smallTextSize);
            _speedReach = 0f;
            _speedCaption = _leftHead = _rightHead = SKRect.Empty;
            _leftFoot = _rightFoot = _speedFoot = _altitudeFoot = SKRect.Empty;

            try
            {
                if (f.DrawBackground)
                    DrawBackground(f);
                if (f.ShowAttitude)
                {
                    DrawPitchLadder(f);
                    DrawBankScale(f);
                }

                // the rows in the corners first: the tapes keep clear of them
                DrawSystems(f);
                DrawBatteries(f);
                DrawNavigation(f);
                DrawArming(f);

                if (f.ShowHeading)
                    DrawHeadingTape(f);
                else if (_detail != Detail.Minimal)
                    DrawCrossTrack(f, _margin + _unit);

                if (f.ShowSpeed)
                    DrawSpeedTape(f);
                if (f.ShowAltitude)
                    DrawAltitudeTape(f);
                if (f.ShowAttitude)
                {
                    DrawWaterline();
                    DrawFlightPathMarker(f);
                }

                DrawUserItems(f);
                DrawFlightMode(f);
                DrawAlerts(f);
            }
            finally
            {
                _canvas = null;
            }
        }

        private static HudFrame Normalize(HudFrame frame)
        {
            var f = frame.Copy();
            f.Roll = Wrap180(FiniteOr(f.Roll, 0));
            f.Pitch = Clamp(FiniteOr(f.Pitch, 0), -90, 90);
            f.Heading = Wrap360(FiniteOr(f.Heading, 0));
            f.FlightPathValid = f.FlightPathValid && IsFinite(f.FlightPathAoa) && IsFinite(f.FlightPathSsa);
            f.FlightPathAoa = Clamp(FiniteOr(f.FlightPathAoa, 0), -90, 90);
            f.FlightPathSsa = Clamp(FiniteOr(f.FlightPathSsa, 0), -90, 90);
            f.GroundTrack = Optional(f.GroundTrack);
            f.TurnRate = Readout(f.TurnRate);
            f.TargetHeading = Optional(f.TargetHeading);
            f.Airspeed = Optional(f.Airspeed);
            f.Groundspeed = Readout(f.Groundspeed);
            f.SpeedTrend = Readout(f.SpeedTrend);
            f.TargetSpeed = Optional(f.TargetSpeed);
            f.VerticalSpeed = Readout(f.VerticalSpeed);
            f.Altitude = Readout(f.Altitude);
            f.AltitudeTrend = Readout(f.AltitudeTrend);
            f.TargetAltitude = Optional(f.TargetAltitude);
            f.SpeedRange = IsFinite(f.SpeedRange) && f.SpeedRange > 0 ? Math.Min(f.SpeedRange, 1e6) : 12.0;
            f.AltitudeRange = IsFinite(f.AltitudeRange) && f.AltitudeRange > 0 ? Math.Min(f.AltitudeRange, 1e6) : 15.0;
            f.XtrackMeters = Optional(f.XtrackMeters);
            f.DistanceToHome = Optional(f.DistanceToHome);
            f.HeadingToHome = Optional(f.HeadingToHome);
            f.WpDistance = Optional(f.WpDistance);
            f.WpEta = Optional(f.WpEta);
            f.WpBearing = Optional(f.WpBearing);
            f.WindDirection = Optional(f.WindDirection);
            f.WindSpeed = Optional(f.WindSpeed);
            f.LinkQuality = IsFinite(f.LinkQuality) ? Clamp(f.LinkQuality, 0, 100) : double.NaN;
            f.Vibration = Optional(f.Vibration);
            f.EkfStatus = Optional(f.EkfStatus);
            f.Load = Optional(f.Load);
            f.Mode = f.Mode ?? "";
            f.Message = f.Message ?? "";
            f.SpeedUnits = f.SpeedUnits ?? "";
            f.AltitudeUnits = f.AltitudeUnits ?? "";
            f.DistanceUnits = f.DistanceUnits ?? "";
            return f;
        }

        private void Layout(HudFrame f)
        {
            _cx = f.Width / 2f;
            _cy = f.Height / 2f;
            // How much is shown follows the HUD's size; the symbol scale only makes it bigger or smaller
            var size = Math.Min(f.Height, f.Width * 0.75f) / 100f;
            _detail = size >= 4.4f ? Detail.Full : size >= 2.2f ? Detail.Compact : Detail.Minimal;
            _unit = size * (float) (IsFinite(f.SymbolScale) ? Clamp(f.SymbolScale, 0.5, 2.0) : 1.0);
            var minimal = _detail == Detail.Minimal;
            _lineWidth = Math.Max(1.25f, 0.24f * _unit);
            _outlineWidth = Math.Max(1f, 0.2f * _unit);
            // At Large, the small size is the legacy HUD's text, a 28th of its height, and the readouts and the mode are
            // a size or two larger; Medium and Small are smaller
            var textScale = f.TextSize == HudTextSize.Small ? 0.7f : f.TextSize == HudTextSize.Medium ? 0.85f : 1f;
            _textSize = Math.Max(minimal ? 7.5f : 8.5f, 4.1f * textScale * _unit);
            _smallTextSize = Math.Max(minimal ? 7f : 7.5f, 3.57f * textScale * _unit);
            _largeTextSize = Math.Max(minimal ? 9f : 10f, 4.6f * textScale * _unit);
            _pxPerDegree = 1.75f * _unit;
            _tapeOffset = Math.Min(0.31f * f.Width, 44f * _unit);
            _tapeHalfHeight = Math.Min(0.27f * f.Height, 27f * _unit);
            _margin = Math.Max(3f, 1.6f * _unit);
            // At the foot, the flight mode and a message over it, which the bank scale keeps clear of with its
            // reference, 1.5 units under the circle
            _messageBottom = f.Height - _margin - 1.44f * (minimal ? _textSize : _largeTextSize) - 0.5f * _unit;
            var underCenter = _messageBottom - 1.6f * _textSize - 0.5f * _unit - 1.5f * _unit - _cy;
            _fieldRadius = Math.Max(10f * _unit,
                Math.Min(Math.Min(0.36f * f.Height, _tapeOffset - 5f * _unit), underCenter));
            // Without a live link the symbology is light gray, as on the legacy HUD, so stale values don't read as live
            _symbol = f.Connected ? f.SymbolColor : NoLink;
            _target = f.Connected ? f.TargetColor : NoLink;
            _good = f.Connected ? Good : NoLink;
            _trend = f.Connected ? Trend : NoLink;
        }

        // ---------------------------------------------------------------------------
        // Primitives

        private SKPath NewPath()
        {
            if (_pathsUsed == _paths.Count)
                _paths.Add(new SKPath());
            var path = _paths[_pathsUsed++];
            path.Rewind();
            return path;
        }

        /// <summary>Strokes a path over its dark outline, which holds it against a bright sky, video and cloud.</summary>
        private void Stroke(SKPath path, SKColor color, float width = 0f, Fade fade = default(Fade))
        {
            if (path.IsEmpty)
                return;

            var lineWidth = width > 0f ? width : _lineWidth;
            var under = WithAlpha(Outline, LineOutline * color.Alpha / 255.0);
            _line.StrokeWidth = lineWidth + 2f * _outlineWidth;
            _line.StrokeCap = SKStrokeCap.Round;
            _line.StrokeJoin = SKStrokeJoin.Round;
            DrawLines(path, under, fade);
            _line.StrokeWidth = lineWidth;
            _line.StrokeCap = SKStrokeCap.Butt;
            _line.StrokeJoin = SKStrokeJoin.Miter;
            DrawLines(path, color, fade);
        }

        private void DrawLines(SKPath path, SKColor color, Fade fade)
        {
            if (fade.Kind == FadeKind.None)
            {
                _line.Color = color;
                _canvas.DrawPath(path, _line);
                return;
            }

            using (var shader = FadeShader(fade, color))
            {
                _line.Shader = shader;
                _line.Color = Opaque;
                _canvas.DrawPath(path, _line);
                _line.Shader = null;
            }
        }

        private SKShader FadeShader(Fade fade, SKColor color)
        {
            var clear = WithAlpha(color, 0);
            if (fade.Kind == FadeKind.Radial)
            {
                _colors3[0] = color;
                _colors3[1] = color;
                _colors3[2] = clear;
                _stops3[0] = 0f;
                _stops3[1] = fade.Inner / fade.Outer;
                _stops3[2] = 1f;
                return SKShader.CreateRadialGradient(new SKPoint(fade.CenterX, fade.CenterY), fade.Outer, _colors3,
                    _stops3, SKShaderTileMode.Clamp);
            }

            var vertical = fade.Kind == FadeKind.Vertical;
            var axisX = vertical ? 0f : fade.Outer;
            var axisY = vertical ? fade.Outer : 0f;
            var edge = (fade.Outer - fade.Inner) / (2f * fade.Outer);
            _colors4[0] = clear;
            _colors4[1] = color;
            _colors4[2] = color;
            _colors4[3] = clear;
            _stops4[0] = 0f;
            _stops4[1] = edge;
            _stops4[2] = 1f - edge;
            _stops4[3] = 1f;
            return SKShader.CreateLinearGradient(new SKPoint(fade.CenterX - axisX, fade.CenterY - axisY),
                new SKPoint(fade.CenterX + axisX, fade.CenterY + axisY), _colors4, _stops4, SKShaderTileMode.Clamp);
        }

        private void Fill(SKPath path, SKColor color)
        {
            if (path.IsEmpty)
                return;

            _line.StrokeWidth = 2f * _outlineWidth;
            _line.StrokeCap = SKStrokeCap.Round;
            _line.StrokeJoin = SKStrokeJoin.Round;
            _line.Color = WithAlpha(Outline, LineOutline * color.Alpha / 255.0);
            _canvas.DrawPath(path, _line);
            _area.Color = color;
            _canvas.DrawPath(path, _area);
        }

        private void Plate(SKPath path, bool readout = false)
        {
            _area.Color = readout ? ReadoutPlateColor : PlateColor;
            _canvas.DrawPath(path, _area);
        }

        private void Plate(SKRect rect)
        {
            _area.Color = PlateColor;
            _canvas.DrawRect(rect, _area);
        }

        /// <summary>An arrow at a center, pointing along an angle clockwise from straight up.</summary>
        private void Arrow(float centerX, float centerY, float size, double angle, SKColor color)
        {
            var radians = Rad(angle);
            var cos = (float) Math.Cos(radians);
            var sin = (float) Math.Sin(radians);
            var arrow = NewPath();

            void To(float x, float y, bool move)
            {
                var px = centerX + x * cos - y * sin;
                var py = centerY + x * sin + y * cos;
                if (move)
                    arrow.MoveTo(px, py);
                else
                    arrow.LineTo(px, py);
            }

            To(0f, 0.5f * size, true);
            To(0f, -0.5f * size, false);
            To(-0.32f * size, -0.14f * size, true);
            To(0f, -0.5f * size, false);
            To(0.32f * size, -0.14f * size, false);
            Stroke(arrow, color);
        }

        private SKRect Callout(float centerY, float size, string text, SKColor color, bool framed)
        {
            var width = TextWidth(size, text) + 2f * size;
            var height = 1.6f * size;
            var rect = SKRect.Create(_cx - width / 2f, centerY - height / 2f, width, height);
            Plate(rect);
            if (framed)
            {
                var box = NewPath();
                box.AddRect(rect);
                Stroke(box, color);
            }

            Text(_cx, centerY, size, text, color, Align.Center);
            return rect;
        }

        /// <summary>
        /// An odometer that rests on the rounded value and turns over quickly around each half, the higher digits along
        /// with it while every digit below shows 9, so changes roll in without the readout sitting between two numbers.
        /// </summary>
        private void RollingNumber(SKRect box, double value, float size, SKColor color)
        {
            var magnitude = Math.Min(Math.Abs(value), MaxReadout);
            var whole = (long) Math.Floor(magnitude);
            var fraction = magnitude - whole;
            var turn = Clamp((fraction - 0.5) / RollBand + 0.5, 0, 1);
            if (turn < 0.001)
                turn = 0;
            var advance = TextWidth(size, "0");
            // Far enough apart that a resting digit's neighbors stay outside the box
            var row = 1.2f * size;
            var centerY = box.MidY;

            _canvas.Save();
            _canvas.ClipRect(box, SKClipOperation.Intersect, false);
            var x = box.Right - advance;
            var rest = whole;
            var lowerAllNines = true;
            for (var position = 0; position < 12; position++)
            {
                var beyond = position > 0 && rest == 0;
                var digitTurn = lowerAllNines ? (float) turn : 0f;
                if (beyond && digitTurn <= 0f)
                    break;
                var digit = (int) (rest % 10);
                if (!beyond)
                    Text(x, centerY - digitTurn * row, size, Digits[digit], color);
                if (digitTurn > 0f)
                {
                    var next = beyond ? 1 : (digit + 1) % 10;
                    Text(x, centerY + (1f - digitTurn) * row, size, Digits[next], color);
                }

                x -= advance;
                if (beyond)
                    break;
                lowerAllNines = lowerAllNines && digit == 9;
                rest /= 10;
            }

            if (value <= -0.5)
                Text(x, centerY, size, "-", color);
            _canvas.Restore();
        }

        // ---------------------------------------------------------------------------
        // Text

        private float Advance(char character, int pixelSize, bool bold)
        {
            var key = ((long) pixelSize << 17) | (bold ? 1L << 16 : 0L) | character;
            float advance;
            if (!_advances.TryGetValue(key, out advance))
            {
                var paint = bold ? _boldText : _text;
                paint.TextSize = pixelSize;
                advance = paint.MeasureText(character.ToString());
                _advances[key] = advance;
            }

            return advance;
        }

        private float TextWidth(float size, string text, bool bold = false)
        {
            if (string.IsNullOrEmpty(text))
                return 0f;
            text = Say(text);
            var pixelSize = PixelSize(size);
            var width = 0f;
            foreach (var character in text)
                width += Advance(character, pixelSize, bold);
            return width;
        }

        // the mode in capitals, which has the vehicle's name for it
        private string _mode;

        // only the HUD's own texts are translated: the vehicle's messages stay as it sent them
        private string Say(string text)
        {
            return text == _mode ? text : Translations.Exact(text);
        }

        private static int PixelSize(float size)
        {
            return Math.Max(1, (int) Math.Round(size, MidpointRounding.AwayFromZero));
        }

        private Glyph GlyphOf(char character, int pixelSize, SKColor color, bool bold)
        {
            if (_glyphs.Count > MaxCachedGlyphs)
                ClearGlyphs();

            var key = new GlyphKey(character, pixelSize, (uint) color, bold);
            Glyph glyph;
            if (_glyphs.TryGetValue(key, out glyph))
                return glyph;

            glyph = new Glyph();
            var paint = bold ? _boldText : _text;
            paint.TextSize = pixelSize;
            using (var path = paint.GetTextPath(character.ToString(), 0f, 0f))
            {
                if (path != null && !path.IsEmpty)
                {
                    // a pixel round the character at the usual sizes, as the legacy HUD's text has
                    var outline = Math.Max(1f, 0.065f * pixelSize);
                    var bounds = path.Bounds;
                    var left = (int) Math.Floor(bounds.Left - outline);
                    var top = (int) Math.Floor(bounds.Top - outline);
                    var width = (int) Math.Ceiling(bounds.Right + outline) - left;
                    var height = (int) Math.Ceiling(bounds.Bottom + outline) - top;
                    var info = new SKImageInfo(Math.Max(1, width), Math.Max(1, height), SKImageInfo.PlatformColorType,
                        SKAlphaType.Premul);
                    using (var surface = SKSurface.Create(info))
                    {
                        if (surface != null)
                        {
                            var canvas = surface.Canvas;
                            canvas.Clear(SKColors.Transparent);
                            canvas.Translate(-left, -top);
                            _glyphOutline.StrokeWidth = 2f * outline;
                            _glyphOutline.Color = WithAlpha(Outline, color.Alpha / 255.0);
                            canvas.DrawPath(path, _glyphOutline);
                            _glyphFill.Color = color;
                            canvas.DrawPath(path, _glyphFill);
                            canvas.Flush();
                            glyph.Image = surface.Snapshot();
                            glyph.OriginX = left;
                            glyph.OriginY = top;
                        }
                    }
                }
            }

            _glyphs[key] = glyph;
            return glyph;
        }

        /// <summary>Text vertically centered on y, from the cached characters; returns its width.</summary>
        private float Text(float x, float y, float size, string text, SKColor color, Align align = Align.Left,
            float opacity = 1f, bool bold = false)
        {
            if (string.IsNullOrEmpty(text) || size < 1f || opacity <= 0f)
                return 0f;

            text = Say(text);
            var pixelSize = PixelSize(size);
            var width = TextWidth(size, text, bold);
            var pen = x;
            if (align == Align.Center)
                pen -= width / 2f;
            else if (align == Align.Right)
                pen -= width;

            // Centered on y by the height of the digits and capitals
            var baseline = y + 0.36f * pixelSize;
            // On whole pixels when not turned, so each character is copied rather than resampled
            var matrix = _canvas.TotalMatrix;
            var snap = matrix.SkewX == 0f && matrix.SkewY == 0f && matrix.ScaleX != 0f && matrix.ScaleY != 0f;
            _image.Color = new SKColor(0, 0, 0, (byte) Math.Round(255 * Math.Min(1f, opacity)));
            foreach (var character in text)
            {
                var glyph = GlyphOf(character, pixelSize, color, bold);
                if (glyph.Image != null)
                {
                    var left = pen + glyph.OriginX;
                    var top = baseline + glyph.OriginY;
                    if (snap)
                    {
                        left = (float) ((Math.Round(left * matrix.ScaleX + matrix.TransX) - matrix.TransX) /
                                        matrix.ScaleX);
                        top = (float) ((Math.Round(top * matrix.ScaleY + matrix.TransY) - matrix.TransY) /
                                       matrix.ScaleY);
                    }

                    _canvas.DrawImage(glyph.Image, left, top, _image);
                }

                pen += Advance(character, pixelSize, bold);
            }

            return width;
        }

        /// <summary>The text, cut short with an ellipsis where it is wider than the width.</summary>
        private string Fit(float size, string text, float maxWidth, bool bold = false)
        {
            // a room worked out from this text's own width can come out a rounding short of it
            if (TextWidth(size, text, bold) <= maxWidth + 0.01f)
                return text;

            var pixelSize = PixelSize(size);
            var room = maxWidth - TextWidth(size, Ellipsis, bold);
            var width = 0f;
            var count = 0;
            while (count < text.Length)
            {
                var advance = Advance(text[count], pixelSize, bold);
                if (width + advance > room)
                    break;
                width += advance;
                count++;
            }

            return count == 0 ? "" : text.Substring(0, count).TrimEnd() + Ellipsis;
        }

        private string FormatDistance(double distance, HudFrame f)
        {
            if (f.DistanceUnits == "m" && distance >= 1000.0)
                return (distance / 1000.0).ToString("0.0", Invariant) + "km";
            if (f.DistanceUnits == "ft" && distance >= 5280.0)
                return (distance / 5280.0).ToString("0.0", Invariant) + "mi";
            return Round(distance).ToString(Invariant) + f.DistanceUnits;
        }

        private bool BlinkOn
        {
            get { return _clockMs / BlinkMs % 2 == 0; }
        }

        // ---------------------------------------------------------------------------
        // Synthetic vision

        private void DrawBackground(HudFrame f)
        {
            var reach = (float) Hypot(f.Width, f.Height);
            var horizonY = (float) (f.Pitch * _pxPerDegree);
            // all of the HUD, however far the canvas turns
            var half = reach / 2f + 2f;
            // The sky shades from its top color at the top of the view to its bottom color at the horizon, and the
            // ground from its top color there to its bottom color at the bottom, as on the legacy HUD
            var extent = Math.Max(f.Height, half);

            _canvas.Save();
            _canvas.Translate(_cx, _cy);
            _canvas.RotateDegrees((float) -f.Roll);

            // In bands of solid color, one for each step of the color: a gradient shader's rows step the same way (it
            // doesn't dither) and take ten times as long to fill. They meet edge to edge unsmoothed, the sky reaching a
            // pixel past the horizon, under the ground
            _area.Shader = null;
            _area.IsAntialias = false;
            FillBands(-half, -extent, horizonY, horizonY + 1f, f.SkyTop, f.SkyBottom, half);
            FillBands(horizonY + 1f, horizonY, extent, half, f.GroundTop, f.GroundBottom, half);
            // and the ground's first band again, smoothed, so the horizon's edge is
            _area.IsAntialias = true;
            var groundBands = BandCount(f.GroundTop, f.GroundBottom, extent - horizonY);
            FillRows(Math.Max(horizonY, -half), Math.Min(horizonY + (extent - horizonY) / groundBands, half),
                Mix(f.GroundTop, f.GroundBottom, 0.5 / groundBands), half);

            DrawGroundGrid(f);

            // A thin band of light along the horizon
            var band = 2.5f * _unit;
            _colors3[0] = WithAlpha(_symbol, 0);
            _colors3[1] = WithAlpha(_symbol, 0.3);
            _colors3[2] = WithAlpha(_symbol, 0);
            using (var glow = SKShader.CreateLinearGradient(new SKPoint(0f, horizonY - band),
                       new SKPoint(0f, horizonY + band), _colors3, null, SKShaderTileMode.Clamp))
            {
                _area.Shader = glow;
                _area.Color = Opaque;
                _canvas.DrawRect(SKRect.Create(-reach, horizonY - band, 2f * reach, 2f * band), _area);
                _area.Shader = null;
            }

            _line.StrokeWidth = 1f;
            _line.StrokeCap = SKStrokeCap.Butt;
            _line.Color = WithAlpha(_symbol, 0.55);
            _canvas.DrawLine(-reach, horizonY, reach, horizonY, _line);
            _canvas.Restore();
        }

        /// <summary>
        /// Fills the rows from <paramref name="top"/> to <paramref name="bottom"/> of the turned background:
        /// <paramref name="from"/> above <paramref name="y0"/>, <paramref name="to"/> below <paramref name="y1"/>,
        /// and between them a band of solid color for each step from one to the other. Rows out of sight, past
        /// ±<paramref name="half"/>, are left out.
        /// </summary>
        private void FillBands(float top, float y0, float y1, float bottom, SKColor from, SKColor to, float half)
        {
            top = Math.Max(top, -half);
            bottom = Math.Min(bottom, half);
            if (top >= bottom)
                return;

            FillRows(top, Math.Min(y0, bottom), from, half);
            var count = BandCount(from, to, y1 - y0);
            var height = (y1 - y0) / count;
            for (var k = 0; k < count; k++)
            {
                // each band's edges the same numbers as its neighbors', so they meet without a gap
                var start = y0 + k * height;
                var end = k == count - 1 ? y1 : y0 + (k + 1) * height;
                if (end <= top || start >= bottom)
                    continue;
                FillRows(Math.Max(top, start), Math.Min(bottom, end), Mix(from, to, (k + 0.5) / count), half);
            }

            FillRows(Math.Max(top, y1), bottom, to, half);
        }

        private void FillRows(float top, float bottom, SKColor color, float half)
        {
            if (bottom <= top)
                return;
            _area.Color = color;
            _canvas.DrawRect(SKRect.Create(-half, top, 2f * half, bottom - top), _area);
        }

        /// <summary>The bands from one color to the other: a step of the color each, none under a pixel and a half.</summary>
        private static int BandCount(SKColor from, SKColor to, float rows)
        {
            var steps = Math.Max(Math.Abs(to.Red - from.Red),
                Math.Max(Math.Abs(to.Green - from.Green), Math.Abs(to.Blue - from.Blue)));
            return Math.Max(1, Math.Min(steps, (int) (rows / 1.5f)));
        }

        private static SKColor Mix(SKColor from, SKColor to, double t)
        {
            return new SKColor(
                (byte) Math.Round(from.Red + (to.Red - from.Red) * t),
                (byte) Math.Round(from.Green + (to.Green - from.Green) * t),
                (byte) Math.Round(from.Blue + (to.Blue - from.Blue) * t),
                (byte) Math.Round(from.Alpha + (to.Alpha - from.Alpha) * t));
        }

        /// <summary>The steps the ground grid fades in by under the horizon.</summary>
        private const int GridSteps = 24;

        /// <summary>The ground grid's even lines in each step of its fade, then its odd ones; null for none.</summary>
        private readonly SKPath[] _gridPaths = new SKPath[2 * (GridSteps + 1)];

        private void DrawGroundGrid(HudFrame f)
        {
            if (!IsFinite(f.NorthMeters) || !IsFinite(f.EastMeters) || Math.Abs(f.NorthMeters) > MaxReadout ||
                Math.Abs(f.EastMeters) > MaxReadout)
                return;

            // A grid fixed to the ground under the vehicle, in the ladder's projection, so it slides by as the vehicle
            // flies. Its spacing doubles with height, the lines about to go fading out first so nothing pops.
            var height = Clamp(FiniteOr(f.HeightMeters, 0), 3, 50000);
            var level = Math.Log(height * 0.8, 2);
            var spacing = Math.Pow(2, Math.Floor(level));
            var oddAlpha = 1.0 - (level - Math.Floor(level));
            var reach = 14.0 * height;
            var lineCount = (int) Math.Ceiling(reach / spacing);
            const int samples = 40;

            // The lines fade in over the first 0.4 of the HUD's height under the horizon, in steps of a solid color
            // each: Skia draws a hairline with a shader ten times slower
            var fadeDepth = 0.4 * f.Height;
            Array.Clear(_gridPaths, 0, _gridPaths.Length);
            for (var pass = 0; pass < 2; pass++)
            {
                var northSouth = pass == 0;
                var position = northSouth ? f.EastMeters : f.NorthMeters;
                var first = (long) Math.Floor(position / spacing);
                for (var k = -lineCount; k <= lineCount; k++)
                {
                    var index = first + k;
                    var offset = index * spacing - position;
                    if (Math.Abs(offset) > reach)
                        continue;
                    var paths = index % 2 == 0 ? 0 : GridSteps + 1;
                    SKPath path = null;
                    var drawing = false;
                    var lastX = 0f;
                    var lastY = 0f;
                    var lastDepth = 0.0;
                    for (var i = 0; i <= samples; i++)
                    {
                        // Denser near the vehicle, where the lines sweep fastest
                        var t = 2.0 * i / samples - 1.0;
                        var along = reach * t * Math.Abs(t);
                        var north = northSouth ? along : offset;
                        var east = northSouth ? offset : along;
                        var relative = Wrap180(Deg(Math.Atan2(east, north)) - f.Heading);
                        if (Math.Abs(relative) >= 100.0)
                        {
                            drawing = false;
                            path = null;
                            continue;
                        }

                        // under the horizon, in pixels
                        var depth = Deg(Math.Atan2(height, Hypot(north, east))) * _pxPerDegree;
                        var x = (float) (relative * _pxPerDegree);
                        var y = (float) (f.Pitch * _pxPerDegree + depth);
                        if (drawing)
                        {
                            var step = (int) Math.Min(GridSteps, (lastDepth + depth) / 2.0 / fadeDepth * GridSteps);
                            var stepPath = _gridPaths[paths + step] ?? (_gridPaths[paths + step] = NewPath());
                            if (stepPath != path)
                            {
                                stepPath.MoveTo(lastX, lastY);
                                path = stepPath;
                            }

                            path.LineTo(x, y);
                        }

                        drawing = true;
                        lastX = x;
                        lastY = y;
                        lastDepth = depth;
                    }
                }
            }

            // Hairlines, which Skia draws several times faster than a turned stroke this thin, as bright as that stroke
            var weight = Clamp(0.12 * _unit, 1, 2);
            _line.Shader = null;
            _line.StrokeWidth = 0f;
            _line.StrokeCap = SKStrokeCap.Butt;
            _line.StrokeJoin = SKStrokeJoin.Miter;
            for (var i = 0; i < _gridPaths.Length; i++)
            {
                if (_gridPaths[i] == null)
                    continue;
                var step = i % (GridSteps + 1);
                var fade = step == GridSteps ? 1.0 : (step + 0.5) / GridSteps;
                // the lines about to go, every other one, as faint as they are on their way out
                var alpha = 0.3 * weight * fade * (i > GridSteps ? Clamp(oddAlpha, 0, 1) : 1.0);
                _line.Color = WithAlpha(_symbol, alpha);
                _canvas.DrawPath(_gridPaths[i], _line);
            }
        }

        // ---------------------------------------------------------------------------
        // Attitude

        private void DrawPitchLadder(HudFrame f)
        {
            var color = _symbol;
            var fade = new Fade(FadeKind.Radial, 0f, 0f, 0.68f * _fieldRadius, _fieldRadius);
            var gap = 4.2f * _unit;
            var tick = 0.9f * _unit;

            _canvas.Save();
            _canvas.Translate(_cx, _cy);
            _canvas.RotateDegrees((float) -f.Roll);

            var horizon = NewPath();
            var rungs = NewPath();
            _labels.Clear();
            for (var angle = -90; angle <= 90; angle += 5)
            {
                var y = (float) ((f.Pitch - angle) * _pxPerDegree);
                if (Math.Abs(y) > _fieldRadius)
                    continue;

                if (angle == 0)
                {
                    horizon.MoveTo(-_fieldRadius, y);
                    horizon.LineTo(-gap, y);
                    horizon.MoveTo(gap, y);
                    horizon.LineTo(_fieldRadius, y);
                    continue;
                }

                if (Math.Abs(angle) == 90)
                {
                    // Zenith and nadir
                    var r = 1.2f * _unit;
                    rungs.AddCircle(0f, y, r);
                    var d = (angle > 0 ? 0.35f : 0.7f) * r;
                    rungs.MoveTo(-d, y - d);
                    rungs.LineTo(d, y + d);
                    rungs.MoveTo(d, y - d);
                    rungs.LineTo(-d, y + d);
                    continue;
                }

                if (angle % 10 != 0)
                {
                    // Five-degree marks: short, plain, and only with room for them
                    if (_detail != Detail.Full)
                        continue;
                    for (var side = -1; side <= 1; side += 2)
                    {
                        var length = 2.2f * _unit;
                        if (angle > 0)
                        {
                            rungs.MoveTo(side * gap, y);
                            rungs.LineTo(side * (gap + length), y);
                        }
                        else
                        {
                            rungs.MoveTo(side * gap, y);
                            rungs.LineTo(side * (gap + 0.4f * length), y);
                            rungs.MoveTo(side * (gap + 0.6f * length), y);
                            rungs.LineTo(side * (gap + length), y);
                        }
                    }

                    continue;
                }

                var rungLength = 7f * _unit;
                // Climb lines are solid; dive lines are dashed and bent by half the pitch angle, ends toward the horizon
                var bend = angle < 0 ? Rad(-angle / 2.0) : 0.0;
                var towardHorizon = angle > 0 ? 1f : -1f;
                for (var side = -1; side <= 1; side += 2)
                {
                    var innerX = side * gap;
                    var directionX = (float) (side * Math.Cos(bend));
                    var directionY = (float) -Math.Sin(bend);
                    var outerX = innerX + directionX * rungLength;
                    var outerY = y + directionY * rungLength;
                    var tickY = outerY + towardHorizon * tick;
                    if (angle > 0)
                    {
                        rungs.MoveTo(innerX, y);
                        rungs.LineTo(outerX, outerY);
                        rungs.LineTo(outerX, tickY);
                    }
                    else
                    {
                        var dash = rungLength / 4.2f;
                        for (var i = 0; i < 3; i++)
                        {
                            var start = i * 1.6f * dash;
                            rungs.MoveTo(innerX + directionX * start, y + directionY * start);
                            rungs.LineTo(innerX + directionX * (start + dash), y + directionY * (start + dash));
                        }

                        rungs.LineTo(outerX, tickY);
                    }

                    if (_detail != Detail.Minimal)
                    {
                        _labels.Add(new Label(outerX + directionX * 0.8f * _unit,
                            outerY + directionY * 0.8f * _unit + towardHorizon * tick * 0.5f, PitchLabels[angle + 90],
                            side < 0 ? Align.Right : Align.Left));
                    }
                }
            }

            Stroke(horizon, color, 1.25f * _lineWidth, fade);
            Stroke(rungs, color, 0f, fade);
            foreach (var label in _labels)
                Text(label.X, label.Y, _smallTextSize, label.Text, color, label.Align, fade.AlphaAt(label.X, label.Y));
            _canvas.Restore();
        }

        private void DrawBankScale(HudFrame f)
        {
            var color = _symbol;
            var r = _fieldRadius;

            var scale = NewPath();
            // the lower third of the circle, from its right to its left
            scale.AddArc(new SKRect(_cx - r, _cy - r, _cx + r, _cy + r), 30f, 120f);
            foreach (var angle in BankMarks)
            {
                var length = Math.Abs(angle) % 30 == 0 ? 1.7f * _unit : 0.9f * _unit;
                float x, y;
                Along(angle, out x, out y);
                scale.MoveTo(_cx + x * r, _cy + y * r);
                scale.LineTo(_cx + x * (r + length), _cy + y * (r + length));
            }

            // Fixed reference under the scale's zero
            scale.MoveTo(_cx, _cy + r + 0.25f * _unit);
            scale.LineTo(_cx - 0.7f * _unit, _cy + r + 1.5f * _unit);
            scale.LineTo(_cx + 0.7f * _unit, _cy + r + 1.5f * _unit);
            scale.Close();
            Stroke(scale, color);

            // The pointer turns with the horizon, red as the legacy HUD's, and bigger past 45 degrees as its is bolder
            float directionX, directionY;
            Along(f.Roll, out directionX, out directionY);
            var acrossX = directionY;
            var acrossY = -directionX;
            var steep = Math.Abs(f.Roll) > 45.0 ? 1.3f : 1f;
            var tipX = _cx + directionX * (r - 0.25f * _unit);
            var tipY = _cy + directionY * (r - 0.25f * _unit);
            var backX = _cx + directionX * (r - steep * 1.7f * _unit);
            var backY = _cy + directionY * (r - steep * 1.7f * _unit);
            var pointer = NewPath();
            pointer.MoveTo(tipX, tipY);
            pointer.LineTo(backX + acrossX * steep * 0.8f * _unit, backY + acrossY * steep * 0.8f * _unit);
            pointer.LineTo(backX - acrossX * steep * 0.8f * _unit, backY - acrossY * steep * 0.8f * _unit);
            pointer.Close();
            Fill(pointer, f.Connected ? Reference : NoLink);
        }

        /// <summary>From straight down, toward the right for positive angles.</summary>
        private static void Along(double degrees, out float x, out float y)
        {
            var radians = Rad(degrees);
            x = (float) Math.Sin(radians);
            y = (float) Math.Cos(radians);
        }

        /// <summary>
        /// The nose: where the camera and the airframe point. It never moves, and is red, as the legacy HUD's aircraft
        /// symbol, link or not: it is the airframe, not a value.
        /// </summary>
        private void DrawWaterline()
        {
            var u = _unit;
            var w = NewPath();
            w.MoveTo(_cx - 3.8f * u, _cy);
            w.LineTo(_cx - 1.9f * u, _cy);
            w.LineTo(_cx - 0.95f * u, _cy + 1.4f * u);
            w.LineTo(_cx, _cy);
            w.LineTo(_cx + 0.95f * u, _cy + 1.4f * u);
            w.LineTo(_cx + 1.9f * u, _cy);
            w.LineTo(_cx + 3.8f * u, _cy);
            Stroke(w, Reference, 1.5f * _lineWidth);
        }

        /// <summary>
        /// Where the vehicle is going through the air, as the legacy HUD's marker: below the nose by the angle of attack
        /// and right of it by the sideslip, on the pitch ladder's scale. The autopilot works both out itself, so the
        /// marker holds steady, and they are the airframe's own angles, so it doesn't turn with the horizon.
        /// </summary>
        private void DrawFlightPathMarker(HudFrame f)
        {
            if (!f.FlightPathValid)
                return;

            var offsetX = (float) (f.FlightPathSsa * _pxPerDegree);
            var offsetY = (float) (f.FlightPathAoa * _pxPerDegree);
            var limit = _fieldRadius - 3f * _unit;
            var distance = (float) Hypot(offsetX, offsetY);
            var limited = distance > limit;
            if (limited)
            {
                offsetX *= limit / distance;
                offsetY *= limit / distance;
            }

            // The legacy HUD's shape: wings and a fin as long again as the circle's radius
            var cx = _cx + offsetX;
            var cy = _cy + offsetY;
            var r = 1.5f * _unit;
            var marker = NewPath();
            marker.AddCircle(cx, cy, r);
            marker.MoveTo(cx - 2f * r, cy);
            marker.LineTo(cx - r, cy);
            marker.MoveTo(cx + r, cy);
            marker.LineTo(cx + 2f * r, cy);
            marker.MoveTo(cx, cy - r);
            marker.LineTo(cx, cy - 2f * r);
            if (limited)
            {
                // Off the field of view: held at its edge and crossed out
                var d = 0.7f * r;
                marker.MoveTo(cx - d, cy - d);
                marker.LineTo(cx + d, cy + d);
                marker.MoveTo(cx + d, cy - d);
                marker.LineTo(cx - d, cy + d);
            }

            // red, as the legacy HUD's
            Stroke(marker, f.Connected ? Reference : NoLink, 1.15f * _lineWidth);
        }

        // ---------------------------------------------------------------------------
        // Heading

        private void DrawHeadingTape(HudFrame f)
        {
            var color = _symbol;
            var halfWidth = Math.Min(0.27f * f.Width, _tapeOffset - 6f * _unit);
            // clear of the rows in the corners, with the bugs held at its ends
            if (!_leftHead.IsEmpty)
                halfWidth = Math.Min(halfWidth, _cx - _leftHead.Right - 1.5f * _unit);
            if (!_rightHead.IsEmpty)
                halfWidth = Math.Min(halfWidth, _rightHead.Left - _cx - 1.5f * _unit);
            halfWidth = Math.Max(10f * _unit, halfWidth);
            var pxPerDegree = (float) (halfWidth / HeadingHalfRange);
            var fade = new Fade(FadeKind.Horizontal, _cx, 0f, 0.7f * halfWidth, halfWidth);
            var heading = f.Heading;
            var labelY = _margin + 0.5f * _smallTextSize + 0.2f * _unit;
            var baseY = labelY + 0.6f * _smallTextSize + 1.5f * _unit;

            Func<double, float> xFor = bearing =>
                _cx + (float) Clamp(Wrap180(bearing - heading), -HeadingHalfRange, HeadingHalfRange) * pxPerDegree;

            // The readout sits on the tape's center, over the marks it would hide, its caret on the base line
            var text = (Round(heading) % 360).ToString("000", Invariant);
            var boxHalfWidth = (TextWidth(_largeTextSize, text) + 1.6f * _unit) / 2f;
            var boxHeight = 1.3f * _largeTextSize;
            var boxTop = labelY - 0.65f * _largeTextSize;
            var boxBottom = boxTop + boxHeight;

            var ticks = NewPath();
            var labelled = _detail != Detail.Minimal;
            var labelStep = 10f * pxPerDegree >= 2.4f * TextWidth(_smallTextSize, "00") ? 10 : 30;
            var first = (int) Math.Ceiling((heading - HeadingHalfRange) / 5.0) * 5;
            for (var degrees = first; degrees <= heading + HeadingHalfRange; degrees += 5)
            {
                var x = _cx + (float) (degrees - heading) * pxPerDegree;
                if (Math.Abs(x - _cx) < boxHalfWidth + 0.4f * _unit)
                    continue;
                var wrapped = (degrees % 360 + 360) % 360;
                ticks.MoveTo(x, baseY);
                ticks.LineTo(x, baseY - (wrapped % 10 == 0 ? 1.4f : 0.7f) * _unit);
                if (labelled && wrapped % labelStep == 0 &&
                    Math.Abs(x - _cx) > boxHalfWidth + 0.8f * _smallTextSize)
                {
                    var label = wrapped % 90 == 0 ? Cardinals[wrapped / 90] : HeadingLabels[wrapped / 10];
                    Text(x, labelY, _smallTextSize, label, color, Align.Center, fade.AlphaAt(x, labelY));
                }
            }

            Stroke(ticks, color, 0f, fade);

            // Where the heading will be in a few seconds at this turn rate
            var turn = Clamp(f.TurnRate * TurnTrendSeconds, -HeadingHalfRange, HeadingHalfRange);
            if (Math.Abs(turn) * pxPerDegree > boxHalfWidth)
            {
                var end = _cx + (float) turn * pxPerDegree;
                var trend = NewPath();
                trend.MoveTo(_cx + (turn < 0 ? -boxHalfWidth : boxHalfWidth), baseY);
                trend.LineTo(end, baseY);
                trend.MoveTo(end, baseY - 0.7f * _unit);
                trend.LineTo(end, baseY + 0.7f * _unit);
                Stroke(trend, _trend, 1.6f * _lineWidth);
            }

            var markerY = baseY + 0.5f * _unit;
            if (IsFinite(f.GroundTrack) && Math.Abs(Wrap180(f.GroundTrack - heading)) <= HeadingHalfRange)
            {
                var x = xFor(f.GroundTrack);
                var track = NewPath();
                track.MoveTo(x, markerY);
                track.LineTo(x - 0.6f * _unit, markerY + 1.0f * _unit);
                track.LineTo(x + 0.6f * _unit, markerY + 1.0f * _unit);
                track.Close();
                Fill(track, color);
            }

            if (IsFinite(f.TargetHeading))
            {
                // Notched bug on the heading the autopilot is steering for, in the theme's target color as the legacy
                // HUD's marker, held at the tape's end when off it
                var x = xFor(f.TargetHeading);
                var half = 1.0f * _unit;
                var bug = NewPath();
                bug.MoveTo(x - 0.4f * _unit, markerY);
                bug.LineTo(x - half, markerY);
                bug.LineTo(x - half, markerY + 1.1f * _unit);
                bug.LineTo(x + half, markerY + 1.1f * _unit);
                bug.LineTo(x + half, markerY);
                bug.LineTo(x + 0.4f * _unit, markerY);
                bug.LineTo(x, markerY + 0.55f * _unit);
                bug.Close();
                Fill(bug, _target);
            }

            if (f.HomeSet && IsFinite(f.HeadingToHome) && IsFinite(f.DistanceToHome) && f.DistanceToHome > 0.0)
            {
                // Home, green as on the legacy HUD, with a chevron pointing on round when it is off the tape, at its
                // end
                var relative = Wrap180(f.HeadingToHome - heading);
                var off = Math.Abs(relative) > HeadingHalfRange;
                var side = relative > 0.0 ? 1f : -1f;
                var x = xFor(f.HeadingToHome) - (off ? side * 0.75f * _smallTextSize : 0f);
                var y = markerY + 1.8f * _unit + 0.5f * _smallTextSize;
                Text(x, y, _smallTextSize, "H", _good, Align.Center);
                if (off)
                {
                    var chevronX = x + side * 0.75f * _smallTextSize;
                    var s = 0.3f * _smallTextSize;
                    var chevron = NewPath();
                    chevron.MoveTo(chevronX - side * s, y - s);
                    chevron.LineTo(chevronX, y);
                    chevron.LineTo(chevronX - side * s, y + s);
                    Stroke(chevron, _good);
                }
            }

            var box = NewPath();
            var caret = 0.7f * _unit;
            box.MoveTo(_cx - boxHalfWidth, boxTop);
            box.LineTo(_cx + boxHalfWidth, boxTop);
            box.LineTo(_cx + boxHalfWidth, boxBottom);
            box.LineTo(_cx + caret, boxBottom);
            box.LineTo(_cx, Math.Max(boxBottom + caret, baseY + 0.3f * _unit));
            box.LineTo(_cx - caret, boxBottom);
            box.LineTo(_cx - boxHalfWidth, boxBottom);
            box.Close();
            Plate(box);
            Stroke(box, color);
            Text(_cx, boxTop + boxHeight / 2f, _largeTextSize, text, color, Align.Center);

            if (_detail != Detail.Minimal)
                DrawCrossTrack(f, markerY + 2f * _unit + _smallTextSize);
        }

        /// <summary>Course deviation: dots every 20 m, the diamond on the track, with no label.</summary>
        private void DrawCrossTrack(HudFrame f, float top)
        {
            if (!IsFinite(f.XtrackMeters))
                return;

            var color = _symbol;
            var dot = 5f * _unit;
            var y = top + 0.6f * _unit;
            var scale = NewPath();
            for (var k = -2; k <= 2; k++)
            {
                if (k != 0)
                    scale.AddCircle(_cx + k * dot, y, 0.32f * _unit);
            }

            scale.MoveTo(_cx, y - 0.8f * _unit);
            scale.LineTo(_cx, y + 0.8f * _unit);
            Stroke(scale, WithAlpha(color, 0.8));

            var dots = f.XtrackMeters / XtrackMetersPerDot;
            var limited = Math.Abs(dots) > 2.4;
            var x = _cx + (float) Clamp(dots, -2.4, 2.4) * dot;
            var d = 0.75f * _unit;
            var diamond = NewPath();
            diamond.MoveTo(x, y - d);
            diamond.LineTo(x + d, y);
            diamond.LineTo(x, y + d);
            diamond.LineTo(x - d, y);
            diamond.Close();
            // the autopilot's track, in its color
            if (limited)
                Stroke(diamond, _target);
            else
                Fill(diamond, _target);
        }

        // ---------------------------------------------------------------------------
        // Tapes

        private void DrawTape(HudFrame f, Tape tape)
        {
            var color = _symbol;
            var outward = tape.RightSide ? 1f : -1f;
            var spineX = _cx + outward * _tapeOffset;
            var top = _cy - _tapeHalfHeight;
            var bottom = _cy + _tapeHalfHeight;
            var pxPerUnit = (float) (_tapeHalfHeight / tape.Range);
            Func<double, float> yFor = value => _cy - (float) (value - tape.Value) * pxPerUnit;
            var fade = new Fade(FadeKind.Vertical, spineX, _cy, 0.55f * _tapeHalfHeight, _tapeHalfHeight);
            var labelAlign = tape.RightSide ? Align.Left : Align.Right;
            var labelOffset = 2.3f * _unit;
            var boxHeight = 1.4f * _largeTextSize;

            // Labels at least two and a half text heights apart, ticks at least one and a half units
            var major = NiceStep(2.5 * _smallTextSize / pxPerUnit);
            var minor = major;
            foreach (var divisor in MinorDivisors)
            {
                if (major / divisor * pxPerUnit >= 1.5 * _unit)
                {
                    minor = major / divisor;
                    break;
                }
            }

            // A speed never goes below zero, so the tape stops there
            var end = tape.PositiveOnly ? Math.Min(bottom, yFor(0.0)) : bottom;
            var ticks = NewPath();
            if (end > top)
            {
                ticks.MoveTo(spineX, top);
                ticks.LineTo(spineX, end);
            }

            var lowest = tape.PositiveOnly ? Math.Max(0.0, tape.Value - tape.Range) : tape.Value - tape.Range;
            var firstValue = Math.Ceiling(lowest / minor) * minor;
            for (var value = firstValue; value <= tape.Value + tape.Range; value += minor)
            {
                var y = yFor(value);
                var isMajor = IsMultiple(value, major);
                ticks.MoveTo(spineX, y);
                ticks.LineTo(spineX + outward * (isMajor ? 1.6f : 0.8f) * _unit, y);
                if (isMajor && _detail != Detail.Minimal && Math.Abs(y - _cy) > boxHeight / 2f + 0.5f * _smallTextSize)
                {
                    var x = spineX + outward * labelOffset;
                    Text(x, y, _smallTextSize, Round64(value).ToString(Invariant), color, labelAlign,
                        fade.AlphaAt(x, y));
                }
            }

            Stroke(ticks, color, 0f, fade);

            if (tape.Ground && tape.Value - tape.Range < 0.0)
            {
                // Hatched below the home altitude
                var groundY = Math.Max(top, yFor(0.0));
                var width = 1.6f * _unit;
                var spacing = 0.9f * _unit;
                var hatch = NewPath();
                hatch.MoveTo(spineX, groundY);
                hatch.LineTo(spineX + outward * width, groundY);
                for (var y = groundY + spacing; y < bottom + width; y += spacing)
                {
                    var startY = Math.Min(y, bottom);
                    var endY = Math.Max(groundY, y - width);
                    hatch.MoveTo(spineX + outward * (y - startY), startY);
                    hatch.LineTo(spineX + outward * (y - endY), endY);
                }

                Stroke(hatch, WithAlpha(color, 0.75), 0.6f * _lineWidth, fade);
            }

            if (IsFinite(tape.Target))
            {
                // A bug on the autopilot's target, in the theme's target color, held at the tape's end with its value
                // when off it
                var targetY = yFor(tape.Target);
                var y = Clamp(targetY, top, bottom);
                var inward = -outward;
                var bug = NewPath();
                bug.MoveTo(spineX + inward * 0.35f * _unit, y);
                bug.LineTo(spineX + inward * 1.7f * _unit, y - 0.85f * _unit);
                bug.LineTo(spineX + inward * 1.7f * _unit, y + 0.85f * _unit);
                bug.Close();
                Fill(bug, _target);
                if (targetY != y && _detail != Detail.Minimal)
                {
                    Text(spineX + inward * 2.3f * _unit, y, _smallTextSize, Round64(tape.Target).ToString(Invariant),
                        _target, tape.RightSide ? Align.Right : Align.Left);
                }
            }

            var trendY = Clamp(yFor(tape.Value + tape.Trend), top, bottom);
            if (Math.Abs(trendY - _cy) > boxHeight / 2f + 0.5f * _unit)
            {
                // Where the value is heading over the next few seconds
                var x = spineX - outward * 0.55f * _unit;
                var head = trendY < _cy ? 0.7f * _unit : -0.7f * _unit;
                var trend = NewPath();
                trend.MoveTo(x, _cy);
                trend.LineTo(x, trendY);
                trend.MoveTo(x - 0.45f * _unit, trendY + head);
                trend.LineTo(x, trendY);
                trend.LineTo(x + 0.45f * _unit, trendY + head);
                Stroke(trend, _trend, 1.3f * _lineWidth);
            }

            // Readout over the tape's center, pointing at the spine
            var readoutColor = tape.Alert ? Warning : color;
            var digitsWidth = tape.Digits * TextWidth(_largeTextSize, "0");
            var tipX = spineX + outward * 0.3f * _unit;
            var neckX = spineX + outward * 1.4f * _unit;
            var farX = neckX + outward * (digitsWidth + 1.4f * _unit);
            var box = NewPath();
            box.MoveTo(tipX, _cy);
            box.LineTo(neckX, _cy - 0.32f * boxHeight);
            box.LineTo(neckX, _cy - boxHeight / 2f);
            box.LineTo(farX, _cy - boxHeight / 2f);
            box.LineTo(farX, _cy + boxHeight / 2f);
            box.LineTo(neckX, _cy + boxHeight / 2f);
            box.LineTo(neckX, _cy + 0.32f * boxHeight);
            box.Close();
            Plate(box, true);
            Stroke(box, readoutColor);
            var digitsRight = Math.Max(neckX, farX) - 0.7f * _unit;
            var digits = SKRect.Create(digitsRight - digitsWidth - 0.3f * _unit,
                _cy - boxHeight / 2f + 0.5f * _lineWidth, digitsWidth + 0.3f * _unit, boxHeight - _lineWidth);
            RollingNumber(digits, tape.Value, _largeTextSize, readoutColor);
            if (!tape.RightSide)
            {
                // labels of up to three digits, and the readout
                _speedReach = Math.Max(labelOffset + TextWidth(_smallTextSize, "000"), Math.Abs(farX - spineX)) +
                              _lineWidth;
            }

            if (_detail != Detail.Minimal)
            {
                // over the tape, where the rows in its corner leave room for it
                var captionY = top - 2.2f * _unit;
                var width = TextWidth(_smallTextSize, tape.Caption);
                var caption = LineAt(tape.RightSide ? spineX : spineX - width, captionY, width, _smallTextSize);
                if (!Near(caption, tape.RightSide ? _rightHead : _leftHead))
                {
                    Text(spineX, captionY, _smallTextSize, tape.Caption, WithAlpha(color, 0.85),
                        tape.RightSide ? Align.Left : Align.Right);
                    if (!tape.RightSide)
                        _speedCaption = caption;
                }
            }
        }

        private void DrawSpeedTape(HudFrame f)
        {
            var air = IsFinite(f.Airspeed) && f.Airspeed > 0.0;
            var speed = air ? f.Airspeed : f.Groundspeed;
            DrawTape(f, new Tape
            {
                RightSide = false,
                Value = speed,
                Range = f.SpeedRange,
                Trend = f.Armed ? f.SpeedTrend : 0.0,
                Target = f.TargetSpeed,
                PositiveOnly = true,
                Alert = f.LowSpeed,
                Caption = (air ? "AS " : "GS ") + f.SpeedUnits,
                Digits = 3
            });

            if (_detail == Detail.Minimal)
                return;

            if (air)
            {
                // under the tape, where the rows in the corner leave room for it; as wide as three digits make it, so
                // what keeps clear of it doesn't move as it changes
                var x = _cx - _tapeOffset;
                var y = _cy + _tapeHalfHeight + 1.4f * _unit;
                var text = "GS " + Round64(f.Groundspeed).ToString(Invariant);
                var width = Math.Max(TextWidth(_smallTextSize, text), TextWidth(_smallTextSize, "GS 000"));
                var line = LineAt(x - width, y, width, _smallTextSize);
                if (!Near(line, _leftFoot))
                {
                    Text(x, y, _smallTextSize, text, f.LowGroundspeed ? Caution : _symbol, Align.Right);
                    _speedFoot = line;
                }
            }
        }

        private void DrawAltitudeTape(HudFrame f)
        {
            DrawTape(f, new Tape
            {
                RightSide = true,
                Value = f.Altitude,
                Range = f.AltitudeRange,
                Trend = f.AltitudeTrend,
                Target = f.TargetAltitude,
                Ground = f.HomeSet,
                Caption = "ALT " + f.AltitudeUnits,
                Digits = 4
            });

            if (_detail == Detail.Minimal)
                return;

            // under the tape, where the rows in the corner leave room for it
            var climb = "VS " + (f.VerticalSpeed >= 0.0 ? "+" : "") + f.VerticalSpeed.ToString("0.0", Invariant);
            var x = _cx + _tapeOffset;
            var y = _cy + _tapeHalfHeight + 1.4f * _unit;
            var line = LineAt(x, y, Math.Max(TextWidth(_smallTextSize, climb), TextWidth(_smallTextSize, "VS +00.0")),
                _smallTextSize);
            if (!Near(line, _rightFoot))
            {
                Text(x, y, _smallTextSize, climb, _symbol, Align.Left);
                _altitudeFoot = line;
            }
        }

        // ---------------------------------------------------------------------------
        // Corners

        private void DrawSystems(HudFrame f)
        {
            _leftTop = _margin;
            if (!f.HasVehicle || _detail == Detail.Minimal)
                return;

            var normal = _symbol;
            _rows.Clear();
            // the link as its bars, then its quality
            if (!f.Connected)
            {
                _rows.Add(new Row("", "LOST", 2, 0, false, 0.0));
            }
            else if (IsFinite(f.LinkQuality))
            {
                _rows.Add(new Row("", Round(f.LinkQuality).ToString(Invariant) + "%",
                    f.LinkQuality >= 80.0 ? 0 : f.LinkQuality >= 50.0 ? 1 : 2, 0, false, f.LinkQuality));
            }

            // the EKF and the vibration as the legacy HUD has them: their names in green, orange or red. The GPS is on the
            // main bar, so it isn't here
            if (f.EkfCustom)
                _rows.Add(new Row("EKF", "", 0, 1, true));
            else if (IsFinite(f.EkfStatus))
                _rows.Add(new Row("EKF", "", f.EkfStatus > EkfWarning ? 2 : f.EkfStatus > EkfCaution ? 1 : 0, 1));

            if (f.VibrationCustom)
                _rows.Add(new Row("VIB", "", 0, 2, true));
            else if (IsFinite(f.Vibration))
                _rows.Add(new Row("VIB", "", f.Vibration > VibrationWarning ? 2 : f.Vibration > VibrationCaution ? 1 : 0, 2));

            if (IsFinite(f.Load) && f.Load >= 90.0)
                _rows.Add(new Row("CPU", Round(f.Load).ToString(Invariant) + "%", 1));

            var size = _smallTextSize;
            var left = _margin;
            var barStep = 0.75f * _unit;
            var barsWidth = 2f * barStep + 0.45f * _unit;
            var y = _margin + 0.5f * size + 0.2f * _unit;
            var drawn = false;
            foreach (var row in _rows)
            {
                // each in the color of how it is, green while well; a plugin's row is kept for it to draw
                var color = row.Level == 2 ? Warning : row.Level == 1 ? Caution : _good;
                var signal = IsFinite(row.Signal);
                var x = left;
                if (signal)
                {
                    // The legacy HUD's three bars, lit past 20, 50 and 80%
                    var lit = NewPath();
                    var dark = NewPath();
                    for (var i = 0; i < 3; i++)
                    {
                        var height = (0.4f + 0.3f * i) * 0.8f * size;
                        var bar = SKRect.Create(left + i * barStep, y + 0.4f * size - height, 0.45f * _unit, height);
                        (row.Signal > SignalBars[i] ? lit : dark).AddRect(bar);
                    }

                    if (!row.Custom)
                    {
                        Fill(lit, color);
                        Fill(dark, WithAlpha(normal, 0.35));
                    }

                    x += barsWidth + 0.6f * _unit;
                }

                // the link's quality in the HUD's own color, its bars saying how it is; LOST in red. EKF and VIB in bold
                var text = row.Label.Length > 0 && row.Value.Length > 0 ? row.Label + " " + row.Value : row.Label + row.Value;
                var bold = row.Hit != 0;
                var textWidth = row.Custom ? TextWidth(size, "VIB 00.00") : TextWidth(size, text, bold);
                if (!row.Custom)
                    Text(x, y, size, text, signal && f.Connected ? normal : color, bold: bold);
                var box = SKRect.Create(left - 0.4f * _unit, y - 0.75f * size, x - left + textWidth + 0.8f * _unit,
                    1.5f * size);

                if (row.Hit == 1)
                    _hits.Ekf = box;
                else if (row.Hit == 2)
                    _hits.Vibration = box;
                // a value at its widest, 100%, so what keeps clear of the rows doesn't move with it
                var widest = row.Value.Length == 0
                    ? textWidth
                    : Math.Max(textWidth, TextWidth(size, row.Label.Length > 0 ? row.Label + " 100%" : "100%"));
                _leftHead = Join(_leftHead, LineAt(left, y, x - left + widest, size));
                y += 1.8f * size;
                drawn = true;
            }

            if (drawn)
                _leftTop = y - 1.8f * size + 0.75f * size + 1.2f * _unit;
        }

        private void DrawBatteries(HudFrame f)
        {
            if (!f.HasVehicle)
                return;

            var right = f.Width - _margin;
            var y = _margin + 0.5f * _textSize + 0.2f * _unit;
            DrawBattery(f, "BAT", f.Battery, right, ref y);
            if (IsFinite(f.Battery2.Voltage) && f.Battery2.Voltage > 0.0)
                DrawBattery(f, "BAT2", f.Battery2, right, ref y);
        }

        private void DrawBattery(HudFrame f, string label, HudBattery battery, float right, ref float y)
        {
            var voltage = Optional(battery.Voltage);
            var remaining = Optional(battery.Remaining);
            if (!IsFinite(voltage) && !IsFinite(remaining))
                return;

            var color = battery.State >= 2 ? Warning : battery.State == 1 ? Caution : _symbol;
            var percent = IsFinite(remaining)
                ? Round(Clamp(remaining, 0, 100)).ToString(Invariant) + "%"
                : voltage.ToString("0.0", Invariant) + "V";
            // what keeps clear of the corner goes by each value at its widest, so it doesn't move as they change: the
            // percentage at 100%, or the voltage shown where there is none
            var valueWidth = Math.Max(TextWidth(_textSize, IsFinite(remaining) ? "100%" : "00.0V"),
                Text(right, y, _textSize, percent, color, Align.Right));
            if (_detail == Detail.Minimal)
            {
                _rightHead = Join(_rightHead, LineAt(right - valueWidth, y, valueWidth, _textSize));
                y += 1.6f * _textSize;
                return;
            }

            var labelWidth = TextWidth(_smallTextSize, label + " ");
            var percentWidth = TextWidth(_textSize, "100%");
            // clear of the voltage too
            var labelRight = right - valueWidth - 0.4f * _unit;
            var labelLeft = labelRight -
                            Text(labelRight, y, _smallTextSize, label, WithAlpha(color, 0.85), Align.Right);
            _rightHead = Join(_rightHead, LineAt(labelLeft, y, right - labelLeft, _textSize));
            y += 0.5f * _textSize + 0.7f * _unit;

            // Ten-segment gauge under the percentage
            if (IsFinite(remaining))
            {
                var width = percentWidth + labelWidth;
                var height = 0.75f * _unit;
                var gap = 0.3f * _unit;
                var segment = (width - 9f * gap) / 10f;
                var lit = Round(Clamp(remaining, 0, 100) / 10.0);
                var on = NewPath();
                var off = NewPath();
                for (var i = 0; i < 10; i++)
                    (i < lit ? on : off).AddRect(SKRect.Create(right - width + i * (segment + gap), y, segment, height));
                // green while the pack is well
                Fill(on, battery.State == 0 ? _good : color);
                Stroke(off, WithAlpha(color, 0.5), 0.5f * _lineWidth);
                _rightHead = Join(_rightHead, SKRect.Create(right - width, y, width, height));
                y += height + 0.6f * _unit;
            }

            // The pack's voltage, or its cells' as "4S 3.92V", and its current
            var details = "";
            var widest = "";
            if (IsFinite(voltage))
            {
                details = battery.Cells > 0
                    ? battery.Cells.ToString(Invariant) + "S " + (voltage / battery.Cells).ToString("0.00", Invariant) + "V"
                    : voltage.ToString("0.0", Invariant) + "V";
                widest = battery.Cells > 0 ? "0S 0.00V" : "00.0V";
            }

            if (IsFinite(battery.Current) && _detail == Detail.Full)
            {
                details += (details.Length > 0 ? " " : "") + battery.Current.ToString("0.0", Invariant) + "A";
                widest += (widest.Length > 0 ? " " : "") + "00.0A";
            }

            y += 0.5f * _smallTextSize;
            if (details.Length > 0)
            {
                var detailsWidth = Math.Max(TextWidth(_smallTextSize, widest),
                    Text(right, y, _smallTextSize, details, WithAlpha(color, 0.85), Align.Right));
                _rightHead = Join(_rightHead, LineAt(right - detailsWidth, y, detailsWidth, _smallTextSize));
            }

            y += 0.5f * _smallTextSize + 1.6f * _unit + 0.5f * _textSize;
        }

        private void DrawNavigation(HudFrame f)
        {
            if (!f.HasVehicle || _detail == Detail.Minimal)
                return;

            var full = _detail == Detail.Full;
            var color = _symbol;
            var right = f.Width - _margin;
            var arrowSize = 1.1f * _smallTextSize;
            var y = f.Height - _margin - 0.5f * _smallTextSize;

            // Right-aligned rows from the bottom up: label, an arrow relative to the nose in its color, value
            Action<string, double, SKColor, string, float> row = (label, bearing, arrowColor, value, size) =>
            {
                var x = right - TextWidth(size, value);
                Text(x, y, size, value, color);
                if (IsFinite(bearing))
                {
                    x -= 0.5f * _unit + arrowSize / 2f;
                    Arrow(x, y, arrowSize, bearing - f.Heading, arrowColor);
                    x -= arrowSize / 2f;
                }

                x -= 0.6f * _unit;
                x -= Text(x, y, _smallTextSize, label, WithAlpha(color, 0.85), Align.Right);
                _rightFoot = Join(_rightFoot, LineAt(x, y, right - x, Math.Max(size, arrowSize)));
                y -= 1.9f * size;
            };

            if (IsFinite(f.WindSpeed))
            {
                // The arrow shows where the wind blows to
                var arrow = IsFinite(f.WindDirection) && f.WindSpeed >= 0.05;
                row("WIND", arrow ? f.WindDirection + 180.0 : double.NaN, color,
                    f.WindSpeed.ToString("0.0", Invariant) + f.SpeedUnits, _smallTextSize);
            }

            if (full && f.HomeSet && IsFinite(f.DistanceToHome))
            {
                // H, with its arrow green, as home is on the heading tape
                row("H", f.DistanceToHome > 0.0 ? f.HeadingToHome : double.NaN, _good,
                    FormatDistance(f.DistanceToHome, f), _smallTextSize);
            }

            // where the autopilot is going is in the bottom-left corner (DrawArming)
        }

        // where the autopilot is going, in its targets' color, from the left: its name, an arrow to it relative to the nose and
        // how far, over its ETA where it is moving, the lowest at y. Returns how far up they reach, or y where there is none
        private float DrawTarget(HudFrame f, float y)
        {
            if (!IsFinite(f.WpDistance))
                return y;

            if (IsFinite(f.WpEta))
            {
                var after = _margin + Text(_margin, y, _smallTextSize, "ETA", WithAlpha(_symbol, 0.85)) + 0.6f * _unit;
                var end = after + Text(after, y, _smallTextSize, FormatTime(f.WpEta), _symbol);
                _leftFoot = Join(_leftFoot, LineAt(_margin, y, end - _margin, _smallTextSize));
                // spaced as the rows at the right are
                y -= 1.9f * _smallTextSize;
            }

            var label = "WP";
            var mode = f.Mode.ToLowerInvariant();
            if (mode == "auto" && f.WpNumber > 0)
                label = "WP " + f.WpNumber.ToString(Invariant);
            else if (mode == "loiter")
                label = "LOITER";
            else if (mode == "rtl")
                label = "RTL";
            else if (mode == "guided")
                label = "GUIDED";

            var x = _margin + Text(_margin, y, _smallTextSize, label, WithAlpha(_symbol, 0.85)) + 0.6f * _unit;
            var arrowSize = 1.1f * _smallTextSize;
            if (IsFinite(f.WpBearing) && f.WpDistance > 0.0)
            {
                Arrow(x + arrowSize / 2f, y, arrowSize, f.WpBearing - f.Heading, _target);
                x += arrowSize + 0.5f * _unit;
            }

            // as large as the rest of the line, as home's is
            x += Text(x, y, _smallTextSize, FormatDistance(f.WpDistance, f), _symbol);
            _leftFoot = Join(_leftFoot, LineAt(_margin, y, x - _margin, arrowSize));
            return y - 0.5f * _smallTextSize;
        }

        /// <summary>
        /// Whether a disarmed vehicle is ready to arm (a click shows its pre-arm checks) and the safety switch, in the
        /// bottom-left corner. Armed or disarmed is on the main bar, so it isn't on the HUD.
        /// </summary>
        private void DrawArming(HudFrame f)
        {
            _leftBottom = f.Height - _margin;
            if (!f.HasVehicle || _detail == Detail.Minimal)
                return;

            var y = f.Height - _margin - 0.5f * _smallTextSize;
            var top = _leftBottom;

            // the target at the foot, where it stays as the vehicle arms, and the arming state over it
            var over = DrawTarget(f, y);
            if (over < y)
            {
                top = over;
                y = over - 1.2f * _smallTextSize;
            }

            if (!f.Armed && f.PrearmAvailable)
            {
                var width = Text(_margin, y, _smallTextSize, f.PrearmOk ? "READY TO ARM" : "NOT READY",
                    f.PrearmOk ? _good : Caution, bold: true);
                _hits.Prearm = SKRect.Create(_margin - 0.4f * _unit, y - 0.75f * _smallTextSize, width + 0.8f * _unit,
                    1.5f * _smallTextSize);
                _leftFoot = Join(_leftFoot, LineAt(_margin, y, width, _smallTextSize));
                top = y - 0.5f * _smallTextSize;
                y -= 1.7f * _smallTextSize;
            }

            if (f.SafetyActive)
            {
                var width = Text(_margin, y, _smallTextSize, "SAFETY ON", Caution);
                _leftFoot = Join(_leftFoot, LineAt(_margin, y, width, _smallTextSize));
                top = y - 0.5f * _smallTextSize;
            }

            if (top < _leftBottom)
                _leftBottom = top - 1.2f * _unit;
        }

        /// <summary>
        /// The user's own readouts, as text alone in the left column, between the system rows and the pre-arm state: each
        /// label with its value in bold on the line under it, both at the left, at the HUD's small text size or as much
        /// smaller as it takes to fit the column. Only past the least size is a label cut short, a value made smaller
        /// still and what doesn't fit counted on its last line.
        /// </summary>
        private void DrawUserItems(HudFrame f)
        {
            var items = f.UserItems;
            if (items == null || items.Count == 0 || _detail == Detail.Minimal)
                return;

            var color = _symbol;
            var pad = 0.6f * _unit;
            var left = Math.Max(1f, _margin - pad);
            var top = _leftTop;
            var bottom = _leftBottom;
            float right;
            if (f.ShowSpeed)
            {
                // clear of the speed tape's labels and readout, and under its caption and over the ground speed under
                // it where those reach as far
                right = _cx - _tapeOffset - _speedReach - pad;
                if (!_speedCaption.IsEmpty && _speedCaption.Left < right + pad)
                    top = Math.Max(top, _speedCaption.Bottom + pad);
                if (!_speedFoot.IsEmpty && _speedFoot.Left < right + pad)
                    bottom = Math.Min(bottom, _speedFoot.Top - pad);
            }
            else
            {
                // or of the pitch ladder without it
                right = _cx - _fieldRadius - 2f * _unit;
            }

            var width = right - left - 2f * pad;
            var room = bottom - top - 2f * pad;
            // In the values' size: a line of the user's text, or the count of what isn't shown, is a line; a label and
            // its value are two, the value nearer its label than the next, with as much room over the label as under
            // the value
            const float line = 1.3f, pair = 2.35f, least = 7f;
            if (width < 2f * least || room < line * least)
                return;

            // The HUD's small text, or as small as it takes for all of it to fit the column's height and width, down
            // to the least that can be read
            var lines = 0f;
            foreach (var item in items)
                lines += item.Value == null ? line : pair;
            // (a hair under the height, so the sum of the lines comes out within it)
            var size = Math.Min(_smallTextSize, 0.999f * room / lines);
            var widest = WidestUserItem(items, size);
            if (widest > width)
                size *= width / widest;
            size = Math.Max(least, size);
            // whole pixels can come out a little wider
            while (size > least && WidestUserItem(items, size) > width)
                size = Math.Max(least, size - 0.5f);

            var labelSize = UserLabelSize(size);
            var lineHeight = line * size;
            var pairHeight = pair * size;

            // as many as fit, the last line counting the rest
            var used = 0f;
            var shown = 0;
            while (shown < items.Count)
            {
                var height = items[shown].Value == null ? lineHeight : pairHeight;
                // the last one needs no line for the rest under it
                var after = shown + 1 < items.Count ? lineHeight : 0f;
                if (used + height + after > room)
                    break;
                used += height;
                shown++;
            }

            var more = shown < items.Count ? "+" + (items.Count - shown).ToString(Invariant) + " MORE" : null;
            if (more != null)
            {
                if (used + lineHeight > room)
                    return;
                used += lineHeight;
            }

            // as wide as its widest line, within the column
            var blockWidth = Math.Min(width, Math.Max(TextWidth(labelSize, more), WidestUserItem(items, size, shown)));

            var textLeft = left + pad;
            var y = top + pad;
            for (var i = 0; i < shown; i++)
            {
                var item = items[i];
                Text(textLeft, y + 0.65f * size, labelSize, Fit(labelSize, item.Label, blockWidth), color);
                if (item.Value == null)
                {
                    // a line of the user's text
                    y += lineHeight;
                    continue;
                }

                // a value wider than the block made smaller, as a number cut short would read as another
                var value = TextWidth(size, item.Value, true);
                var valueSize = value > blockWidth ? size * blockWidth / value : size;
                Text(textLeft, y + 1.65f * size, valueSize, item.Value, color, bold: true);
                y += pairHeight;
            }

            if (more != null)
                Text(textLeft, y + 0.65f * size, labelSize, more, color);
        }

        /// <summary>A user item's label beside its value's size: a little smaller, and never under the least.</summary>
        private static float UserLabelSize(float size)
        {
            return Math.Max(6f, 0.85f * size);
        }

        /// <summary>
        /// The widest label or bold value of the first <paramref name="count"/> user items (all by default), at a value
        /// size.
        /// </summary>
        private float WidestUserItem(IList<HudUserItem> items, float size, int count = int.MaxValue)
        {
            var labelSize = UserLabelSize(size);
            var widest = 0f;
            for (var i = 0; i < Math.Min(count, items.Count); i++)
                widest = Math.Max(widest,
                    Math.Max(TextWidth(labelSize, items[i].Label), TextWidth(size, items[i].Value, true)));
            return widest;
        }

        private void DrawFlightMode(HudFrame f)
        {
            if (!f.HasVehicle)
                return;

            var color = _symbol;
            var mode = _mode = f.Mode.Length == 0 ? "----" : f.Mode.ToUpperInvariant();
            var size = _detail == Detail.Minimal ? _textSize : _largeTextSize;
            var halfWidth = TextWidth(size, mode, true) / 2f + 1.2f * _unit;
            var halfHeight = 0.72f * size;
            var y = f.Height - _margin - halfHeight;
            var arm = 0.9f * _unit;

            Plate(SKRect.Create(_cx - halfWidth, y - halfHeight, 2f * halfWidth, 2f * halfHeight));
            var brackets = NewPath();
            for (var side = -1; side <= 1; side += 2)
            {
                var x = _cx + side * halfWidth;
                brackets.MoveTo(x - side * arm, y - halfHeight);
                brackets.LineTo(x, y - halfHeight);
                brackets.LineTo(x, y + halfHeight);
                brackets.LineTo(x - side * arm, y + halfHeight);
            }

            Stroke(brackets, color);
            Text(_cx, y, size, mode, color, Align.Center, bold: true);
        }

        private void DrawAlerts(HudFrame f)
        {
            var y = _cy - 0.42f * _fieldRadius;
            if (f.HasVehicle && !f.Connected)
                y = AlertCallout(y, "LINK LOST", Warning, true);
            if (f.HasVehicle && f.Failsafe)
                AlertCallout(y, "FAILSAFE", Warning, true);

            if (f.HasVehicle && f.Message.Length > 0)
            {
                // Over the flight mode, as wide as it needs up to the HUD's width less its margins; only a message wider than
                // that is shrunk, and one too wide even then is cut short
                var color = SeverityColor(f.MessageSeverity, _symbol);
                var maxWidth = f.Width - 2f * (_margin + _unit);
                var size = _textSize;
                var width = TextWidth(size, f.Message) + 1.6f * size;
                if (width > maxWidth)
                {
                    // to the whole pixels text is drawn in, which a size worked out from the width can round up past
                    var least = 0.8f * _smallTextSize;
                    size = (float) Math.Floor(size * maxWidth / width);
                    while (size > least && TextWidth(size, f.Message) + 1.6f * size > maxWidth)
                        size--;
                    size = Math.Max(least, size);
                }

                var message = Fit(size, f.Message, maxWidth - 1.6f * size);
                var messageWidth = TextWidth(size, message) + 1.6f * size;
                var plate = SKRect.Create(_cx - messageWidth / 2f, _messageBottom - 1.6f * size, messageWidth,
                    1.6f * size);
                // over the rows in the corners and the lines under the tapes where it would cover them
                for (var i = 0; i < 4; i++)
                {
                    if (!(Lift(ref plate, _leftFoot) | Lift(ref plate, _rightFoot) | Lift(ref plate, _speedFoot) |
                          Lift(ref plate, _altitudeFoot)))
                        break;
                }

                Plate(plate);
                Text(_cx, plate.MidY, size, message, color, Align.Center);
            }
        }

        /// <summary>Moves a plate up over what it would cover; returns whether it moved.</summary>
        private bool Lift(ref SKRect plate, SKRect below)
        {
            if (!Near(plate, below))
                return false;
            plate.Offset(0f, below.Top - 0.5f * _unit - plate.Bottom);
            return true;
        }

        /// <summary>Whether one thing would cover another, or come within half a unit of it.</summary>
        private bool Near(SKRect rect, SKRect other)
        {
            var gap = 0.5f * _unit;
            return !rect.IsEmpty && !other.IsEmpty && rect.Left < other.Right + gap && rect.Right > other.Left - gap &&
                   rect.Top < other.Bottom + gap && rect.Bottom > other.Top - gap;
        }

        /// <summary>A callout over the center, the next going above it; returns where the next goes.</summary>
        private float AlertCallout(float y, string text, SKColor color, bool flashing)
        {
            if (flashing)
                _hits.Blinking = true;
            var rect = Callout(y, _largeTextSize, text, color, !flashing || BlinkOn);
            return y - rect.Height - 0.8f * _unit;
        }

        private static SKColor SeverityColor(int severity, SKColor normal)
        {
            // MAV_SEVERITY: lower is worse; ERROR and worse are warnings, WARNING a caution
            return severity <= 3 ? Warning : severity == 4 ? Caution : normal;
        }

        // ---------------------------------------------------------------------------
        // Helpers

        // m:ss, or h:mm:ss from an hour
        private static string FormatTime(double seconds)
        {
            var total = (long) Math.Round(Clamp(seconds, 0, 359999), MidpointRounding.AwayFromZero);
            if (total >= 3600)
            {
                return (total / 3600).ToString(Invariant) + ":" + (total / 60 % 60).ToString("00", Invariant) + ":" +
                       (total % 60).ToString("00", Invariant);
            }

            return (total / 60).ToString(Invariant) + ":" + (total % 60).ToString("00", Invariant);
        }

        /// <summary>Where a line of text drawn from left, centered on y, is.</summary>
        private static SKRect LineAt(float left, float y, float width, float size)
        {
            return new SKRect(left, y - 0.5f * size, left + width, y + 0.5f * size);
        }

        /// <summary>The rectangle taking in both; an empty one adds nothing.</summary>
        private static SKRect Join(SKRect rect, SKRect other)
        {
            if (rect.IsEmpty)
                return other;
            return new SKRect(Math.Min(rect.Left, other.Left), Math.Min(rect.Top, other.Top),
                Math.Max(rect.Right, other.Right), Math.Max(rect.Bottom, other.Bottom));
        }

        /// <summary>The smallest 1-2-5 step of at least minimum.</summary>
        private static double NiceStep(double minimum)
        {
            var magnitude = Math.Pow(10.0, Math.Floor(Math.Log10(Math.Max(minimum, 1e-6))));
            foreach (var factor in StepFactors)
            {
                if (factor * magnitude >= minimum)
                    return factor * magnitude;
            }

            return 10.0 * magnitude;
        }

        private static bool IsMultiple(double value, double step)
        {
            var ratio = value / step;
            return Math.Abs(ratio - Math.Round(ratio)) < 1e-6;
        }

        private static string[] MakeLabels(int from, int to, string format)
        {
            var labels = new string[to - from + 1];
            for (var i = from; i <= to; i++)
                labels[i - from] = i.ToString(format, Invariant);
            return labels;
        }

        private static SKColor WithAlpha(SKColor color, double alpha)
        {
            return color.WithAlpha((byte) Math.Round(Clamp(color.Alpha * alpha, 0, 255)));
        }

        private static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        private static double FiniteOr(double value, double fallback)
        {
            return IsFinite(value) ? value : fallback;
        }

        /// <summary>A value always shown: zero until reported, held in range.</summary>
        private static double Readout(double value)
        {
            return Clamp(FiniteOr(value, 0), -MaxReadout, MaxReadout);
        }

        /// <summary>A value shown only once reported, held in range.</summary>
        private static double Optional(double value)
        {
            return IsFinite(value) ? Clamp(value, -MaxReadout, MaxReadout) : double.NaN;
        }

        private static double Wrap180(double degrees)
        {
            var wrapped = (degrees + 180.0) % 360.0;
            if (wrapped < 0.0)
                wrapped += 360.0;
            return wrapped - 180.0;
        }

        private static double Wrap360(double degrees)
        {
            var wrapped = degrees % 360.0;
            return wrapped < 0.0 ? wrapped + 360.0 : wrapped;
        }

        private static double Clamp(double value, double min, double max)
        {
            return value < min ? min : value > max ? max : value;
        }

        private static float Clamp(float value, float min, float max)
        {
            return value < min ? min : value > max ? max : value;
        }

        private static int Round(double value)
        {
            return (int) Math.Round(value, MidpointRounding.AwayFromZero);
        }

        private static long Round64(double value)
        {
            return (long) Math.Round(value, MidpointRounding.AwayFromZero);
        }

        private static double Hypot(double x, double y)
        {
            return Math.Sqrt(x * x + y * y);
        }

        private static double Rad(double degrees)
        {
            return degrees * Math.PI / 180.0;
        }

        private static double Deg(double radians)
        {
            return radians * 180.0 / Math.PI;
        }

        private void ClearGlyphs()
        {
            foreach (var glyph in _glyphs.Values)
            {
                if (glyph.Image != null)
                    glyph.Image.Dispose();
            }

            _glyphs.Clear();
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;

            ClearGlyphs();
            foreach (var path in _paths)
                path.Dispose();
            _paths.Clear();
            _line.Dispose();
            _area.Dispose();
            _image.Dispose();
            _text.Dispose();
            _boldText.Dispose();
            _glyphOutline.Dispose();
            _glyphFill.Dispose();
        }
    }
}
