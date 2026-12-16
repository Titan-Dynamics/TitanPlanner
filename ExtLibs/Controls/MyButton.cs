using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Windows.Forms;


using System.Drawing.Drawing2D;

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
        /// Draws a filled triangle pointing this way, in the text colour, instead of the text. Font arrows (◄ ►) are a
        /// few jagged pixels on a small button and differ from font to font.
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

        /// <summary>Sets the colors it is about to be drawn in, for a button that has them from something else.</summary>
        protected virtual void UpdateColors()
        {
        }

        protected override void OnPaint(PaintEventArgs pevent)
        {
            //base.OnPaint(pevent);

            if (inOnPaint)
                return;

            inOnPaint = true;

            try
            {
                UpdateColors();

                Graphics gr = pevent.Graphics;

                gr.Clear(this.BackColor);

                PaintButton(gr, this.Width, this.Height, _mouseover, _mousedown);
            }
            catch { }

            inOnPaint = false;
        }

        /// <summary>
        /// Draws the button somewhere else, as it would look there: for what draws its own buttons (the PLAN map's) to have
        /// them as the rest of the app's, with this one hidden to hold the text, colors and whether it is enabled.
        /// </summary>
        public void DrawAt(Graphics g, Rectangle bounds, bool hover, bool pressed)
        {
            UpdateColors();
            var state = g.Save();
            try
            {
                g.TranslateTransform(bounds.X, bounds.Y);
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.SystemDefault;
                PaintButton(g, bounds.Width, bounds.Height, hover, pressed);
            }
            finally
            {
                g.Restore(state);
            }
        }

        private void PaintButton(Graphics gr, int buttonWidth, int buttonHeight, bool mouseover, bool mousedown)
        {
                gr.SmoothingMode = SmoothingMode.AntiAlias;

                Rectangle outside = new Rectangle(0, 0, buttonWidth, buttonHeight);

                LinearGradientBrush linear = new LinearGradientBrush(outside, BGGradTop, BGGradBot, LinearGradientMode.Vertical);

                Pen mypen = new Pen(Outline, 1);

                GraphicsPath outline = new GraphicsPath();

                float wid = 1;

                int width = buttonWidth - 1;
                int height = buttonHeight - 1;

                // tl
                outline.AddArc(0, 0, wid, wid, 180, 90);
                // top line
                outline.AddLine(wid, 0, width - wid, 0);
                // tr
                outline.AddArc(width - wid, 0, wid, wid, 270, 90);
                // br
                outline.AddArc(width - wid, height - wid, wid, wid, 0, 90);
                // bottom line
                outline.AddLine(wid, height, width - wid, height);
                // bl
                outline.AddArc(0, height - wid, wid, wid, 90, 90);
                // left line
                outline.AddLine(0, height - wid, 0, wid - wid / 2);


                gr.FillPath(linear, outline);

                gr.DrawPath(mypen, outline);

                SolidBrush mybrush = this.Enabled ? new SolidBrush(TextColor) : new SolidBrush(TextColorNotEnabled);

                if (mouseover)
                {
                    SolidBrush brush = new SolidBrush(ColorMouseOver);

                    gr.FillPath(brush, outline);
                }
                if (mousedown)
                {
                    SolidBrush brush = new SolidBrush(ColorMouseDown);

                    gr.FillPath(brush, outline);
                }

                if (!this.Enabled)
                {
                    SolidBrush brush = new SolidBrush(_ColorNotEnabled);

                    gr.FillPath(brush, outline);
                }


                if (_arrow != ButtonArrow.None)
                {
                    DrawArrow(gr, mybrush, buttonWidth, buttonHeight);
                }
                else
                {
                    StringFormat stringFormat = new StringFormat();
                    stringFormat.Alignment = StringAlignment.Center;
                    stringFormat.LineAlignment = StringAlignment.Center;

                    string display = this.Text;
                    int amppos = display.IndexOf('&');
                    if (amppos != -1)
                        display = display.Remove(amppos, 1);

                    gr.DrawString(display, this.Font, mybrush, outside, stringFormat);
                }
        }

        /// <summary>A triangle in the middle of the button, two fifths of its smaller side long.</summary>
        private void DrawArrow(Graphics gr, Brush brush, int width, int height)
        {
            float cx = width / 2f, cy = height / 2f;
            float half = Math.Min(width, height) / 5f;
            // the point sits a third of the way past the centre, so the triangle's area is centred
            float tip = half * 4 / 3f, back = half * 2 / 3f;

            PointF[] points;
            switch (_arrow)
            {
                case ButtonArrow.Left:
                    points = new[] { new PointF(cx - tip, cy), new PointF(cx + back, cy - half), new PointF(cx + back, cy + half) };
                    break;
                case ButtonArrow.Right:
                    points = new[] { new PointF(cx + tip, cy), new PointF(cx - back, cy - half), new PointF(cx - back, cy + half) };
                    break;
                case ButtonArrow.Up:
                    points = new[] { new PointF(cx, cy - tip), new PointF(cx - half, cy + back), new PointF(cx + half, cy + back) };
                    break;
                default:
                    points = new[] { new PointF(cx, cy + tip), new PointF(cx - half, cy - back), new PointF(cx + half, cy - back) };
                    break;
            }

            gr.FillPolygon(brush, points);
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
