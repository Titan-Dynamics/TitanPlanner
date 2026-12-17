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
    /// narrow. It can be a numbered step, and have a line on how it went (<see cref="SetResult"/>).
    /// </summary>
    public sealed class ActionCard : Control, ICardRow
    {
        private const int Pad = 16;
        private const int Gap = 8;
        private const int Badge = 26;
        private const int BadgeRoom = Badge + 14;
        // the least room for the text beside the buttons
        private const int LeastText = 240;

        private static readonly Font TitleFont = new Font("Segoe UI", 10F, FontStyle.Bold);
        private static readonly Font TextFont = new Font("Segoe UI", 9F);

        private readonly string _title, _text;
        private readonly int _step;
        private readonly Button[] _buttons;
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
            _buttons = buttons;
            Controls.AddRange(buttons);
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
            _result = result ?? "";
            _tone = tone;
            // it can be another height now
            for (var parent = Parent; parent is CardGrid || parent is CardPage; parent = parent.Parent)
                parent.PerformLayout();
            Invalidate();
        }

        // its buttons' corners show what is under them
        public override Color BackColor
        {
            get { return ThemeManager.ControlBGColor; }
            set { }
        }

        private int TextLeft => Pad + (_step > 0 ? BadgeRoom : 0);

        private int ButtonsWidth => _buttons.Sum(a => a.Width) + Gap * Math.Max(0, _buttons.Length - 1);

        private bool Beside(int width)
        {
            return _buttons.Length > 0 && width - TextLeft - Pad * 2 - ButtonsWidth >= LeastText;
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
            int text = TextHeight(width), buttons = _buttons.Length > 0 ? _buttons[0].Height : 0;
            return Pad * 2 + (Beside(width) || buttons == 0 ? Math.Max(text, buttons) : text + Pad + buttons);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            bool beside = Beside(Width);
            int x = beside ? Width - Pad - ButtonsWidth : TextLeft;
            foreach (var button in _buttons)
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
            var back = PaintCard(g, this);
            var ink = LogStyle.Blend(back, ThemeManager.TextColor, Enabled ? 1 : 0.45);
            int x = TextLeft, y = Pad, wide = TextWidth(Width);

            if (_step > 0)
            {
                var badge = new Rectangle(Pad, Pad - 3, Badge, Badge);
                using (var fill = new SolidBrush(Enabled ? MapButton.Accent : LogStyle.Blend(back, ink, 0.3)))
                    g.FillEllipse(fill, badge);
                TextRenderer.DrawText(g, _step.ToString(), TitleFont, badge, Enabled ? LogStyle.OnAccent : back,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }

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
