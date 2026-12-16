using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;
using GMap.NET;
using GMap.NET.WindowsForms;
using log4net;
using MissionPlanner.Utilities.nfz;

namespace MissionPlanner.NoFly
{
    /// <summary>
    /// The US TFRs (<see cref="USTFR"/>) on a map: red while in effect, orange while scheduled, gone once over. It asks
    /// for them while the map is over the US and they are due, and redraws as they or the time change. All of it is on
    /// the map's thread but the asking.
    /// </summary>
    public sealed class TfrLayer
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        // soon after the start, then as often as an area's color can be out of date
        private const int FirstMs = 5000;
        private const int EveryMs = 30000;

        // shared by the areas: a polygon's own default pen is every polygon's
        private readonly Pen _inEffectPen = new Pen(Color.Red, 3) {LineJoin = LineJoin.Round};
        private readonly Pen _scheduledPen = new Pen(Color.Orange, 3) {LineJoin = LineJoin.Round};
        private readonly Brush _inEffectFill = new SolidBrush(Color.FromArgb(30, Color.Red));
        private readonly Brush _scheduledFill = new SolidBrush(Color.FromArgb(30, Color.Orange));

        private readonly GMapControl _map;
        private readonly GMapOverlay _overlay;
        private readonly Timer _timer = new Timer {Interval = FirstMs};
        private List<(USTFR.Area Area, bool InEffect)> _drawn = new List<(USTFR.Area, bool)>();
        private bool _refreshing;

        public TfrLayer(GMapControl map, GMapOverlay overlay)
        {
            _map = map;
            _overlay = overlay;
            _map.Disposed += (s, e) => _timer.Dispose();
            _timer.Tick += (s, e) =>
            {
                _timer.Interval = EveryMs;
                Update();
            };
            _timer.Start();
        }

        /// <summary>Draws the TFRs as they are now (none with their setting off), and asks for them if they are due.</summary>
        public async void Update()
        {
            try
            {
                Draw();
                if (_refreshing || !MainV2.ShowTFR || !USTFR.Due(DateTime.UtcNow) ||
                    !USTFR.Covers(_map.Position.Lat, _map.Position.Lng))
                    return;

                _refreshing = true;
                try
                {
                    await Task.Run(() => USTFR.Refresh());
                }
                finally
                {
                    _refreshing = false;
                }

                if (!_map.IsDisposed)
                    Draw();
            }
            catch (Exception ex)
            {
                log.Error(ex);
            }
        }

        private void Draw()
        {
            var now = DateTime.UtcNow;
            var areas = new List<(USTFR.Area Area, bool InEffect)>();
            if (MainV2.ShowTFR)
            {
                // those in effect over those scheduled
                areas = USTFR.Notices(now).SelectMany(a => a.Areas).Where(a => !a.Over(now))
                    .Select(a => (Area: a, InEffect: a.InEffect(now))).OrderBy(a => a.InEffect).ToList();
            }

            if (areas.SequenceEqual(_drawn))
                return;

            _drawn = areas;
            _overlay.Polygons.Clear();
            foreach (var (area, inEffect) in areas)
            {
                _overlay.Polygons.Add(
                    new GMapPolygon(area.Points.Select(a => new PointLatLng(a[0], a[1])).ToList(), "TFR")
                    {
                        Stroke = inEffect ? _inEffectPen : _scheduledPen,
                        Fill = inEffect ? _inEffectFill : _scheduledFill
                    });
            }
        }
    }
}
