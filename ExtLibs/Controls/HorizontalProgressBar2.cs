using System;
using System.Collections.Generic;
using System.Linq;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Text;
using System.Windows.Forms;
using AGaugeApp;
using System.IO.Ports;
using System.Threading;


using System.Security.Cryptography.X509Certificates;

using System.Net;
using System.Net.Sockets;
using System.Xml; // config file
using System.Runtime.InteropServices; // dll imports
using log4net;

using MissionPlanner;
using System.Reflection;

using System.IO;

using System.Drawing.Drawing2D;

namespace MissionPlanner.Controls
{
    public class HorizontalProgressBar2:  BSE.Windows.Forms.ProgressBar
    {
        private string m_Text;
        int offset = 0;
        int _min = 0;
        int _max = 0;
        int _value = 0;
        public bool reverse = false;
        int displayvalue = 0;
        bool _drawlabel = true;

        [System.ComponentModel.Browsable(true),
System.ComponentModel.Category("Mine"),
System.ComponentModel.Description("draw text under Bar")]
        public bool DrawLabel
        {
            get
            {
                return _drawlabel;
            }
            set
            {
                _drawlabel = value;
            }
        }

        public HorizontalProgressBar2()
        {
            this.SetStyle(
    ControlStyles.ResizeRedraw |
    ControlStyles.OptimizedDoubleBuffer |
    ControlStyles.AllPaintingInWmPaint |
    ControlStyles.SupportsTransparentBackColor |
    ControlStyles.UserPaint, true);
        }

        public new int Value
        {
            get { return _value; }
            set
            {
                if (displayvalue == value)
                    return;
                _value = value;
                displayvalue = _value;

                if (reverse)
                {
                    int dif = _value - Minimum;
                    _value = Maximum - dif;
                }

                int ans = _value + offset;
                if (ans <= base.Minimum)
                {
                    ans = base.Minimum + 1; // prevent an exception for the -1 hack
                }
                else if (ans >= base.Maximum)
                {
                    ans = base.Maximum;
                }

                base.Value = ans;

                this.Invalidate();

                if (this.DesignMode) return;
            }
        }

        public new int Minimum
        {
            get { return _min; }
            set
            {
                _min = value;
                if (_min < 0)
                {
                    base.Minimum = 0; offset = (_max - value) / 2; base.Maximum = _max - value;
                }
                else
                {
                    base.Minimum = value;
                }
            }
        }

        public new int Maximum { get { return _max; } set { _max = value; base.Maximum = value; } }

        [System.ComponentModel.Browsable(true),
System.ComponentModel.Category("Mine"),
System.ComponentModel.Description("Text under Bar")]
        public string Label
        {
            get
            {
                return m_Text;
            }
            set
            {
                if (m_Text != value)
                {
                    m_Text = value;
                }
            }
        }

             [System.ComponentModel.Browsable(true),
System.ComponentModel.Category("Mine"),
System.ComponentModel.Description("values scaled for display")]
        public float DisplayScale
        {
            get { return _displayscale; }
            set { _displayscale = value; }
        }

        private float _displayscale = 1;

        private static readonly StringFormat standing = new StringFormat(StringFormatFlags.DirectionVertical)
            { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };

        /// <summary>Whether it stands, filled from its foot.</summary>
        protected virtual bool Upright => false;

        // reversed, it is filled from its other end
        private double Part(int value)
        {
            double part = (value - Minimum) / (double)Math.Max(1, Maximum - Minimum);
            return reverse ? 1 - part : part;
        }

        protected override void OnResize(EventArgs e)
        {
            //base.Width = this.Width;
            //base.Height = this.Height - 30;
            base.OnResize(e);
        }

        private int _minline, _maxline;

        /// <summary>The limits marked on it, both 0 for none.</summary>
        public int minline { get { return _minline; } set { SetLimit(ref _minline, value); } }
        public int maxline { get { return _maxline; } set { SetLimit(ref _maxline, value); } }

        private void SetLimit(ref int limit, int value)
        {
            if (limit == value)
                return;
            limit = value;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var r = ClientRectangle;
            double at = Part(displayvalue);
            Flat.DrawBar(g, r, reverse ? at : 0, reverse ? 1 : at, BackgroundColor, ValueColor, Upright);

            if (minline != 0 && maxline != 0)
            {
                Flat.DrawLimit(g, r, Part(minline), reverse, (minline * _displayscale).ToString(), Font, ForeColor, Upright);
                Flat.DrawLimit(g, r, Part(maxline), !reverse, (maxline * _displayscale).ToString(), Font, ForeColor, Upright);
            }

            if (!DrawLabel)
                return;

            var text = (Translations.Of(m_Text) + "  " + (displayvalue * _displayscale).ToString()).Trim();
            if (Width < Height)
            {
                using (var brush = new SolidBrush(ForeColor))
                    g.DrawString(text, Font, brush, r, standing);
            }
            else
            {
                Flat.DrawText(g, text, Font, ForeColor, r);
            }
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
        }
    }
}
