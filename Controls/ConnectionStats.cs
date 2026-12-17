using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Threading;
using System.Windows.Forms;
using ZedGraph;

namespace MissionPlanner.Controls
{
    public partial class ConnectionStats : UserControl
    {
        private readonly MAVLinkInterface _mavlink;
        private CompositeDisposable _subscriptionsDisposable;
        private RollingPointPairList _rxBytesPerSecList;
        private RollingPointPairList _txBytesPerSecList;
        private LineItem _rxCurve;
        private LineItem _txCurve;
        private DateTime _graphStartTime;

        public ConnectionStats(MAVLinkInterface comPort)
            : this()
        {
            _mavlink = comPort;

            chk_mavlink2.Checked = _mavlink.MAV.mavlinkv2;

            chk_signing.Checked = _mavlink.MAV.signing;

            this.Load += ConnectionStats_Load;
            this.Disposed += (sender, e) => StopUpdates();
        }

        public ConnectionStats()
        {
            InitializeComponent();
            BuildPage();
        }

        // the text boxes hold what is counted
        private void BuildPage()
        {
            Func<string> In(TextBox box, string units = "") => () => box.Text.Length == 0 ? "\u2013" : box.Text + units;

            var received = new SettingsCard(groupBox1.Text);
            received.AddAcross(new ReadingCell(label2.Text, In(txt_BytesPerSecondRx)), new ReadingCell(label5.Text, In(txt_LinkQuality)),
                new ReadingCell(label8.Text, In(txt_PacketsPerSecond)));
            received.Add(label1, Cell.Value(In(txt_BytesReceived)));
            received.Add(label3, Cell.Value(In(txt_PacketsRx)));
            received.Add(label4, Cell.Value(In(txt_PacketsLost)));
            received.Add(label10, Cell.Value(() => double.TryParse(txt_MaxPacketInterval.Text, out var ms) ? ms.ToString("0") + " ms" : "\u2013"));

            var sent = new SettingsCard(groupBox2.Text);
            sent.AddAcross(new ReadingCell(label7.Text, In(txt_BytesPerSecondSent)));
            sent.Add(label6, Cell.Value(In(txt_BytesSent)));
            sent.Add(chk_mavlink2.Text, Cell.Of(chk_mavlink2));
            sent.Add(chk_signing.Text, Cell.Of(chk_signing));
            sent.Add("Counts and graph", Cell.Of(but_reset));

            foreach (var box in new[] {txt_BytesPerSecondRx, txt_LinkQuality, txt_PacketsPerSecond, txt_BytesReceived, txt_PacketsRx, txt_PacketsLost,
                txt_MaxPacketInterval})
                box.TextChanged += (s, e) => received.RefreshLive();
            txt_BytesPerSecondSent.TextChanged += (s, e) => sent.RefreshLive();
            txt_BytesSent.TextChanged += (s, e) => sent.RefreshLive();

            zedGraphBytesPerSec.Anchor = AnchorStyles.None;
            var page = new CardPage {Tight = true, FillsDown = true};
            page.Add(new CardGrid(240, received, sent) {Tight = true, Shares = new[] {4, 3}}, 0);
            page.Add(new CardText("Bytes a second", 10.5F, FontStyle.Bold), 14);
            page.Add(new ControlRow(zedGraphBytesPerSec, 200), 6);
            Controls.Clear();
            Controls.Add(page);
            Size = new Size(560, page.HeightFor(560));
        }

