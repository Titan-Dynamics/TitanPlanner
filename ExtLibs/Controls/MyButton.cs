using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Windows.Forms;


namespace MissionPlanner.Controls
{
    /// <summary>The way a MyButton's drawn arrow points (MyButton.Arrow).</summary>
    public enum ButtonArrow
    {
        None,
        Left,
        Right,
        Up,
        Down
    }

    public class MyButton : Button
    {
        bool _mouseover = false;
        bool _mousedown = false;

        internal Color _BGGradTop;
        internal Color _BGGradBot;
        internal Color _TextColor;
        internal Color _TextColorNotEnabled;
        internal Color _Outline;
        internal Color _ColorNotEnabled;
        internal Color _ColorMouseOver;
        internal Color _ColorMouseDown;

        bool inOnPaint = false;

        [System.ComponentModel.Browsable(true), System.ComponentModel.Category("Colors")]
        [DefaultValue(typeof(Color), "0x94, 0xc1, 0x1f")]
        public Color BGGradTop { get { return _BGGradTop; } set { _BGGradTop = value; this.Invalidate(); } }
        [System.ComponentModel.Browsable(true), System.ComponentModel.Category("Colors")]
        [DefaultValue(typeof(Color), "0xcd, 0xe2, 0x96")]
        public Color BGGradBot { get { return _BGGradBot; } set { _BGGradBot = value; this.Invalidate(); } }
        [System.ComponentModel.Browsable(true), System.ComponentModel.Category("Colors")]
        [DefaultValue(typeof(Color), "73, 0x2b, 0x3a, 0x03")]
        public Color ColorNotEnabled { get { return _ColorNotEnabled; } set { _ColorNotEnabled = value; this.Invalidate(); } }
        [System.ComponentModel.Browsable(true), System.ComponentModel.Category("Colors")]
        [DefaultValue(typeof(Color), "73, 0x2b, 0x3a, 0x03")]
        public Color ColorMouseOver { get { return _ColorMouseOver; } set { _ColorMouseOver = value; this.Invalidate(); } }
        [System.ComponentModel.Browsable(true), System.ComponentModel.Category("Colors")]
        [DefaultValue(typeof(Color), "150, 0x2b, 0x3a, 0x03")]
        public Color ColorMouseDown { get { return _ColorMouseDown; } set { _ColorMouseDown = value; this.Invalidate(); } }

        // i want to ignore forecolor
        [System.ComponentModel.Browsable(true), System.ComponentModel.Category("Colors")]
        [DefaultValue(typeof(Color), "0x40, 0x57, 0x04")]
        public Color TextColor { get { return _TextColor; } set { _TextColor = value; this.Invalidate(); } }
        [System.ComponentModel.Browsable(true), System.ComponentModel.Category("Colors")]
        public Color TextColorNotEnabled { get { return (_TextColorNotEnabled.IsEmpty) ? _TextColor : _TextColorNotEnabled; } set { _TextColorNotEnabled = value; this.Invalidate(); } }
        [System.ComponentModel.Browsable(true), System.ComponentModel.Category("Colors")]
        [DefaultValue(typeof(Color), "0x79, 0x94, 0x29")]
        public Color Outline { get { return _Outline; } set { _Outline = value; this.Invalidate(); } }

        [System.ComponentModel.Browsable(true), System.ComponentModel.Category("Behavior")]
        [DefaultValue(false)]
        public bool IgnoreTheme { get; set; } = false;

        private ButtonArrow _arrow = ButtonArrow.None;

        /// <summary>
        /// Draws an arrow pointing this way, in the text color, instead of the text. Font arrows (◄ ►) are a few jagged
        /// pixels on a small button and differ from font to font.
        /// </summary>
        [System.ComponentModel.Browsable(true), System.ComponentModel.Category("Appearance")]
        [DefaultValue(ButtonArrow.None)]
        public ButtonArrow Arrow { get { return _arrow; } set { _arrow = value; this.Invalidate(); } }

        protected override Size DefaultSize => base.DefaultSize;

