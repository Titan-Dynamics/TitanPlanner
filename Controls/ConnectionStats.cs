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

        // what was received in the theme's accent, and what was sent in its text's color. The readings are in their lines' colors,
        // in bold.
        private static Color DownloadColor => Look.Accent;

        private static Color UploadColor => Look.Ink;

        // the text boxes hold what is counted: Download and Upload as they always were, readings side by side, over the graph
        private void BuildPage()
        {
            const string none = "\u2013";
            Func<string> In(TextBox box) => () => box.Text.Length == 0 ? none : box.Text;
            Func<Color> downloadInk = () => DownloadColor, uploadInk = () => UploadColor;
            SettingsRow Pair(SettingsCard card, Control leftName, TextBox left, string leftWidest, Control rightName, TextBox right,
                string rightWidest)
            {
                // the second apart from the first's reading
                var second = Cell.Named(rightName.Text, In(right), rightWidest);
                second.Lead = 16;
                second.Ink = downloadInk;
                second.Strong = true;
                var first = Cell.Named(leftName.Text, In(left), leftWidest);
                first.Ink = downloadInk;
                first.Strong = true;
                var row = card.AddAcross(first, second);
                row.Ruled = true;
                return row;
            }

            var download = new SettingsCard(groupBox1.Text) {Tight = true};
            Pair(download, label1, txt_BytesReceived, "888.88KB", label2, txt_BytesPerSecondRx, "888.88KB");
            Pair(download, label3, txt_PacketsRx, "8888888", label8, txt_PacketsPerSecond, "888");
            Pair(download, label4, txt_PacketsLost, "88888", label5, txt_LinkQuality, "100%");
            var longest = Cell.Value(() => double.TryParse(txt_MaxPacketInterval.Text, out var ms) ? ms.ToString("0") : none);
            longest.Ink = downloadInk;
            longest.Strong = true;
            download.Add(label10, longest);

            var upload = new SettingsCard(groupBox2.Text) {Tight = true};
            var sentBytes = Cell.Value(In(txt_BytesSent));
            var sentRate = Cell.Value(In(txt_BytesPerSecondSent));
            sentBytes.Ink = sentRate.Ink = uploadInk;
            sentBytes.Strong = sentRate.Strong = true;
            upload.Add(label6, sentBytes);
            upload.Add(label7, sentRate);
            upload.Add(chk_mavlink2.Text, Cell.Of(chk_mavlink2));
            upload.Add(chk_signing.Text, Cell.Of(chk_signing));

            foreach (var box in new[] {txt_BytesPerSecondRx, txt_LinkQuality, txt_PacketsPerSecond, txt_BytesReceived, txt_PacketsRx, txt_PacketsLost,
                txt_MaxPacketInterval})
                box.TextChanged += (s, e) => download.RefreshLive();
            txt_BytesPerSecondSent.TextChanged += (s, e) => upload.RefreshLive();
            txt_BytesSent.TextChanged += (s, e) => upload.RefreshLive();

            // the app's graph, in the theme from the start: a window's own graph is given other colors by the theme pass each
            // time the window is activated, which only its next reading put right
            var designed = zedGraphBytesPerSec;
            zedGraphBytesPerSec = new ThemedGraph {IsShowContextMenu = false};
            designed.Dispose();
            SetupBytesPerSecGraph();

            // as narrow as it goes from 560 before something has to wrap, which would have it scroll; its window is that size
            const int width = 560;
            var page = new CardPage {Tight = true, FillsDown = true};
            page.Add(new CardGrid(180, download, upload) {Tight = true, Shares = new[] {3, 2}}, 0);
            page.Add(new CardFrame(zedGraphBytesPerSec, 160), 8);
            Controls.Clear();
            Controls.Add(page);
            int high = page.HeightFor(width), least = width;
            while (least - 4 >= width * 4 / 5 && page.HeightFor(least - 4) <= high)
                least -= 4;
            Size = new Size(least, high);
        }

        // how often what it shows changes: five times a second
        private static readonly TimeSpan Every = TimeSpan.FromMilliseconds(200);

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

            // over the last few seconds, every fifth of a second: the windows overlap
            IObservable<double> PerSecond(IObservable<int> counts, double seconds) => counts
                .Buffer(TimeSpan.FromSeconds(seconds), Every)
                .Select(xs => xs.Sum() / seconds);

            var subscriptions = new List<IDisposable>
            {
                // the totals
                packetsReceivedCount
                    .Sample(Every)
                    .SubscribeForTextUpdates(txt_PacketsRx),
                packetsLostCount
                    .Sample(Every)
                    .SubscribeForTextUpdates(txt_PacketsLost),
                _mavlink.BytesReceived
                    .Scan(0, (x, y) => x + y)
                    .Sample(Every)
                    .Select(ToHumanReadableByteCount)
                    .SubscribeForTextUpdates(txt_BytesReceived),
                _mavlink.BytesSent
                    .Scan(0, (x, y) => x + y)
                    .Sample(Every)
                    .Select(ToHumanReadableByteCount)
                    .SubscribeForTextUpdates(txt_BytesSent),

                // packets a second, over the last 3 seconds
                PerSecond(_mavlink.WhenPacketReceived, 3)
                    .ObserveOn(SynchronizationContext.Current)
                    .Subscribe(x => this.txt_PacketsPerSecond.Text = x.ToString("0")),

                // the share of the packets sent that arrived (those missed are known by their sequence numbers), over the last 3
                // seconds
                CombineWithDefault(_mavlink.WhenPacketReceived, _mavlink.WhenPacketLost, Tuple.Create)
                    .Buffer(TimeSpan.FromSeconds(3), Every)
                    .Select(CalculateAverage)
                    .ObserveOn(SynchronizationContext.Current)
                    .Subscribe(x => this.txt_LinkQuality.Text = x.ToString("00%")),

                // bytes a second, received over the last 3 seconds and sent over the last 5
                PerSecond(_mavlink.BytesReceived, 3)
                    .Select(x => ToHumanReadableByteCount((int) x))
                    .SubscribeForTextUpdates(txt_BytesPerSecondRx),
                PerSecond(_mavlink.BytesSent, 5)
                    .Select(x => ToHumanReadableByteCount((int) x))
                    .SubscribeForTextUpdates(txt_BytesPerSecondSent),

                // the longest time between good packets so far
                _mavlink.WhenPacketReceived
                    .TimeInterval()
                    .Select(x => x.Interval.Ticks)
                    .Scan(0L, Math.Max)
                    .Select(TimeSpan.FromTicks)
                    .Select(ts => ts.TotalMilliseconds)
                    .Sample(Every)
                    .ObserveOn(SynchronizationContext.Current)
                    .SubscribeForTextUpdates(txt_MaxPacketInterval),

                // the graph: the bytes of the last second, each way
                PerSecond(_mavlink.BytesReceived, 1)
                    .ObserveOn(SynchronizationContext.Current)
                    .Subscribe(bytesPerSec => UpdateGraph(_rxBytesPerSecList, (int) bytesPerSec)),
                PerSecond(_mavlink.BytesSent, 1)
                    .ObserveOn(SynchronizationContext.Current)
                    .Subscribe(bytesPerSec => UpdateGraph(_txBytesPerSecList, (int) bytesPerSec)),
            };

            subscriptions.ForEach(d => _subscriptionsDisposable.Add(d));
        }

        private void SetupBytesPerSecGraph()
        {
            _graphStartTime = DateTime.Now;
            // the last minute, at five points a second
            _rxBytesPerSecList = new RollingPointPairList(300);
            _txBytesPerSecList = new RollingPointPairList(300);

            GraphPane myPane = zedGraphBytesPerSec.GraphPane;

            // Clear any existing curves
            myPane.CurveList.Clear();

            // no titles: its legend says what it is, and the time needs none
            myPane.Title.IsVisible = false;
            myPane.XAxis.Title.IsVisible = false;
            myPane.YAxis.Title.IsVisible = false;
            myPane.Margin.All = 4;
            myPane.IsFontsScaled = false;
            myPane.Border.IsVisible = false;
            myPane.Legend.IsVisible = true;
            myPane.Legend.Border.IsVisible = false;
            myPane.Legend.Position = LegendPos.Top;
            // one under the other from the start: the curves add their minimum, maximum and mean to their names as they are drawn,
            // after the legend is laid out, so side by side they ran into each other and then took a second line
            myPane.Legend.IsHStack = false;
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

            _rxCurve = myPane.AddCurve(groupBox1.Text, _rxBytesPerSecList, DownloadColor, SymbolType.None);
            _rxCurve.Line.Width = 2;

            _txCurve = myPane.AddCurve(groupBox2.Text, _txBytesPerSecList, UploadColor, SymbolType.None);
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

            // as the readings are, with the theme's accent
            if (_rxCurve != null)
                _rxCurve.Color = DownloadColor;
            if (_txCurve != null)
                _txCurve.Color = UploadColor;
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
            return string.Format("{0}B", i);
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