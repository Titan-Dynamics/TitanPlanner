using MissionPlanner.Utilities;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using ZedGraph;
using Label = System.Windows.Forms.Label;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// The frequencies in what a flight's gyros and accelerometers measured, a graph for each: from the batches of samples in
    /// its log, the raw IMU data or the IMU messages, or from a recording of its sound. What is read stays, so the graphs
    /// are worked out again as a setting is changed.
    /// </summary>
    public class fftui : Form
    {
        private enum Source
        {
            Best,
            Batches,
            Raw,
            Imu
        }

        // the gyros are first in what is read, then as many accelerometers
        private const int MaxSensors = 6;

        // ms between two readings that is a break in the log, not how long it takes
        private const int Break = 1000;

        private const int Gap = 8;

        // the messages an IMU's raw data is in: one for all of them, or one each in older logs
        private static readonly string[] RawTypes = new[] {"ACC", "GYR"}
            .Concat(Enumerable.Range(1, MaxSensors).SelectMany(a => new[] {"ACC" + a, "GYR" + a})).ToArray();

        /// <summary>What a sensor measured, and how often.</summary>
        private sealed class Sensor
        {
            public string Name;
            public bool IsGyro;
            public readonly List<double> X = new List<double>(), Y = new List<double>(), Z = new List<double>();
            private double _rate, _elapsed, _last;
            private int _steps;

            /// <summary>Readings a second: as the log says, or as they came.</summary>
            public double Rate
            {
                get { return _rate > 0 ? _rate : _elapsed > 0 ? Math.Round(1000 * _steps / _elapsed, 1) : 0; }
                set { _rate = value; }
            }

            /// <param name="time">In ms.</param>
            public void Add(double time, double x, double y, double z)
            {
                double step = time - _last;
                if (step < 0)
                    return;

                if (X.Count > 0 && step < Break)
                {
                    _elapsed += step;
                    _steps++;
                }

                _last = time;
                X.Add(x);
                Y.Add(y);
                Z.Add(z);
            }
        }

        /// <summary>A sensor's frequencies: for each of its axes how much there is of each.</summary>
        private sealed class Spectrum
        {
            public string Name;
            public bool IsGyro;
            public double Rate;
            public List<(string Axis, PointPairList Points)> Lines = new List<(string, PointPairList)>();
        }

        private sealed class GridPanel : Panel
        {
            public GridPanel()
            {
                DoubleBuffered = true;
            }
        }

        private readonly ComboBox _source = new ComboBox {DropDownStyle = ComboBoxStyle.DropDownList, Width = 150};
        private readonly ComboBox _samples = new ComboBox {DropDownStyle = ComboBoxStyle.DropDownList, Width = 70};
        private readonly NumericUpDown NUM_startfreq = new NumericUpDown {Maximum = 1000, Value = 5, Width = 60};
        private readonly CheckBox chk_mag, _split;
        private readonly Label _about, _empty;
        private readonly GridPanel _grid = new GridPanel {Dock = DockStyle.Fill};

        // what was read last, and from which file
        private List<Sensor> _read = new List<Sensor>();
        private string _file, _name = "";

        // how many graphs a sensor has, which go side by side
        private int _perSensor = 1;

        // the graphs are being worked out, or are to be again after that
        private bool _working, _again;

        double prevMouseX = 0;
        double prevMouseY = 0;

        public fftui()
        {
            Text = "FFT";
            Font = Look.Text;
            ClientSize = new Size(1200, 760);
            MinimumSize = new Size(480, 360);
            StartPosition = FormStartPosition.CenterScreen;
            Icon = MainV2.instance?.Icon;

            _source.Items.AddRange(new object[] {"The best there is", "Batch samples", "Raw IMU data", "IMU messages"});
            _source.SelectedIndex = 0;
            for (int bins = 8; bins <= 14; bins++)
                _samples.Items.Add(1 << bins);
            _samples.SelectedItem = 1024;

            var bar = new GraphBar();
            bar.AddButton<MyButton>("Open Log", "A log that has batches of IMU samples, raw IMU data or at least IMU messages").Click += (s, e) => OpenLog();
            bar.AddButton<SecondaryButton>("Open WAV", "A recording of the sound, in 16 bits").Click += BUT_runwav_Click;
            bar.AddField("Data", _source, toolTip: "Batch samples and raw IMU data have what filters are set by. IMU messages are too few to show more than\n" +
                                                   "slow vibration.");
            bar.AddField("Samples", _samples, toolTip: "How many are worked out at a time. More tell close frequencies apart, and fewer even out the noise.");
            bar.AddField("From", NUM_startfreq, "Hz", "Leaves out what is slower: the vehicle's own movement");
            chk_mag = bar.AddTick("Magnitude", "How strong each frequency is, in place of decibels");
            _split = bar.AddTick("Split axes", "A graph for each axis of a sensor");
            _about = bar.AddText("");

            _empty = new Label
            {
                Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Font = new Font(Look.Text.FontFamily, 11),
                Text = "Open the log of a flight to see the frequencies of its vibration.\n\n" +
                       "FFT Setup, under Optional Hardware, has what the vehicle records for it."
            };
            _grid.Controls.Add(_empty);
            _grid.Layout += (s, e) => PlaceGraphs();
            Controls.Add(_grid);
            Controls.Add(bar);

            _source.SelectedIndexChanged += (s, e) =>
            {
                // it is read again for what is in it besides
                if (_file != null)
                    ReadFile(_file);
            };
            _samples.SelectedIndexChanged += (s, e) => ShowSpectra();
            NUM_startfreq.ValueChanged += (s, e) => ShowSpectra();
            chk_mag.CheckedChanged += (s, e) => ShowSpectra();
            _split.CheckedChanged += (s, e) => ShowSpectra();
        }

        protected override void OnLoad(EventArgs e)
        {
            ThemeManager.ApplyThemeTo(this);
            base.OnLoad(e);
        }

        #region Reading

        private void OpenLog()
        {
            using (OpenFileDialog ofd = new OpenFileDialog())
            {
                ofd.Filter = "*.log;*.bin|*.log;*.bin;*.BIN;*.LOG";

                if (ofd.ShowDialog(this) == DialogResult.OK)
                    ReadFile(ofd.FileName);
            }
        }

        private async void ReadFile(string name)
        {
            var source = (Source) _source.SelectedIndex;
            await Read(name, () =>
            {
                using (var file = new DFLogBuffer(name))
                    return ReadLog(file, source);
            });
            // a recording isn't read for other data
            _file = name;
        }

        // away from the window's thread, as a log takes a while
        private async Task Read(string name, Func<List<Sensor>> read)
        {
            Enabled = false;
            Loading.ShowLoading("Reading " + Path.GetFileName(name), this);
            string problem = null;
            try
            {
                _read = await Task.Run(read);
            }
            catch (Exception ex)
            {
                _read = new List<Sensor>();
                problem = "It couldn't be read: " + ex.Message;
            }
            finally
            {
                Loading.Close();
            }

            if (IsDisposed)
                return;
            Enabled = true;
            _name = Path.GetFileName(name);
            _empty.Text = problem ?? "There is too little in it to work with. Try fewer samples at a time, or other data.";
            ShowSpectra();
        }

        private static List<Sensor> ReadLog(DFLogBuffer file, Source source)
        {
            var has = file.SeenMessageTypes;
            if (source == Source.Best)
                source = has.Contains("ISBH") ? Source.Batches : has.Any(RawTypes.Contains) ? Source.Raw : Source.Imu;

            var alldata = new Sensor[MaxSensors * 2];
            for (int a = 0; a < alldata.Length; a++)
                alldata[a] = new Sensor {Name = (a < MaxSensors ? "Gyro " : "Accelerometer ") + (a % MaxSensors + 1), IsGyro = a < MaxSensors};

            if (source == Source.Batches)
                ReadBatches(file, alldata);
            else if (source == Source.Raw)
                ReadRaw(file, alldata);
            else
                ReadImu(file, alldata);
            return alldata.ToList();
        }

        // a message's time and the three axes of a field, where each type has them
        private sealed class Fields
        {
            private readonly DFLogBuffer _file;
            private readonly Dictionary<string, int[]> _offsets = new Dictionary<string, int[]>();

            public Fields(DFLogBuffer file)
            {
                _file = file;
            }

            public void Add(DFLog.DFItem item, string field, Sensor to)
            {
                if (!_offsets.TryGetValue(item.msgtype + field, out var at))
                    _offsets[item.msgtype + field] = at = new[] {"TimeUS", field + "X", field + "Y", field + "Z"}
                        .Select(a => _file.dflog.FindMessageOffset(item.msgtype, a)).ToArray();

                double Number(int offset) => Convert.ToDouble(item.raw[offset], CultureInfo.InvariantCulture);
                to.Add(Number(at[0]) / 1000.0, Number(at[1]), Number(at[2]), Number(at[3]));
            }
        }

        // which of them it is of: the message's instance, or the number its type ends in where each has its own
        private static int SensorOf(DFLog.DFItem item, string type)
        {
            if (!string.IsNullOrEmpty(item.instance))
                return int.Parse(item.instance, CultureInfo.InvariantCulture);
            var number = item.msgtype.Substring(type.Length);
            return number == "" ? 0 : int.Parse(number, CultureInfo.InvariantCulture) - 1;
        }

        //FMT, 172, 23, ACC1, IIfff, TimeMS,TimeUS,AccX,AccY,AccZ
        //FMT, 175, 23, GYR1, IIfff, TimeMS,TimeUS,GyrX,GyrY,GyrZ
        private static void ReadRaw(DFLogBuffer file, Sensor[] alldata)
        {
            var fields = new Fields(file);
            foreach (var item in file.GetEnumeratorType(RawTypes))
            {
                if (item.msgtype == null)
                    continue;

                bool gyro = item.msgtype.StartsWith("GYR");
                int sensorno = SensorOf(item, "GYR");
                if (sensorno < MaxSensors)
                    fields.Add(item, gyro ? "Gyr" : "Acc", alldata[sensorno + (gyro ? 0 : MaxSensors)]);
            }
        }

        //FMT, 131, 43, IMU, IffffffIIf, TimeMS,GyrX,GyrY,GyrZ,AccX,AccY,AccZ,ErrG,ErrA,Temp
        //FMT, 135, 43, IMU2, IffffffIIf, TimeMS,GyrX,GyrY,GyrZ,AccX,AccY,AccZ,ErrG,ErrA,Temp
        private static void ReadImu(DFLogBuffer file, Sensor[] alldata)
        {
            var fields = new Fields(file);
            foreach (var item in file.GetEnumeratorType(new string[] {"IMU", "IMU2", "IMU3"}))
            {
                if (item.msgtype == null)
                    continue;

                int sensorno = SensorOf(item, "IMU");
                if (sensorno >= MaxSensors)
                    continue;

                fields.Add(item, "Gyr", alldata[sensorno]);
                fields.Add(item, "Acc", alldata[sensorno + MaxSensors]);
            }
        }

        // a batch is announced with its sensor and rate, and its samples come after in parts
        private static void ReadBatches(DFLogBuffer file, Sensor[] alldata)
        {
            int Ns = 0;
            Sensor data = null;
            double multiplier = -1;

            foreach (var item in file.GetEnumeratorType(new string[] {"ISBH", "ISBD"}))
            {
                if (item.msgtype == null)
                    continue;

                if (item.msgtype.StartsWith("ISBH"))
                {
                    double Field(string name) => double.Parse(item.items[file.dflog.FindMessageOffset(item.msgtype, name)], CultureInfo.InvariantCulture);
                    Ns = (int) Field("N");
                    int instance = (int) Field("instance");
                    // 0 for an accelerometer and 1 for a gyro
                    data = instance < MaxSensors ? alldata[instance + (Field("type") == 1 ? 0 : MaxSensors)] : null;
                    multiplier = Field("mul");
                    if (data != null)
                        data.Rate = Field("smp_rate");
                }
                else if (item.msgtype.StartsWith("ISBD") && data != null)
                {
                    if (Ns != Convert.ToInt32(item.GetRaw("N"), CultureInfo.InvariantCulture))
                        continue;

                    foreach (var (name, values) in new[] {("x", data.X), ("y", data.Y), ("z", data.Z)})
                    {
                        var ua = (BinaryLog.UnionArray) item.raw[file.dflog.FindMessageOffset(item.msgtype, name)];
                        ua.Shorts.ForEach(aa => { values.Add(aa / multiplier); });
                    }
                }
            }
        }

        private async void BUT_runwav_Click(object sender, EventArgs e)
        {
            using (OpenFileDialog ofd = new OpenFileDialog())
            {
                ofd.Filter = "*.wav|*.wav";

                if (ofd.ShowDialog(this) != DialogResult.OK)
                    return;

                _file = null;
                await Read(ofd.FileName, () => ReadWav(ofd.FileName));
            }
        }

        // the first channel of a recording
        private static List<Sensor> ReadWav(string name)
        {
            using (var file = new BinaryReader(File.OpenRead(name)))
            {
                string Word() => Encoding.ASCII.GetString(file.ReadBytes(4));
                if (Word() != "RIFF" || file.ReadInt32() == 0 || Word() != "WAVE")
                    throw new InvalidDataException("it isn't a WAV file.");

                var sound = new Sensor {Name = "Sound"};
                int channels = 1;
                while (file.BaseStream.Position + 8 <= file.BaseStream.Length)
                {
                    var part = Word();
                    long length = file.ReadUInt32(), end = file.BaseStream.Position + length + length % 2;
                    if (part == "fmt ")
                    {
                        int format = file.ReadInt16();
                        channels = Math.Max(1, (int) file.ReadInt16());
                        sound.Rate = file.ReadInt32();
                        file.ReadBytes(6);
                        // 1 for plain samples, and -2 for those described further on
                        if (file.ReadInt16() != 16 || format != 1 && format != -2)
                            throw new InvalidDataException("only 16-bit recordings can be.");
                    }
                    else if (part == "data")
                    {
                        var samples = file.ReadBytes((int) Math.Min(length, file.BaseStream.Length - file.BaseStream.Position));
                        for (int i = 0; i + 1 < samples.Length; i += 2 * channels)
                            sound.X.Add(BitConverter.ToInt16(samples, i));
                        break;
                    }

                    file.BaseStream.Position = Math.Min(end, file.BaseStream.Length);
                }

                return new List<Sensor> {sound};
            }
        }

        #endregion

        #region The graphs

        // how much there is of each frequency, the mean of as many parts as there are; null for one with less than a part
        private static Spectrum SpectrumOf(Sensor data, int bins, double from, bool indB)
        {
            int N = 1 << bins;
            if (data.X.Count < N || data.Rate <= 0)
                return null;

            Utilities.FFT2 fft = new FFT2();
            var spectrum = new Spectrum {Name = data.Name, IsGyro = data.IsGyro, Rate = data.Rate};
            foreach (var (axis, values) in new[] {(data.Y.Count > 0 ? "X" : "", data.X), ("Y", data.Y), ("Z", data.Z)})
            {
                // a sound has only the first
                int parts = values.Count / N;
                if (parts == 0)
                    continue;

                var samples = values.AsSpan();
                var avg = new double[N / 2];
                for (int part = 0; part < parts; part++)
                {
                    var fftanswer = fft.rin(samples.Slice(N * part, N), (uint) bins, indB);
                    for (int b = 0; b < avg.Length; b++)
                        avg[b] += fftanswer[b] / parts;
                }

                var points = new PointPairList();
                for (int b = 0; b < avg.Length; b++)
                {
                    double freq = b * spectrum.Rate / N;
                    if (freq >= from)
                        points.Add(freq, avg[b]);
                }

                spectrum.Lines.Add((axis, points));
            }

            return spectrum;
        }

        /// <summary>Works the graphs out from what was read, as it is all set now, and shows them.</summary>
        private async void ShowSpectra()
        {
            // what is set while they are is done after
            _again = true;
            if (_working)
                return;

            _working = true;
            while (_again && !IsDisposed)
            {
                _again = false;
                var read = _read;
                int bins = (int) Math.Round(Math.Log((int) _samples.SelectedItem, 2));
                double from = (double) NUM_startfreq.Value;
                bool indB = !chk_mag.Checked;
                _about.Text = read.Count == 0 ? _name : _name + ", working it out...";
                var spectra = await Task.Run(() =>
                    read.AsParallel().AsOrdered().Select(a => SpectrumOf(a, bins, from, indB)).Where(a => a != null).ToList());
                if (_again || IsDisposed)
                    continue;
                _about.Text = _name;
                ShowGraphs(spectra, indB);
            }

            _working = false;
        }

        private void ShowGraphs(List<Spectrum> spectra, bool indB)
        {
            var graphs = new List<ThemedGraph>();
            // ones of the same kind have the same scale, to be told apart by
            foreach (var kind in spectra.GroupBy(a => a.IsGyro))
            {
                var values = kind.SelectMany(a => a.Lines).SelectMany(a => a.Points).Select(a => a.Y).DefaultIfEmpty().ToList();
                double least = values.Min(), most = values.Max(), room = (most - least) * 0.05;
                foreach (var spectrum in kind)
                {
                    if (_split.Checked)
                        graphs.AddRange(spectrum.Lines.Select((a, i) => NewGraph(spectrum, new[] {a}, i, indB, least - room, most + room)));
                    else
                        graphs.Add(NewGraph(spectrum, spectrum.Lines, 0, indB, least - room, most + room));
                }
            }

            _perSensor = _split.Checked ? spectra.Select(a => a.Lines.Count).DefaultIfEmpty(1).Max() : 1;
            _grid.SuspendLayout();
            foreach (var old in _grid.Controls.OfType<ThemedGraph>().ToList())
                old.Dispose();
            _grid.Controls.AddRange(graphs.ToArray());
            _empty.Visible = graphs.Count == 0;
            _grid.ResumeLayout(true);
        }

        private ThemedGraph NewGraph(Spectrum spectrum, IReadOnlyList<(string Axis, PointPairList Points)> lines, int firstColor, bool indB,
            double least, double most)
        {
            var graph = new ThemedGraph {IsShowPointValues = true};
            graph.PointValueEvent += zedGraphControl_PointValueEvent;
            graph.MouseMoveEvent += zedGraphControl1_MouseMoveEvent;

            var pane = graph.GraphPane;
            pane.Title.Text = spectrum.Name + (lines.Count == 1 && spectrum.Lines.Count > 1 ? " " + lines[0].Axis : "") + ", " +
                              spectrum.Rate.ToString("0.#") + " samples a second";
            pane.XAxis.Title.Text = "Frequency (Hz)";
            pane.YAxis.Title.Text = indB ? "Strength (dB)" : "Strength";
            pane.Legend.IsVisible = lines.Count > 1;
            pane.Legend.Position = LegendPos.InsideTopRight;
            for (int i = 0; i < lines.Count; i++)
            {
                // the legend has a line of its own: ZedGraph writes statistics to the name of one that is drawn
                var color = GraphLook.Lines[firstColor + i];
                pane.CurveList.Add(new LineItem(lines[i].Axis, new PointPairList(), color, SymbolType.None) {Line = {Width = 2}});
                var curve = new LineItem("", lines[i].Points, color, SymbolType.None) {Tag = lines[i].Axis, Line = {Width = 1.5f, IsAntiAlias = true}};
                curve.Label.IsVisible = false;
                pane.CurveList.Add(curve);
            }

            pane.XAxis.Scale.Min = 0;
            pane.XAxis.Scale.Max = spectrum.Rate / 2;
            pane.YAxis.Scale.Min = least;
            pane.YAxis.Scale.Max = most;
            return graph;
        }

        // each near the shape that shows it best, in all of the window
        private void PlaceGraphs()
        {
            var graphs = _grid.Controls.OfType<ThemedGraph>().ToList();
            var area = Rectangle.Inflate(_grid.ClientRectangle, -Gap, -Gap);
            int columns = MultiPlotGrid.Columns(graphs.Count / _perSensor, area.Size, Gap, MultiPlotGrid.TargetAspect * _perSensor) * _perSensor;
            var cells = MultiPlotGrid.Cells(graphs.Count, area, columns, Gap);
            for (int i = 0; i < graphs.Count; i++)
            {
                graphs[i].Bounds = cells[i];
                // as many numbers along it as there is room for now
                graphs[i].AxisChange();
            }
        }

        private string zedGraphControl_PointValueEvent(ZedGraphControl sender, GraphPane pane, CurveItem curve, int iPt)
        {
            return string.Format("{0} {1:0.#} Hz, {2:0} rpm", curve.Tag, curve[iPt].X, curve[iPt].X * 60.0).Trim();
        }

        private bool zedGraphControl1_MouseMoveEvent(ZedGraphControl sender, MouseEventArgs e)
        {
            // debounce for mousemove and tooltip label

            if (e.X == prevMouseX && e.Y == prevMouseY)
                return true;

            prevMouseX = e.X;
            prevMouseY = e.Y;

            // not handled
            return false;
        }

        #endregion
    }
}
