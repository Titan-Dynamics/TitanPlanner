using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using GMap.NET;
using GMap.NET.Projections;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MissionPlanner.Utilities.Tests
{
    /// <summary>Zooming a map to points so that they are in the part of it nothing is drawn over.</summary>
    [TestClass]
    public class MapFitTests
    {
        private static readonly PureProjection Mercator = MercatorProjection.Instance;
        private static readonly Size Map = new Size(1500, 700);
        // over a terrain profile
        private static readonly Rectangle Clear = Rectangle.FromLTRB(40, 90, 1400, 490);

        private static readonly PointLatLng[] Mission =
        {
            new PointLatLng(34.984, -117.863), new PointLatLng(34.990, -117.858), new PointLatLng(34.991, -117.848),
            new PointLatLng(34.984, -117.843)
        };

        private static List<PointF> Fitted(PointLatLng[] points, Rectangle area, double bearing, out double zoom)
        {
            PointLatLng center;
            Assert.IsTrue(MapFit.Fit(Mercator, points, Map, area, bearing, 4, 20, out zoom, out center));
            double z = zoom;
            return points.Select(a => MapFit.OnMap(Mercator, a, center, z, Map, bearing)).ToList();
        }

        [TestMethod]
        public void TheyFillTheClearPartAndAreInItsMiddle()
        {
            foreach (var bearing in new[] {0.0, 30, 90, 200})
            {
                double zoom;
                var on = Fitted(Mission, Clear, bearing, out zoom);
                Assert.IsTrue(on.All(a => a.X >= Clear.Left - 2 && a.X <= Clear.Right + 2 && a.Y >= Clear.Top - 2 &&
                                          a.Y <= Clear.Bottom + 2), "in it at " + bearing);
                float left = on.Min(a => a.X), right = on.Max(a => a.X), top = on.Min(a => a.Y), bottom = on.Max(a => a.Y);
                Assert.AreEqual((Clear.Left + Clear.Right) / 2f, (left + right) / 2, 3);
                Assert.AreEqual((Clear.Top + Clear.Bottom) / 2f, (top + bottom) / 2, 3);
                // to a tenth of a level
                Assert.IsTrue((right - left) * 1.08 >= Clear.Width || (bottom - top) * 1.08 >= Clear.Height, "filled at " + bearing);
            }
        }

        [TestMethod]
        public void LessRoomIsFurtherOut()
        {
            double all, some;
            Fitted(Mission, new Rectangle(0, 0, Map.Width, Map.Height), 0, out all);
            Fitted(Mission, Rectangle.FromLTRB(40, 90, 1400, 240), 0, out some);
            Assert.IsTrue(some < all);
        }

        [TestMethod]
        public void OnePointIsNoCloserThanTheMost()
        {
            double zoom;
            var on = Fitted(Mission.Take(1).ToArray(), Clear, 0, out zoom);
            Assert.AreEqual(20, zoom);
            Assert.AreEqual(Clear.Top + Clear.Height / 2f, on[0].Y, 2);

            var center = MapFit.CenterOn(Mercator, Mission[1], 17.5, Map, Clear, 45);
            var at = MapFit.OnMap(Mercator, Mission[1], center, 17.5, Map, 45);
            Assert.AreEqual(Clear.Left + Clear.Width / 2f, at.X, 2);
            Assert.AreEqual(Clear.Top + Clear.Height / 2f, at.Y, 2);
        }

        [TestMethod]
        public void NothingToFitOrNowhereToFitItIsLeftAlone()
        {
            double zoom;
            PointLatLng center;
            Assert.IsFalse(MapFit.Fit(Mercator, new PointLatLng[0], Map, Clear, 0, 4, 20, out zoom, out center));
            Assert.IsFalse(MapFit.Fit(Mercator, Mission, Map, Rectangle.Empty, 0, 4, 20, out zoom, out center));
        }
    }
}
