using MissionPlanner.Utilities;
using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Advanced;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;
using ZedGraph;
using Label = System.Windows.Forms.Label;
using Size = System.Drawing.Size;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// How the frequencies in what a gyro or accelerometer measured went through a flight: a picture for each of its axes, time
    /// across and frequency up, colored by strength. It is drawn again as a setting is changed.
    /// </summary>
    public class SpectrogramUI : Form
    {
        private static readonly string[] Axes = {"X", "Y", "Z"};

        private readonly ComboBox cmb_sensor = new ComboBox {DropDownStyle = ComboBoxStyle.DropDownList, Width = 130};
        private readonly NumericUpDown num_min = new NumericUpDown {Minimum = -1000, Maximum = 1000, Value = -80, Width = 60};
        private readonly NumericUpDown num_max = new NumericUpDown {Minimum = -1000, Maximum = 1000, Value = -20, Width = 60};
        private readonly Label _about;
        private readonly ThemedGraph _graph = new ThemedGraph {Dock = DockStyle.Fill};

        private DFLogBuffer file;
        private string _name;

        // the pictures are being made, or are to be again after that
        private bool _working, _again;

        private sealed class Picture
        {
            public Bitmap Image;
            // in seconds and Hz
            public double Start, End, Wide, Most;
        }

        public SpectrogramUI()
        {
            Text = "Spectrogram";
            Font = Look.Text;
            ClientSize = new Size(1200, 760);
            MinimumSize = new Size(480, 360);
            StartPosition = FormStartPosition.CenterScreen;
            Icon = MainV2.instance?.Icon;

            // by the messages a log has them in
            cmb_sensor.Items.AddRange(Enumerable.Range(1, 5).Select(a => new DropItem("Gyro " + a, "GYR" + a))
                .Concat(Enumerable.Range(1, 5).Select(a => new DropItem("Accelerometer " + a, "ACC" + a))).Cast<object>().ToArray());
            cmb_sensor.DisplayMember = nameof(DropItem.Text);
            cmb_sensor.SelectedIndex = 0;

            var bar = new GraphBar();
            bar.AddButton<MyButton>("Open Log", "A log that has batches of IMU samples, or raw IMU data").Click += but_loadlog_Click;
            bar.AddField("Sensor", cmb_sensor);
            bar.AddField("Colors from", num_min, toolTip: "How strong a vibration is at the first color");
            bar.AddField("to", num_max, "dB", "How strong a vibration is at the last color");
            _about = bar.AddText("");

            for (int i = 1; i < Axes.Length; i++)
                _graph.MasterPane.Add(new GraphPane());
            for (int i = 0; i < Axes.Length; i++)
            {
                var pane = _graph.MasterPane[i];
                pane.XAxis.Title.Text = "Time (s)";
                pane.YAxis.Title.Text = "Frequency (Hz)";
                pane.XAxis.Scale.Max = pane.YAxis.Scale.Max = 100;
            }

            _graph.Restyle();
            ShowTitles();
            Controls.Add(_graph);
            Controls.Add(bar);

            cmb_sensor.SelectedIndexChanged += (s, e) => Draw();
            num_min.ValueChanged += (s, e) => Draw();
            num_max.ValueChanged += (s, e) => Draw();
        }

        protected override void OnLoad(EventArgs e)
        {
            ThemeManager.ApplyThemeTo(this);
            base.OnLoad(e);
            Arrange();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            if (!_working)
                file?.Dispose();
        }

        // one under another, as they share their time
        private void Arrange()
        {
            using (var g = _graph.CreateGraphics())
                _graph.MasterPane.SetLayout(g, PaneLayout.SingleColumn);
            _graph.AxisChange();
            _graph.Invalidate();
        }

        private void ShowTitles()
        {
            for (int i = 0; i < Axes.Length; i++)
                _graph.MasterPane[i].Title.Text = ((DropItem) cmb_sensor.SelectedItem).Text + " " + Axes[i];
        }

        private void but_loadlog_Click(object sender, EventArgs e)
        {
            using (OpenFileDialog ofd = new OpenFileDialog())
            {
                ofd.Filter = "*.log;*.bin|*.log;*.bin;*.BIN;*.LOG";

                if (ofd.ShowDialog(this) == DialogResult.OK)
                    Open(ofd.FileName);
            }
        }

        private async void Open(string name)
        {
            Enabled = false;
            Loading.ShowLoading("Reading " + Path.GetFileName(name), this);
            DFLogBuffer read = null;
            _about.Text = _name = Path.GetFileName(name);
            try
            {
                read = await Task.Run(() => new DFLogBuffer(name));
            }
            catch (Exception ex)
            {
                _about.Text += " couldn't be read: " + ex.Message;
            }
            finally
            {
                Loading.Close();
            }

            if (IsDisposed || read == null)
            {
                read?.Dispose();
                if (!IsDisposed)
                    Enabled = true;
                return;
            }

            Enabled = true;
            if (!_working)
                file?.Dispose();
            file = read;
            Draw();
        }

        /// <summary>Makes the pictures again, as it is all set now.</summary>
        private async void Draw()
        {
            // what is set while they are made is drawn after
            _again = true;
            if (_working || file == null)
                return;

            _working = true;
            while (_again && !IsDisposed)
            {
                _again = false;
                var log = file;
                var sensor = (DropItem) cmb_sensor.SelectedItem;
                int least = (int) num_min.Value, most = (int) num_max.Value;
                var field = ((string) sensor.Value).StartsWith("GYR") ? "Gyr" : "Acc";

                _about.Text = _name + ", drawing it...";
                Picture[] pictures = null;
                try
                {
                    pictures = await Task.Run(() => Axes.Select(a => MakePicture(log, (string) sensor.Value, field + a, least, most)).ToArray());
                }
                catch (Exception ex)
                {
                    // one the log hasn't, mostly
                    this.LogError(ex);
                }

                if (_again || IsDisposed)
                    continue;
                _about.Text = _name;
                Show(pictures, sensor.Text);
            }

            _working = false;
            if (IsDisposed)
                file?.Dispose();
        }

        private static Picture MakePicture(DFLogBuffer log, string sensor, string field, int least, int most)
        {
            using (var image = Spectrogram.GenerateImage(log, out var freqt, out var allfftdata, sensor, field, min: least, max: most))
            {
                // a column for each part of the log, by when it starts, and at the end empty ones for parts that weren't whole
                double start = allfftdata.Min(a => a.timeus) / 1000000.0, last = allfftdata.Max(a => a.timeus) / 1000000.0;
                double wide = allfftdata.Count > 1 ? (last - start) / (allfftdata.Count - 1) : 1;
                return new Picture {Image = image.ToBitmap(), Start = start, End = last + wide, Wide = wide * image.Width, Most = freqt.Max()};
            }
        }

        private void Show(Picture[] pictures, string sensor)
        {
            ShowTitles();
            for (int i = 0; i < Axes.Length; i++)
            {
                var pane = _graph.MasterPane[i];
                pane.GraphObjList.Clear();
                if (pictures == null)
                {
                    pane.Title.Text = "The log has no batches or raw data of " + sensor.ToLowerInvariant();
                    continue;
                }

                var picture = pictures[i];
                pane.GraphObjList.Add(new ImageObj(picture.Image, picture.Start, picture.Most, picture.Wide, picture.Most)
                    {ZOrder = ZOrder.F_BehindGrid, IsClippedToChartRect = true});
                pane.XAxis.Scale.Min = picture.Start;
                pane.XAxis.Scale.Max = picture.End;
                pane.YAxis.Scale.Min = 0;
                pane.YAxis.Scale.Max = picture.Most;
            }

            Arrange();
        }
    }

    public static class ImageSharpExtensions
    {
        public static System.Drawing.Bitmap ToBitmap<TPixel>(this SixLabors.ImageSharp.Image<TPixel> image) where TPixel : unmanaged, IPixel<TPixel>
        {
            using (var memoryStream = new MemoryStream())
            {
                var imageEncoder = image.GetConfiguration().ImageFormatsManager.FindEncoder(PngFormat.Instance);
                image.Save(memoryStream, imageEncoder);

                memoryStream.Seek(0, SeekOrigin.Begin);

                return new System.Drawing.Bitmap(memoryStream);
            }
        }

        public static Image<TPixel> ToImageSharpImage<TPixel>(this System.Drawing.Bitmap bitmap) where TPixel : unmanaged, IPixel<TPixel>
        {
            using (var memoryStream = new MemoryStream())
            {
                bitmap.Save(memoryStream, System.Drawing.Imaging.ImageFormat.Png);

                memoryStream.Seek(0, SeekOrigin.Begin);

                return Image<TPixel>.Load<TPixel>(memoryStream);
            }
        }
    }
}
