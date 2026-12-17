using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using MissionPlanner.Controls.Logs;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls
{
    /// <summary>What a servo output can be tested at.</summary>
    public enum ServoTest
    {
        Min,
        Trim,
        Max,
        Sweep
    }

    /// <summary>What can be changed of a servo output, in the order of the table's columns.</summary>
    public enum ServoPart
    {
        None,
        Reversed,
        Function,
        Min,
        Slider,
        Trim,
        Max,
        Even,
        Offset,
        TestMin,
        TestTrim,
        TestMax,
        TestSweep
    }

    /// <summary>A servo output: how it is set up, and its pulse now. Pulses are in microseconds.</summary>
    public sealed class ServoRow
    {
        public const int Least = 500, Most = 2500;

        public int Servo;

        // which of its parameters the vehicle has
        public bool HasReversed, HasFunction, HasMin, HasTrim, HasMax;

        public bool Reversed;
        public int Function;
        public int Min = 1100, Trim = 1500, Max = 1900;

        /// <summary>How far min and max are from trim, while they are kept as far from it as each other, or null.</summary>
        public int? Offset;

        public int Position;

        // whether it can be tested, the test running on it, and whether its function is held meanwhile
        public bool CanTest, FunctionHeld;
        public ServoTest? Testing;

        /// <summary>The farthest from trim that both min and max can be.</summary>
        public int MostOffset => Math.Max(0, Math.Min(Trim - Least, Most - Trim));

        /// <summary>Keeps min and max even if they are as far from trim as each other.</summary>
        public void FindOffset()
        {
            int offset = Trim - Min;
            Offset = offset >= 0 && offset <= MostOffset && Max - Trim == offset ? offset : (int?) null;
        }

        /// <summary>Puts min and max this far from trim, or as far as both can be.</summary>
        public void Spread(int offset)
        {
            Offset = Math.Max(0, Math.Min(MostOffset, offset));
            Min = Trim - Offset.Value;
            Max = Trim + Offset.Value;
        }

        /// <summary>Centers the range it has on trim.</summary>
        public void Center()
        {
            Spread(Math.Abs(Max - Min) / 2);
        }
    }

    /// <summary>
    /// The servo outputs of the Servo Output page, a row each, in the look of the PLAN screen's table
    /// (<see cref="WaypointTable"/>). It is drawn as one control: a box, slider or button for each of their settings was some
    /// 400 windows, which took the page a second to show. A text box is made for the number being typed in, and a list as the
    /// functions are opened. What the user changes is put in the row, then told with <see cref="Edited"/>. Tab goes through
    /// the settings, the arrow keys change a number, and Space or Enter presses.
    /// </summary>
    public sealed class ServoTable : Control
    {
        private const int Step = 10;
        // the PLAN table's, but for rows high enough for a slider
        private const int HeaderHeight = 32, RowHeight = 34, CellPad = 8;
        private const int IndexWidth = 48, ReversedWidth = 72, NumberWidth = 78, EvenWidth = 34, TestWidth = 54;
        private const int StepperWidth = 16;
        // the least of those that share what is left over
        private const int PositionLeast = 110, FunctionLeast = 140, SliderLeast = 140;

        private static readonly Font TextFont = new Font("Segoe UI", 9F);
        private static readonly Font StrongFont = new Font("Segoe UI Semibold", 9.75F);
        private static readonly Font HeaderFont = new Font("Segoe UI Semibold", 9F);
        private static readonly ServoPart[] Parts =
            Enum.GetValues(typeof(ServoPart)).Cast<ServoPart>().Where(a => a != ServoPart.None).ToArray();

        // a held arrow goes on stepping
        private readonly Timer _repeat = new Timer();
        private readonly HoverTip _tip;
        private IList<ServoRow> _rows = new List<ServoRow>();
        private IList<KeyValuePair<int, string>> _functions = new List<KeyValuePair<int, string>>();
        private Dictionary<int, string> _names = new Dictionary<int, string>();

        // where each column is
        private int _position, _positionWide, _reversed, _function, _functionWide, _min, _slider, _sliderWide, _trim, _max, _even,
            _offset, _test;

        private (ServoRow Row, ServoPart Part) _hover, _at, _pressed;
        private bool _hoverUp, _hoverDown;
        private int _stepping;
        private ServoRow _sliding;
        private TextBox _edit;
        private (ServoRow Row, ServoPart Part) _editing;

        /// <summary>The user changed this of a row, which has it already (the slider's is Trim, and Even's its offset).</summary>
        public event Action<ServoRow, ServoPart> Edited;

        /// <summary>A test button was pressed.</summary>
        public event Action<ServoRow, ServoTest> TestPressed;

        public ServoTable()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            TabStop = true;
            _tip = new HoverTip(this);
            _repeat.Tick += (s, e) =>
            {
                _repeat.Interval = 50;
                StepBy(_pressed.Row, _pressed.Part, _stepping);
            };
        }

        /// <summary>The narrowest it can be.</summary>
        public static int LeastWidth => FixedWidth + PositionLeast + FunctionLeast + SliderLeast;

        private static int FixedWidth => IndexWidth + ReversedWidth + NumberWidth * 4 + EvenWidth + TestWidth * 4 + CellPad * 3;

        public int FullHeight => HeaderHeight + _rows.Count * RowHeight;

        public IList<ServoRow> Rows
        {
            get { return _rows; }
            set
            {
                EndEdit(false);
                _rows = value;
                _hover = _at = _pressed = default((ServoRow, ServoPart));
                Invalidate();
            }
        }

        /// <summary>The functions an output can have, by their numbers, in the order listed.</summary>
        public IList<KeyValuePair<int, string>> Functions
        {
            get { return _functions; }
            set
            {
                _functions = value;
                _names = value.GroupBy(a => a.Key).ToDictionary(a => a.Key, a => a.First().Value);
                Invalidate();
            }
        }

        /// <summary>Draws a row's position again.</summary>
        public void InvalidatePosition(ServoRow row)
        {
            int index = _rows.IndexOf(row);
            if (index >= 0)
                Invalidate(new Rectangle(_position, TopOf(index), _positionWide, RowHeight));
        }

        #region Layout

        private int HeaderTop => Math.Max(0, -Top);

        protected override void OnLocationChanged(EventArgs e)
        {
            base.OnLocationChanged(e);
            Invalidate();
        }

        private static int TopOf(int row)
        {
            return HeaderHeight + row * RowHeight;
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);

            // what the rest leaves, over the whole width
            int room = Math.Max(0, Width - FixedWidth);
            _positionWide = Math.Max(PositionLeast, room * 22 / 100);
            _functionWide = Math.Max(FunctionLeast, room * 26 / 100);
            _sliderWide = Math.Max(SliderLeast, room - _positionWide - _functionWide);

            _position = IndexWidth;
            _reversed = _position + _positionWide;
            _function = _reversed + ReversedWidth;
            _min = _function + _functionWide;
            _slider = _min + NumberWidth;
            _trim = _slider + _sliderWide;
            _max = _trim + NumberWidth;
            _even = _max + NumberWidth + CellPad;
            _offset = _even + EvenWidth;
            _test = _offset + NumberWidth + CellPad;

            if (_edit != null && _edit.Visible)
                PlaceEdit();
        }

        private Rectangle BoundsOf(int row, ServoPart part)
        {
            int y = TopOf(row);
            switch (part)
            {
                case ServoPart.Reversed:
                    return new Rectangle(_reversed, y, ReversedWidth, RowHeight);
                case ServoPart.Function:
                    return new Rectangle(_function, y, _functionWide, RowHeight);
                case ServoPart.Min:
                    return new Rectangle(_min, y, NumberWidth, RowHeight);
                case ServoPart.Slider:
                    return new Rectangle(_slider, y, _sliderWide, RowHeight);
                case ServoPart.Trim:
                    return new Rectangle(_trim, y, NumberWidth, RowHeight);
                case ServoPart.Max:
                    return new Rectangle(_max, y, NumberWidth, RowHeight);
                case ServoPart.Even:
                    return new Rectangle(_even, y, EvenWidth, RowHeight);
                case ServoPart.Offset:
                    return new Rectangle(_offset, y, NumberWidth, RowHeight);
                default:
                    return new Rectangle(_test + (part - ServoPart.TestMin) * TestWidth, y, TestWidth, RowHeight);
            }
        }

        private (ServoRow Row, ServoPart Part) PartAt(Point point)
        {
            int index = (point.Y - HeaderHeight) / RowHeight;
            // the headings stay at the top as the rows scroll under them
            if (point.Y < HeaderTop + HeaderHeight || index >= _rows.Count)
                return (null, ServoPart.None);

            return (_rows[index], Parts.FirstOrDefault(a => BoundsOf(index, a).Contains(point)));
        }

        private static bool IsNumber(ServoPart part)
        {
            return part == ServoPart.Min || part == ServoPart.Trim || part == ServoPart.Max || part == ServoPart.Offset;
        }

        private static bool IsTest(ServoPart part)
        {
            return part >= ServoPart.TestMin;
        }

        private static bool CanUse(ServoRow row, ServoPart part)
        {
            switch (part)
            {
                case ServoPart.None:
                    return false;
                case ServoPart.Reversed:
                    return row.HasReversed;
                case ServoPart.Function:
                    return row.HasFunction && !row.FunctionHeld;
                case ServoPart.Min:
                    return row.HasMin && row.Offset == null;
                case ServoPart.Max:
                    return row.HasMax && row.Offset == null;
                case ServoPart.Slider:
                case ServoPart.Trim:
                    return row.HasTrim;
                case ServoPart.Even:
                    // with trim at an end there is no room on one side of it
                    return row.HasMin && row.HasTrim && row.HasMax && (row.Offset != null || row.MostOffset > 0);
                case ServoPart.Offset:
                    return row.Offset != null;
                default:
                    return row.CanTest;
            }
        }

        #endregion

        #region Changing

        private static int ValueOf(ServoRow row, ServoPart part)
        {
            return part == ServoPart.Min ? row.Min
                : part == ServoPart.Max ? row.Max
                : part == ServoPart.Offset ? row.Offset ?? 0
                : row.Trim;
        }

        private void SetValue(ServoRow row, ServoPart part, int value)
        {
            if (!CanUse(row, part))
                return;

            int now = ValueOf(row, part);
            // one the vehicle has outside what is offered is kept until it is changed
            value = part == ServoPart.Offset
                ? Math.Max(0, Math.Min(row.MostOffset, value))
                : Math.Max(Math.Min(ServoRow.Least, now), Math.Min(Math.Max(ServoRow.Most, now), value));
            if (value == now)
                return;

            switch (part)
            {
                case ServoPart.Min:
                    row.Min = value;
                    break;
                case ServoPart.Max:
                    row.Max = value;
                    break;
                case ServoPart.Offset:
                    row.Spread(value);
                    break;
                default:
                    // moved on its own, so no longer in the middle
                    row.Trim = value;
                    row.Offset = null;
                    part = ServoPart.Trim;
                    break;
            }

            Edited?.Invoke(row, part);
            Invalidate();
        }

        private void StepBy(ServoRow row, ServoPart part, int by)
        {
            if (row == null)
                return;

            SetValue(row, part, ValueOf(row, part) + by);
            if (_editing.Row == row && _editing.Part == part)
                ShowEdited();
        }

        private void SlideTo(ServoRow row, int x)
        {
            var track = TrackOf(BoundsOf(_rows.IndexOf(row), ServoPart.Slider));
            double at = (x - track.Left) / (double) Math.Max(1, track.Width);
            int value = ServoRow.Least + (int) Math.Round(at * (ServoRow.Most - ServoRow.Least) / Step) * Step;
            SetValue(row, ServoPart.Trim, Math.Max(ServoRow.Least, Math.Min(ServoRow.Most, value)));
        }

        private void Press(ServoRow row, ServoPart part)
        {
            if (!CanUse(row, part))
                return;

            switch (part)
            {
                case ServoPart.Reversed:
                    row.Reversed = !row.Reversed;
                    Edited?.Invoke(row, part);
                    break;
                case ServoPart.Even:
                    if (row.Offset == null)
                        row.Center();
                    else
                        row.Offset = null;
                    Edited?.Invoke(row, part);
                    break;
                case ServoPart.Function:
                    OpenFunctions(row);
                    break;
                default:
                    if (IsNumber(part))
                        BeginEdit(row, part);
                    else if (IsTest(part))
                        TestPressed?.Invoke(row, (ServoTest) (part - ServoPart.TestMin));
                    break;
            }

            Invalidate();
        }

        private void OpenFunctions(ServoRow row)
        {
            var at = BoundsOf(_rows.IndexOf(row), ServoPart.Function);
            // where it shows, as it can be scrolled
            var room = Parent == null ? ClientRectangle : RectangleToClient(Parent.RectangleToScreen(Parent.ClientRectangle));
            DropList.Show(this, at, room, _functions, _functions.Where(a => a.Key == row.Function).Cast<object>().FirstOrDefault(),
                a => ((KeyValuePair<int, string>) a).Value, a =>
                {
                    int function = ((KeyValuePair<int, string>) a).Key;
                    if (function == row.Function || !CanUse(row, ServoPart.Function))
                        return;
                    row.Function = function;
                    Edited?.Invoke(row, ServoPart.Function);
                    Invalidate();
                });
        }

        // the number typed in a text box over it
        private void BeginEdit(ServoRow row, ServoPart part)
        {
            EndEdit(true);
            if (_edit == null)
            {
                _edit = new TextBox
                {
                    BorderStyle = BorderStyle.None, Font = TextFont, MaxLength = 5, TabStop = false, Visible = false,
                    TextAlign = HorizontalAlignment.Right
                };
                _edit.KeyDown += Edit_KeyDown;
                _edit.LostFocus += (s, e) => EndEdit(true);
                Controls.Add(_edit);
            }

            _editing = (row, part);
            _edit.BackColor = EditorColor;
            _edit.ForeColor = ThemeManager.TextColor;
            PlaceEdit();
            ShowEdited();
            _edit.Visible = true;
            _edit.Focus();
            Invalidate();
        }

        // a little lighter than the row, as the PLAN table's
        private static Color EditorColor => LogStyle.Blend(ThemeManager.BGColor, ThemeManager.TextColor, 0.1);

        private void PlaceEdit()
        {
            var box = BoundsOf(_rows.IndexOf(_editing.Row), _editing.Part);
            _edit.Bounds = new Rectangle(box.X + CellPad, box.Y + (box.Height - 1 - _edit.PreferredHeight) / 2,
                box.Width - CellPad * 2 - StepperWidth, _edit.PreferredHeight);
        }

        private void ShowEdited()
        {
            _edit.Text = ValueOf(_editing.Row, _editing.Part).ToString(CultureInfo.InvariantCulture);
            _edit.SelectAll();
        }

        private void EndEdit(bool keep)
        {
            var (row, part) = _editing;
            if (row == null)
                return;

            _editing = default((ServoRow, ServoPart));
            if (keep && int.TryParse(_edit.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
                SetValue(row, part, value);

            bool focused = _edit.Focused;
            _edit.Visible = false;
            if (focused)
                Focus();
            Invalidate();
        }

        private void Edit_KeyDown(object sender, KeyEventArgs e)
        {
            switch (e.KeyCode)
            {
                case Keys.Enter:
                    EndEdit(true);
                    break;
                case Keys.Escape:
                    EndEdit(false);
                    break;
                case Keys.Up:
                case Keys.Down:
                    // from what is typed
                    if (int.TryParse(_edit.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var typed))
                        SetValue(_editing.Row, _editing.Part, typed);
                    StepBy(_editing.Row, _editing.Part, e.KeyCode == Keys.Up ? Step : -Step);
                    break;
                default:
                    return;
            }

            e.Handled = e.SuppressKeyPress = true;
        }

        #endregion

        #region Mouse and keys

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_sliding != null)
            {
                SlideTo(_sliding, e.X);
                return;
            }

            var hover = PartAt(e.Location);
            bool up = false, down = false;
            if (hover.Row != null && IsNumber(hover.Part))
            {
                var box = BoundsOf(_rows.IndexOf(hover.Row), hover.Part);
                if (e.X >= box.Right - CellPad - StepperWidth)
                {
                    up = e.Y < box.Y + box.Height / 2;
                    down = !up;
                }
            }

            _tip.Set(TipOf(hover.Row, hover.Part), hover.Row == null ? Rectangle.Empty : BoundsOf(_rows.IndexOf(hover.Row), hover.Part));

            if (hover.Equals(_hover) && up == _hoverUp && down == _hoverDown)
                return;

            _hover = hover;
            _hoverUp = up;
            _hoverDown = down;
            bool usable = hover.Row != null && CanUse(hover.Row, hover.Part);
            Cursor = !usable ? Cursors.Default : IsNumber(hover.Part) && !up && !down ? Cursors.IBeam : Cursors.Hand;
            Invalidate();
        }

        private static string TipOf(ServoRow row, ServoPart part)
        {
            return row == null ? null
                : part == ServoPart.Even ? "Keep Min and Max the same distance from Trim"
                : IsTest(part) && !row.CanTest && row.HasFunction ? "Motors are tested on Motor Setup"
                : null;
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _tip.Hide();
            _hover = default((ServoRow, ServoPart));
            _hoverUp = _hoverDown = false;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            // a number being typed is taken as it is left
            Focus();
            EndEdit(true);
            if (e.Button != MouseButtons.Left)
                return;

            _tip.Hide();
            var (row, part) = PartAt(e.Location);
            if (row == null)
                return;

            // any of it makes a row the current one
            _at = (row, part);
            Invalidate();
            if (!CanUse(row, part))
                return;

            _pressed = (row, part);
            if (part == ServoPart.Slider)
            {
                _sliding = row;
                SlideTo(row, e.X);
            }
            else if (IsNumber(part) && e.X >= BoundsOf(_rows.IndexOf(row), part).Right - CellPad - StepperWidth)
            {
                var box = BoundsOf(_rows.IndexOf(row), part);
                _stepping = e.Y < box.Y + box.Height / 2 ? Step : -Step;
                StepBy(row, part, _stepping);
                _repeat.Interval = 400;
                _repeat.Start();
            }
            else if (!IsTest(part))
            {
                Press(row, part);
            }

            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            var (row, part) = _pressed;
            _pressed = default((ServoRow, ServoPart));
            _sliding = null;
            _stepping = 0;
            _repeat.Stop();
            // a button, if it is let go of on it
            if (row != null && IsTest(part) && PartAt(e.Location).Equals((row, part)))
                Press(row, part);
            Invalidate();
        }

        protected override bool IsInputKey(Keys keyData)
        {
            var key = keyData & Keys.KeyCode;
            return key == Keys.Up || key == Keys.Down || key == Keys.Left || key == Keys.Right || base.IsInputKey(keyData);
        }

        // Tab through the settings that can be changed, and on to the next control after the last
        protected override bool ProcessDialogKey(Keys keyData)
        {
            if ((keyData & Keys.KeyCode) != Keys.Tab || (keyData & (Keys.Control | Keys.Alt)) != 0)
                return base.ProcessDialogKey(keyData);

            bool typing = _editing.Row != null;
            if (typing)
                _at = _editing;
            EndEdit(true);

            var all = _rows.SelectMany(a => Parts.Where(b => CanUse(a, b)).Select(b => (Row: a, Part: b))).ToList();
            int index = all.IndexOf(_at) + ((keyData & Keys.Shift) != 0 ? -1 : 1);
            if (index < 0 || index >= all.Count)
            {
                _at = default((ServoRow, ServoPart));
                Invalidate();
                return base.ProcessDialogKey(keyData);
            }

            _at = all[index];
            if (typing && IsNumber(_at.Part))
                BeginEdit(_at.Row, _at.Part);
            ScrollTo(_at.Row);
            Invalidate();
            return true;
        }

        private void ScrollTo(ServoRow row)
        {
            if (!(Parent is ScrollableControl host))
                return;

            int top = Top + TopOf(_rows.IndexOf(row)), over = top - HeaderHeight, under = top + RowHeight - host.ClientSize.Height;
            if (over < 0 || under > 0)
                host.AutoScrollPosition = new Point(-host.AutoScrollPosition.X, -host.AutoScrollPosition.Y + (over < 0 ? over : under));
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            var (row, part) = _at;
            if (row == null || !CanUse(row, part))
                return;

            bool number = IsNumber(part) || part == ServoPart.Slider;
            switch (e.KeyCode)
            {
                case Keys.Up when number:
                case Keys.Right when part == ServoPart.Slider:
                    StepBy(row, part, Step);
                    break;
                case Keys.Down when number:
                case Keys.Left when part == ServoPart.Slider:
                    StepBy(row, part, -Step);
                    break;
                case Keys.Space:
                case Keys.Enter:
                case Keys.Down when part == ServoPart.Function:
                    Press(row, part);
                    break;
                default:
                    return;
            }

            e.Handled = true;
            Invalidate();
        }

        // a digit starts typing the number the keys are on
        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            base.OnKeyPress(e);
            if (!char.IsDigit(e.KeyChar) || _at.Row == null || !IsNumber(_at.Part) || !CanUse(_at.Row, _at.Part))
                return;

            BeginEdit(_at.Row, _at.Part);
            _edit.Text = e.KeyChar.ToString();
            _edit.SelectionStart = 1;
            e.Handled = true;
        }

        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            _repeat.Stop();
            Invalidate();
        }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            Invalidate();
        }

        #endregion

        #region Drawing

        // the theme's colors are read as it draws, so a new one shows
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(ThemeManager.BGColor);
            for (int i = 0; i < _rows.Count; i++)
            {
                if (TopOf(i) < e.ClipRectangle.Bottom && TopOf(i + 1) > e.ClipRectangle.Top)
                    DrawRow(g, i, e.ClipRectangle);
            }

            if (e.ClipRectangle.Top < HeaderTop + HeaderHeight)
                DrawHeader(g);
        }

        private static void Text(Graphics g, string text, Font font, Color color, Rectangle cell, TextFormatFlags side)
        {
            TextRenderer.DrawText(g, text, font,
                new Rectangle(cell.X + CellPad, cell.Y, Math.Max(0, cell.Width - CellPad * 2), cell.Height), color,
                side | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis |
                TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        }

        private void DrawHeader(Graphics g)
        {
            var back = ThemeManager.ControlBGColor;
            var dim = LogStyle.Blend(back, ThemeManager.TextColor, 0.72);
            using (var brush = new SolidBrush(back))
                g.FillRectangle(brush, 0, HeaderTop, Width, HeaderHeight);

            void Name(string name, int x, int wide, TextFormatFlags side = TextFormatFlags.Left) =>
                Text(g, name, HeaderFont, dim, new Rectangle(x, HeaderTop, wide, HeaderHeight), side);

            Name("#", 0, IndexWidth, TextFormatFlags.HorizontalCenter);
            Name("Position", _position, _positionWide);
            Name("Reverse", _reversed, ReversedWidth, TextFormatFlags.HorizontalCenter);
            Name("Function", _function, _functionWide);
            Name("Min", _min, NumberWidth - StepperWidth, TextFormatFlags.Right);
            Name("Trim", _trim, NumberWidth - StepperWidth, TextFormatFlags.Right);
            Name("Max", _max, NumberWidth - StepperWidth, TextFormatFlags.Right);
            Name("Equidistant", _even, EvenWidth + NumberWidth);
            Name("Test", _test, TestWidth * 4);
        }

        private void DrawRow(Graphics g, int index, Rectangle clip)
        {
            var row = _rows[index];
            Color page = ThemeManager.BGColor, ink = ThemeManager.TextColor, accent = MapButton.Accent;
            var r = new Rectangle(0, TopOf(index), Width, RowHeight);
            bool chosen = _at.Row == row, hover = _hover.Row == row;

            var back = chosen ? LogStyle.Blend(page, accent, 0.16) : hover ? LogStyle.Blend(page, ink, 0.04) : page;
            using (var fill = new SolidBrush(back))
                g.FillRectangle(fill, r);
            using (var line = new Pen(LogStyle.Blend(page, ink, 0.1)))
                g.DrawLine(line, r.Left, r.Bottom - 1, r.Right, r.Bottom - 1);
            if (chosen)
            {
                using (var bar = new SolidBrush(accent))
                    g.FillRectangle(bar, r.X, r.Y, 3, r.Height - 1);
            }

            Text(g, row.Servo.ToString(), TextFont, chosen ? ink : LogStyle.Blend(page, ink, 0.66),
                new Rectangle(0, r.Y, IndexWidth, r.Height), TextFormatFlags.HorizontalCenter);
            DrawPosition(g, row, new Rectangle(_position, r.Y, _positionWide, r.Height), back, ink);
            // only the positions change by themselves
            if (clip.Left >= _position && clip.Right <= _position + _positionWide)
                return;

            foreach (var part in Parts)
            {
                var box = BoundsOf(index, part);
                bool usable = CanUse(row, part), lit = usable && _hover.Equals((row, part));
                switch (part)
                {
                    case ServoPart.Reversed:
                        DrawTick(g, box, row.Reversed, usable, back);
                        break;
                    case ServoPart.Even:
                        DrawTick(g, box, row.Offset != null, usable, back);
                        break;
                    case ServoPart.Function:
                        DrawFunction(g, row, box, usable, back, ink, hover || chosen);
                        break;
                    case ServoPart.Slider:
                        DrawSlider(g, row, box, usable, back, ink, lit || _sliding == row);
                        break;
                    case ServoPart.Offset:
                        if (usable)
                            DrawNumber(g, row, part, box, true, back, ink, lit);
                        break;
                    default:
                        if (IsNumber(part))
                            DrawNumber(g, row, part, box, usable, back, ink, lit);
                        else
                            DrawTest(g, row, (ServoTest) (part - ServoPart.TestMin), box, usable, back, ink, hover || chosen, lit);
                        break;
                }

                // where typing goes
                if (_editing.Equals((row, part)) || (usable && Focused && _at.Equals((row, part)) && !IsTest(part)))
                {
                    using (var ring = new Pen(LogStyle.Blend(back, accent, 0.8)))
                        g.DrawRectangle(ring, box.X, box.Y, box.Width - 1, box.Height - 2);
                }
            }
        }

        private static void DrawTick(Graphics g, Rectangle box, bool ticked, bool usable, Color back)
        {
            LogGrid.DrawBox(g, box, ticked, back);
            if (usable)
                return;
            // faded, as it can't be used
            using (var veil = new SolidBrush(Color.FromArgb(180, back)))
                g.FillRectangle(veil, box.X, box.Y, box.Width, box.Height - 1);
        }

        // a bar of how far it is, with the pulse over it
        private static void DrawPosition(Graphics g, ServoRow row, Rectangle box, Color back, Color ink)
        {
            var bar = new Rectangle(box.X + CellPad, box.Y + 7, box.Width - CellPad * 2, box.Height - 15);
            using (var track = new SolidBrush(LogStyle.Blend(back, ink, 0.08)))
                g.FillRectangle(track, bar);

            double part = (row.Position - ServoRow.Least) / (double) (ServoRow.Most - ServoRow.Least);
            int wide = (int) Math.Round(bar.Width * Math.Max(0, Math.Min(1, part)));
            if (wide > 0)
            {
                using (var fill = new SolidBrush(LogStyle.Blend(back, MapButton.Accent, 0.75)))
                    g.FillRectangle(fill, bar.X, bar.Y, wide, bar.Height);
            }

            Text(g, row.Position.ToString(), TextFont, row.Position > 0 ? ink : LogStyle.Blend(back, ink, 0.35), bar,
                TextFormatFlags.HorizontalCenter);
        }

        private void DrawFunction(Graphics g, ServoRow row, Rectangle box, bool usable, Color back, Color ink, bool lit)
        {
            const int arrow = 18;
            var name = !row.HasFunction ? "" : _names.TryGetValue(row.Function, out var known) ? known : row.Function.ToString();
            Text(g, name, StrongFont, !usable || row.Function == 0 ? LogStyle.Blend(back, ink, 0.4) : ink,
                new Rectangle(box.X, box.Y, box.Width - arrow, box.Height), TextFormatFlags.Left);
            if (usable)
                Arrow(g, LogStyle.Blend(back, ink, lit ? 0.85 : 0.4), box.Right - arrow / 2f - 2, box.Y + box.Height / 2f, 3.5f, false);
        }

        private static void Arrow(Graphics g, Color color, float x, float y, float size, bool up)
        {
            var smoothing = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float tip = up ? -size * 0.55f : size * 0.55f;
            using (var pen = new Pen(color, 1.6f) {StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round})
                g.DrawLines(pen, new[] {new PointF(x - size, y - tip), new PointF(x, y + tip), new PointF(x + size, y - tip)});
            g.SmoothingMode = smoothing;
        }

        // on the right, with arrows to step it beside it while the pointer is on it or it is typed in
        private void DrawNumber(Graphics g, ServoRow row, ServoPart part, Rectangle box, bool usable, Color back, Color ink, bool lit)
        {
            bool editing = _editing.Equals((row, part));
            if (editing)
            {
                using (var fill = new SolidBrush(EditorColor))
                    g.FillRectangle(fill, box.X, box.Y, box.Width, box.Height - 1);
            }
            else
            {
                Text(g, ValueOf(row, part).ToString(), TextFont, usable ? ink : LogStyle.Blend(back, ink, 0.35),
                    new Rectangle(box.X, box.Y, box.Width - StepperWidth, box.Height), TextFormatFlags.Right);
            }

            if (!usable || (!lit && !editing))
                return;

            float x = box.Right - CellPad - StepperWidth / 2f + 3, y = box.Y + (box.Height - 1) / 2f;
            var dim = LogStyle.Blend(back, ink, 0.6);
            Arrow(g, lit && _hoverUp ? MapButton.Accent : dim, x, y - 5, 3.2f, true);
            Arrow(g, lit && _hoverDown ? MapButton.Accent : dim, x, y + 5, 3.2f, false);
        }

        private static Rectangle TrackOf(Rectangle box)
        {
            return Rectangle.Inflate(box, -CellPad - 6, 0);
        }

        // where trim is, on the range from min to max
        private static void DrawSlider(Graphics g, ServoRow row, Rectangle box, bool usable, Color back, Color ink, bool lit)
        {
            var track = TrackOf(box);
            int y = box.Y + (box.Height - 1) / 2;
            int At(int value) => track.X + (int) Math.Round(track.Width * Math.Max(0, Math.Min(1,
                (value - ServoRow.Least) / (double) (ServoRow.Most - ServoRow.Least))));

            using (var line = new SolidBrush(LogStyle.Blend(back, ink, usable ? 0.22 : 0.1)))
            {
                g.FillRectangle(line, track.X, y, track.Width + 1, 2);
                for (int value = ServoRow.Least; value <= ServoRow.Most; value += 500)
                    g.FillRectangle(line, At(value), y - 3, 1, 8);
            }

            if (!usable)
                return;

            int from = At(Math.Min(row.Min, row.Max)), to = At(Math.Max(row.Min, row.Max));
            using (var range = new SolidBrush(LogStyle.Blend(back, MapButton.Accent, 0.6)))
                g.FillRectangle(range, from, y - 1, to - from + 1, 4);
            using (var thumb = new SolidBrush(lit ? MapButton.Accent : ink))
                g.FillRectangle(thumb, At(row.Trim) - 3, y - 8, 7, 18);
        }

        private void DrawTest(Graphics g, ServoRow row, ServoTest test, Rectangle cell, bool usable, Color back, Color ink, bool rowLit,
            bool lit)
        {
            var accent = MapButton.Accent;
            var box = new Rectangle(cell.X + 2, cell.Y + 5, cell.Width - 4, cell.Height - 11);
            bool running = row.Testing == test, pressed = _pressed.Equals((row, ServoPart.TestMin + (int) test));
            var chip = running || pressed ? accent : lit ? LogStyle.Blend(back, accent, 0.22) : LogStyle.Blend(back, ink, 0.09);
            if (usable)
            {
                using (var fill = new SolidBrush(chip))
                    g.FillRectangle(fill, box);
            }

            TextRenderer.DrawText(g, running ? "Stop" : test.ToString(), TextFont, box,
                running || pressed ? LogStyle.OnAccent
                : lit ? LogStyle.AccentOn(chip)
                : LogStyle.Blend(back, ink, !usable ? 0.25 : rowLit ? 0.95 : 0.75),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }

        #endregion

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _repeat.Dispose();
                _tip.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
