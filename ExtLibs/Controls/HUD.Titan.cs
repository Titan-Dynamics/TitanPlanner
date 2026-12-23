using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Text;
using MissionPlanner.Controls.TitanHud;
using OpenTK.Graphics.OpenGL;
using SkiaSharp;

namespace MissionPlanner.Controls
{
    /// <summary>Which HUD is drawn.</summary>
    public enum HudStyle
    {
        /// <summary>The HUD drawn in HUD.cs's doPaint.</summary>
        Legacy,

        /// <summary>The fighter-style HUD of TitanHud/, from TitanGroundControl.</summary>
        Titan
    }

    /// <summary>How large the Titan HUD's text is.</summary>
    public enum HudTextSize
    {
        /// <summary>As large as the legacy HUD's.</summary>
        Large,
        Medium,
        Small
    }

    /// <summary>
    /// The Titan HUD: the values the HUD is given, put in a <see cref="HudFrame"/> and painted by a
    /// <see cref="HudPainter"/> with Skia into a picture of its own, which is then drawn over the video, if any, as the
    /// legacy HUD draws its own symbology: a texture with OpenGL, an image with GDI+. Plugins' painters, the custom EKF
    /// and vibration renderers, the click zones and the MJPEG stream work as they do with the legacy HUD.
    /// </summary>
    public partial class HUD
    {
        private const double TitanTrendSeconds = 6.0;

        private static readonly Stopwatch TitanClock = Stopwatch.StartNew();

        private HudStyle _style = HudStyle.Legacy;
        private HudTextSize _titanTextSize = HudTextSize.Medium;
        private float _satcount;

        private HudPainter _titanPainter;
        private readonly HudFrame _titanFrame = new HudFrame();
        private readonly HudHits _titanHits = new HudHits();
        private readonly List<HudUserItem> _titanItems = new List<HudUserItem>();
        private readonly List<string> _titanItemKeys = new List<string>();
        private readonly Dictionary<string, string> _titanLabels = new Dictionary<string, string>();

        // the frame's pixels: drawn by Skia, shown through GDI+ or uploaded to OpenGL
        private SKBitmap _titanPixels;
        private SKSurface _titanSurface;
        private Bitmap _titanImage;
        private int _titanTexture;
        private Size _titanTextureSize;
        private object _titanTextureContext;

        private System.Windows.Forms.Timer _titanBlink;

        /// <summary>
        /// How near its target the vehicle counts as there, in meters (WP_RADIUS, or WP_LOITER_RAD where that is 0): the
        /// Titan style's target and ETA aren't shown within it.
        /// </summary>
        [System.ComponentModel.Browsable(false)]
        public float waypointradius { get; set; }

        // whether the target and its ETA show: off once about there, and on again only clear of it, so they don't come and go
        private bool _targetShown = true;

        [System.ComponentModel.Browsable(true), System.ComponentModel.Category("Values"), DefaultValue(HudStyle.Legacy)]
        public HudStyle Style
        {
            get { return _style; }
            set
            {
                if (_style != value)
                {
                    _style = value;
                    this.Invalidate();
                }
            }
        }

        /// <summary>How large the Titan style's text is.</summary>
        [System.ComponentModel.Browsable(true), System.ComponentModel.Category("Values"), DefaultValue(HudTextSize.Medium)]
        public HudTextSize TitanTextSize
        {
            get { return _titanTextSize; }
            set
            {
                if (_titanTextSize != value)
                {
                    _titanTextSize = value;
                    this.Invalidate();
                }
            }
        }

        /// <summary>The first GPS's satellites, shown by the Titan HUD.</summary>
        [System.ComponentModel.Browsable(true), System.ComponentModel.Category("Values"), DefaultValue(0f)]
        public float satcount
        {
            get { return _satcount; }
            set
            {
                if (_satcount != value)
                {
                    _satcount = value;
                    this.Invalidate();
                }
            }
        }

