using MissionPlanner.Utilities;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using ZedGraph;
using Label = System.Windows.Forms.Label;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// A live graph of one MAVLink field (<see cref="MAVLinkFieldKey"/>): its last <see cref="Points"/> values, a line
    /// per element of an array field. Its tools: Smooth (a moving average drawn over the readings), Best fit (the
    /// straight line through them, with its slope), Derivative (the rate of change in place of the value), the
    /// statistics of what is shown under it, and Save Data As CSV on its right-click menu. The MAVLink Inspector shows
    /// the selected field in one and pops it out into a <see cref="MAVLinkGraphWindow"/>. Values arrive on the link's
    /// thread and are drawn on a 10 Hz timer; the analysis is <see cref="SeriesAnalysis"/>.
    /// </summary>
    public class MAVLinkFieldGraph : UserControl
    {
        public const int DefaultPoints = 250;
        private const int MinPoints = 10;
        private const int MaxPoints = 20000;
        private const string PointsSetting = "MAVLinkInspector_GraphPoints";
        private const string SmoothSetting = "MAVLinkInspector_GraphSmooth";
        private const string BestFitSetting = "MAVLinkInspector_GraphBestFit";

        // the Smooth choices, and how many readings each averages over
        private static readonly string[] SmoothNames = {"Off", "Light", "Medium", "Heavy"};
        private static readonly int[] SmoothWindows = {1, 5, 15, 45};

        // the most lines of an array field the statistics list, one row each
        private const int StatsRows = 4;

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

        // A type of its own, which the theme doesn't take for a ZedGraphControl, so its colors are only Style's. The
        // theme is applied again whenever a window is activated (MainV2's WM_NCACTIVATE), and its graph colors (the
        // grid in the text color, other fills) would make a popped-out graph look unlike the inspector's.
        private class GraphControl : ZedGraphControl
        {
        }

        // a line's curves: its readings, and when they're on, their moving average and line of best fit
        private class Series
        {
            public readonly PointPairList Raw = new PointPairList();
            public PointPairList Smooth;
            public PointPairList Fit;
        }

        private readonly ZedGraphControl _zg;
        private readonly ComboBox _smooth;
        private readonly CheckBox _bestFit;
        private readonly CheckBox _derivative;
        private readonly Label _stats;
        private readonly ToolTip _tips = new ToolTip();
        private readonly Timer _timer;
        private readonly object _lock = new object();

        // from the link's thread, for the timer to draw
        private List<Sample> _pending = new List<Sample>();

        // what is drawn, oldest first, for a pop-out to start from and to redraw after Points changes
        private readonly Queue<Sample> _samples = new Queue<Sample>();

        // the curves as made, and the arrays the readings are worked on in (kept, as a graph can hold 20000)
        private readonly List<Series> _series = new List<Series>();
        private bool _seriesSmooth, _seriesFit;
        private double[] _x = new double[0], _t = new double[0], _work = new double[0];
        private double[][] _y = new double[0][];

        private MAVLinkInterface _mav;
        private volatile MAVLinkFieldKey _key;
        private volatile int _capacity;
        private bool _changed;

        /// <summary>Pop out was clicked.</summary>
        public event EventHandler PopOut;

        /// <summary>The user set <see cref="Points"/>.</summary>
        public event EventHandler PointsChanged;

        /// <param name="popOut">
        /// Whether its row of tools, over the graph, has a Pop out button too (the inspector's graph; a popped-out one
        /// has none).
        /// </param>
        public MAVLinkFieldGraph(bool popOut)
        {
            _capacity = SavedPoints;

            _zg = new GraphControl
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
            _zg.ContextMenuBuilder += AddMenuItems;

            // the statistics of what is shown, a row per line
            _stats = new Label {Dock = DockStyle.Bottom, AutoSize = false, Height = 0, Padding = new Padding(6, 2, 6, 4)};
            _stats.Resize += (s, e) => SizeStats();

            var tips = _tips;

            _smooth = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Width = 76,
                Margin = new Padding(4, 4, 12, 0)
            };
            _smooth.Items.AddRange(SmoothNames.Cast<object>().ToArray());
            _smooth.SelectedIndex =
                Math.Max(0, Math.Min(SmoothNames.Length - 1, Settings.Instance.GetInt32(SmoothSetting, 0)));
            _smooth.SelectedIndexChanged += (s, e) =>
            {
                Settings.Instance[SmoothSetting] = _smooth.SelectedIndex.ToString(CultureInfo.InvariantCulture);
                _changed = true;
            };
            tips.SetToolTip(_smooth,
                "Averages each reading with those around it, to show the trend under the noise.\n" +
                "The readings stay faint behind it.");

            _bestFit = new CheckBox
            {
                Text = "Best fit",
                AutoSize = true,
                Margin = new Padding(0, 6, 12, 0),
                Checked = Settings.Instance.GetBoolean(BestFitSetting)
            };
            _bestFit.CheckedChanged += (s, e) =>
            {
                Settings.Instance[BestFitSetting] = _bestFit.Checked.ToString();
                _changed = true;
            };
            tips.SetToolTip(_bestFit,
                "The straight line of best fit through the readings shown.\n" +
                "Its slope, the change per second, is in the statistics under the graph.");

            _derivative = new CheckBox {Text = "Derivative", AutoSize = true, Margin = new Padding(0, 6, 12, 0)};
            _derivative.CheckedChanged += (s, e) => _changed = true;
            tips.SetToolTip(_derivative, "Graphs how fast the value changes, per second, in place of the value.");

            var points = new NumericUpDown
            {
                Minimum = MinPoints,
                Maximum = MaxPoints,
                Increment = 50,
                Value = SavedPoints,
                Width = 72,
                Margin = new Padding(4, 4, 12, 0)
            };
            points.ValueChanged += (s, e) =>
            {
                Points = (int) points.Value;
                PointsChanged?.Invoke(this, EventArgs.Empty);
            };
            tips.SetToolTip(points, "How many readings the graph keeps.");

            // wraps onto more rows where the graph is narrow
            var tools = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true,
                Padding = new Padding(6, 0, 6, 3)
            };
            tools.Controls.Add(new Label {Text = "Smooth", AutoSize = true, Margin = new Padding(0, 7, 0, 0)});
            tools.Controls.Add(_smooth);
            tools.Controls.Add(_bestFit);
            tools.Controls.Add(_derivative);
            tools.Controls.Add(new Label {Text = "Points", AutoSize = true, Margin = new Padding(0, 7, 0, 0)});
            tools.Controls.Add(points);
            if (popOut)
            {
                var button = new MyButton {Text = "Pop out", Width = 80, Height = 24, Margin = new Padding(0, 3, 0, 0)};
                button.Click += (s, e) => PopOut?.Invoke(this, EventArgs.Empty);
                tools.Controls.Add(button);
            }

            // the graph fills what the tools and statistics leave
            Controls.Add(_zg);
            Controls.Add(_stats);
            Controls.Add(tools);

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

        /// <summary>Whether it graphs the rate of change, per second, in place of the value.</summary>
        public bool Derivative
        {
            get => _derivative.Checked;
            set => _derivative.Checked = value;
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

            // the lines take their names from the key
            _key = key;
            foreach (var sample in seed)
                _samples.Enqueue(sample);
            while (_samples.Count > _capacity)
                _samples.Dequeue();
            Redraw();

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
            _series.Clear();
            _zg.GraphPane.CurveList.Clear();
            _stats.Text = "";
            SizeStats();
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

        // the readings that came since the last draw, into the samples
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
                _samples.Enqueue(sample);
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
            Redraw();
        }

        private void SetPoints(int points)
        {
            if (points == _capacity)
                return;
            _capacity = points;
            SavedPoints = points;

            while (_samples.Count > _capacity)
                _samples.Dequeue();
            Redraw();
        }

        // the curves, the statistics and the axes from the readings, with the tools as they are set
        private void Redraw()
        {
            Style();

            var key = _key;
            int n = _samples.Count;
            int lines = 0;
            foreach (var sample in _samples)
                lines = Math.Max(lines, sample.Values.Length);

            Room(ref _x, n);
            Room(ref _t, n);
            Room(ref _work, n);
            if (_y.Length < lines)
                Array.Resize(ref _y, lines);
            for (int j = 0; j < lines; j++)
                Room(ref _y[j], n);

            // the x axis in ZedGraph's dates, and the seconds from the first reading for the derivative and the fit
            var first = n > 0 ? _samples.Peek().Time : DateTime.MinValue;
            int i = 0;
            foreach (var sample in _samples)
            {
                _x[i] = new XDate(sample.Time).XLDate;
                _t[i] = (sample.Time - first).TotalSeconds;
                for (int j = 0; j < lines; j++)
                    _y[j][i] = j < sample.Values.Length ? sample.Values[j] : double.NaN;
                i++;
            }

            var window = SmoothWindows[Math.Max(0, _smooth.SelectedIndex)];
            var derivative = _derivative.Checked;
            MakeCurves(key, lines, window > 1, _bestFit.Checked);

            var rows = new List<string>();
            for (int j = 0; j < lines; j++)
            {
                var y = _y[j];
                if (derivative)
                {
                    SeriesAnalysis.Derivative(_t, y, n, _work);
                    Array.Copy(_work, y, n);
                }

                var series = _series[j];
                SetPoints(series.Raw, y, n);

                if (series.Smooth != null)
                {
                    SeriesAnalysis.MovingAverage(y, n, window, _work);
                    SetPoints(series.Smooth, _work, n);
                }

                double? slope = null;
                if (series.Fit != null)
                {
                    series.Fit.Clear();
                    if (SeriesAnalysis.LinearFit(_t, y, n, out var m, out var c) && Ends(y, n, out var a, out var b))
                    {
                        series.Fit.Add(_x[a], c + m * _t[a]);
                        series.Fit.Add(_x[b], c + m * _t[b]);
                        slope = m;
                    }
                }

                if (j < StatsRows)
                    rows.Add(StatsRow(lines > 1 ? "[" + j + "]" : null, y, n, slope));
            }

            if (lines > StatsRows)
                rows.Add("and " + (lines - StatsRows) + " more");
            var text = string.Join(Environment.NewLine, rows);
            if (_stats.Text != text)
                _stats.Text = text;
            SizeStats();

            var pane = _zg.GraphPane;
            var units = key == null ? "" : MAVLinkFields.Units(key.Field);
            if (derivative)
                units = units.Length > 0 ? units + "/s" : "per second";
            pane.YAxis.Title.Text = units;
            pane.YAxis.Title.IsVisible = units.Length > 0;

            FitAxes(n);
            _zg.AxisChange();
            _zg.Invalidate();
        }

        // an array that holds n, grown to the points kept so it isn't made again as readings come
        private void Room(ref double[] array, int n)
        {
            if (array == null || array.Length < n)
                array = new double[Math.Max(n, _capacity)];
        }

        // the curve's points set to the x axis and y, reusing the points it has
        private void SetPoints(PointPairList list, double[] y, int n)
        {
            if (list.Count > n)
                list.RemoveRange(n, list.Count - n);
            for (int i = 0; i < n; i++)
            {
                if (i < list.Count)
                {
                    var point = list[i];
                    point.X = _x[i];
                    point.Y = y[i];
                }
                else
                {
                    list.Add(_x[i], y[i]);
                }
            }
        }

        // the first and last real readings
        private static bool Ends(double[] y, int n, out int first, out int last)
        {
            first = 0;
            last = n - 1;
            while (first < n && !SeriesAnalysis.IsReal(y[first]))
                first++;
            while (last >= 0 && !SeriesAnalysis.IsReal(y[last]))
                last--;
            return first < last;
        }

        // the curves for the lines and the tools, made again only when those change
        private void MakeCurves(MAVLinkFieldKey key, int lines, bool smooth, bool fit)
        {
            if (_series.Count == lines && _seriesSmooth == smooth && _seriesFit == fit)
                return;

            var pane = _zg.GraphPane;
            pane.CurveList.Clear();
            _series.Clear();
            _seriesSmooth = smooth;
            _seriesFit = fit;

            var readings = new List<CurveItem>();
            var averages = new List<CurveItem>();
            var fits = new List<CurveItem>();
            for (int j = 0; j < lines; j++)
            {
                var color = lines > 1 ? Palette[j % Palette.Length] : MapButton.Accent;
                var name = key == null ? "" : lines > 1 ? key.Field.Name + "[" + j + "]" : key.Field.Name;
                var series = new Series();

                // the legend names the line drawn in full: the average, when there is one
                readings.Add(smooth
                    ? Curve("", series.Raw, Color.FromArgb(80, color), 1)
                    : Curve(name, series.Raw, color, 2));
                if (smooth)
                {
                    series.Smooth = new PointPairList();
                    averages.Add(Curve(name, series.Smooth, color, 2));
                }

                if (fit)
                {
                    series.Fit = new PointPairList();
                    var line = Curve("", series.Fit, color, 1.5f);
                    line.Line.Style = DashStyle.Dash;
                    fits.Add(line);
                }

                _series.Add(series);
            }

            // ZedGraph draws the first curve on top: the best fits, then the averages, then the readings
            pane.CurveList.AddRange(fits);
            pane.CurveList.AddRange(averages);
            pane.CurveList.AddRange(readings);
            pane.Legend.IsVisible = lines > 1;
        }

        private static LineItem Curve(string name, PointPairList points, Color color, float width)
        {
            var line = new LineItem(name, points, color, SymbolType.None);
            line.Line.Width = width;
            line.Line.IsAntiAlias = true;
            line.Label.IsVisible = name.Length > 0;
            return line;
        }

        private static string StatsRow(string name, double[] y, int n, double? slope)
        {
            var summary = SeriesAnalysis.Summarize(y, n);
            var row = new StringBuilder();
            if (name != null)
                row.Append(name).Append("   ");
            if (summary.Count == 0)
                return row.Append("No readings").ToString();

            row.Append("Last ").Append(Number(summary.Last))
                .Append("   Min ").Append(Number(summary.Min))
                .Append("   Max ").Append(Number(summary.Max))
                .Append("   Mean ").Append(Number(summary.Mean))
                .Append("   Std dev ").Append(Number(summary.StdDev));
            if (slope.HasValue)
                row.Append("   Slope ").Append(slope.Value >= 0 ? "+" : "").Append(Number(slope.Value)).Append("/s");
            return row.ToString();
        }

        private static string Number(double value)
        {
            return value.ToString("G5", CultureInfo.CurrentCulture);
        }

        // the statistics as tall as their rows, wrapped to the width
        private void SizeStats()
        {
            var height = 0;
            if (_stats.Text.Length > 0)
            {
                var width = Math.Max(1, _stats.Width - _stats.Padding.Horizontal);
                height = TextRenderer.MeasureText(_stats.Text, _stats.Font, new Size(width, int.MaxValue),
                    TextFormatFlags.WordBreak).Height + _stats.Padding.Vertical;
            }

            if (_stats.Height != height)
                _stats.Height = height;
        }

        // The values' axis fitted to them, and the time axis from the first reading to the last, with no space before
        // or after them (an automatic axis adds a tenth either side and rounds out to its steps). Both left alone while
        // the user has zoomed in.
        private void FitAxes(int n)
        {
            var pane = _zg.GraphPane;
            if (pane.ZoomStack.Count > 0)
                return;

            pane.YAxis.Scale.MinAuto = pane.YAxis.Scale.MaxAuto = true;

            var scale = pane.XAxis.Scale;
            if (n < 2 || _x[n - 1] <= _x[0])
            {
                scale.MinAuto = scale.MaxAuto = true;
                return;
            }

            scale.Min = _x[0];
            scale.Max = _x[n - 1];
        }

        private void AddMenuItems(ZedGraphControl sender, ContextMenuStrip menu, Point mouse,
            ZedGraphControl.ContextMenuObjectState state)
        {
            menu.Items.Add(new ToolStripMenuItem("Save Data As CSV...", null, (s, e) => SaveCsv())
                {Enabled = _key != null && _samples.Count > 0});
        }

        // the readings the graph holds, as received (not smoothed or derived), to a CSV file the user picks
        private void SaveCsv()
        {
            var key = _key;
            var samples = Samples();
            if (key == null || samples.Count == 0)
                return;

            var invalid = Path.GetInvalidFileNameChars();
            var name = new string(key.Name.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
            using (var dialog = new SaveFileDialog
                   {
                       Filter = "CSV files (*.csv)|*.csv",
                       FileName = name + " " + DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss", CultureInfo.InvariantCulture) +
                                  ".csv"
                   })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                    return;

                try
                {
                    File.WriteAllText(dialog.FileName, Csv(key, samples));
                }
                catch (Exception ex)
                {
                    CustomMessageBox.Show("Couldn't save the data: " + ex.Message, Strings.ERROR);
                }
            }
        }

        // the time, then a column per line
        private static string Csv(MAVLinkFieldKey key, List<Sample> samples)
        {
            var lines = samples.Max(a => a.Values.Length);
            var text = new StringBuilder("time");
            for (int j = 0; j < lines; j++)
                text.Append(',').Append(lines > 1 ? key.Field.Name + "[" + j + "]" : key.Field.Name);
            text.AppendLine();

            foreach (var sample in samples)
            {
                text.Append(sample.Time.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture));
                for (int j = 0; j < lines; j++)
                {
                    text.Append(',');
                    if (j < sample.Values.Length && SeriesAnalysis.IsReal(sample.Values[j]))
                        text.Append(sample.Values[j].ToString("R", CultureInfo.InvariantCulture));
                }

                text.AppendLine();
            }

            return text.ToString();
        }

        // the theme's colors, the grid a little lighter than the background; on every redraw, so a new theme shows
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
                _tips.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
