using MissionPlanner.Utilities;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using ZedGraph;
using Label = System.Windows.Forms.Label;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// A live graph of one MAVLink field (<see cref="MAVLinkFieldKey"/>): its last <see cref="Points"/> values, a line
    /// per element of an array field. The MAVLink Inspector shows the selected field in one and pops it out into a
    /// <see cref="MAVLinkGraphWindow"/>. Values arrive on the link's thread and are drawn on a 10 Hz timer.
    /// </summary>
    public class MAVLinkFieldGraph : UserControl
    {
        public const int DefaultPoints = 250;
        private const int MinPoints = 10;
        private const int MaxPoints = 20000;
        private const string PointsSetting = "MAVLinkInspector_GraphPoints";

        private static readonly Color[] Palette =
        {
            Color.FromArgb(0x4F, 0xC3, 0xF7), Color.FromArgb(0x81, 0xC7, 0x84), Color.FromArgb(0xF0, 0x62, 0x92),
            Color.FromArgb(0xBA, 0x68, 0xC8), Color.FromArgb(0xFF, 0xD5, 0x4F), Color.FromArgb(0x4D, 0xD0, 0xE1),
            Color.FromArgb(0xE5, 0x73, 0x73), Color.FromArgb(0xA1, 0x88, 0x7F), Color.FromArgb(0x90, 0xA4, 0xAE)
        };

        /// <summary>A reading: when it came, and the field's numbers then.</summary>
        public struct Sample
        {
            public DateTime Time;
            public double[] Values;
        }

        private readonly ZedGraphControl _zg;
        private readonly Timer _timer;
        private readonly object _lock = new object();

        // from the link's thread, for the timer to draw
        private List<Sample> _pending = new List<Sample>();

        // what is drawn, oldest first, for a pop-out to start from and to redraw after Points changes
        private readonly Queue<Sample> _samples = new Queue<Sample>();

        private MAVLinkInterface _mav;
        private volatile MAVLinkFieldKey _key;
        private volatile int _capacity;
        private bool _changed;

        /// <param name="pointsBox">
        /// Whether it has its own Points box, in a row above it (a popped-out graph); the inspector's are on its search
        /// row, setting <see cref="Points"/>.
        /// </param>
        public MAVLinkFieldGraph(bool pointsBox)
        {
            _capacity = SavedPoints;

            _zg = new ZedGraphControl
            {
                Dock = DockStyle.Fill,
                IsShowPointValues = true,
                PointValueFormat = "G7",
                PointDateFormat = "HH:mm:ss.fff",
                IsAntiAlias = true
            };
            var pane = _zg.GraphPane;
            pane.Title.IsVisible = false;
            pane.XAxis.Title.IsVisible = false;
            pane.XAxis.Type = AxisType.Date;
            pane.XAxis.Scale.Format = "HH:mm:ss";
            pane.Legend.Position = LegendPos.Top;
            pane.Legend.Border.IsVisible = false;

            Controls.Add(_zg);

            if (pointsBox)
            {
                var points = PointsBox();
                points.ValueChanged += (s, e) => Points = (int) points.Value;

                var tools = new FlowLayoutPanel
                {
                    Dock = DockStyle.Right,
                    AutoSize = true,
                    AutoSizeMode = AutoSizeMode.GrowAndShrink,
                    FlowDirection = FlowDirection.LeftToRight,
                    WrapContents = false
                };
                tools.Controls.Add(PointsLabel());
                tools.Controls.Add(points);

                var header = new Panel {Dock = DockStyle.Top, Height = 30, Padding = new Padding(0, 0, 6, 0)};
                header.Controls.Add(tools);
                Controls.Add(header);
            }

            _timer = new Timer {Interval = 100};
            _timer.Tick += (s, e) => Draw();
        }

        /// <summary>The field it follows, or null.</summary>
        public MAVLinkFieldKey Key => _key;

        /// <summary>How many points it keeps; setting it remembers it (<see cref="SavedPoints"/>).</summary>
        public int Points
        {
            get => _capacity;
            set => SetPoints(Math.Max(MinPoints, Math.Min(MaxPoints, value)));
        }

        /// <summary>A Points box: its range, step and the remembered value.</summary>
        public static NumericUpDown PointsBox()
        {
            return new NumericUpDown
            {
                Minimum = MinPoints,
                Maximum = MaxPoints,
                Increment = 50,
                Value = SavedPoints,
                Width = 72,
                Margin = new Padding(4, 4, 8, 0)
            };
        }

        public static Label PointsLabel()
        {
            return new Label {Text = "Points", AutoSize = true, Margin = new Padding(0, 7, 0, 0)};
        }

        /// <summary>The points a graph keeps, as the user last set them (250 until then).</summary>
        public static int SavedPoints
        {
            get
            {
                var points = Settings.Instance.GetInt32(PointsSetting, DefaultPoints);
                return Math.Max(MinPoints, Math.Min(MaxPoints, points));
            }
            set => Settings.Instance[PointsSetting] = value.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>Follows a field from <paramref name="mav"/>, starting from the readings in <paramref name="seed"/>.</summary>
        public void Follow(MAVLinkInterface mav, MAVLinkFieldKey key, IEnumerable<Sample> seed)
        {
            Stop();

            var units = MAVLinkFields.Units(key.Field);
            var pane = _zg.GraphPane;
            pane.YAxis.Title.Text = units;
            pane.YAxis.Title.IsVisible = units.Length > 0;

            // the lines take their names from the key
            _key = key;
            _samples.Clear();
            foreach (var sample in seed)
                _samples.Enqueue(sample);
            while (_samples.Count > _capacity)
                _samples.Dequeue();
            Rebuild();

            _mav = mav;
            mav.OnPacketReceived += OnPacket;
            mav.OnPacketSent += OnPacket;
            _timer.Start();
        }

        /// <summary>Stops following, and clears the graph.</summary>
        public void Stop()
        {
            if (_mav != null)
            {
                _mav.OnPacketReceived -= OnPacket;
                _mav.OnPacketSent -= OnPacket;
                _mav = null;
            }

            _key = null;
            _timer.Stop();
            lock (_lock)
                _pending.Clear();
            _samples.Clear();
            _zg.GraphPane.CurveList.Clear();
            _zg.Invalidate();
        }

        /// <summary>What it shows, oldest first: for a pop-out to start from.</summary>
        public List<Sample> Samples()
        {
            Take();
            return _samples.ToList();
        }

        private void OnPacket(object sender, MAVLink.MAVLinkMessage message)
        {
            var key = _key;
            if (key == null || !key.Matches(message))
                return;

            var values = MAVLinkFields.Values(key.Field, message.data);
            if (values == null)
                return;

            // what the planner sends has no receive time
            var time = message.rxtime == DateTime.MinValue ? DateTime.Now : message.rxtime;
            lock (_lock)
            {
                _pending.Add(new Sample {Time = time, Values = values});
                // not drawn for a while (the timer stopped): only the last of them would be kept
                if (_pending.Count > _capacity * 2)
                    _pending.RemoveRange(0, _pending.Count - _capacity);
            }
        }

        // the readings that came since the last draw, into the samples and the lines
        private void Take()
        {
            List<Sample> batch;
            lock (_lock)
            {
                if (_pending.Count == 0)
                    return;
                batch = _pending;
                _pending = new List<Sample>();
            }

            foreach (var sample in batch)
            {
                _samples.Enqueue(sample);
                Append(sample);
            }

            while (_samples.Count > _capacity)
                _samples.Dequeue();
            _changed = true;
        }

        private void Draw()
        {
            Take();
            if (!_changed || !Visible)
                return;
            _changed = false;
            _zg.AxisChange();
            _zg.Invalidate();
        }

        private void SetPoints(int points)
        {
            if (points == _capacity)
                return;
            _capacity = points;
            SavedPoints = points;

            while (_samples.Count > _capacity)
                _samples.Dequeue();
            Rebuild();
        }

        // the lines from the samples
        private void Rebuild()
        {
            Style();
            _zg.GraphPane.CurveList.Clear();
            foreach (var sample in _samples)
                Append(sample);
            _changed = true;
            _zg.AxisChange();
            _zg.Invalidate();
        }

        private void Append(Sample sample)
        {
            var pane = _zg.GraphPane;
            var x = new XDate(sample.Time).XLDate;
            for (int i = 0; i < sample.Values.Length; i++)
            {
                while (pane.CurveList.Count <= i)
                    AddLine(pane.CurveList.Count, sample.Values.Length);
                pane.CurveList[i].AddPoint(x, sample.Values[i]);
            }
        }

        private void AddLine(int index, int count)
        {
            var key = _key;
            var name = key == null ? "" : count > 1 ? key.Field.Name + "[" + index + "]" : key.Field.Name;
            var color = count > 1 ? Palette[index % Palette.Length] : MapButton.Accent;
            var line = new LineItem(name, new RollingPointPairList(_capacity), color, SymbolType.None);
            line.Line.Width = 2;
            line.Line.IsAntiAlias = true;
            _zg.GraphPane.CurveList.Add(line);
            _zg.GraphPane.Legend.IsVisible = count > 1;
        }

        // the theme's colors, set again here as the theme sets the grid to the text color
        private void Style()
        {
            var pane = _zg.GraphPane;
            var text = ThemeManager.TextColor;
            var back = ThemeManager.BGColor;
            var grid = Blend(back, text, 0.16);
            pane.Fill = new Fill(back);
            pane.Chart.Fill = new Fill(back);
            pane.Chart.Border.Color = grid;
            pane.Legend.Fill = new Fill(back);
            pane.Legend.FontSpec.FontColor = text;
            foreach (var axis in new Axis[] {pane.XAxis, pane.YAxis})
            {
                axis.Color = grid;
                axis.Scale.FontSpec.FontColor = text;
                axis.Title.FontSpec.FontColor = text;
                axis.MajorTic.Color = grid;
                axis.MinorTic.Color = grid;
                axis.MajorGrid.IsVisible = true;
                axis.MajorGrid.Color = grid;
                axis.MajorGrid.DashOn = 1;
                axis.MajorGrid.DashOff = 0;
                axis.Scale.MinAuto = axis.Scale.MaxAuto = true;
            }
        }

        private static Color Blend(Color from, Color to, double amount)
        {
            return Color.FromArgb(
                (int) (from.R + (to.R - from.R) * amount),
                (int) (from.G + (to.G - from.G) * amount),
                (int) (from.B + (to.B - from.B) * amount));
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            _changed = true;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Stop();
                _timer.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
