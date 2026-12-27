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
    /// A live graph of one MAVLink field (<see cref="MAVLinkFieldKey"/>), or of Status values (<see cref="StatusValues"/>,
    /// sampled 20 times a second; several for the DATA screen's Live Data): its last <see cref="Points"/> values, a line
    /// per element of an array field or per Status value. Its tools: Smooth (a moving average drawn over the readings), Best fit (the
    /// straight line through them, with its slope), Derivative (the rate of change in place of the value), the
    /// statistics of what is shown under it, and Save Data As CSV on its right-click menu. The MAVLink Inspector shows
    /// the selected field in one and pops it out into a <see cref="MAVLinkGraphWindow"/>. Values arrive on the link's
    /// thread and are drawn on a 10 Hz timer; the analysis is <see cref="SeriesAnalysis"/>.
    /// </summary>
    public class MAVLinkFieldGraph : UserControl
    {
        public const int DefaultPoints = 250;
        public const int MinPoints = 10;
        public const int MaxPoints = 20000;
        private const string PointsSetting = "MAVLinkInspector_GraphPoints";
        private const string SmoothSetting = "MAVLinkInspector_GraphSmooth";
        private const string BestFitSetting = "MAVLinkInspector_GraphBestFit";

        /// <summary>The Smooth choices (<see cref="Smooth"/>), none to the most.</summary>
        public static readonly string[] SmoothNames = {"Off", "Light", "Medium", "Heavy"};

        // how many readings each Smooth choice averages over
        private static readonly int[] SmoothWindows = {1, 5, 15, 45};

        // what the tools do, for theirs and the Multi Plot's, which sets them for all its graphs
        public const string SmoothTip = "Averages each reading with those around it, to show the trend under the noise.\n" +
                                        "The readings stay faint behind it.";
        public const string BestFitTip = "The straight line of best fit through the readings shown.";
        public const string DerivativeTip = "Graphs how fast the value changes, per second, in place of the value.";
        public const string PointsTip = "How many readings the graph keeps.";

        // the most lines of an array field the statistics list, one row each
        private const int StatsRows = 4;

        /// <summary>A reading: when it came, and the field's numbers then.</summary>
        public struct Sample
        {
            public DateTime Time;
            public double[] Values;
        }

        // A type of its own, which the theme doesn't take for a ZedGraphControl, so its colors are only GraphLook's. The
        // theme is applied again whenever a window is activated (MainV2's WM_NCACTIVATE), and its graph colors (the
        // grid in the text color, other fills) would make a popped-out graph look unlike the inspector's.
        private class GraphControl : ZedGraphControl
        {
        }

        // The statistics under the graph, drawn double-buffered: a Label clears and repaints itself each time its text
        // changes, ten times a second, which flickers.
        private sealed class StatsLabel : Control
        {
            public const TextFormatFlags Flags = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix;

            public StatsLabel()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                         ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            }

            protected override void OnTextChanged(EventArgs e)
            {
                base.OnTextChanged(e);
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.Clear(BackColor);
                var text = new Rectangle(Padding.Left, Padding.Top, Math.Max(0, Width - Padding.Horizontal),
                    Math.Max(0, Height - Padding.Vertical));
                TextRenderer.DrawText(e.Graphics, Text, Font, text, ForeColor, Flags);
            }
        }

        // The x that removes a graph (the Multi Plot's): drawn in the text color, faint until the pointer is on it,
        // then on a round of its own.
        private sealed class CloseGlyph : Control
        {
            private bool _hover;

            public CloseGlyph()
            {
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                         ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
                SetStyle(ControlStyles.Selectable, false);
                BackColor = Color.Transparent;
                Size = new Size(24, 24);
                Cursor = Cursors.Hand;
            }

            protected override void OnMouseEnter(EventArgs e)
            {
                base.OnMouseEnter(e);
                _hover = true;
                Invalidate();
            }

            protected override void OnMouseLeave(EventArgs e)
            {
                base.OnMouseLeave(e);
                _hover = false;
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                var text = ThemeManager.TextColor;
                if (_hover)
                {
                    using (var round = new SolidBrush(Color.FromArgb(50, text)))
                        g.FillEllipse(round, 2, 2, Width - 5, Height - 5);
                }

                float cx = (Width - 1) / 2f, cy = (Height - 1) / 2f, r = 4.5f;
                using (var pen = new Pen(_hover ? text : Color.FromArgb(150, text), 1.6f)
                       {StartCap = LineCap.Round, EndCap = LineCap.Round})
                {
                    g.DrawLine(pen, cx - r, cy - r, cx + r, cy + r);
                    g.DrawLine(pen, cx - r, cy + r, cx + r, cy - r);
                }
            }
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
        private readonly NumericUpDown _pointsBox;
        // the tools ShowTools hides: Smooth, Best fit, Derivative, Points and Pop out
        private readonly List<Control> _toolControls = new List<Control>();
        private bool _showTools = true;
        private readonly StatsLabel _stats;

        // the width the statistics' height was found at: at it, the height only grows (SizeStats)
        private int _statsWidth;

        // the value axis's range as held (HoldValueRange), while _yHeld
        private bool _yHeld;
        private double _yMin, _yMax;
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
        // or readings it is given (Add)
        private volatile bool _given;
        // or the Status values it samples, on _sampler, a line each
        private volatile string[] _statuses;
        private readonly Timer _sampler;
        private volatile int _capacity;

        // the lines' names when it follows several Status values, else null (the field's name, an index for each
        // element of an array)
        private string[] _lineNames;

        // its lines' and file's names and its values' units, from the field or the Status value
        private string _name = "";
        private string _fileName = "";
        private string _units = "";
        private readonly Label _title;
        // the row of tools over the graph
        private readonly FlowLayoutPanel _tools;
        private bool _changed;

        /// <summary>Pop out was clicked.</summary>
        public event EventHandler PopOut;

        /// <summary>The user set <see cref="Points"/>.</summary>
        public event EventHandler PointsChanged;

        /// <summary>Remove was clicked (a graph made removable, the Multi Plot's).</summary>
        public event EventHandler RemoveClicked;

        /// <param name="popOut">
        /// Whether its row of tools, over the graph, has a Pop out button too (the inspector's graph; a popped-out one
        /// has none).
        /// </param>
        public MAVLinkFieldGraph(bool popOut) : this(popOut, false)
        {
        }

        /// <param name="popOut">Whether its row of tools has a Pop out button.</param>
        /// <param name="removable">Whether its row of tools ends in a Remove button (<see cref="RemoveClicked"/>).</param>
        public MAVLinkFieldGraph(bool popOut, bool removable)
        {
            _capacity = SavedPoints;

            _zg = new GraphControl
            {
                Dock = DockStyle.Fill,
                IsShowPointValues = true,
                // as the statistics have them, to three decimals at most
                PointValueFormat = "0.###",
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
            // a zoom works the axes out as ZedGraph has them, and is drawn again for the value axis's least step
            _zg.ZoomEvent += (control, before, after) => _changed = true;

            // the statistics of what is shown, a row per line
            _stats = new StatsLabel {Dock = DockStyle.Bottom, Height = 0, Padding = new Padding(6, 2, 6, 4)};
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
            tips.SetToolTip(_smooth, Translations.Of(SmoothTip));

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
                Translations.Of(BestFitTip + "\nIts slope, the change per second, is in the statistics under the graph."));

            _derivative = new CheckBox {Text = "Derivative", AutoSize = true, Margin = new Padding(0, 6, 12, 0)};
            _derivative.CheckedChanged += (s, e) =>
            {
                // other numbers: the value axis fits them afresh
                _yHeld = false;
                _changed = true;
            };
            tips.SetToolTip(_derivative, Translations.Of(DerivativeTip));

            var points = _pointsBox = new NumericUpDown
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
            tips.SetToolTip(points, Translations.Of(PointsTip));

            // wraps onto more rows where the graph is narrow
            var tools = _tools = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true,
                Padding = new Padding(6, 0, 6, 3)
            };
            // the Title, when it has one
            _title = new Label
            {
                AutoSize = true,
                Font = new Font(Font, FontStyle.Bold),
                Margin = new Padding(0, 7, 14, 0),
                Visible = false
            };
            tools.Controls.Add(_title);
            _toolControls.Add(new Label {Text = "Smooth", AutoSize = true, Margin = new Padding(0, 7, 0, 0)});
            _toolControls.Add(_smooth);
            _toolControls.Add(_bestFit);
            _toolControls.Add(_derivative);
            _toolControls.Add(new Label {Text = "Points", AutoSize = true, Margin = new Padding(0, 7, 0, 0)});
            _toolControls.Add(points);
            if (popOut)
            {
                var button = new MyButton {Text = "Pop out", Width = 80, Height = 24, Margin = new Padding(0, 3, 0, 0)};
                button.Click += (s, e) => PopOut?.Invoke(this, EventArgs.Empty);
                _toolControls.Add(button);
            }

            foreach (var tool in _toolControls)
                tools.Controls.Add(tool);

            // a small x at the right end of the row, which removes the graph
            if (removable)
            {
                var remove = new CloseGlyph {Margin = new Padding(0, 3, 0, 0)};
                remove.Click += (s, e) => RemoveClicked?.Invoke(this, EventArgs.Empty);
                tips.SetToolTip(remove, Translations.Of("Remove"));
                AddTrailing(remove);
            }

            // the graph fills what the tools and statistics leave
            Controls.Add(_zg);
            Controls.Add(_stats);
            Controls.Add(tools);

            _timer = new Timer {Interval = 100};
            _timer.Tick += (s, e) => Draw();

            _sampler = new Timer {Interval = 50};
            _sampler.Tick += (s, e) => SampleStatus();
        }

        /// <summary>The field it follows, or null (none, or a Status value).</summary>
        public MAVLinkFieldKey Key => _key;

        /// <summary>The Status value it follows, or null (none, a field, or several values).</summary>
        public string Status
        {
            get
            {
                var statuses = _statuses;
                return statuses != null && statuses.Length == 1 ? statuses[0] : null;
            }
        }

        /// <summary>A name at the start of its row of tools, or "" for none.</summary>
        public string Title
        {
            get => _title.Text;
            set
            {
                _title.Text = value ?? "";
                _title.Visible = _title.Text.Length > 0;
            }
        }

        /// <summary>The Title's tooltip.</summary>
        public string TitleTip
        {
            set => _tips.SetToolTip(_title, value ?? "");
        }

        /// <summary>
        /// Adds a button at the start of its row of tools, before Smooth (Live Data's Choose Values), as wide as its text.
        /// </summary>
        /// <param name="secondary">Whether it's drawn as a <see cref="SecondaryButton"/>, of less weight than the rest.</param>
        public MyButton AddLeadingButton(string text, string toolTip, EventHandler click, bool secondary = false)
        {
            var button = ToolButton(text, toolTip, click, secondary);
            button.Margin = new Padding(0, 3, 14, 0);
            _tools.Controls.Add(button);
            _tools.Controls.SetChildIndex(button, 0);
            return button;
        }

        // the buttons at the end of its row of tools, pushed to its right edge (PlaceTrailing)
        private readonly List<Control> _trailing = new List<Control>();
        private bool _placingTrailing;

        /// <summary>
        /// Adds a button at the end of its row of tools, against its right edge (Live Data's Multi Plot), as wide as
        /// its text. Where the row is too narrow for it, it goes on the next line as the other tools do.
        /// </summary>
        public MyButton AddTrailingButton(string text, string toolTip, EventHandler click)
        {
            var button = ToolButton(text, toolTip, click, false);
            button.Margin = new Padding(0, 3, 0, 0);
            AddTrailing(button);
            return button;
        }

        // a control at the end of the row, pushed to its right edge with the others there
        private void AddTrailing(Control control)
        {
            _tools.Controls.Add(control);
            if (_trailing.Count == 0)
            {
                _tools.Layout += (s, e) => PlaceTrailing();
                _tools.SizeChanged += (s, e) => PlaceTrailing();
            }

            _trailing.Add(control);
            PlaceTrailing();
        }

        private MyButton ToolButton(string text, string toolTip, EventHandler click, bool secondary)
        {
            var button = secondary ? new SecondaryButton() : new MyButton();
            button.Text = text;
            button.Width = TextRenderer.MeasureText(text, Font).Width + 24;
            button.Height = 24;
            button.Click += click;
            if (!string.IsNullOrEmpty(toolTip))
                _tips.SetToolTip(button, Translations.Of(toolTip));
            return button;
        }

        // A FlowLayoutPanel has no right alignment: the first trailing button's left margin takes what the row has to
        // spare on its first line, putting the trailing buttons at its right edge. Without room on the first line they
        // wrap with no margin, as the row's other tools do.
        private void PlaceTrailing()
        {
            if (_trailing.Count == 0 || _placingTrailing)
                return;

            _placingTrailing = true;
            try
            {
                var first = _trailing[0];
                int used = _tools.Padding.Left;
                foreach (Control tool in _tools.Controls)
                {
                    if (tool == first)
                        break;
                    // the Title is hidden while it has no text, the tools while ShowTools is off (Visible is false
                    // whenever the graph isn't shown)
                    if ((tool == _title && _title.Text.Length == 0) || (!_showTools && _toolControls.Contains(tool)))
                        continue;
                    used += tool.Margin.Horizontal + tool.Width;
                }

                // the trailing buttons' widths and margins but the first's left one, which is what's being set
                int trailing = _trailing.Sum(a => a.Width + a.Margin.Right) + _trailing.Skip(1).Sum(a => a.Margin.Left);
                // a pixel short of the edge, so rounding can't push it onto the next line
                int spare = _tools.ClientSize.Width - _tools.Padding.Right - used - trailing - 1;
                int left = Math.Max(0, spare);
                if (first.Margin.Left != left)
                    first.Margin = new Padding(left, first.Margin.Top, first.Margin.Right, first.Margin.Bottom);
            }
            finally
            {
                _placingTrailing = false;
            }
        }

        /// <summary>How many points it keeps; setting it remembers it (<see cref="SavedPoints"/>).</summary>
        public int Points
        {
            get => _capacity;
            set => SetPoints(Math.Max(MinPoints, Math.Min(MaxPoints, value)));
        }

        /// <summary>
        /// Whether the statistics are listed under the graph (on unless set off: Live Data, whose legend has the lines'
        /// minimum, maximum and mean).
        /// </summary>
        public bool ShowStatistics { get; set; } = true;

        /// <summary>
        /// Whether its tools (Smooth, Best fit, Derivative, Points, Pop out) are in its row, over the graph: off, the row
        /// has only its Title and the remove x, and the tools are set from outside (the Multi Plot's, for all its
        /// graphs).
        /// </summary>
        public bool ShowTools
        {
            get => _showTools;
            set
            {
                if (value == _showTools)
                    return;
                _showTools = value;
                foreach (var tool in _toolControls)
                    tool.Visible = value;
                PlaceTrailing();
            }
        }

        /// <summary>The Smooth choice, an index into <see cref="SmoothNames"/>.</summary>
        public int Smooth
        {
            get => Math.Max(0, _smooth.SelectedIndex);
            set => _smooth.SelectedIndex = Math.Max(0, Math.Min(SmoothNames.Length - 1, value));
        }

        /// <summary>Whether the line of best fit is drawn through each line.</summary>
        public bool BestFit
        {
            get => _bestFit.Checked;
            set => _bestFit.Checked = value;
        }

        /// <summary>The Smooth choice graphs start with: the last one set.</summary>
        public static int SavedSmooth =>
            Math.Max(0, Math.Min(SmoothNames.Length - 1, Settings.Instance.GetInt32(SmoothSetting, 0)));

        /// <summary>Whether graphs start with the line of best fit: as last set.</summary>
        public static bool SavedBestFit => Settings.Instance.GetBoolean(BestFitSetting);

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
            _name = key.Field.Name;
            _fileName = key.Name;
            _units = MAVLinkFields.Units(key.Field);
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

        /// <summary>
        /// Follows the readings it is given (<see cref="Add"/>), of something other than a MAVLink field, such as a DroneCAN
        /// message's, starting from those in <paramref name="seed"/>.
        /// </summary>
        /// <param name="name">What its lines are called.</param>
        /// <param name="fileName">What its data is saved as.</param>
        public void Follow(string name, string fileName, string units, IEnumerable<Sample> seed)
        {
            Stop();

            _name = name;
            _fileName = fileName;
            _units = units ?? "";
            foreach (var sample in seed)
                _samples.Enqueue(sample);
            while (_samples.Count > _capacity)
                _samples.Dequeue();
            Redraw();

            _given = true;
            _timer.Start();
        }

        /// <summary>A reading of what it follows, from any thread; none while it follows something else.</summary>
        public void Add(Sample sample)
        {
            if (!_given)
                return;

            lock (_lock)
            {
                _pending.Add(sample);
                if (_pending.Count > _capacity * 2)
                    _pending.RemoveRange(0, _pending.Count - _capacity);
            }
        }

        /// <summary>
        /// Follows a Status value (<see cref="StatusValues"/>) of the vehicle selected, read 20 times a second, starting
        /// with no readings.
        /// </summary>
        public void FollowStatus(string name)
        {
            FollowStatus(new[] {name}, null);
        }

        /// <summary>
        /// Follows Status values (<see cref="StatusValues"/>) of the vehicle selected, a line each, read 20 times a
        /// second, starting with no readings (none, for no values). <paramref name="labels"/> names the lines, in the
        /// same order (the values' names when null). The value axis shows their units when they share them.
        /// </summary>
        public void FollowStatus(IList<string> names, IList<string> labels)
        {
            Stop();

            var statuses = names.ToArray();
            var lines = labels != null && labels.Count == statuses.Length ? labels.ToArray() : statuses;
            if (statuses.Length == 0)
            {
                _name = _fileName = _units = "";
                Redraw();
                return;
            }

            _name = statuses.Length == 1 ? lines[0] : "Status";
            _lineNames = statuses.Length > 1 ? lines : null;
            _fileName = statuses.Length == 1 ? "Status." + statuses[0] : "Status";
            var cs = MainV2.comPort?.MAV?.cs;
            var units = statuses.Select(a => StatusValues.Units(cs, a)).Distinct().ToList();
            _units = units.Count == 1 ? units[0] : "";
            _statuses = statuses;
            Redraw();

            _sampler.Start();
            _timer.Start();
        }

        // the Status values' readings now, to draw with the rest; a value that can't be read is a gap in its line
        private void SampleStatus()
        {
            var names = _statuses;
            if (names == null)
                return;

            var cs = MainV2.comPort?.MAV?.cs;
            var values = new double[names.Length];
            bool any = false;
            for (int i = 0; i < names.Length; i++)
            {
                var value = StatusValues.Read(cs, names[i]);
                values[i] = value ?? double.NaN;
                any |= value.HasValue;
            }

            if (!any)
                return;

            lock (_lock)
            {
                _pending.Add(new Sample {Time = DateTime.Now, Values = values});
                if (_pending.Count > _capacity * 2)
                    _pending.RemoveRange(0, _pending.Count - _capacity);
            }
        }

        // a line's name: the Status value's, or the field's with the element's index when it has several
        private string LineName(int line, int lines)
        {
            if (_lineNames != null && line < _lineNames.Length)
                return _lineNames[line];
            if (_name.Length == 0)
                return "";
            return lines > 1 ? _name + "[" + line + "]" : _name;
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
            _given = false;
            _statuses = null;
            _lineNames = null;
            _yHeld = false;
            _statsWidth = 0;
            _sampler.Stop();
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
            if (_pointsBox.Value != points)
                _pointsBox.Value = points;

            while (_samples.Count > _capacity)
                _samples.Dequeue();
            Redraw();
        }

        // the curves, the statistics and the axes from the readings, with the tools as they are set
        private void Redraw()
        {
            // on every redraw, so a new theme shows
            GraphLook.Style(_zg.GraphPane);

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
            MakeCurves(lines, window > 1, _bestFit.Checked);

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
                    rows.Add(StatsRow(lines <= 1 ? null : _lineNames != null ? LineName(j, lines) : "[" + j + "]", y, n,
                        slope));
            }

            if (lines > StatsRows)
                rows.Add("and " + (lines - StatsRows) + " more");
            var text = ShowStatistics ? string.Join(Environment.NewLine, rows) : "";
            if (_stats.Text != text)
                _stats.Text = text;
            SizeStats();

            var pane = _zg.GraphPane;
            var units = _units;
            if (derivative)
                units = units.Length > 0 ? units + "/s" : "per second";
            pane.YAxis.Title.Text = units;
            pane.YAxis.Title.IsVisible = units.Length > 0;

            FitAxes(n);
            _zg.AxisChange();
            if (HoldValueRange())
                _zg.AxisChange();
            KeepLeastStep();
            // after AxisChange, which sets the time axis's unit from its span
            PinTimeTicks(pane.XAxis.Scale);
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
        private void MakeCurves(int lines, bool smooth, bool fit)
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
                var color = lines > 1 ? GraphLook.Lines[j % GraphLook.Lines.Length] : MapButton.Accent;
                var name = LineName(j, lines);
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
            {
                var text = Number(slope.Value);
                row.Append("   Slope ").Append(text.StartsWith(CultureInfo.CurrentCulture.NumberFormat.NegativeSign) ? "" : "+")
                    .Append(text).Append("/s");
            }

            return row.ToString();
        }

        private static string Number(double value)
        {
            return SeriesAnalysis.Number(value, CultureInfo.CurrentCulture);
        }

        // the statistics as tall as their rows, wrapped to the width
        private void SizeStats()
        {
            var height = 0;
            if (_stats.Text.Length > 0)
            {
                var width = Math.Max(1, _stats.Width - _stats.Padding.Horizontal);
                height = TextRenderer.MeasureText(_stats.Text, _stats.Font, new Size(width, int.MaxValue),
                    StatsLabel.Flags).Height + _stats.Padding.Vertical;

                // At the same width it only grows: numbers changing length wrap the rows differently, and a height
                // that came and went with them would move the whole graph. A new width or a new start measures afresh.
                if (_stats.Width == _statsWidth)
                    height = Math.Max(height, _stats.Height);
            }

            _statsWidth = _stats.Width;
            if (_stats.Height != height)
                _stats.Height = height;
        }

        /// <summary>
        /// The value axis held steady (<see cref="SeriesAnalysis.HoldRange"/>) rather than refitted to every reading,
        /// whose ends, and the labels at them, would jump as readings cross its steps. Called after the automatic fit;
        /// true when it set the range, for the axis to be worked out again. Not while zoomed in.
        /// </summary>
        private bool HoldValueRange()
        {
            var pane = _zg.GraphPane;
            var scale = pane.YAxis.Scale;
            if (pane.ZoomStack.Count > 0 || !SeriesAnalysis.IsReal(scale.Min) || !SeriesAnalysis.IsReal(scale.Max) ||
                scale.Max <= scale.Min)
            {
                _yHeld = false;
                return false;
            }

            var held = _yHeld
                ? SeriesAnalysis.HoldRange(_yMin, _yMax, scale.Min, scale.Max)
                : (Min: scale.Min, Max: scale.Max);
            _yHeld = true;
            _yMin = held.Min;
            _yMax = held.Max;
            if (held.Min == scale.Min && held.Max == scale.Max)
                return false;

            // set for this draw; the next one fits automatically again first (FitAxes)
            scale.Min = held.Min;
            scale.Max = held.Max;
            return true;
        }

        /// <summary>
        /// The value axis's step no finer than <see cref="SeriesAnalysis.LeastStep"/>, so its labels have three decimals at
        /// most: ZedGraph takes the step from the range and the labels' decimals from the step, and readings that differ by
        /// a rounding error only (a battery's 12.6 V) would have labels of sixteen. Its ends go out to the steps, but for a
        /// zoom's. Called once the axis is worked out, which it works out again where it changes it; the step is automatic
        /// again after, for the next time (a zoom's, or the next draw's).
        /// </summary>
        private void KeepLeastStep()
        {
            var pane = _zg.GraphPane;
            var scale = pane.YAxis.Scale;
            if (!(scale.MajorStep < SeriesAnalysis.LeastStep * 0.999) || !SeriesAnalysis.IsReal(scale.Min) ||
                !SeriesAnalysis.IsReal(scale.Max))
                return;

            if (pane.ZoomStack.Count == 0)
            {
                var range = SeriesAnalysis.OnLeastSteps(scale.Min, scale.Max);
                scale.Min = range.Min;
                scale.Max = range.Max;
            }

            scale.MajorStep = SeriesAnalysis.LeastStep;
            _zg.AxisChange();
            scale.MajorStepAuto = true;
        }

        // The values' axis fitted to them, and the time axis from the first reading to the last, with no space before
        // or after them (an automatic axis adds a tenth either side and rounds out to its steps). Both left alone while
        // the user has zoomed in.
        private void FitAxes(int n)
        {
            var pane = _zg.GraphPane;
            var scale = pane.XAxis.Scale;
            if (pane.ZoomStack.Count > 0)
            {
                FreeTimeTicks(scale);
                return;
            }

            pane.YAxis.Scale.MinAuto = pane.YAxis.Scale.MaxAuto = true;

            if (n < 2 || _x[n - 1] <= _x[0])
            {
                scale.MinAuto = scale.MaxAuto = true;
                FreeTimeTicks(scale);
                return;
            }

            scale.Min = _x[0];
            scale.Max = _x[n - 1];
            ChooseTimeStep(scale);
        }

        // the time axis's steps in seconds, each dividing a day, and the minor step under each
        private static readonly double[] TimeSteps = {1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 900, 1800, 3600, 7200};
        private static readonly double[] TimeMinorSteps = {1, 1, 1, 2, 5, 5, 10, 30, 60, 120, 300, 300, 600, 1200};

        // the time axis's step in seconds as last chosen, 0 for ZedGraph's own
        private double _timeStep;

        /// <summary>
        /// The time axis's step for its span (Min to Max), from <see cref="TimeSteps"/> for about 5 ticks across, kept while
        /// it gives 3 to 8 so a span that wavers doesn't change it. Its ticks are set after AxisChange (PinTimeTicks).
        /// </summary>
        private void ChooseTimeStep(Scale scale)
        {
            double span = (scale.Max - scale.Min) * XDate.SecondsPerDay;
            if (_timeStep <= 0 || span / _timeStep < 3 || span / _timeStep > 8)
            {
                int pick = TimeSteps.Length - 1;
                for (int i = 0; i < TimeSteps.Length; i++)
                {
                    if (TimeSteps[i] >= span / 5)
                    {
                        pick = i;
                        break;
                    }
                }

                _timeStep = TimeSteps[pick];
            }

            scale.MajorStepAuto = false;
            scale.MinorStepAuto = false;
        }

        /// <summary>
        /// The time axis ticked at whole steps of the clock (every 5 s at :00, :05, :10 ...), so the grid and its times move
        /// with the readings. ZedGraph's own ticks start at the first whole second after the axis's start, which keeps the
        /// grid at the same place on the graph and jumps it a second at a time. Set after AxisChange: picking the scale
        /// sets the major unit from the span (minutes past 3 minutes) whatever the step.
        /// </summary>
        private void PinTimeTicks(Scale scale)
        {
            if (_timeStep <= 0)
                return;

            int index = Array.IndexOf(TimeSteps, _timeStep);
            scale.MajorUnit = DateUnit.Second;
            scale.MinorUnit = DateUnit.Second;
            scale.MajorStep = _timeStep;
            scale.MinorStep = TimeMinorSteps[Math.Max(0, index)];

            // the first whole step at or after the start; dates count from a midnight, and each step divides a day
            double start = scale.Min * XDate.SecondsPerDay;
            scale.BaseTic = Math.Ceiling(start / _timeStep - 1e-9) * _timeStep / XDate.SecondsPerDay;
        }

        // the time axis's ticks left to ZedGraph (zoomed in, or too few readings to span)
        private void FreeTimeTicks(Scale scale)
        {
            _timeStep = 0;
            scale.MajorStepAuto = true;
            scale.MinorStepAuto = true;
            scale.BaseTic = PointPairBase.Missing;
        }

        private void AddMenuItems(ZedGraphControl sender, ContextMenuStrip menu, Point mouse,
            ZedGraphControl.ContextMenuObjectState state)
        {
            // ZedGraph's Undo All Zoom/Pan as Reset, back to following the readings; its Un-Zoom (a step back) and Set
            // Scale to Default left out
            menu.Items.RemoveByKey("unzoom");
            menu.Items.RemoveByKey("set_default");
            var reset = menu.Items["undo_all"];
            if (reset != null)
                reset.Text = "Reset";

            menu.Items.Add(new ToolStripMenuItem("Save Data As CSV...", null, (s, e) => SaveCsv())
                {Enabled = _name.Length > 0 && _samples.Count > 0});
        }

        // the readings the graph holds, as received (not smoothed or derived), to a CSV file the user picks
        private void SaveCsv()
        {
            var samples = Samples();
            if (_name.Length == 0 || samples.Count == 0)
                return;

            // the columns named before the dialog, as the lines are now
            var lines = samples.Max(a => a.Values.Length);
            var columns = Enumerable.Range(0, lines).Select(j => LineName(j, lines)).ToArray();

            var invalid = Path.GetInvalidFileNameChars();
            var name = new string(_fileName.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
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
                    File.WriteAllText(dialog.FileName, Csv(columns, samples));
                }
                catch (Exception ex)
                {
                    CustomMessageBox.Show("Couldn't save the data: " + ex.Message, Strings.ERROR);
                }
            }
        }

        // the time, then a column per line
        private static string Csv(string[] columns, List<Sample> samples)
        {
            var lines = columns.Length;
            var text = new StringBuilder("time");
            foreach (var column in columns)
                text.Append(',').Append(column);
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
                _sampler.Dispose();
                _tips.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