        /// <summary>
        /// Draws the Titan HUD over what doPaint has drawn so far (the video, if any), sets the click zones and runs the
        /// custom EKF and vibration renderers in their rows.
        /// </summary>
        private void DrawTitan()
        {
            int width = Width, height = Height;
            if (width < 1 || height < 1)
                return;

            if (_titanPainter == null)
                _titanPainter = new HudPainter();
            EnsureTitanSurface(width, height);
            FillTitanFrame(width, height);

            var canvas = _titanSurface.Canvas;
            canvas.Clear(SKColors.Transparent);
            _titanPainter.Paint(canvas, _titanFrame, _titanHits);
            canvas.Flush();

            graphicsObject.ResetTransform();
            if (opengl)
            {
                DrawTitanTexture();
            }
            else
            {
                // pixel for pixel
                graphicsObjectGDIP.InterpolationMode = InterpolationMode.NearestNeighbor;
                graphicsObjectGDIP.DrawImage(_titanImage, 0, 0, width, height);
                graphicsObjectGDIP.InterpolationMode = InterpolationMode.Bilinear;
            }

            ekfhitzone = ToRectangle(_titanHits.Ekf);
            vibehitzone = ToRectangle(_titanHits.Vibration);
            prearmhitzone = ToRectangle(_titanHits.Prearm);

            if (CustomEkfRenderer != null && !ekfhitzone.IsEmpty)
            {
                try { CustomEkfRenderer.Render(this, ekfhitzone, _titanHits.FontSize, displayicons); }
                catch (Exception ex) { log.Error("Custom ekf renderer", ex); }
            }

            if (CustomVibeRenderer != null && !vibehitzone.IsEmpty)
            {
                try { CustomVibeRenderer.Render(this, vibehitzone, _titanHits.FontSize, displayicons); }
                catch (Exception ex) { log.Error("Custom vibe renderer", ex); }
            }

            ScheduleTitanBlink();
        }

        private void EnsureTitanSurface(int width, int height)
        {
            if (_titanPixels != null && _titanPixels.Width == width && _titanPixels.Height == height)
                return;

            DisposeTitanSurface();
            // premultiplied BGRA: what GDI+ calls PArgb, and what OpenGL takes as BGRA blended as premultiplied
            var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
            _titanPixels = new SKBitmap(info);
            _titanSurface = SKSurface.Create(info, _titanPixels.GetPixels(), _titanPixels.RowBytes);
            _titanImage = new Bitmap(width, height, _titanPixels.RowBytes,
                System.Drawing.Imaging.PixelFormat.Format32bppPArgb, _titanPixels.GetPixels());
        }

        /// <summary>The frame as a texture, drawn over the whole HUD; the GL context is current.</summary>
        private void DrawTitanTexture()
        {
            int width = _titanPixels.Width, height = _titanPixels.Height;
            // OpenGL 1 (Windows' own renderer, over remote desktop) takes only powers of two: the frame goes in a
            // corner of one
            var size = npotSupported ? new Size(width, height) : new Size(NextPowerOf2(width), NextPowerOf2(height));

            // a window made again (moved to another form) has a context of its own, without the texture
            if (!ReferenceEquals(_titanTextureContext, Context))
            {
                _titanTextureContext = Context;
                _titanTexture = 0;
                _titanTextureSize = Size.Empty;
            }

            if (_titanTexture == 0)
                GL.GenTextures(1, out _titanTexture);
            GL.BindTexture(TextureTarget.Texture2D, _titanTexture);
            if (_titanTextureSize != size)
            {
                GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba, size.Width, size.Height, 0,
                    OpenTK.Graphics.OpenGL.PixelFormat.Bgra, PixelType.UnsignedByte, IntPtr.Zero);
                _titanTextureSize = size;
            }

