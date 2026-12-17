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
    public class HorizontalProgressBar : ProgressBar
    {
        private string m_Text;
        int _min = 0;
        int _max = 0;
        int _value = 0;
        bool ctladded = false;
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
                if (_drawlabel == false)
                {
                    if (this.Parent != null && ctladded == true)
                    {
                        this.Parent.Controls.Remove(lbl);
                        this.Parent.Controls.Remove(lbl1);
                    }
                    ctladded = true;
                }
            }
        }
        System.Windows.Forms.Label lbl1 = new System.Windows.Forms.Label();
        System.Windows.Forms.Label lbl = new System.Windows.Forms.Label();


        public HorizontalProgressBar()
            : base()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw, true);
            drawlbl();
            Maximum = 100;
            Minimum = 0;
        }

        private Color _backgroundColor, _valueColor;

        /// <summary>What the rest of it is in; the theme gives it.</summary>
        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Color BackgroundColor
        {
            get { return _backgroundColor.IsEmpty ? Flat.Blend(Flat.Behind(this), Flat.InkOn(Flat.Behind(this)), 0.08) : _backgroundColor; }
            set
            {
                if (_backgroundColor == value)
                    return;
                _backgroundColor = value;
                Invalidate();
            }
        }

        /// <summary>What it is filled in; the theme gives it.</summary>
        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Color ValueColor
        {
            get { return _valueColor.IsEmpty ? ForeColor : _valueColor; }
            set
            {
                if (_valueColor == value)
                    return;
                _valueColor = value;
                Invalidate();
            }
        }

        // drawn here, so Windows isn't told it: its own would glide there, drawing over and over
        public new int Value
        {
            get { return _value; }
            set
            {
                if (_value == value)
                    return;

                _value = value;

                drawlbl();
                Invalidate();

                if (this.Parent != null && ctladded == false)
                {
                    this.Parent.Controls.Add(lbl);
                    this.Parent.Controls.Add(lbl1);
                    ctladded = true;
                }
            }
        }

        [System.ComponentModel.Browsable(true), DefaultValue(0)]
        public new int Minimum
        {
            get { return _min; }
            set
            {
                _min = value;
                Invalidate();

                if (this.DesignMode) return;

                if (this.Parent != null && ctladded == false)
                {
                    this.Parent.Controls.Add(lbl);
                    this.Parent.Controls.Add(lbl1);
                    ctladded = true;
                }
            }
        }

        [System.ComponentModel.Browsable(true), DefaultValue(100)]
        public new int Maximum { get { return _max; } set { _max = value; Invalidate(); } }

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
                    drawlbl();
                }
            }
        }

        private void drawlbl()
        {
            if (DrawLabel)
            {
                lbl.Location = new Point(this.Location.X, this.Location.Y + this.Height + 2);
                lbl.ClientSize = new Size(this.Width, 13);
                lbl.TextAlign = ContentAlignment.MiddleCenter;
                lbl.Text = m_Text;

                lbl1.Location = new Point(this.Location.X, this.Location.Y + this.Height + 15);
                lbl1.ClientSize = new Size(this.Width, 13);
                lbl1.TextAlign = ContentAlignment.MiddleCenter;
                lbl1.Text = Value.ToString();
            }
        }

        private int _minline, _maxline;

        /// <summary>The limits marked on it, each 0 for none.</summary>
        public int minline { get { return _minline; } set { SetLimit(ref _minline, value); } }
        public int maxline { get { return _maxline; } set { SetLimit(ref _maxline, value); } }

        private void SetLimit(ref int limit, int value)
        {
            if (limit == value)
                return;
            limit = value;
            Invalidate();
        }

        /// <summary>Whether it stands, filled from its foot.</summary>
        protected virtual bool Upright => false;

        private double Part(int value)
        {
            return (value - Minimum) / (double)Math.Max(1, Maximum - Minimum);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var ink = Parent?.ForeColor ?? Flat.InkOn(Flat.Behind(this));
            Flat.DrawBar(e.Graphics, ClientRectangle, 0, Part(Value), BackgroundColor, ValueColor, Upright);
            if (minline != 0)
                Flat.DrawLimit(e.Graphics, ClientRectangle, Part(minline), false, minline.ToString(), Font, ink, Upright);
            if (maxline != 0)
                Flat.DrawLimit(e.Graphics, ClientRectangle, Part(maxline), true, maxline.ToString(), Font, ink, Upright);
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
        }
    }
}