        void ConnectionStats_Load(object sender, EventArgs e)
        {
            _subscriptionsDisposable = new CompositeDisposable();

            txt_BytesPerSecondRx.Text = "";
            txt_BytesPerSecondSent.Text = "";
            txt_BytesReceived.Text = "";
            txt_BytesSent.Text = "";
            txt_LinkQuality.Text = "";
            txt_MaxPacketInterval.Text = "";
            txt_PacketsLost.Text = "";
            txt_PacketsPerSecond.Text = "";
            txt_PacketsRx.Text = "";

            // Setup the bytes/sec graph
            SetupBytesPerSecGraph();

            var packetsReceivedCount = _mavlink.WhenPacketReceived.Scan(0, (x, y) => x + y);
            var packetsLostCount = _mavlink.WhenPacketLost.Scan(0, (x, y) => x + y);

            var bytesReceivedEverySecond = _mavlink.BytesReceived
                .Buffer(TimeSpan.FromSeconds(1))
                .Select(bytes => bytes.Sum());

            var bytesSentEverySecond = _mavlink.BytesSent
                .Buffer(TimeSpan.FromSeconds(1))
                .Select(bytes => bytes.Sum());

            var subscriptions = new List<IDisposable>
            {
                // Total number of packets received
                // but only update the text box at 4Hz
                packetsReceivedCount
                    .Sample(TimeSpan.FromMilliseconds(250))
                    .SubscribeForTextUpdates(txt_PacketsRx),
                packetsLostCount
                    .Sample(TimeSpan.FromMilliseconds(250))
                    .SubscribeForTextUpdates(txt_PacketsLost),

                // Packets per second = total number of packets received over the
                // last 3 seconds divided by three
                // Do that every second
                _mavlink.WhenPacketReceived
                    .Buffer(TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(1))
                    .Select(xs => xs.Sum()/3.0)
                    .ObserveOn(SynchronizationContext.Current)
                    .Subscribe(x => this.txt_PacketsPerSecond.Text = x.ToString("0")),

                // Link quality is a percentage of the number of good packets received
                // to the number of packets missed (detected by mavlink seq no.)
                // Calculated as an average over the last 3 seconds (non weighted)
                // Calculated every second
                CombineWithDefault(_mavlink.WhenPacketReceived, _mavlink.WhenPacketLost, Tuple.Create)
                    .Buffer(TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(1))
                    .Select(CalculateAverage)
                    .ObserveOn(SynchronizationContext.Current)
                    .Subscribe(x => this.txt_LinkQuality.Text = x.ToString("00%")),

                // Bytes per second is the average number of bytes received every second
                // sampled for the last 3 seconds
                // updated every second
                bytesReceivedEverySecond
                    .Buffer(3, 1)
                    .Select(xs => (int) xs.Average())
                    .Select(ToHumanReadableByteCount)
                    .SubscribeForTextUpdates(txt_BytesPerSecondRx),

                // Total bytes received - just count them up,
                // but only update the text box at 4Hz so as not to swamp the UI thread
                // Also use a human friendly version e.g '1.3K' not 1345
                _mavlink.BytesReceived
                    .Scan(0, (x, y) => x + y)
                    .Sample(TimeSpan.FromMilliseconds(250))
                    .Select(ToHumanReadableByteCount)
                    .SubscribeForTextUpdates(txt_BytesReceived),
                _mavlink.BytesSent
                    .Scan(0, (x, y) => x + y)
                    .Sample(TimeSpan.FromMilliseconds(250))
                    .Select(ToHumanReadableByteCount)
                    .SubscribeForTextUpdates(txt_BytesSent),
                bytesSentEverySecond
                    .Buffer(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(1))
                    .Select(xs => xs.Any() ? xs.Average() : 0)
                    .Select(x => ToHumanReadableByteCount((int) x))
                    .SubscribeForTextUpdates(txt_BytesPerSecondSent),

//                                        Observable.Interval(TimeSpan.FromSeconds(1))
//                                            .Scan(TimeSpan.Zero, (a, _) => a.Add(TimeSpan.FromSeconds(1)))
//                                            .ObserveOn(SynchronizationContext.Current)
//                                            .Subscribe(ts => this.txt_TimeConnected.Text = ts.ToString()),

                // The maximum length of time between reception of good packets
                // evaluated continuously
                _mavlink.WhenPacketReceived
                    .TimeInterval()
                    .Select(x => x.Interval.Ticks)
                    .Scan(0L, Math.Max)
                    .Select(TimeSpan.FromTicks)
                    .Select(ts => ts.TotalMilliseconds)
                    .ObserveOn(SynchronizationContext.Current)
                    .SubscribeForTextUpdates(txt_MaxPacketInterval),

                // Update graph with RX bytes per second
                bytesReceivedEverySecond
                    .ObserveOn(SynchronizationContext.Current)
                    .Subscribe(bytesPerSec => UpdateGraph(_rxBytesPerSecList, bytesPerSec)),

                // Update graph with TX bytes per second
                bytesSentEverySecond
                    .ObserveOn(SynchronizationContext.Current)
                    .Subscribe(bytesPerSec => UpdateGraph(_txBytesPerSecList, bytesPerSec)),
            };

            subscriptions.ForEach(d => _subscriptionsDisposable.Add(d));
        }