            GL.TexSubImage2D(TextureTarget.Texture2D, 0, 0, 0, width, height, OpenTK.Graphics.OpenGL.PixelFormat.Bgra,
                PixelType.UnsignedByte, _titanPixels.GetPixels());
            // pixel for pixel
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter,
                (int) TextureMinFilter.Nearest);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter,
                (int) TextureMagFilter.Nearest);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS,
                (int) TextureWrapMode.ClampToEdge);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT,
                (int) TextureWrapMode.ClampToEdge);

            var right = (float) width / size.Width;
            var bottom = (float) height / size.Height;

            var polySmoothEnabled = GL.IsEnabled(EnableCap.PolygonSmooth);
            if (polySmoothEnabled)
                GL.Disable(EnableCap.PolygonSmooth);
            GL.Enable(EnableCap.Texture2D);
            GL.Color4(Color.White);
            // the pixels are premultiplied
            GL.BlendFunc(BlendingFactor.One, BlendingFactor.OneMinusSrcAlpha);

            GL.Begin(PrimitiveType.TriangleStrip);
            GL.TexCoord2(0f, 0f);
            GL.Vertex2(0f, 0f);
            GL.TexCoord2(0f, bottom);
            GL.Vertex2(0f, (float) height);
            GL.TexCoord2(right, 0f);
            GL.Vertex2((float) width, 0f);
            GL.TexCoord2(right, bottom);
            GL.Vertex2((float) width, (float) height);
            GL.End();

            GL.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
            GL.Disable(EnableCap.Texture2D);
            GL.BindTexture(TextureTarget.Texture2D, 0);
            if (polySmoothEnabled)
                GL.Enable(EnableCap.PolygonSmooth);
        }

        /// <summary>Paints again as a flashing warning turns on or off, while one shows, telemetry or not.</summary>
        private void ScheduleTitanBlink()
        {
            if (!_titanHits.Blinking || _overlaySource != null || !IsHandleCreated || InvokeRequired || IsDisposed)
                return;

            if (_titanBlink == null)
            {
                _titanBlink = new System.Windows.Forms.Timer();
                _titanBlink.Tick += (s, e) =>
                {
                    _titanBlink.Stop();
                    Invalidate();
                };
            }

            if (_titanBlink.Enabled)
                return;
            var untilChange = HudPainter.BlinkMs - (int) (TitanClock.ElapsedMilliseconds % HudPainter.BlinkMs);
            _titanBlink.Interval = Math.Max(15, untilChange + 1);
            _titanBlink.Start();
        }

        private void FillTitanFrame(int width, int height)
        {
            var f = _titanFrame;
            var now = TitanClock.ElapsedMilliseconds;
            // what the units are in meters, for what is worked out in them
            var speedToMeters = MetersPerSecondPerSpeedUnit(speedunit);
            var altToMeters = MetersPerUnit(altunit);
            var distToMeters = MetersPerUnit(distunit);
            var groundspeedMeters = _groundspeed * speedToMeters;
            var climbMeters = _verticalspeed * speedToMeters;
            var armed = status;

            f.Width = width;
            f.Height = height;
            f.TextSize = _titanTextSize;
            // doPaint has bgon off over video and on an overlay
            f.DrawBackground = bgon;
            // the theme's colors, as the legacy HUD draws in (Alt Ground Color sets the ground's)
            f.SymbolColor = TitanColor(_hudcolor);
            f.TargetColor = TitanColor(targetHeadingColor);
            f.SkyTop = TitanColor(_skyColor1);
            f.SkyBottom = TitanColor(_skyColor2);
            f.GroundTop = TitanColor(_groundColor1);
            f.GroundBottom = TitanColor(_groundColor2);
            f.ClockMs = now;

            f.ShowAttitude = displayrollpitch;
            f.ShowHeading = displayheading;
            f.ShowSpeed = displayspeed;
            f.ShowAltitude = displayalt;

            f.HasVehicle = connected;
            f.Connected = connected && _linkqualitygcs > 0;

            f.Armed = armed;
            f.Failsafe = failsafe;
            f.SafetyActive = safetyactive;
            f.PrearmAvailable = displayprearm;
            f.PrearmOk = prearmstatus;

            f.Roll = _roll;
            f.Pitch = _pitch;
            f.Heading = _heading;
            // the flight path marker as the legacy HUD has it: from the autopilot's angle of attack and sideslip, with
            // its AOA/SSA option
            f.FlightPathValid = displayAOASSA;
            f.FlightPathAoa = _AOA;
            f.FlightPathSsa = _SSA;
            f.GroundTrack = groundspeedMeters > 2.0 ? _groundcourse : double.NaN;
            // the rate of a coordinated turn at this bank
            f.TurnRate = groundspeedMeters > 1.0
                ? 9.80665 * Math.Tan(_roll * Math.PI / 180.0) / groundspeedMeters * 180.0 / Math.PI
                : 0.0;
            // the autopilot's targets are its own only while it flies
            f.TargetHeading = armed ? _targetheading : double.NaN;

            f.Airspeed = _airspeed;
            f.Groundspeed = _groundspeed;
            f.SpeedTrend = _accel_air * TitanTrendSeconds;
            f.TargetSpeed = armed && _targetspeed != 0 ? _targetspeed : double.NaN;
            f.SpeedRange = 12.0 / speedToMeters;
            // both are under AIRSPEED_MIN, which a plane on the ground always is
            f.LowSpeed = armed && _lowairspeed;
            f.LowGroundspeed = armed && _lowgroundspeed;
            f.VerticalSpeed = _verticalspeed;

            f.Altitude = _alt;
            f.AltitudeTrend = climbMeters / altToMeters * TitanTrendSeconds;
            f.TargetAltitude = armed && _targetalt != 0 ? _targetalt : double.NaN;
            f.AltitudeRange = 15.0 / altToMeters;
            // groundalt is home's altitude above sea level: set once home is
            f.HomeSet = groundalt != 0 || _distToHome > 0;

            f.XtrackMeters = displayxtrack ? _xtrack_error : double.NaN;
            f.DistanceToHome = displaywp ? _distToHome : double.NaN;
            // AZToMav is from home to the vehicle
            f.HeadingToHome = (_AZToMav + 180.0) % 360.0;
            f.WpNumber = _wpno;
            // the target and how long to it at this ground speed, not once within the waypoint radius, with a margin each way
            double toTarget = _disttowp * distToMeters, radius = Math.Abs(waypointradius);
            if (toTarget <= radius * 1.25)
                _targetShown = false;
            else if (toTarget >= radius * 1.5)
                _targetShown = true;
            f.WpDistance = displaywp && _targetShown && (_disttowp > 0 || armed) ? _disttowp : double.NaN;
            f.WpBearing = _bearingtowp;
            f.WpEta = !double.IsNaN(f.WpDistance) && groundspeedMeters > 1.0 ? toTarget / groundspeedMeters : double.NaN;
            f.Mode = _mode;
            f.WindDirection = _windDirection;
            f.WindSpeed = displaywind ? _windSpeed : double.NaN;

            var batteryState = criticalvoltagealert ? 2 : lowvoltagealert ? 1 : 0;
            var cells = displayCellVoltage ? _batterycellcount : 0;
            f.Battery = batteryon
                ? TitanBattery(_batterylevel, _current, _batteryremaining, batteryState, cells)
                : HudBattery.None;
            f.Battery2 = batteryon && batteryon2 && _batterylevel2 > 0
                ? TitanBattery(_batterylevel2, _current2, _batteryremaining2, batteryState, 0)
                : HudBattery.None;

            f.Vibration = displayvibe ? Math.Max(vibex, Math.Max(vibey, vibez)) : double.NaN;
            f.VibrationCustom = displayvibe && CustomVibeRenderer != null;
            f.EkfStatus = displayekf ? ekfstatus : double.NaN;
            f.EkfCustom = displayekf && CustomEkfRenderer != null;
            f.LinkQuality = displayconninfo ? _linkqualitygcs : double.NaN;
            f.Load = _load;
            f.Message = message ?? "";
            f.MessageSeverity = (int) messageSeverity;

            // the vehicle's place from home, for the ground grid under the synthetic sky
            if (f.HomeSet)
            {
                var distance = _distToHome * distToMeters;
                var bearing = _AZToMav * Math.PI / 180.0;
                f.NorthMeters = distance * Math.Cos(bearing);
                f.EastMeters = distance * Math.Sin(bearing);
            }
            else
            {
                f.NorthMeters = f.EastMeters = double.NaN;
            }

            f.HeightMeters = _alt * altToMeters;

            f.SpeedUnits = speedunit ?? "";
            f.AltitudeUnits = altunit ?? "";
            f.DistanceUnits = distunit ?? "";

            FillTitanUserItems();
            f.UserItems = _titanItems;
        }

        private static HudBattery TitanBattery(float voltage, float current, float remaining, int state, int cells)
        {
            return new HudBattery
            {
                Voltage = voltage > 0 ? voltage : double.NaN,
                // not measured, the autopilot sends -1 (as -0.01 A)
                Current = current >= 0 ? current : double.NaN,
                Remaining = remaining >= 0 ? remaining : double.NaN,
                State = state,
                Cells = cells
            };
        }

        /// <summary>The user's items, in the order the legacy HUD draws them, with its formatting.</summary>
        private void FillTitanUserItems()
        {
            _titanItems.Clear();
            _titanItemKeys.Clear();
            foreach (var key in CustomItems.Keys)
            {
                var name = key as string;
                if (name != null)
                    _titanItemKeys.Add(name);
            }

            _titanItemKeys.Sort();
            foreach (var key in _titanItemKeys)
            {
                try
                {
                    var item = (Custom) CustomItems[key];
                    if (item.Item == null)
                        continue;

                    var name = item.Item.Name;
                    if (name == "string")
                    {
                        // a line of the user's text, as typed
                        _titanItems.Add(new HudUserItem((item.Header ?? "").Trim(), null));
                        continue;
                    }

                    _titanItems.Add(new HudUserItem(TitanLabel(item.Header, name), TitanItemValue(name, item.GetValue)));
                }
                catch
                {
                    // as the legacy HUD, an item that can't be read is left out
                }
            }
        }

        /// <summary>
        /// An item's label: its header without the ": " the legacy HUD puts the value after, or the name of what it shows,
        /// in capitals and words (timeInAir is TIME IN AIR, battery_usedmah BATTERY USEDMAH).
        /// </summary>
        private string TitanLabel(string header, string name)
        {
            var text = (header ?? "").Trim();
            if (text.EndsWith(":"))
                text = text.Substring(0, text.Length - 1).TrimEnd();
            if (text.Length == 0)
                text = name ?? "";

            string label;
            if (_titanLabels.TryGetValue(text, out label))
                return label;

            var words = new StringBuilder(text.Length + 4);
            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                if (c == '_')
                    c = ' ';
                else if (i > 0 && char.IsUpper(c) && char.IsLower(text[i - 1]))
                    words.Append(' ');
                if (c != ' ' || words.Length > 0 && words[words.Length - 1] != ' ')
                    words.Append(char.ToUpperInvariant(c));
            }

            label = words.ToString().TrimEnd();
            if (_titanLabels.Count > 256)
                _titanLabels.Clear();
            _titanLabels[text] = label;
            return label;
        }

        private static string TitanItemValue(string name, double value)
        {
            var invariant = CultureInfo.InvariantCulture;
            if (name.Contains("lat") || name.Contains("lng"))
                return value.ToString("0.#######", invariant);
            if (name == "battery_usedmah")
                return value.ToString("0", invariant);
            if (name == "timeInAir")
            {
                var hours = (int) (value / (60 * 60));
                var minutes = (int) (value / 60) % 60;
                var seconds = (int) (value % 60);
                return hours.ToString("00", invariant) + ":" + minutes.ToString("00", invariant) + ":" +
                       seconds.ToString("00", invariant);
            }

            return value.ToString("0.##", invariant);
        }

        private static double MetersPerSecondPerSpeedUnit(string unit)
        {
            switch (unit)
            {
                case "fps":
                    return 0.3048;
                case "kph":
                    return 1 / 3.6;
                case "mph":
                    return 0.44704;
                case "kts":
                    return 1852.0 / 3600.0;
                default:
                    return 1.0;
            }
        }

        private static double MetersPerUnit(string unit)
        {
            return unit == "ft" ? 0.3048 : 1.0;
        }

        private static Rectangle ToRectangle(SKRect rect)
        {
            if (rect.IsEmpty)
                return Rectangle.Empty;
            return Rectangle.FromLTRB((int) Math.Floor(rect.Left), (int) Math.Floor(rect.Top),
                (int) Math.Ceiling(rect.Right), (int) Math.Ceiling(rect.Bottom));
        }

        private static SKColor TitanColor(Color color)
        {
            return new SKColor(color.R, color.G, color.B, color.A);
        }

        private void DisposeTitanSurface()
        {
            if (_titanImage != null)
            {
                _titanImage.Dispose();
                _titanImage = null;
            }

            if (_titanSurface != null)
            {
                _titanSurface.Dispose();
                _titanSurface = null;
            }

            if (_titanPixels != null)
            {
                _titanPixels.Dispose();
                _titanPixels = null;
            }
        }

        private void DisposeTitan()
        {
            try
            {
                if (_titanBlink != null)
                {
                    _titanBlink.Dispose();
                    _titanBlink = null;
                }

                if (opengl && _titanTexture != 0)
                    GL.DeleteTexture(_titanTexture);
                _titanTexture = 0;
                _titanTextureSize = Size.Empty;

                DisposeTitanSurface();
                if (_titanPainter != null)
                {
                    _titanPainter.Dispose();
                    _titanPainter = null;
                }
            }
            catch (Exception ex)
            {
                log.Debug("Titan HUD dispose", ex);
            }
        }
    }
}