        public MyButton()
        {
            _BGGradTop = Color.FromArgb(0x94, 0xc1, 0x1f);
            _BGGradBot = Color.FromArgb(0xcd, 0xe2, 0x96);
            _TextColor = Color.FromArgb(0x40, 0x57, 0x04);
            _Outline = Color.FromArgb(0x79, 0x94, 0x29);
            _ColorNotEnabled = Color.FromArgb(73, 0x2b, 0x3a, 0x03);
            _ColorMouseOver = Color.FromArgb(73, 0x2b, 0x3a, 0x03);
            _ColorMouseDown = Color.FromArgb(150, 0x2b, 0x3a, 0x03);
        }

        protected override void OnPaint(PaintEventArgs pevent)
        {
            //base.OnPaint(pevent);

            if (inOnPaint)
                return;

            inOnPaint = true;

            try
            {
                Graphics gr = pevent.Graphics;

                gr.Clear(Flat.Behind(this));

                PaintButton(gr, ClientRectangle, Flat.Behind(this), _mouseover, _mousedown);

                // where the keyboard got to it, as Tab does
                if (Focused && ShowFocusCues)
                    Flat.DrawEdge(gr, Rectangle.Inflate(ClientRectangle, -2, -2), FocusColor);
            }
            catch { }

            inOnPaint = false;
        }

        /// <summary>
        /// Draws the button somewhere else, as it would look there: for what draws its own buttons (the PLAN map's) to have
        /// them as the rest of the app's, with this one hidden to hold the text, colors and whether it is enabled.
        /// </summary>
        /// <param name="back">What it is on there, if that isn't what this one is on.</param>
        public void DrawAt(Graphics g, Rectangle bounds, bool hover, bool pressed, Color? back = null)
        {
            var state = g.Save();
            try
            {
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.SystemDefault;
                PaintButton(g, bounds, back ?? Flat.Behind(this), hover, pressed);
            }
            finally
            {
                g.Restore(state);
            }
        }

        /// <summary>One of less weight, beside the one thing to do: a chip of what it is on.</summary>
        public bool Quiet { get; set; }

        /// <summary>The color of the line in it that shows it has the keyboard.</summary>
        protected virtual Color FocusColor => TextColor;

        /// <summary>What is drawn round it, or nothing (empty): a button that waits for a key or a click has it.</summary>
        protected virtual Color EdgeColor => Color.Empty;

        /// <summary>Draws it in a rectangle, as it is when it isn't enabled, is under the pointer or is pressed.</summary>
        protected virtual void PaintButton(Graphics gr, Rectangle bounds, Color back, bool mouseover, bool mousedown)
        {
            if (Quiet && Enabled)
            {
                var on = Flat.InkOn(back);
                Flat.FillFace(gr, bounds, mousedown ? BGGradTop : mouseover ? Flat.Blend(back, BGGradTop, 0.22) : Flat.Blend(back, on, 0.09));
                Flat.DrawText(gr, Flat.Caption(Text), Font, mousedown ? TextColor : Flat.Blend(back, on, 0.92), bounds, pad: 3);
                return;
            }

            // flat, in the top one of its colors
            var ink = Flat.DrawButton(gr, bounds, _arrow == ButtonArrow.None ? Flat.Caption(this.Text) : null, this.Font, BGGradTop,
                TextColor, back, mouseover, mousedown, Enabled);
            if (_arrow != ButtonArrow.None)
                Flat.DrawArrow(gr, ink, bounds.X + bounds.Width / 2f, bounds.Y + bounds.Height / 2f, _arrow,
                    Math.Max(2.5f, Math.Min(5, Math.Min(bounds.Width, bounds.Height) / 4f)));
            if (!EdgeColor.IsEmpty)
                Flat.DrawEdge(gr, bounds, EdgeColor, 2);
        }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
        }

        protected override void OnPaintBackground(PaintEventArgs pevent)
        {
            //base.OnPaintBackground(pevent);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            _mouseover = true;
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _mouseover = false;
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs mevent)
        {
            _mousedown = true;
            base.OnMouseDown(mevent);
        }

        protected override void OnMouseUp(MouseEventArgs mevent)
        {
            _mousedown = false;
            base.OnMouseUp(mevent);
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
        }
    }
}
