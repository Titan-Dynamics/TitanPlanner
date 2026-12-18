using System;
using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MissionPlanner.Utilities.Tests
{
    /// <summary>Where a waypoint added above or below an item of a mission goes.</summary>
    [TestClass]
    public class NewWaypointTests
    {
        private const double MetersPerDegree = 6371000 * Math.PI / 180;
        private static readonly PointLatLngAlt Home = new PointLatLngAlt(34, -118, 600);

        // meters north of home
        private static Locationwp North(double meters, MAVLink.MAV_CMD command = MAVLink.MAV_CMD.WAYPOINT)
        {
            return new Locationwp {id = (ushort) command, lat = 34 + meters / MetersPerDegree, lng = -118, alt = 50};
        }

        private static Locationwp Here(MAVLink.MAV_CMD command)
        {
            return new Locationwp {id = (ushort) command, alt = 50};
        }

        // how far north of home a place is, in meters
        private static double NorthOf(PointLatLngAlt place)
        {
            Assert.IsNotNull(place);
            Assert.AreEqual(-118, place.Lng, 1e-9);
            return (place.Lat - 34) * MetersPerDegree;
        }

        [TestMethod]
        public void BetweenTwoWaypointsItIsHalfway()
        {
            var mission = new List<Locationwp> {North(100), North(300)};
            Assert.AreEqual(200, NorthOf(NewWaypoint.Place(mission, 1, Home)), 0.01);
        }

        [TestMethod]
        public void BeforeTheFirstItIsHalfwayFromHome()
        {
            var mission = new List<Locationwp> {Here(MAVLink.MAV_CMD.TAKEOFF), North(100), North(300)};
            // above the takeoff and below it, as a takeoff is where the vehicle is
            Assert.AreEqual(50, NorthOf(NewWaypoint.Place(mission, 0, Home)), 0.01);
            Assert.AreEqual(50, NorthOf(NewWaypoint.Place(mission, 1, Home)), 0.01);
        }

        [TestMethod]
        public void ItemsOffTheWayAreLeftOut()
        {
            // a region of interest and a landing's start aren't where the vehicle goes, nor is a speed change anywhere
            var mission = new List<Locationwp>
            {
                North(100), North(5000, MAVLink.MAV_CMD.DO_SET_ROI), Here(MAVLink.MAV_CMD.DO_CHANGE_SPEED),
                North(4000, MAVLink.MAV_CMD.DO_LAND_START), North(300)
            };
            for (int at = 1; at <= 4; at++)
                Assert.AreEqual(200, NorthOf(NewWaypoint.Place(mission, at, Home)), 0.01, "at " + at);
        }

        [TestMethod]
        public void AReturnToLaunchIsAtHome()
        {
            var mission = new List<Locationwp> {North(100), North(300), Here(MAVLink.MAV_CMD.RETURN_TO_LAUNCH)};
            Assert.AreEqual(150, NorthOf(NewWaypoint.Place(mission, 2, Home)), 0.01);
        }

        [TestMethod]
        public void PastTheLastItGoesOnByHalfTheLastLeg()
        {
            var mission = new List<Locationwp> {North(100), North(300)};
            Assert.AreEqual(400, NorthOf(NewWaypoint.Place(mission, 2, Home)), 0.01);
            // with one waypoint, the leg from home
            Assert.AreEqual(150, NorthOf(NewWaypoint.Place(new List<Locationwp> {North(100)}, 1, Home)), 0.01);
        }

        [TestMethod]
        public void WithoutHomeBeforeTheFirstGoesBackByHalfTheFirstLeg()
        {
            var mission = new List<Locationwp> {North(100), North(300)};
            Assert.AreEqual(0, NorthOf(NewWaypoint.Place(mission, 0, null)), 0.01);
        }

        [TestMethod]
        public void NowhereWithNothingToGoBy()
        {
            Assert.IsNull(NewWaypoint.Place(new List<Locationwp>(), 0, null));
            Assert.IsNull(NewWaypoint.Place(new List<Locationwp> {Here(MAVLink.MAV_CMD.TAKEOFF)}, 1, null));
            // one place, and none to go on from
            Assert.IsNull(NewWaypoint.Place(new List<Locationwp> {North(100)}, 1, null));
        }
    }
}
