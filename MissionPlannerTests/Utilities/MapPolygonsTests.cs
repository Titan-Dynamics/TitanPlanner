using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using GMap.NET;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MissionPlanner.Utilities.Tests
{
    [TestClass]
    public class MapPolygonsTests
    {
        private static readonly PointLatLngAlt Origin = new PointLatLngAlt(34.9840544, -117.8634203);

        // by meters east and north
        private static List<PointLatLng> Polygon(params (double East, double North)[] corners)
        {
            return corners.Select(a => (PointLatLng) Origin.newpos(90, a.East).newpos(0, a.North)).ToList();
        }

        private static readonly List<PointLatLng> Square = Polygon((0, 0), (200, 0), (200, 100), (0, 100));

        [TestMethod]
        public void ItsSizeEitherWayRound()
        {
            Assert.AreEqual(20000, MapPolygons.Area(Square), 60);
            Assert.AreEqual(20000, MapPolygons.Area(Enumerable.Reverse(Square).ToList()), 60);
            Assert.AreEqual(600, MapPolygons.Perimeter(Square), 1);
            Assert.AreEqual(0, MapPolygons.Area(new List<PointLatLng>()));
            // as it was, not closed for the sum
            Assert.AreEqual(4, Square.Count);
        }

        [TestMethod]
        public void OutAndInEitherWayRound()
        {
            foreach (var square in new[] {Square, Enumerable.Reverse(Square).ToList()})
            {
                Assert.AreEqual(220 * 120, MapPolygons.Area(MapPolygons.Offset(square, 10).Single()), 100);
                Assert.AreEqual(180 * 80, MapPolygons.Area(MapPolygons.Offset(square, -10).Single()), 60);
            }

            // nothing left
            Assert.AreEqual(0, MapPolygons.Offset(Square, -60).Count);
        }

        [TestMethod]
        public void InCanTakeItApart()
        {
            // two squares with a neck between them
            var both = Polygon((0, 0), (100, 0), (100, 45), (200, 45), (200, 0), (300, 0), (300, 100), (200, 100), (200, 55),
                (100, 55), (100, 100), (0, 100));
            Assert.AreEqual(1, MapPolygons.Offset(both, -2).Count);
            var apart = MapPolygons.Offset(both, -10);
            Assert.AreEqual(2, apart.Count);
            foreach (var part in apart)
                Assert.AreEqual(80 * 80, MapPolygons.Area(part), 40);
        }

        [TestMethod]
        public void OnASideButNotInside()
        {
            var corners = new[] {new PointF(0, 0), new PointF(100, 0), new PointF(100, 100)};
            Assert.IsTrue(MapPolygons.IsOnOutline(corners, new PointF(50, 5), 7));
            Assert.IsTrue(MapPolygons.IsOnOutline(corners, new PointF(104, -4), 7));
            // the side that closes it
            Assert.IsTrue(MapPolygons.IsOnOutline(corners, new PointF(50, 52), 7));
            Assert.IsFalse(MapPolygons.IsOnOutline(corners, new PointF(70, 30), 7));
            // past the end of a side
            Assert.IsFalse(MapPolygons.IsOnOutline(corners, new PointF(-20, 0), 7));
            Assert.IsFalse(MapPolygons.IsOnOutline(new PointF[0], new PointF(0, 0), 7));
        }

        [TestMethod]
        public void AreasAsText()
        {
            var culture = CultureInfo.GetCultureInfo("en-US");
            Assert.AreEqual("2.00 ha (4.94 acres)\n20,000 m² (215,278 ft²)", MapPolygons.AreaText(20000, culture));
            Assert.AreEqual("1,234 ha (3,049 acres)\n12,340,000 m² (132,826,526 ft²)", MapPolygons.AreaText(12340000, culture));
        }

        [TestMethod]
        public void OneInAFileAsItAlwaysWas()
        {
            var lines = MapPolygons.ToFile(new List<List<PointLatLng>> {Square}, "#saved").ToList();
            Assert.AreEqual(6, lines.Count);
            Assert.AreEqual(lines[1], lines[5]);
            CollectionAssert.AreEqual(Square, MapPolygons.FromFile(lines).Single());
            // tabs, a comment among them and what isn't a corner
            Assert.AreEqual(3, MapPolygons.FromFile(new[] {"1\t2", "# a note", "1 3", "", "x", "2 3"}).Single().Count);
            Assert.AreEqual(0, MapPolygons.FromFile(new[] {"#saved"}).Count);
        }

        [TestMethod]
        public void SeveralInAFile()
        {
            var other = Polygon((500, 0), (600, 0), (550, 80));
            var read = MapPolygons.FromFile(MapPolygons.ToFile(new List<List<PointLatLng>> {Square, other}, "#saved"));
            Assert.AreEqual(2, read.Count);
            CollectionAssert.AreEqual(Square, read[0]);
            CollectionAssert.AreEqual(other, read[1]);
        }

        [TestMethod]
        public void AFileThatIsNotOne()
        {
            Assert.ThrowsException<FormatException>(() => MapPolygons.FromFile(new[] {"hello there"}));
        }
    }
}
