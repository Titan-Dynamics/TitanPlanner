using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using MissionPlanner.Utilities;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// Link Stats in small, a button as high as a field: what comes down the main link and what goes up it, a second, over
    /// the last two seconds, and its link quality, in the colors Link Stats has them (what comes down in the accent). A click
    /// opens Link Stats.
    /// </summary>
    public sealed class LinkStatsButton : Control
    {
        // how often it reads, and over how many of those the rates are
        private const int TickMs = 500, Window = 4;

        private readonly System.Windows.Forms.Timer _timer = new System.Windows.Forms.Timer {Interval = TickMs};
        private readonly long[] _down = new long[Window], _up = new long[Window];
        private MAVLinkInterface _link;
        private IDisposable _downSub, _upSub;
        private long _downNow, _upNow;
        private int _slot, _filled;
        private double _downRate, _upRate;
        private bool _hover, _pressed;

        public LinkStatsButton()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
            TabStop = false;
            _timer.Tick += (s, e) => Read();
        }

        /// <summary>The field color it is drawn in, as the boxes beside it are.</summary>
        public Func<Color> Fill { get; set; }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            // only while it shows: connected
            if (Visible)
            {
                Follow(MainV2.comPort);
                _timer.Start();
            }
            else
            {
                _timer.Stop();
                Follow(null);
            }
        }

        // the bytes of the link it shows, counted as they come and go
        private void Follow(MAVLinkInterface link)
        {
            if (link == _link)
                return;
            _downSub?.Dispose();
            _upSub?.Dispose();
            _downSub = _upSub = null;
            _link = link;
            Array.Clear(_down, 0, Window);
            Array.Clear(_up, 0, Window);
            _filled = _slot = 0;
            _downRate = _upRate = 0;
            Interlocked.Exchange(ref _downNow, 0);
            Interlocked.Exchange(ref _upNow, 0);
            if (link == null)
                return;
            _downSub = link.BytesReceived.Subscribe(bytes => Interlocked.Add(ref _downNow, bytes));
            _upSub = link.BytesSent.Subscribe(bytes => Interlocked.Add(ref _upNow, bytes));
        }

        private void Read()
        {
            // the link shown can change, as a vehicle on another one is picked
            Follow(MainV2.comPort);
            _down[_slot] = Interlocked.Exchange(ref _downNow, 0);
            _up[_slot] = Interlocked.Exchange(ref _upNow, 0);
            _slot = (_slot + 1) % Window;
            _filled = Math.Min(Window, _filled + 1);
            double seconds = _filled * TickMs / 1000.0;
            long down = 0, up = 0;
            for (int i = 0; i < Window; i++)
            {
                down += _down[i];
                up += _up[i];
            }

            _downRate = down / seconds;
            _upRate = up / seconds;
            Invalidate();
        }

        /// <summary>A rate in a few characters: "214 B/s", "6.1 kB/s", "125 kB/s"; shorter, "214", "6.1k".</summary>
        public static string Rate(double bytes, bool shorter = false)
        {
            if (bytes < 1000)
                return Math.Round(bytes) + (shorter ? "" : " B/s");
            double k = bytes / 1000;
            return (k < 100 ? k.ToString("0.0") : k.ToString("0")) + (shorter ? "k" : " kB/s");
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var fill = Fill?.Invoke() ?? Look.FieldOn(Look.Behind(this));
            Look.DrawField(g, ClientRectangle, fill, _hover || _pressed, _pressed, Enabled);

            var link = _link;
            var ink = Look.Ink;
            var dim = Look.Dim(fill);
            var font = Font;

            // the link quality, in the color for how it is
            string value = null;
            var color = ink;
            if (link != null)
            {
                int quality = link.MAV.cs.linkqualitygcs;
                bool quiet = (DateTime.UtcNow - link.MAV.lastvalidpacket).TotalSeconds > 3;
                value = quiet ? "No data" : quality + "%";
                color = quiet || quality < 60 ? Look.Error : quality < 90 ? Look.Warning : Look.Good;
            }

            // what comes down (its arrow in the accent), what goes up and the link quality, spread evenly from edge to edge with
            // at least the least room between them: the rates with their units, else without, else without the quality's label,
            // else what comes down alone
            // an arrow and the label a little apart from their values
            int edge = 7, least = Math.Max(8, font.Height * 3 / 4), apart = Math.Max(3, font.Height / 3);
            var groups = new List<Group>();
            foreach (var (shorter, withLabel, withUp) in new[] {(false, true, true), (true, true, true), (true, false, true), (true, false, false)})
            {
                groups.Clear();
                groups.Add(new Group(font, apart, ("↓", Look.Accent), (Rate(_downRate, shorter), ink)));
                if (withUp)
                    groups.Add(new Group(font, apart, ("↑", dim), (Rate(_upRate, shorter), ink)));
                if (value != null)
                    groups.Add(withLabel && value.EndsWith("%")
                        ? new Group(font, apart, ("LQ", dim), (value, color))
                        : new Group(font, 0, (value, color)));
                if (Spare(groups) >= least * (groups.Count - 1))
                    break;
            }

            float gap = groups.Count > 1 ? Math.Max(0, Spare(groups)) / (float) (groups.Count - 1) : 0, x = edge;
            foreach (var group in groups)
            {
                // the last against the right edge, whatever the rounding
                int at = group == groups[groups.Count - 1] && groups.Count > 1 ? Width - edge - group.Shown : (int) Math.Round(x);
                group.Draw(g, at, Height);
                x += group.Shown + gap;
            }

            int Spare(List<Group> them) => Width - edge * 2 - them.Sum(one => one.Shown);
        }

        /// <summary>
        /// Text in a few colors, so far apart, drawn as one piece would be. TextRenderer counts room after the last letter of what
        /// it measures, some 7 px at this size, however short: a piece goes where it falls in the whole, and the whole is as wide
        /// as it shows.
        /// </summary>
        private sealed class Group
        {
            private readonly (string Text, Color Color)[] _pieces;
            private readonly int[] _at;
            private readonly Font _font;

            public Group(Font font, int apart, params (string Text, Color Color)[] pieces)
            {
                _font = font;
                _pieces = pieces;
                _at = new int[pieces.Length];
                int whole = Look.WidthOf(string.Concat(pieces.Select(p => p.Text)), font);
                for (int i = 0; i < pieces.Length; i++)
                    _at[i] = whole - Look.WidthOf(string.Concat(pieces.Skip(i).Select(p => p.Text)), font) + apart * i;
                Shown = Math.Max(0, whole - After(font) + apart * (pieces.Length - 1));
            }

            /// <summary>How wide it shows.</summary>
            public int Shown { get; }

            public void Draw(Graphics g, int x, int high)
            {
                for (int i = 0; i < _pieces.Length; i++)
                {
                    var piece = _pieces[i];
                    TextRenderer.DrawText(g, piece.Text, _font, new Rectangle(x + _at[i], 0, Look.WidthOf(piece.Text, _font) + 2, high),
                        piece.Color, Look.OneLine);
                }
            }

            // the room TextRenderer counts after the last letter: a letter measured alone, less what it adds to another
            private static int After(Font font)
            {
                int one = Look.WidthOf("x", font);
                return Math.Max(0, 2 * one - Look.WidthOf("xx", font));
            }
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
            _hover = _pressed = false;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left)
                return;
            _pressed = true;
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            _pressed = false;
            Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _timer.Dispose();
                Follow(null);
            }

            base.Dispose(disposing);
        }
    }
}