        private void SetupBytesPerSecGraph()
        {
            _graphStartTime = DateTime.Now;
            _rxBytesPerSecList = new RollingPointPairList(60); // Keep 60 seconds of data
            _txBytesPerSecList = new RollingPointPairList(60);

            GraphPane myPane = zedGraphBytesPerSec.GraphPane;

            // Clear any existing curves
            myPane.CurveList.Clear();

            // its name is over it, and the time needs none
            myPane.Title.IsVisible = false;
            myPane.XAxis.Title.IsVisible = false;
            myPane.YAxis.Title.IsVisible = false;
            myPane.Margin.All = 4;
            myPane.IsFontsScaled = false;
            myPane.Border.IsVisible = false;
            myPane.Legend.IsVisible = true;
            myPane.Legend.Border.IsVisible = false;
            myPane.Legend.Position = LegendPos.Top;
            foreach (var font in new[] {myPane.Legend.FontSpec, myPane.XAxis.Scale.FontSpec, myPane.YAxis.Scale.FontSpec})
            {
                font.Family = Look.Small.FontFamily.Name;
                font.Size = 11;
            }

            foreach (var axis in new Axis[] {myPane.XAxis, myPane.YAxis})
            {
                axis.MajorGrid.IsVisible = true;
                axis.MajorGrid.DashOff = 0;
                axis.MinorTic.IsAllTics = false;
                axis.MajorTic.IsAllTics = false;
                axis.Scale.MagAuto = false;
            }

            myPane.XAxis.Scale.Format = "0 s";

            // Set initial scale
            myPane.XAxis.Scale.Min = 0;
            myPane.XAxis.Scale.Max = 30;
            myPane.YAxis.Scale.Min = 0;

            _rxCurve = myPane.AddCurve(groupBox1.Text, _rxBytesPerSecList, Look.Accent, SymbolType.None);
            _rxCurve.Line.Width = 2;

            _txCurve = myPane.AddCurve(groupBox2.Text, _txBytesPerSecList, Color.FromArgb(0x4F, 0xC3, 0xF7), SymbolType.None);
            _txCurve.Line.Width = 2;

            StyleGraph();
            zedGraphBytesPerSec.AxisChange();
        }

        // in the colors of the page it is on, over those the theme gives every graph, which can change while it is open
        private void StyleGraph()
        {
            var pane = zedGraphBytesPerSec.GraphPane;
            Color back = Look.Page, grid = Look.Blend(back, Look.Ink, 0.16);
            pane.Fill = pane.Chart.Fill = pane.Legend.Fill = new Fill(back);
            pane.Chart.Border.Color = grid;
            pane.Legend.FontSpec.FontColor = Look.Ink;
            foreach (var axis in new Axis[] {pane.XAxis, pane.YAxis})
            {
                axis.Color = axis.MajorGrid.Color = grid;
                axis.Scale.FontSpec.FontColor = Look.Dim(back);
            }
        }

        private void UpdateGraph(RollingPointPairList list, int bytesPerSec)
        {
            if (list == null || zedGraphBytesPerSec == null || zedGraphBytesPerSec.IsDisposed)
                return;

            double time = (DateTime.Now - _graphStartTime).TotalSeconds;
            list.Add(time, bytesPerSec);

            // Keep X axis rolling
            Scale xScale = zedGraphBytesPerSec.GraphPane.XAxis.Scale;
            if (time > xScale.Max - 5)
            {
                xScale.Max = time + 5;
                xScale.Min = xScale.Max - 30;
            }

            // Auto-scale Y axis
            StyleGraph();
            zedGraphBytesPerSec.AxisChange();
            zedGraphBytesPerSec.Invalidate();
        }

        public void StopUpdates()
        {
            // none while it hasn't been shown
            _subscriptionsDisposable?.Dispose();
        }

        private static IObservable<TResult> CombineWithDefault<TSource, TResult>(IObservable<TSource> first,
            Subject<TSource> second, Func<TSource, TSource, TResult> resultSelector)
        {
            return Observable.Defer(() =>
            {
                var foo = new Subject<TResult>();

                first.Select(x => resultSelector(x, default(TSource))).Subscribe(foo);
                second.Select(x => resultSelector(default(TSource), x)).Subscribe(foo);

                return foo;
            });
        }

        private static double CalculateAverage(IList<Tuple<int, int>> xs)
        {
            var packetsReceived = xs.Sum(t => t.Item1);
            var packetsLost = xs.Sum(t => t.Item2);

            return packetsReceived / (packetsReceived + (double)packetsLost);
        }

        public static string ToHumanReadableByteCount(int i)
        {
            if (i > 1024 * 1024 * 1024)
                return string.Format("{0:0.00}GB", i / (float)(1024 * 1024 * 1024));
            if (i > 1024 * 1024)
                return string.Format("{0:0.00}MB", i / (float)(1024 * 1024));
            if (i > 1024)
                return string.Format("{0:0.00}KB", i / (float)1024);
            return string.Format("{0:####}B", i);
        }

        private void chk_mavlink2_CheckedChanged(object sender, EventArgs e)
        {
            _mavlink.MAV.mavlinkv2 = chk_mavlink2.Checked;
        }

        private void chk_signing_CheckedChanged(object sender, EventArgs e)
        {
            _mavlink.MAV.signing = chk_signing.Checked;
        }

        private void but_reset_Click(object sender, EventArgs e)
        {
            StopUpdates();
            ConnectionStats_Load(this, null);
        }
    }


    public static class CompositeDisposableEx
    {
        public static IDisposable SubscribeForTextUpdates<T>(this IObservable<T> source, TextBox txtBox)
        {
            return source
                .ObserveOn(SynchronizationContext.Current)
                .Subscribe(x => txtBox.Text = x.ToString());
        }
    }
}