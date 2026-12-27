using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls
{
    /// <summary>How a cell is at the moment, for it to draw itself.</summary>
    public struct CellLook
    {
        /// <summary>The color it is on.</summary>
        public Color Back;

        /// <summary>In a card a field has its box; in a table only its value shows.</summary>
        public bool Boxed;

        public bool Hover, Focused, Pressed, Editing, RowLit;

        /// <summary>Where the pointer is on it, in the surface's space.</summary>
        public Point Mouse;
    }

    /// <summary>
    /// A setting, value or button on a <see cref="SettingsCard"/> or <see cref="SettingsTable"/>, which draws it and has it
    /// changed: no window of its own, so a page of hundreds opens at once. <see cref="Of"/> makes one of a control a page
    /// already has: the control leaves the page but goes on holding the value, with its events and the code that works on it;
    /// what that code does to its Enabled, Visible, Text or colors shows. The others are made of a function that gets the value
    /// and one that sets it, or of a parameter by its name (<see cref="Param"/>).
    /// </summary>
    public abstract class Cell
    {
        internal CellSurface Surface;

        /// <summary>The control it is of, or null.</summary>
        public Control Control { get; private set; }

        /// <summary>How wide it is, or 0 for as wide as its kind is.</summary>
        public int Width { get; set; }

        public string ToolTip { get; set; }

        /// <summary>Its tooltip where that changes, in place of <see cref="ToolTip"/>.</summary>
        public Func<string> ToolTipWhen { get; set; }

        internal string Tip => ToolTipWhen != null ? ToolTipWhen() : ToolTip;

        /// <summary>Whether it can be used, besides what its control says; null for always.</summary>
        public Func<bool> EnabledWhen { get; set; }

        /// <summary>Whether it is there, besides what its control says; null for always.</summary>
        public Func<bool> VisibleWhen { get; set; }

        private Color _firstBack, _firstInk;

        public bool Enabled => (Control == null || Control.Enabled) && (EnabledWhen == null || EnabledWhen()) && (Surface == null || Surface.Enabled);

        public bool Visible => (Control == null || Control.Visible) && (_param == null || MainV2.comPort.MAV.param.ContainsKey(_param)) &&
                               (VisibleWhen == null || VisibleWhen());

        // the parameter it is for, without which it isn't there
        private string _param;

        #region Making one

        /// <summary>
        /// A cell of a control the page has: a check box, radio button, combo box, number box, text box, button, label, track
        /// bar or progress bar. It is taken off the page. Do it before the control is given its value, right after
        /// InitializeComponent: a combo box not on a page has no items of its data source until then.
        /// </summary>
        public static Cell Of(Control control, int width = 0, string toolTip = null)
        {
            Cell cell;
            switch (control)
            {
                case CheckBox box:
                    cell = new TickCell(() => box.CheckState == CheckState.Indeterminate ? (bool?) null : box.Checked, a => Click(box));
                    box.CheckStateChanged += cell.Changed;
                    break;
                case RadioButton radio:
                    cell = new TickCell(() => radio.Checked, a => Click(radio)) {Radio = true};
                    radio.CheckedChanged += cell.Changed;
                    break;
                case ComboBox combo:
                    cell = ChoiceCell.Of(combo);
                    break;
                case NumericUpDown number:
                    cell = NumberCell.Of(number);
                    break;
                case TextBoxBase text:
                    cell = TextCell.Of(text);
                    break;
                case TrackBar slider:
                    cell = new SliderCell(() => slider.Value, a => slider.Value = (int) Math.Round(a), () => slider.Minimum, () => slider.Maximum)
                        {Grain = Math.Max(1, slider.SmallChange)};
                    slider.ValueChanged += cell.Changed;
                    break;
                case ButtonBase button:
                    cell = new ButtonCell(() => button.Text, () => Click(button));
                    break;
                case ProgressBar bar:
                    cell = new BarCell(() => bar.Value, () => bar.Minimum, () => bar.Maximum);
                    break;
                default:
                    cell = new ValueCell(() => control.Text);
                    break;
            }

            cell.Width = width;
            cell.ToolTip = toolTip;
            cell.Take(control);
            return cell;
        }

        // off the page, so what its code does to Visible and Enabled is its own, not its parent's
        private void Take(Control control)
        {
            Control = control;
            control.Parent = null;
            _firstBack = control.BackColor;
            _firstInk = control.ForeColor;
            control.EnabledChanged += Changed;
            control.VisibleChanged += Laid;
            control.TextChanged += Changed;
            control.BackColorChanged += Changed;
            control.ForeColorChanged += Changed;

            // a parameter is written while the page goes on
            if (control is MavlinkNumericUpDown number)
                number.WriteInBackground = true;
            else if (control is MavlinkComboBox choice)
                choice.WriteInBackground = true;
            else if (control is MavlinkCheckBox tick)
                tick.WriteInBackground = true;
        }

        /// <summary>Has one made of functions go by a control of the page too: whether it can be used, and its colors.</summary>
        internal Cell GoBy(Control control)
        {
            Take(control);
            return this;
        }

        protected void Changed(object sender, EventArgs e)
        {
            Surface?.Redraw(this);
        }

        protected void Laid(object sender, EventArgs e)
        {
            Surface?.LayOut();
        }

        // as Windows Forms raises an event of a control for what the user does
        protected static void Raise(Control control, string what, EventArgs e)
        {
            control.GetType().GetMethod(what, BindingFlags.Instance | BindingFlags.NonPublic)?.Invoke(control, new object[] {e});
        }

        // as a press on it does: a check box turns over, a radio button turns the others of its group off
        private static void Click(Control control)
        {
            if (control is RadioButton radio && radio.Parent == null)
            {
                // off its page there is no group for it to see to
                foreach (var other in Group(radio))
                    other.Checked = other == radio;
            }

            Raise(control, "OnClick", EventArgs.Empty);
        }

        private static IEnumerable<RadioButton> Group(RadioButton radio)
        {
            return Groups.FirstOrDefault(a => a.Contains(radio)) ?? new[] {radio};
        }

        private static readonly List<RadioButton[]> Groups = new List<RadioButton[]>();

        /// <summary>Radio buttons of which one can be on, as cells.</summary>
        public static Cell[] OfGroup(params RadioButton[] radios)
        {
            Groups.Add(radios);
            radios[0].Disposed += (s, e) => Groups.Remove(radios);
            return radios.Select(a => Of(a)).ToArray();
        }

        /// <summary>
        /// A cell for a parameter: one of its options, a set of them, or a number in its range, as its description has it. Of
        /// several names it is the first the vehicle has; with none of them it doesn't show until it has the first one, as
        /// those behind an enable come once that is on. It is written as it is changed, while the page goes on, and read
        /// again by <see cref="CellSurface.ReadParams"/>.
        /// </summary>
        public static Cell Param(params string[] names)
        {
            var firmware = MainV2.comPort.MAV.cs.firmware.ToString();
            var name = names.FirstOrDefault(MainV2.comPort.MAV.param.ContainsKey) ?? names[0];
            Cell cell;
            var examples = ExamplesOf(name, firmware);
            if (examples != null)
            {
                cell = OfExamples(name, examples, firmware);
            }
            else if (ParameterMetaDataRepository.GetParameterOptionsInt(name, firmware).Count > 0)
            {
                var choice = new MavlinkComboBox();
                cell = Of(choice);
                cell.Read = () => choice.setup(new[] {name}, MainV2.comPort.MAV.param);
            }
            else if (ParameterMetaDataRepository.GetParameterBitMaskInt(name, firmware).Count > 0)
            {
                cell = new BitsCell(name);
            }
            else
            {
                var number = new MavlinkNumericUpDown();
                cell = Of(number);
                ((NumberCell) cell).Units =
                    ParameterMetaDataRepository.GetParameterMetaData(name, ParameterMetaDataConstants.Units, firmware);
                cell.Read = () =>
                {
                    bool whole = MainV2.comPort.MAV.param[name]?.TypeAP != MAVLink.MAV_PARAM_TYPE.REAL32;
                    double least = whole ? -2e9 : -1e6, most = whole ? 2e9 : 1e6;
                    number.setup((float) least, (float) most, 1, whole ? 1 : 0.1f, name, MainV2.comPort.MAV.param);
                };
            }

            cell._param = name;
            cell.ToolTip = Description(name, firmware);
            cell.Read();
            return cell;
        }

        // the options of a parameter that can be other numbers too, as it has a range they are only some of, or they aren't all
        // whole, as an expo's; null for any other
        private static List<DropItem> ExamplesOf(string name, string firmware)
        {
            var listed = ParameterMetaDataRepository.GetParameterMetaData(name, ParameterMetaDataConstants.Values, firmware);
            var units = ParameterMetaDataRepository.GetParameterMetaData(name, ParameterMetaDataConstants.Units, firmware);
            var options = new List<DropItem>();
            bool whole = true;
            foreach (var option in listed.Split(new[] {','}, StringSplitOptions.RemoveEmptyEntries).Select(a => a.Split(new[] {':'}, 2)))
            {
                if (option.Length < 2 || !double.TryParse(option[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
                    continue;
                options.Add(new DropItem(option[1].Trim() + " (" + (value + " " + units).Trim() + ")", value));
                whole &= int.TryParse(option[0], out _);
            }

            double least = 0, most = 0;
            bool some = ParameterMetaDataRepository.GetParameterRange(name, ref least, ref most, firmware) && most - least >= options.Count;
            return options.Count > 0 && (some || !whole) ? options : null;
        }

        // one of those options, or another number typed in its place
        private static Cell OfExamples(string name, List<DropItem> options, string firmware)
        {
            double now = 0, least = double.MinValue, most = double.MaxValue;
            ParameterMetaDataRepository.GetParameterRange(name, ref least, ref most, firmware);
            ChoiceCell cell = null;

            void Set(double value)
            {
                now = value;
                ParamWriteQueue.Write(name, value, ok =>
                {
                    if (!ok)
                        cell.Read();
                    cell.Surface?.Redraw(cell);
                }, 400);
            }

            cell = new ChoiceCell(() => options, () => now, a => Set((double) a))
            {
                Typed = a =>
                {
                    if (!double.TryParse(a.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var typed))
                        return;
                    // in its range, but for an option that is out of it, such as -1 for none
                    if (!options.Any(b => Equals(b.Value, typed)))
                        typed = Math.Max(least, Math.Min(most, typed));
                    Set(MainV2.comPort.MAV.param[name]?.TypeAP == MAVLink.MAV_PARAM_TYPE.REAL32 ? typed : Math.Round(typed));
                },
                Read = () => now = Math.Round(MainV2.comPort.MAV.param[name]?.Value ?? 0, 6)
            };
            return cell;
        }

        /// <summary>A tick for a parameter that is one value when ticked and another when not.</summary>
        public static Cell ParamTick(double on, double off, params string[] names)
        {
            var box = new MavlinkCheckBox();
            var cell = Of(box);
            var name = names.FirstOrDefault(MainV2.comPort.MAV.param.ContainsKey) ?? names[0];
            cell._param = name;
            cell.ToolTip = Description(name, MainV2.comPort.MAV.cs.firmware.ToString());
            cell.Read = () => box.setup(on, off, name, MainV2.comPort.MAV.param);
            cell.Read();
            return cell;
        }

        /// <summary>
        /// A cell for a parameter that is a pin's number: one of those its description has, with the boards they are of, or
        /// another that is typed in.
        /// </summary>
        public static Cell ParamPin(string name)
        {
            var firmware = MainV2.comPort.MAV.cs.firmware.ToString();
            var pins = ParameterMetaDataRepository.GetParameterOptionsInt(name, firmware)
                .Select(a => a.Key < 0 ? new DropItem(a.Value, a.Key) : new DropItem(a.Key.ToString(), a.Key) {Detail = a.Value}).ToList();
            int pin = -1;
            ChoiceCell cell = null;

            void Set(int to)
            {
                pin = to;
                ParamWriteQueue.Write(name, to, ok =>
                {
                    if (!ok)
                        cell.Read();
                    cell.Surface?.Redraw(cell);
                });
            }

            cell = new ChoiceCell(() => pins, () => pin, a => Set((int) a))
            {
                Width = 120, ToolTip = Description(name, firmware), _param = name,
                Typed = a =>
                {
                    if (int.TryParse(a.Trim(), out int typed) && typed >= -1 && typed <= 127)
                        Set(typed);
                }
            };
            cell.Read = () => pin = (int) Math.Round(MainV2.comPort.MAV.param[name]?.Value ?? pin);
            cell.Read();
            return cell;
        }

        /// <summary>A parameter's name and what it does, for a tooltip.</summary>
        public static string Description(string name, string firmware)
        {
            var text = ParameterMetaDataRepository.GetParameterMetaData(name, ParameterMetaDataConstants.Description, firmware);
            return string.IsNullOrEmpty(text) ? name : name + "\n" + Wrap(text, 80);
        }

        // Windows' tooltips only break where told to
        internal static string Wrap(string text, int wide)
        {
            var lines = new List<string>();
            var line = "";
            foreach (var word in text.Replace("\r", "").Replace("\n", " ").Split(' '))
            {
                if (line.Length > 0 && line.Length + word.Length >= wide)
                {
                    lines.Add(line);
                    line = "";
                }

                line += (line.Length > 0 ? " " : "") + word;
            }

            lines.Add(line);
            return string.Join("\n", lines);
        }

        public static NumberCell Number(Func<double> get, Action<double> set, double least, double most, double step = 1, int decimals = 0,
            string units = null)
        {
            return new NumberCell(get, set, () => least, () => most, step, decimals) {Units = units};
        }

        public static ChoiceCell Choice(Func<IEnumerable<DropItem>> items, Func<object> get, Action<object> set)
        {
            return new ChoiceCell(items, get, set);
        }

        public static TickCell Tick(Func<bool> get, Action<bool> set, string text = null)
        {
            return new TickCell(() => get(), set) {Text = text};
        }

        public static ButtonCell Button(string text, Action press, ButtonTone tone = ButtonTone.Quiet)
        {
            return new ButtonCell(() => text, press) {Tone = tone};
        }

        /// <summary>A small button at the end of a table's row.</summary>
        public static ButtonCell IconButton(RowIcon icon, Action press, string toolTip = null)
        {
            return new ButtonCell(() => "", press) {Icon = icon, Width = 32, ToolTip = toolTip};
        }

        /// <summary>Text that can change while the page shows (<see cref="CellSurface.RefreshLive"/>).</summary>
        public static ValueCell Value(Func<string> text)
        {
            return new ValueCell(text) {Live = true};
        }

        /// <summary>A reading with its name, for readings side by side in a row across (<see cref="SettingsRow.Ruled"/>).</summary>
        /// <param name="widest">The widest the reading is taken to be, so that the row keeps its shape as it changes.</param>
        public static NamedValueCell Named(string name, Func<string> value, string widest = "")
        {
            return new NamedValueCell(name, value) {Live = true, Widest = widest};
        }

        /// <summary>A bar of a live value.</summary>
        public static BarCell Bar(Func<double> get, double least, double most, Func<string> text = null)
        {
            return new BarCell(get, () => least, () => most) {Text = text, Live = true};
        }

        #endregion

        /// <summary>Reads its parameter again, or null where it has none.</summary>
        public Action Read { get; set; }

        /// <summary>What else is done as it is pressed or the keyboard comes to it, as a control is entered; null for nothing.</summary>
        public Action Entered { get; set; }

        /// <summary>Whether its value changes by itself, so it is looked at again by <see cref="CellSurface.RefreshLive"/>.</summary>
        public bool Live { get; set; }

        /// <summary>What it shows, to know whether a live one has changed.</summary>
        protected internal virtual string Shows => "";

        /// <summary>How wide it wants to be, and whether it takes what room is left over in a table's column.</summary>
        protected internal abstract int Wanted { get; }

        /// <summary>How high it is in a row of a card that is its cells' alone (<see cref="SettingsCard.AddAcross"/>).</summary>
        protected internal virtual int High => Look.FieldHeight;

        /// <summary>The same at a width, for one that goes on over more lines where it is narrow.</summary>
        protected internal virtual int HighFor(int width) => High;

        protected internal virtual bool Fills => false;

        /// <summary>Whether it is one to press or type in, so the keyboard goes to it.</summary>
        protected internal virtual bool CanUse => Enabled;

        protected internal abstract void Paint(Graphics g, Rectangle r, CellLook look);

        protected internal virtual Cursor CursorAt(Rectangle r, Point at) => Cursors.Hand;

        /// <summary>Pressed at a point; whether it goes on while the button is down (a slider, a held arrow).</summary>
        protected internal virtual bool Press(Rectangle r, Point at) => false;

        /// <summary>The pointer moved with the button down, after a press that goes on.</summary>
        protected internal virtual void Drag(Rectangle r, Point at)
        {
        }

        /// <summary>Let go of on it, or Enter or Space pressed with the keyboard on it.</summary>
        protected internal virtual void Activate(Rectangle r)
        {
        }

        /// <summary>An arrow key: up or right (1), down or left (-1). Whether it was for it.</summary>
        protected internal virtual bool Step(int by, bool across) => false;

        /// <summary>The text to edit, or null for one that isn't typed in.</summary>
        protected internal virtual string EditText => null;

        protected internal virtual bool EditOnRight => false;

        protected internal virtual void Commit(string text)
        {
        }

        // a color the page's code has given the control to point something out, such as the mode in use
        protected Color Marked(Color fill, double how = 0.5)
        {
            return Control != null && Control.BackColor != _firstBack && Control.BackColor.A == 255
                ? Look.Blend(fill, Control.BackColor, how)
                : fill;
        }

        protected Color InkOn(Color back)
        {
            return !Enabled ? Look.Off(back)
                : Control != null && Control.ForeColor != _firstInk ? Control.ForeColor
                : Look.Ink;
        }

        // a field's box in a card, a ring where the keyboard is in a table
        protected Color PaintField(Graphics g, Rectangle r, CellLook look)
        {
            if (look.Boxed)
            {
                var field = Look.FieldOn(look.Back);
                var fill = Marked(Enabled ? field : Look.Blend(look.Back, field, 0.5));
                Look.DrawField(g, r, fill, look.Hover, look.Focused || look.Editing, Enabled);
                return fill;
            }

            var back = Marked(look.Editing ? Look.Blend(Look.Page, Look.Ink, 0.1) : look.Back, 0.35);
            if (back != look.Back)
            {
                using (var fill = new SolidBrush(back))
                    g.FillRectangle(fill, r);
            }

            if (look.Focused || look.Editing)
            {
                using (var ring = new Pen(Look.Blend(look.Back, Look.Accent, 0.8)))
                    g.DrawRectangle(ring, r.X, r.Y, r.Width - 1, r.Height - 1);
            }

            return back;
        }
    }

    /// <summary>A number, typed or stepped by the arrows that show beside it.</summary>
    public sealed class NumberCell : Cell
    {
        internal const int StepperWidth = 18;

        private readonly Func<double> _get, _least, _most;
        private readonly Action<double> _set;
        private readonly double _step;
        private readonly int _decimals;
        private NumericUpDown _number;

        public NumberCell(Func<double> get, Action<double> set, Func<double> least, Func<double> most, double step, int decimals = 0)
        {
            _get = get;
            _set = set;
            _least = least;
            _most = most;
            _step = step;
            _decimals = decimals;
        }

        internal static NumberCell Of(NumericUpDown number)
        {
            var cell = new NumberCell(() => (double) number.Value, null, null, null, 0) {_number = number};
            number.ValueChanged += cell.Changed;
            return cell;
        }

        public string Units { get; set; }

        /// <summary>Without the zeros its decimals end in, for a factor that can have many.</summary>
        public bool Trimmed { get; set; }

        /// <summary>At its field's left, as the text of a choice is, for a column that has both.</summary>
        public bool Left { get; set; }

        // NaN is none yet, as for what is to be measured
        private string Text => _number != null
            ? _number.Value.ToString((_number.ThousandsSeparator ? "N" : "F") + _number.DecimalPlaces, CultureInfo.CurrentCulture)
            : double.IsNaN(_get()) ? ""
            : _get().ToString(Trimmed ? "0." + new string('#', _decimals) : "F" + _decimals, CultureInfo.CurrentCulture);

        protected internal override string Shows => Text;

        // one width for all, so they line up one under another
        protected internal override int Wanted => Math.Max(120, 74 + (string.IsNullOrEmpty(Units) ? 0 : Look.WidthOf(Units, Look.Small)));

        protected internal override string EditText => Text;

        protected internal override bool EditOnRight => !Left;

        private static Rectangle Steppers(Rectangle r)
        {
            return new Rectangle(r.Right - StepperWidth - 1, r.Y, StepperWidth, r.Height);
        }

        protected internal override void Paint(Graphics g, Rectangle r, CellLook look)
        {
            var back = PaintField(g, r, look);
            bool lit = Enabled && (look.Hover || look.Focused || look.Editing);
            if (lit)
            {
                var room = Steppers(r);
                bool over = look.Hover && room.Contains(look.Mouse);
                Look.DrawSteppers(g, room, back, over && look.Mouse.Y < r.Y + r.Height / 2, over && look.Mouse.Y >= r.Y + r.Height / 2);
            }

            int right = r.Right - StepperWidth;
            if (!string.IsNullOrEmpty(Units))
            {
                int wide = Look.WidthOf(Units, Look.Small);
                TextRenderer.DrawText(g, Units, Look.Small, new Rectangle(right - wide, r.Y, wide, r.Height), Look.Blend(back, InkOn(back), 0.6),
                    Look.OneLine | TextFormatFlags.Right);
                right -= wide + 4;
            }

            if (!look.Editing)
                TextRenderer.DrawText(g, Text, Look.Text, Rectangle.FromLTRB(r.X + Start, r.Y, right, r.Bottom), InkOn(back),
                    Look.OneLine | (Left ? TextFormatFlags.Left : TextFormatFlags.Right));
        }

        private int Start => Left ? Look.CellPad : 4;

        /// <summary>Where it is typed in, leaving its units and arrows.</summary>
        internal Rectangle EditRoom(Rectangle r)
        {
            int right = r.Right - StepperWidth - (string.IsNullOrEmpty(Units) ? 0 : Look.WidthOf(Units, Look.Small) + 4);
            return Rectangle.FromLTRB(r.X + Start, r.Y, right, r.Bottom);
        }

        protected internal override Cursor CursorAt(Rectangle r, Point at)
        {
            return Steppers(r).Contains(at) ? Cursors.Hand : Cursors.IBeam;
        }

        private int _held;

        protected internal override bool Press(Rectangle r, Point at)
        {
            if (!Steppers(r).Contains(at))
                return false;
            _held = at.Y < r.Y + r.Height / 2 ? 1 : -1;
            Step(_held, false);
            return true;
        }

        /// <summary>An arrow held down steps on.</summary>
        internal void Repeat()
        {
            Step(_held, false);
        }

        protected internal override bool Step(int by, bool across)
        {
            if (across)
                return false;
            if (_number != null)
            {
                if (by > 0)
                    _number.UpButton();
                else
                    _number.DownButton();
            }
            else
            {
                Set((double.IsNaN(_get()) ? 0 : _get()) + by * _step);
            }

            return true;
        }

        private void Set(double value)
        {
            double now = _get(), least = _least(), most = _most();
            // one outside its range, from elsewhere, stays until it is changed
            if (!double.IsNaN(now))
            {
                least = Math.Min(least, now);
                most = Math.Max(most, now);
            }

            value = Math.Max(least, Math.Min(most, Math.Round(value, _decimals)));
            if (value != now)
                _set(value);
            Surface?.Redraw(this);
        }

        protected internal override void Commit(string text)
        {
            // left as it was, it keeps the decimals that don't show
            if (text == Text)
                return;

            if (_number != null)
            {
                if (!decimal.TryParse(text, NumberStyles.Number, CultureInfo.CurrentCulture, out var typed))
                    return;
                // one with decimals shows all that are typed, as it has them all
                if (_number.DecimalPlaces > 0)
                    _number.DecimalPlaces = Math.Max(_number.DecimalPlaces, BitConverter.GetBytes(decimal.GetBits(typed)[3])[2]);
                // as typed in its own box: it sees to its range, or asks about one over it
                _number.Text = text;
            }
            else if (TryRead(text, out var value))
            {
                Set(value);
            }
        }

        // '.' and ',' are both the decimal point, whatever Windows' own is; in a whole number they only part its thousands
        private bool TryRead(string text, out double value)
        {
            text = _decimals == 0 && DecimalInput.LooksLikeThousands(text) ? text.Replace(".", "").Replace(",", "") : text.Replace(',', '.');
            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }
    }

    /// <summary>One of a list, which opens in the app's drop-down list.</summary>
    public sealed class ChoiceCell : Cell
    {
        private readonly Func<IEnumerable<DropItem>> _items;
        private readonly Func<object> _get;
        private readonly Action<object> _set;
        private Func<string> _text;

        public ChoiceCell(Func<IEnumerable<DropItem>> items, Func<object> get, Action<object> set)
        {
            _items = items;
            _get = get;
            _set = set;
        }

        internal static ChoiceCell Of(ComboBox combo)
        {
            // its items come of its data source only where it has this, which a page gives it
            combo.BindingContext = new BindingContext();
            ChoiceCell cell = null;
            string Written(object item) => cell.TextOf?.Invoke(item) ?? combo.GetItemText(item);
            cell = new ChoiceCell(
                () =>
                {
                    // what fills it as it opens
                    Raise(combo, "OnDropDown", EventArgs.Empty);
                    Raise(combo, "OnClick", EventArgs.Empty);
                    return Enumerable.Range(0, combo.Items.Count).Select(i => new DropItem(Written(combo.Items[i]), i)).ToList();
                },
                () => combo.SelectedIndex,
                a =>
                {
                    if ((int) a >= combo.Items.Count)
                        return;
                    combo.SelectedIndex = (int) a;
                    Raise(combo, "OnSelectionChangeCommitted", EventArgs.Empty);
                }) {_text = () => combo.SelectedIndex >= 0 ? Written(combo.SelectedItem) : Unlisted(combo), _combo = combo};
            combo.SelectedIndexChanged += cell.Changed;
            combo.DataSourceChanged += cell.Changed;
            return cell;
        }

        private ComboBox _combo;

        // a parameter's value that its description doesn't have, as of a newer firmware, shows as the number it is
        private static string Unlisted(ComboBox combo)
        {
            var param = combo is MavlinkComboBox own && own.ParamName != null ? MainV2.comPort.MAV.param[own.ParamName] : null;
            return combo.Text.Length > 0 || param == null ? combo.Text : param.Value.ToString(CultureInfo.CurrentCulture);
        }

        /// <summary>What to show a combo box's item as, where that isn't its text: a unit by its symbol, a file by its name.</summary>
        public Func<object, string> TextOf { get; set; }

        /// <summary>Dim text while nothing is chosen, as where there is nothing to choose from.</summary>
        public string Placeholder { get; set; }

        /// <summary>In the strong font, for a table's main column.</summary>
        public bool Strong { get; set; }

        /// <summary>Whether its choices are names that are the same in every language: the vehicle's flight modes.</summary>
        public bool AsIs { get; set; }

        /// <summary>Faint, for a choice that is none (Disabled).</summary>
        public Func<bool> FaintWhen { get; set; }

        /// <summary>Has what is typed in it, where it can be one that isn't listed, as a pin's number; null for only those listed.</summary>
        public Action<string> Typed { get; set; }

        /// <summary>Whether its list, in sections, is searched by typing as a long one without them is.</summary>
        public bool SearchesSections { get; set; }

        private string Text
        {
            get
            {
                if (_text != null)
                    return _text();
                var now = _get();
                return _items().FirstOrDefault(a => Equals(a.Value, now))?.Text ?? now?.ToString() ?? "";
            }
        }

        protected internal override string Shows => Text;

        protected internal override int Wanted => 220;

        protected internal override bool Fills => true;

        // one that can be typed in too, as a speed
        protected internal override string EditText => Typed != null ? _get()?.ToString() ?? ""
            : _combo != null && _combo.DropDownStyle == ComboBoxStyle.DropDown ? _combo.Text : null;

        protected internal override void Commit(string text)
        {
            if (text == EditText)
                return;
            if (Typed != null)
                Typed(text);
            else if (_combo != null)
                _combo.Text = text;
        }

        protected internal override void Paint(Graphics g, Rectangle r, CellLook look)
        {
            var back = PaintField(g, r, look);
            var text = Text;
            bool none = Placeholder != null && text.Length == 0;
            var ink = none || FaintWhen?.Invoke() == true ? Look.Blend(back, Look.Ink, 0.4) : InkOn(back);
            if (!look.Editing)
            {
                using (TextRenderer.AsIs(AsIs && !none))
                    TextRenderer.DrawText(g, none ? Placeholder : text, Strong ? Look.Strong : Look.Text,
                        new Rectangle(r.X + Look.CellPad, r.Y, Math.Max(0, r.Width - Look.CellPad - Look.ArrowRoom), r.Height), ink, Look.OneLine);
            }

            if (Enabled)
                Look.DrawListArrow(g, r, back, look.Hover || look.Focused || look.RowLit && !look.Boxed);
        }

        protected internal override void Activate(Rectangle r)
        {
            var items = _items().ToList();
            foreach (var item in items)
                item.AsIs |= AsIs;
            if (items.Count > 0)
                DropList.Open(Surface, r, items, _get(), a =>
                {
                    _set(a.Value);
                    Surface?.Redraw(this);
                }, searchSections: SearchesSections);
        }

        protected internal override bool Step(int by, bool across)
        {
            if (across)
                return false;
            var items = _items().Where(a => !a.Heading && a.Enabled).ToList();
            var now = _get();
            int next = items.FindIndex(a => Equals(a.Value, now)) - by;
            if (next >= 0 && next < items.Count)
                _set(items[next].Value);
            Surface?.Redraw(this);
            return true;
        }
    }

    /// <summary>A tick box, with text of its own or that of its row; or one of a group, as a radio button.</summary>
    public sealed class TickCell : Cell
    {
        private const int Box = 22;

        private readonly Func<bool?> _get;
        private readonly Action<bool> _set;

        public TickCell(Func<bool?> get, Action<bool> set)
        {
            _get = get;
            _set = set;
        }

        /// <summary>Text beside it, where its row's name isn't what it is.</summary>
        public string Text { get; set; }

        public bool Radio { get; set; }

        protected internal override string Shows => _get().ToString();

        protected internal override int Wanted => Box + (string.IsNullOrEmpty(Text) ? 0 : Look.WidthOf(Text, Look.Text) + 10);

        protected internal override void Paint(Graphics g, Rectangle r, CellLook look)
        {
            // in a table one with text starts where the column's other texts do
            var box = string.IsNullOrEmpty(Text) && !look.Boxed ? r
                : new Rectangle(r.X + (look.Boxed ? 0 : Look.CellPad - (Box - 14) / 2), r.Y, Box, r.Height);
            if (Radio)
                Look.DrawRadio(g, box, _get() == true, look.Back, Enabled);
            else
                Look.DrawTick(g, box, _get(), look.Back, Enabled);

            if (!string.IsNullOrEmpty(Text))
                TextRenderer.DrawText(g, Text, Look.Text, Rectangle.FromLTRB(box.Right + 2, r.Y, r.Right, r.Bottom), InkOn(look.Back), Look.OneLine);
            if (!look.Focused)
                return;
            using (var ring = new Pen(Look.Blend(look.Back, Look.Accent, 0.8)))
                g.DrawRectangle(ring, r.X, r.Y + 1, r.Width - 1, r.Height - 3);
        }

        protected internal override void Activate(Rectangle r)
        {
            _set(_get() != true);
            Surface?.Redraw(this);
        }
    }

    /// <summary>A button.</summary>
    public sealed class ButtonCell : Cell
    {
        private readonly Func<string> _text;
        private readonly Action _press;

        public ButtonCell(Func<string> text, Action press)
        {
            _text = text;
            _press = press;
        }

        public ButtonTone Tone { get; set; }

        /// <summary>Whether what it does is going on, so it is filled in the accent; null for never.</summary>
        public Func<bool> On { get; set; }

        /// <summary>What it shows in place of text, at the end of a table's row; null for its text.</summary>
        public RowIcon? Icon { get; set; }

        /// <summary>Its text's font; null for the one its tone has.</summary>
        public Font Font { get; set; }

        protected internal override string Shows => _text() + (On?.Invoke() == true ? "1" : "");

        protected internal override int Wanted => Look.ButtonWidth(_text().Replace("&", ""));

        protected internal override void Paint(Graphics g, Rectangle r, CellLook look)
        {
            var at = look.Boxed ? r : new Rectangle(r.X + 2, r.Y + 2, r.Width - 4, r.Height - 5);
            bool on = On?.Invoke() == true;
            if (Icon != null)
                Look.DrawRowIcon(g, r, Icon.Value, look.Back, look.RowLit, look.Hover, Enabled);
            else if (Control is MyButton own && own.IgnoreTheme)
                // one in colors of its own, as what writes to the vehicle is
                own.DrawAt(g, at, look.Hover, look.Pressed, look.Back);
            else
                Look.DrawButton(g, at, _text().Replace("&", ""), look.Back, on ? ButtonTone.Main : Tone, look.Hover, look.Pressed, Enabled, Font);
            if (!look.Focused)
                return;
            using (var ring = new Pen(Look.AccentOn(look.Back)))
                g.DrawRectangle(ring, at.X - 2, at.Y - 2, at.Width + 3, at.Height + 3);
        }

        protected internal override void Activate(Rectangle r)
        {
            _press();
            Surface?.Redraw(this);
        }
    }

    /// <summary>Text typed in a box.</summary>
    public sealed class TextCell : Cell
    {
        private readonly Func<string> _get;
        private readonly Action<string> _set;

        public TextCell(Func<string> get, Action<string> set)
        {
            _get = get;
            _set = set;
        }

        internal static TextCell Of(TextBoxBase box)
        {
            return new TextCell(() => box.Text, a =>
            {
                // as it is typed in and left
                box.Text = a;
                Raise(box, "OnLeave", EventArgs.Empty);
                var check = new System.ComponentModel.CancelEventArgs();
                Raise(box, "OnValidating", check);
                if (!check.Cancel)
                    Raise(box, "OnValidated", EventArgs.Empty);
            }) {_box = box};
        }

        private TextBoxBase _box;

        /// <summary>Dim text while it is empty.</summary>
        public string Placeholder { get; set; }

        /// <summary>Whether it is a file or folder, cut short in its middle rather than at its end, which says which one it is.</summary>
        public bool IsPath { get; set; }

        private bool ReadOnly => _box != null && _box.ReadOnly;

        private bool Hidden => _box is TextBox box && (box.UseSystemPasswordChar || box.PasswordChar != 0);

        protected internal override string Shows => _get();

        protected internal override int Wanted => 220;

        protected internal override bool Fills => true;

        protected internal override bool CanUse => Enabled && !ReadOnly;

        protected internal override string EditText => ReadOnly ? null : _get();

        internal bool Secret => Hidden;

        protected internal override Cursor CursorAt(Rectangle r, Point at) => Cursors.IBeam;

        protected internal override void Commit(string text)
        {
            if (text != _get())
                _set(text);
        }

        protected internal override void Paint(Graphics g, Rectangle r, CellLook look)
        {
            var back = PaintField(g, r, look);
            if (look.Editing)
                return;
            var text = _get() ?? "";
            bool empty = text.Length == 0;
            // what was typed stays as it was
            using (TextRenderer.AsIs(!empty && !ReadOnly))
                TextRenderer.DrawText(g, empty ? Placeholder ?? "" : Hidden ? new string('●', text.Length) : text, Look.Text,
                    Rectangle.Inflate(r, -Look.CellPad, 0), empty ? Look.Blend(back, Look.Ink, 0.45) : InkOn(back),
                    IsPath ? Look.OneLine & ~TextFormatFlags.EndEllipsis | TextFormatFlags.PathEllipsis : Look.OneLine);
        }
    }

    /// <summary>
    /// A reading with its name at its left, as a row of a card has them, for readings side by side in a row across. Without
    /// the room for both on a line, which it says by being higher, the reading goes under its name.
    /// </summary>
    public sealed class NamedValueCell : Cell
    {
        private const int Between = 12;

        private readonly string _name;
        private readonly Func<string> _value;

        public NamedValueCell(string name, Func<string> value)
        {
            _name = name;
            _value = value;
        }

        /// <summary>The widest its reading is taken to be.</summary>
        public string Widest { get; set; } = "";

        /// <summary>Room before its name, apart from what is at its left.</summary>
        public int Lead { get; set; }

        /// <summary>The color of its reading, or null for the text's own.</summary>
        public Func<Color> Ink { get; set; }

        /// <summary>Its reading in bold.</summary>
        public bool Strong { get; set; }

        private Font ValueFont => Strong ? Look.Strong : Look.Text;

        private int Need => Look.WidthOf(_name, Look.Text) + Between + Math.Max(Look.WidthOf(_value(), ValueFont), Look.WidthOf(Widest, ValueFont));

        protected internal override string Shows => _value();

        protected internal override int Wanted => Lead + Need;

        protected internal override int HighFor(int width) => width >= Wanted ? High : Look.Text.Height * 2 + 8;

        protected internal override bool Fills => true;

        protected internal override bool CanUse => false;

        protected internal override Cursor CursorAt(Rectangle r, Point at) => Cursors.Default;

        protected internal override void Paint(Graphics g, Rectangle r, CellLook look)
        {
            var ink = InkOn(look.Back);
            var reading = Ink?.Invoke() ?? ink;
            var room = Rectangle.FromLTRB(r.Left + Lead, r.Top, r.Right, r.Bottom);
            var value = _value();
            if (room.Width >= Need)
            {
                int wide = Look.WidthOf(value, ValueFont) + Between;
                TextRenderer.DrawText(g, _name, Look.Text, Rectangle.FromLTRB(room.Left, room.Top, room.Right - wide, room.Bottom), ink, Look.OneLine);
                TextRenderer.DrawText(g, value, ValueFont, room, reading, Look.OneLine | TextFormatFlags.Right);
                return;
            }

            int half = room.Height / 2;
            TextRenderer.DrawText(g, _name, Look.Text, new Rectangle(room.Left, room.Top, room.Width, half), ink, Look.OneLine);
            TextRenderer.DrawText(g, value, ValueFont, new Rectangle(room.Left, room.Top + half, room.Width, room.Height - half), reading,
                Look.OneLine | TextFormatFlags.Right);
        }
    }

    /// <summary>Text that is only shown, or copied: a reading, what something is.</summary>
    public sealed class ValueCell : Cell
    {
        private readonly Func<string> _text;

        public ValueCell(Func<string> text)
        {
            _text = text;
        }

        public bool Strong { get; set; }

        public bool Dim { get; set; }

        /// <summary>The color of its text, or null for the text's own.</summary>
        public Func<Color> Ink { get; set; }

        /// <summary>On the right of its column, as numbers are; a card has it there anyway.</summary>
        public bool Right { get; set; }

        /// <summary>In the middle of its column, as a row's number is.</summary>
        public bool Middle { get; set; }

        /// <summary>At its room's left, also where a card would have it at the right: a text that leads a row of buttons.</summary>
        public bool Left { get; set; }

        /// <summary>Whether a press on it copies it, as an ID is; it says so under the pointer.</summary>
        public bool Copies { get; set; }

        private bool _copied;

        private Font Font => Strong ? Look.Strong : Look.Text;

        protected internal override string Shows => _text();

        protected internal override int Wanted => Math.Max(60, Look.WidthOf(_text(), Font) + 4) + (Copies ? Look.WidthOf("Copied", Look.Small) + 8 : 0);

        protected internal override bool Fills => true;

        protected internal override bool CanUse => Copies && Enabled;

        protected internal override Cursor CursorAt(Rectangle r, Point at) => Copies ? Cursors.Hand : Cursors.Default;

        protected internal override void Activate(Rectangle r)
        {
            try
            {
                Clipboard.SetText(_text());
                _copied = true;
            }
            catch (ExternalException)
            {
                // another program has the clipboard
            }

            Surface?.Redraw(this);
        }

        protected internal override void Paint(Graphics g, Rectangle r, CellLook look)
        {
            bool lit = Copies && (look.Hover || look.Focused);
            var ink = Ink?.Invoke() ?? InkOn(look.Back);
            var room = look.Boxed ? r : Rectangle.Inflate(r, -Look.CellPad, 0);
            var side = Middle ? TextFormatFlags.HorizontalCenter : Left ? TextFormatFlags.Left
                : look.Boxed || Right ? TextFormatFlags.Right : TextFormatFlags.Left;
            TextRenderer.DrawText(g, _text(), Font, room, Dim && !lit ? Look.Blend(look.Back, ink, 0.66) : ink, Look.OneLine | side);
            if (!lit)
            {
                _copied = false;
                return;
            }

            // beside it, on its free side
            int wide = Look.WidthOf(_text(), Font) + 8;
            TextRenderer.DrawText(g, _copied ? "Copied" : "Copy", Look.Small,
                new Rectangle(side == TextFormatFlags.Left ? room.X + wide : room.X, room.Y, Math.Max(0, room.Width - wide), room.Height),
                Look.AccentOn(look.Back), Look.OneLine | side);
            if (!look.Focused)
                return;
            using (var ring = new Pen(Look.Blend(look.Back, Look.Accent, 0.8)))
                g.DrawRectangle(ring, r.X, r.Y, r.Width - 1, r.Height - 1);
        }
    }

    /// <summary>
    /// A live value in large type over what it is, to be seen while doing something else, as measuring it. Several go side by
    /// side in a card's row of their own (<see cref="SettingsCard.AddAcross"/>).
    /// </summary>
    public sealed class ReadingCell : Cell
    {
        private readonly string _name;
        private readonly Func<string> _text;

        public ReadingCell(string name, Func<string> text)
        {
            _name = name;
            _text = text;
            Live = true;
        }

        /// <summary>In the text's own size, for what is looked up rather than watched.</summary>
        public bool Small { get; set; }

        private Font Font => Small ? Look.Strong : Look.Large;

        protected internal override string Shows => _text();

        protected internal override int Wanted => Math.Max(Look.WidthOf(_text(), Font), Look.WidthOf(_name, Look.Small)) + 8;

        protected internal override int High => Font.Height + Look.Small.Height + 2;

        protected internal override bool CanUse => false;

        protected internal override Cursor CursorAt(Rectangle r, Point at) => Cursors.Default;

        protected internal override void Paint(Graphics g, Rectangle r, CellLook look)
        {
            TextRenderer.DrawText(g, _text(), Font, new Rectangle(r.X, r.Y, r.Width, Font.Height), InkOn(look.Back), Look.OneLine);
            TextRenderer.DrawText(g, _name, Look.Small, new Rectangle(r.X, r.Y + Font.Height, r.Width, Look.Small.Height + 2),
                Look.Dim(look.Back), Look.OneLine);
        }
    }

    /// <summary>A keyboard shortcut, each key of it drawn as one.</summary>
    public sealed class KeysCell : Cell
    {
        private const int High = 20, Gap = 3, WordGap = 7;

        private readonly string _between;
        private readonly string[][] _keys;

        /// <param name="between">The word between one shortcut and the next that does the same, such as "or".</param>
        /// <param name="keys">For each shortcut, the keys pressed at once.</param>
        public KeysCell(string between, params string[][] keys)
        {
            _between = between;
            _keys = keys;
        }

        // the keys and the words between them, from the left
        private IEnumerable<(string Text, int Left, int Width, bool Key)> Parts()
        {
            int left = 0;
            for (int i = 0; i < _keys.Length; i++)
            {
                if (i > 0)
                {
                    int word = Look.WidthOf(_between, Look.Small);
                    yield return (_between, left + WordGap - Gap, word, false);
                    left += word + WordGap * 2 - Gap;
                }

                foreach (var key in _keys[i])
                {
                    int wide = Look.KeyWidth(key);
                    yield return (key, left, wide, true);
                    left += wide + Gap;
                }
            }
        }

        protected internal override string Shows => string.Join(" ", _keys.Select(a => string.Join("-", a)));

        protected internal override int Wanted => Parts().Max(a => a.Left + a.Width);

        protected internal override bool Fills => true;

        protected internal override bool CanUse => false;

        protected internal override Cursor CursorAt(Rectangle r, Point at) => Cursors.Default;

        protected internal override void Paint(Graphics g, Rectangle r, CellLook look)
        {
            int x = r.X + (look.Boxed ? 0 : Look.CellPad), y = r.Y + (r.Height - High) / 2;
            foreach (var part in Parts())
            {
                var at = new Rectangle(x + part.Left, y, part.Width, High);
                if (part.Key)
                    Look.DrawKey(g, at, part.Text, look.Back);
                else
                    TextRenderer.DrawText(g, part.Text, Look.Small, at, Look.Dim(look.Back), Look.OneLine | TextFormatFlags.HorizontalCenter);
            }
        }
    }

    /// <summary>
    /// Small numbered lamps, each lit while what it is for is on, as a joystick's buttons are; over as many lines as they need,
    /// in a card's row of their own (<see cref="SettingsCard.AddAcross"/>).
    /// </summary>
    public sealed class LampsCell : Cell
    {
        private const int Wide = 26, Tall = 20, Gap = 3;

        private readonly Func<bool[]> _lit;

        public LampsCell(Func<bool[]> lit)
        {
            _lit = lit;
            Live = true;
        }

        protected internal override string Shows => string.Concat(_lit().Select(a => a ? '1' : '0'));

        private static int Across(int width) => Math.Max(1, (width + Gap) / (Wide + Gap));

        protected internal override int Wanted => _lit().Length * (Wide + Gap) - Gap;

        protected internal override int HighFor(int width)
        {
            int across = Across(width);
            return Math.Max(1, (_lit().Length + across - 1) / across) * (Tall + Gap) - Gap;
        }

        protected internal override bool CanUse => false;

        protected internal override Cursor CursorAt(Rectangle r, Point at) => Cursors.Default;

        protected internal override void Paint(Graphics g, Rectangle r, CellLook look)
        {
            var lit = _lit();
            int across = Across(r.Width);
            for (int i = 0; i < lit.Length; i++)
            {
                var lamp = new Rectangle(r.X + i % across * (Wide + Gap), r.Y + i / across * (Tall + Gap), Wide, Tall);
                Look.DrawChip(g, lamp, lit[i] ? Look.Accent : Look.Blend(look.Back, Look.Ink, 0.08));
                TextRenderer.DrawText(g, i.ToString(), Look.Small, lamp, lit[i] ? Look.OnAccent : Look.Dim(look.Back),
                    Look.OneLine | TextFormatFlags.HorizontalCenter);
            }
        }
    }

    /// <summary>How a status light (<see cref="LightsCell"/>) shows what it is for.</summary>
    public enum Light
    {
        /// <summary>Not in use: dim.</summary>
        Off,

        /// <summary>Well: green.</summary>
        Good,

        /// <summary>Wrong: red.</summary>
        Bad
    }

    /// <summary>
    /// Status lights, a dot and a name each, down as many columns as fit: green while what it is for is well, red while it is
    /// wrong, dim while it isn't in use. In a card's row of their own (<see cref="SettingsCard.AddAcross"/>).
    /// </summary>
    public sealed class LightsCell : Cell
    {
        private const int Dot = 8, Tall = 24, Gap = 16;

        private readonly (string Name, Func<Light> State)[] _lights;

        public LightsCell(params (string Name, Func<Light> State)[] lights)
        {
            _lights = lights;
            Live = true;
        }

        protected internal override string Shows => string.Concat(_lights.Select(a => (int) a.State()));

        // a column as wide as the longest name, its dot and the room before the next
        private int ColumnWidth => Dot + Look.CellPad + _lights.Select(a => Look.WidthOf(a.Name, Look.Text)).DefaultIfEmpty(0).Max() + Gap;

        private int Columns(int width) => Math.Max(1, Math.Min(_lights.Length, (width + Gap) / ColumnWidth));

        private int Rows(int width) => Math.Max(1, (_lights.Length + Columns(width) - 1) / Columns(width));

        protected internal override int Wanted => ColumnWidth * 2;

        protected internal override int HighFor(int width) => Rows(width) * Tall;

        protected internal override bool CanUse => false;

        protected internal override Cursor CursorAt(Rectangle r, Point at) => Cursors.Default;

        protected internal override void Paint(Graphics g, Rectangle r, CellLook look)
        {
            int rows = Rows(r.Width), across = r.Width / Columns(r.Width);
            for (int i = 0; i < _lights.Length; i++)
            {
                var light = _lights[i].State();
                int x = r.X + i / rows * across, y = r.Y + i % rows * Tall;
                var dot = light == Light.Good ? Look.Good : light == Light.Bad ? Look.Error : Look.Off(look.Back);
                Look.DrawDot(g, dot, x + Dot / 2f, y + Tall / 2f, Dot / 2f);
                TextRenderer.DrawText(g, _lights[i].Name, Look.Text, new Rectangle(x + Dot + Look.CellPad, y, across - Dot - Look.CellPad, Tall),
                    light == Light.Off ? Look.Dim(look.Back) : Look.Ink, Look.OneLine);
            }
        }
    }

    /// <summary>A bar of how far a value is, with marks on it.</summary>
    public sealed class BarCell : Cell
    {
        private readonly Func<double> _get, _least, _most;

        public BarCell(Func<double> get, Func<double> least, Func<double> most)
        {
            _get = get;
            _least = least;
            _most = most;
        }

        /// <summary>What is written on it; the value by default.</summary>
        public Func<string> Text { get; set; }

        /// <summary>Values marked across it, such as a channel's least and most.</summary>
        public Func<double[]> Marks { get; set; }

        /// <summary>Filled from its end, for a reversed one.</summary>
        public Func<bool> Reversed { get; set; }

        /// <summary>What it is filled in, such as a warning's color past a limit; null for the accent.</summary>
        public Func<Color?> Tint { get; set; }

        protected internal override string Shows => _get().ToString("F2") + (Text?.Invoke() ?? "") +
                                                   (Marks == null ? "" : string.Join(" ", Marks().Select(a => a.ToString("F1"))));

        protected internal override int Wanted => 220;

        protected internal override bool Fills => true;

        protected internal override bool CanUse => false;

        protected internal override Cursor CursorAt(Rectangle r, Point at) => Cursors.Default;

        protected internal override void Paint(Graphics g, Rectangle r, CellLook look)
        {
            var bar = new Rectangle(r.X + (look.Boxed ? 0 : Look.CellPad), r.Y + Math.Max(3, (r.Height - 19) / 2), r.Width - (look.Boxed ? 0 : Look.CellPad * 2),
                Math.Min(19, r.Height - 6));
            double least = _least(), most = _most(), value = _get();
            double Part(double a) => most > least ? Math.Max(0, Math.Min(1, (a - least) / (most - least))) : 0;

            bool reversed = Reversed?.Invoke() == true;
            if (reversed)
            {
                Look.DrawBar(g, bar, 0, null, look.Back);
                int wide = (int) Math.Round(bar.Width * Part(value));
                using (var fill = new SolidBrush(Look.Blend(look.Back, Look.Accent, 0.75)))
                    g.FillRectangle(fill, bar.Right - wide, bar.Y, wide, bar.Height);
            }

            var text = Text?.Invoke() ?? value.ToString("0.##");
            if (reversed)
                TextRenderer.DrawText(g, text, Look.Text, bar, value > least ? Look.Ink : Look.Off(look.Back), Look.OneLine | TextFormatFlags.HorizontalCenter);
            else
                Look.DrawBar(g, bar, Part(value), text, look.Back, value > least || least < 0, Tint?.Invoke());

            if (Marks == null)
                return;
            using (var mark = new SolidBrush(Look.Blend(look.Back, Look.Ink, 0.75)))
            {
                foreach (var at in Marks())
                {
                    if (at > least && at < most)
                        g.FillRectangle(mark, bar.X + (int) Math.Round(bar.Width * (reversed ? 1 - Part(at) : Part(at))) - 1, bar.Y - 2, 2, bar.Height + 4);
                }
            }
        }
    }

    /// <summary>A number set by sliding it, with the range it is for marked on its track.</summary>
    public sealed class SliderCell : Cell
    {
        private readonly Func<double> _get, _least, _most;
        private readonly Action<double> _set;

        public SliderCell(Func<double> get, Action<double> set, Func<double> least, Func<double> most)
        {
            _get = get;
            _set = set;
            _least = least;
            _most = most;
        }

        /// <summary>What its values are multiples of.</summary>
        public double Grain { get; set; } = 1;

        /// <summary>The range marked on the track, or null.</summary>
        public Func<(double From, double To)> Range { get; set; }

        /// <summary>How many marks there are along it.</summary>
        public int Ticks { get; set; }

        protected internal override string Shows => _get().ToString("F2");

        protected internal override int Wanted => 220;

        protected internal override bool Fills => true;

        private double Part(double value)
        {
            double least = _least(), most = _most();
            return most > least ? (value - least) / (most - least) : 0;
        }

        protected internal override void Paint(Graphics g, Rectangle r, CellLook look)
        {
            var range = Range?.Invoke();
            Look.DrawSlider(g, r, Part(_get()), look.Back, look.Hover || look.Pressed || look.Focused, Enabled,
                range == null ? double.NaN : Part(range.Value.From), range == null ? double.NaN : Part(range.Value.To), Ticks);
        }

        private void SlideTo(Rectangle r, Point at)
        {
            var track = Look.SliderTrack(r);
            double part = (at.X - track.X) / (double) Math.Max(1, track.Width);
            Set(_least() + part * (_most() - _least()));
        }

        private void Set(double value)
        {
            value = Math.Max(_least(), Math.Min(_most(), Math.Round(value / Grain) * Grain));
            if (value != _get())
                _set(value);
            Surface?.Redraw(this);
        }

        protected internal override bool Press(Rectangle r, Point at)
        {
            SlideTo(r, at);
            return true;
        }

        protected internal override void Drag(Rectangle r, Point at)
        {
            SlideTo(r, at);
        }

        protected internal override bool Step(int by, bool across)
        {
            Set(_get() + by * Grain);
            return true;
        }
    }

    /// <summary>
    /// The options of a parameter that can have several, or of a number whose bits they are: those it has, and a list of ticks
    /// to change them.
    /// </summary>
    public sealed class BitsCell : Cell
    {
        private readonly List<KeyValuePair<int, string>> _options;
        private readonly Func<long> _get;
        private readonly Action<long> _set;

        public BitsCell(List<KeyValuePair<int, string>> options, Func<long> get, Action<long> set)
        {
            _options = options;
            _get = get;
            _set = set;
        }

        public BitsCell(string name)
        {
            _options = ParameterMetaDataRepository.GetParameterBitMaskInt(name, MainV2.comPort.MAV.cs.firmware.ToString());
            long value = 0;
            _get = () => value;
            _set = a =>
            {
                value = a;
                ParamWriteQueue.Write(name, Signed(value, MainV2.comPort.MAV.param[name]?.TypeAP ?? MAVLink.MAV_PARAM_TYPE.INT32), ok =>
                {
                    if (!ok)
                        Read();
                    Surface?.Redraw(this);
                }, 400);
            };
            Read = () =>
            {
                var param = MainV2.comPort.MAV.param[name];
                if (param != null)
                    value = (long) Math.Round(param.Value);
            };
            Read();
        }

        /// <summary>What is said of none of them.</summary>
        public string None { get; set; } = "None";

        private string Text
        {
            get
            {
                long now = _get();
                var on = _options.Where(a => (now & (1L << a.Key)) != 0).Select(a => a.Value).ToList();
                return on.Count > 0 ? string.Join(", ", on) : now == 0 ? None : now.ToString();
            }
        }

        protected internal override string Shows => Text;

        protected internal override int Wanted => 220;

        protected internal override bool Fills => true;

        protected internal override void Paint(Graphics g, Rectangle r, CellLook look)
        {
            var back = PaintField(g, r, look);
            TextRenderer.DrawText(g, Text, Look.Text, new Rectangle(r.X + Look.CellPad, r.Y, Math.Max(0, r.Width - Look.CellPad - Look.ArrowRoom), r.Height),
                Look.Blend(back, InkOn(back), _get() == 0 ? 0.5 : 1), Look.OneLine);
            if (Enabled)
                Look.DrawListArrow(g, r, back, look.Hover || look.Focused || look.RowLit && !look.Boxed);
        }

        protected internal override void Activate(Rectangle r)
        {
            long now = _get();
            DropList.Open(Surface, r, _options.Select(a => new DropItem(a.Value, a.Key) {Ticked = (now & (1L << a.Key)) != 0}), null, a =>
            {
                long bit = 1L << (int) a.Value;
                _set(a.Ticked == true ? _get() | bit : _get() & ~bit);
                Surface?.Redraw(this);
            });
        }

        // as the vehicle has it: an 8-bit one with its top bit on is negative
        private static double Signed(long value, MAVLink.MAV_PARAM_TYPE type)
        {
            return type == MAVLink.MAV_PARAM_TYPE.INT8 ? (sbyte) value : type == MAVLink.MAV_PARAM_TYPE.INT16 ? (short) value
                : type == MAVLink.MAV_PARAM_TYPE.INT32 ? (int) value : value;
        }
    }
}
