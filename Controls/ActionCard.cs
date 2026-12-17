using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using MissionPlanner.Controls.Logs;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// A card on a <see cref="CardPage"/>: what something does, with its buttons at the right, or under it where it is
    /// narrow. It can be a numbered step, and have a line on how it went (<see cref="SetResult"/>). What is done in several
    /// steps on one card goes from each to the next with <see cref="Say"/>.
    /// </summary>
    public sealed class ActionCard : Control, ICardRow
    {
        private const int Pad = 16;
        private const int Gap = 8;
        private const int StepRoom = Look.StepSize + 14;
        // the least room for the text beside the buttons
        private const int LeastText = 240;

        private static readonly Font TitleFont = new Font("Segoe UI", 10F, FontStyle.Bold);
        private static readonly Font TextFont = new Font("Segoe UI", 9F);

        private readonly Button[] _buttons;
        private Button[] _shown;
        private string _title, _text;
        private int _step;
        private string _result = "";
        private StatusTone _tone;

        /// <param name="step">Its number among the page's steps, or 0.</param>
        public ActionCard(string title, string text, int step = 0, params Button[] buttons)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            _title = title;
            _text = text;
            _step = step;
            _buttons = _shown = buttons;
            Controls.AddRange(buttons);
        }

        /// <summary>
        /// Its buttons are in its bottom right corner, where the last of them stays as its text and the others change.
        /// </summary>
        public bool ButtonsInCorner { get; set; }

        /// <summary>Has it say the next of several steps, with the buttons for that: some of those it was made with.</summary>
        public void Say(string title, string text, int step, params Button[] buttons)
        {
            _title = title;
            _text = text;
            _step = step;
            _shown = buttons;
            foreach (var button in _buttons)
                button.Visible = buttons.Contains(button);
            LayOut();
        }

        /// <summary>A button as wide as the cards' others.</summary>
        public static T Button<T>(string text, Action click) where T : MyButton, new()
        {
            var button = new T {Text = text, Font = TextFont, Size = new Size(120, 28)};
            button.Click += (s, e) => click();
            return button;
        }

        /// <summary>How it went, under what it does; empty for nothing.</summary>
        public void SetResult(string result, StatusTone tone = StatusTone.Done)
        {
            if (_result == (result ?? "") && _tone == tone)
                return;
            _result = result ?? "";
            _tone = tone;
            LayOut();
        }

        // it can be another height now
        private void LayOut()
        {
            PerformLayout();
            CardPage.LayOutAround(this);
            Invalidate();
        }

        /// <summary>
        /// The color it is outlined and tinted in, for one that comes only when something has to be done (the accent) or is
        /// wrong (the error's); null for a plain one.
        /// </summary>
        public Func<Color> Tint { get; set; }

        // its buttons' corners show what is under them
        public override Color BackColor
        {
            get { return Tint == null ? ThemeManager.ControlBGColor : Look.Blend(Parent?.BackColor ?? Look.Page, Tint(), 0.16); }
            set { }
        }

        private int TextLeft => Pad + (_step > 0 ? StepRoom : 0);

        private int ButtonsWidth => _shown.Sum(a => a.Width) + Gap * Math.Max(0, _shown.Length - 1);

        private bool Beside(int width)
        {
            return _shown.Length > 0 && !ButtonsInCorner && width - TextLeft - Pad * 2 - ButtonsWidth >= LeastText;
        }

        private int TextWidth(int width)
        {
            return width - TextLeft - Pad - (Beside(width) ? ButtonsWidth + Pad : 0);
        }

        private int TextHeight(int width)
        {
            int wide = TextWidth(width);
            int high = TitleFont.Height + 3 + CardText.Measure(_text, TextFont, wide);
            return _result.Length == 0 ? high : high + 8 + CardText.Measure(_result, TextFont, wide);
        }

        public int HeightFor(int width)
        {
            int text = TextHeight(width), buttons = _shown.Length > 0 ? _shown[0].Height : 0;
            return Pad * 2 + (Beside(width) || buttons == 0 ? Math.Max(text, buttons) : text + Pad + buttons);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            bool beside = Beside(Width);
            int x = beside || ButtonsInCorner ? Width - Pad - ButtonsWidth : TextLeft;
            foreach (var button in _shown)
            {
                button.Location = new Point(x, beside ? (Height - button.Height) / 2 : Height - Pad - button.Height);
                x += button.Width + Gap;
            }
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            Invalidate();
        }

        // a card's shape: rounded, in the controls' color, with a faint edge, unless given others
        internal static Color PaintCard(Graphics g, Control card, Color? edge = null, Color? color = null)
        {
            var back = color ?? ThemeManager.ControlBGColor;
            g.Clear(card.Parent?.BackColor ?? ThemeManager.BGColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = LogStyle.Rounded(new RectangleF(0.5f, 0.5f, card.Width - 1, card.Height - 1), 8))
            using (var fill = new SolidBrush(back))
            using (var line = new Pen(edge ?? LogStyle.Blend(back, ThemeManager.TextColor, 0.12)))
            {
                g.FillPath(fill, path);
                g.DrawPath(line, path);
            }

            return back;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var back = PaintCard(g, this, Tint?.Invoke(), BackColor);
            var ink = LogStyle.Blend(back, ThemeManager.TextColor, Enabled ? 1 : 0.45);
            int x = TextLeft, y = Pad, wide = TextWidth(Width);

            if (_step > 0)
                Look.DrawStep(g, new Point(Pad, Pad - 3), _step, back, Enabled);

            TextRenderer.DrawText(g, _title, TitleFont, new Rectangle(x, y, wide, TitleFont.Height), ink, CardText.Wrapped);
            y += TitleFont.Height + 3;
            int high = CardText.Measure(_text, TextFont, wide);
            TextRenderer.DrawText(g, _text, TextFont, new Rectangle(x, y, wide, high), LogStyle.Blend(back, ink, 0.75),
                CardText.Wrapped);
            if (_result.Length == 0)
                return;

            y += high + 8;
            TextRenderer.DrawText(g, _result, TextFont, new Rectangle(x, y, wide, Height - y),
                _tone == StatusTone.Error ? LogStyle.Error : _tone == StatusTone.Warning ? LogStyle.Warning : LogStyle.AccentOn(back),
                CardText.Wrapped);
        }
    }
}
