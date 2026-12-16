using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MissionPlanner.Utilities.Tests
{
    /// <summary>The mission's length and how far along it the vehicle is, as the DATA map's progress has them.</summary>
    [TestClass]
    public class MissionProgressTests
    {
        private const double MetersPerDegree = 6371000 * Math.PI / 180;
        private static readonly PointLatLngAlt Home = new PointLatLngAlt(34, -118, 600);

        private static Locationwp North(double meters, MAVLink.MAV_CMD command = MAVLink.MAV_CMD.WAYPOINT)
        {
            return new Locationwp {id = (ushort) command, lat = 34 + meters / MetersPerDegree, lng = -118, alt = 50};
        }

        private static Locationwp Here(MAVLink.MAV_CMD command)
        {
            return new Locationwp {id = (ushort) command, alt = 50};
        }

        private static readonly List<Locationwp> Mission = new List<Locationwp>
        {
            Here(MAVLink.MAV_CMD.TAKEOFF), North(100), North(5000, MAVLink.MAV_CMD.DO_SET_ROI), North(300),
            North(4000, MAVLink.MAV_CMD.DO_LAND_START), North(600), Here(MAVLink.MAV_CMD.RETURN_TO_LAUNCH)
        };

        [TestMethod]
        public void EachLegIsFromThePointBefore()
        {
            double along;
            var legs = MissionProgress.Legs(Home, Mission, 4, out along);
            CollectionAssert.AreEqual(new[] {0.0, 100, 200, 300, 600}, legs.Select(a => Math.Round(a / 5) * 5).ToArray());
            Assert.AreEqual(300, along, 2);
        }

        [TestMethod]
        public void AWaypointWithoutAPositionIsAtTheLastPoint()
        {
            double along;
            MissionProgress.Legs(Home, Mission, 1, out along);
            Assert.AreEqual(0, along, 0);
            MissionProgress.Legs(Home, Mission, 3, out along);
            Assert.AreEqual(100, along, 1);
            MissionProgress.Legs(Home, Mission, 7, out along);
            Assert.AreEqual(1200, along, 5);
        }

        [TestMethod]
        public void WithoutHomeItStartsAtTheFirstPoint()
        {
            double along;
            var legs = MissionProgress.Legs(new PointLatLngAlt(), Mission, 6, out along);
            CollectionAssert.AreEqual(new[] {0.0, 200, 300}, legs.Select(a => Math.Round(a / 5) * 5).ToArray());
            Assert.AreEqual(500, along, 3);
            Assert.AreEqual(0, MissionProgress.Legs(null, new List<Locationwp>(), 0, out along).Count);
        }
    }
}
