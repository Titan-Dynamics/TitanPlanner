using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MissionPlanner.Utilities.Mission;

namespace MissionPlanner.Utilities.Tests
{
    /// <summary>How far and how long a mission is to fly, loiters, jumps and the ways from and to home counted.</summary>
    [TestClass]
    public class MissionEstimateTests
    {
        private const double MetersPerDegree = 6371000 * Math.PI / 180;
        private static readonly PointLatLngAlt Home = new PointLatLngAlt(0.0000001, 10, 600);

        // round a 60 m circle
        private const double Round = 2 * Math.PI * 60;

        private static Locationwp At(double east, double north, MAVLink.MAV_CMD command = MAVLink.MAV_CMD.WAYPOINT, float p1 = 0,
            float p2 = 0, float p3 = 0, float alt = 50)
        {
            return new Locationwp
            {
                id = (ushort) command, lat = north / MetersPerDegree, lng = 10 + east / MetersPerDegree, alt = alt, p1 = p1, p2 = p2,
                p3 = p3, frame = 3
            };
        }

        private static Locationwp Here(MAVLink.MAV_CMD command, float p1 = 0, float p2 = 0, float alt = 50)
        {
            return new Locationwp {id = (ushort) command, alt = alt, p1 = p1, p2 = p2, frame = 3};
        }

        private static readonly Locationwp Takeoff = Here(MAVLink.MAV_CMD.TAKEOFF), Rtl = Here(MAVLink.MAV_CMD.RETURN_TO_LAUNCH);

        // ArduPilot's defaults, but for these
        private static MissionEstimate.Vehicle Known(VehicleClass vehicleClass, params (string Name, double Value)[] param)
        {
            return MissionEstimate.Vehicle.Of(vehicleClass, 60,
                name => param.Where(a => a.Name == name).Select(a => (double?) a.Value).FirstOrDefault());
        }

        private static MissionEstimate Plane(params Locationwp[] items)
        {
            return MissionEstimate.Of(Home, items, Known(VehicleClass.Plane));
        }

        private static MissionEstimate Copter(params Locationwp[] items)
        {
            return MissionEstimate.Of(Home, items, Known(VehicleClass.Copter));
        }

        private static void IsAbout(double expected, MissionEstimate distance, MissionEstimate.Ending end = MissionEstimate.Ending.Done)
        {
            Assert.AreEqual(expected, distance.Meters, Math.Max(3, expected * 0.003));
            Assert.AreEqual(end, distance.End);
        }

        [TestMethod]
        public void FromHomeAndBackWhetherOrNotItHasATakeoff()
        {
            double there = 1000 + 1000 + Math.Sqrt(2) * 1000;
            IsAbout(there, Copter(Takeoff, At(1000, 0), At(1000, 1000), Rtl));
            IsAbout(there, Copter(At(1000, 0), At(1000, 1000), Rtl));
            // without one that is known, from the first waypoint
            IsAbout(1000, MissionEstimate.Of(new PointLatLngAlt(), new[] {At(1000, 0), At(1000, 1000), Rtl}, Known(VehicleClass.Copter)));
            IsAbout(0, Copter());
        }

        [TestMethod]
        public void HeightIsNotDistance()
        {
            IsAbout(2000, Copter(Takeoff, At(1000, 0, alt: 900), At(2000, 0, alt: 20)));
        }

        [TestMethod]
        public void ALoitersTurnsAndTheWayRoundToLeaveIt()
        {
            // into the circle's west side, five times round, and on from its east side
            IsAbout(2000 - 120 + 5.5 * Round, Plane(Takeoff, At(1000, 0, MAVLink.MAV_CMD.LOITER_TURNS, 5), At(2000, 0)));
            // at the end of the mission there is nothing to turn to
            IsAbout(1000 - 60 + 5 * Round, Plane(Takeoff, At(1000, 0, MAVLink.MAV_CMD.LOITER_TURNS, 5)));
            // a copter goes on from where it came to the circle, and stays in place without a radius
            IsAbout(1000 - 30 + 2 * 2 * Math.PI * 30 + 1030, Copter(Takeoff, At(1000, 0, MAVLink.MAV_CMD.LOITER_TURNS, 2, 0, 30), At(2000, 0)));
            IsAbout(2000, Copter(Takeoff, At(1000, 0, MAVLink.MAV_CMD.LOITER_TURNS, 2), At(2000, 0)));
        }

        [TestMethod]
        public void ALoiterForATimeIsAtTheCruiseSpeed()
        {
            // 100 s at 12 m/s is 3.18 times round, so 3.5 to leave on the far side
            var distance = Plane(Takeoff, At(1000, 0, MAVLink.MAV_CMD.LOITER_TIME, 100), At(2000, 0));
            IsAbout(2000 - 120 + 3.5 * Round, distance);
            Assert.AreEqual((2000 - 120 + 3.5 * Round) / 12, distance.Seconds, 1);

            // or the mission's: 25 m/s is 6.63
            distance = Plane(Takeoff, Here(MAVLink.MAV_CMD.DO_CHANGE_SPEED, 0, 25), At(1000, 0, MAVLink.MAV_CMD.LOITER_TIME, 100), At(2000, 0));
            IsAbout(2000 - 120 + 7.5 * Round, distance);
            Assert.AreEqual((2000 - 120 + 7.5 * Round) / 25, distance.Seconds, 1);

            // a copter waits
            distance = Copter(Takeoff, At(1000, 0, MAVLink.MAV_CMD.LOITER_TIME, 100), At(2000, 0));
            IsAbout(2000, distance);
            Assert.AreEqual(50 / 2.5 + 200 + 100, distance.Seconds, 1);
            // and a plane circles where it is for one without a position
            IsAbout(1000 + 1200, Plane(Takeoff, At(1000, 0), Here(MAVLink.MAV_CMD.LOITER_TIME, 100)));
        }

        [TestMethod]
        public void ALoiterToAHeightIsForWhatIsLeftToClimb()
        {
            // 1000 m up at 5 m/s is 200 s, or 2400 m, of which 940 are on the way
            IsAbout(940 + 2400 - 940, Plane(Takeoff, At(1000, 0, MAVLink.MAV_CMD.LOITER_TO_ALT, alt: 1050)));
            // there by the time it arrives: just the way round to leave
            IsAbout(2000 - 120 + 0.5 * Round, Plane(Takeoff, At(1000, 0, MAVLink.MAV_CMD.LOITER_TO_ALT, alt: 100), At(2000, 0)));
        }

        [TestMethod]
        public void LoitersOnTheSameCircleGoOnFromOneToTheNext()
        {
            // as an autoland's are: no leaving the first for the second
            IsAbout(2000 - 120 + 3.5 * Round, Plane(Takeoff, At(1000, 0, MAVLink.MAV_CMD.LOITER_TURNS, 1),
                At(1000, 0, MAVLink.MAV_CMD.LOITER_TURNS, 2), At(2000, 0)));
        }

        [TestMethod]
        public void JumpsAreFlownAsOftenAsTheySay()
        {
            // out to 2000, then back to 1000 and out again three times
            IsAbout(2000 + 3 * 2000 + 2000, Copter(Takeoff, At(1000, 0), At(2000, 0), Here(MAVLink.MAV_CMD.DO_JUMP, 2, 3), Rtl));
            // forever: once back, and it says so
            IsAbout(2000 + 1000, Copter(Takeoff, At(1000, 0), At(2000, 0), Here(MAVLink.MAV_CMD.DO_JUMP, 2, -1), Rtl),
                MissionEstimate.Ending.Repeating);
            // by a tag, and nowhere
            IsAbout(2000 + 2000, Copter(Takeoff, Here(MAVLink.MAV_CMD.JUMP_TAG, 7), At(1000, 0), At(2000, 0),
                Here(MAVLink.MAV_CMD.DO_JUMP_TAG, 7, 1), Here(MAVLink.MAV_CMD.DO_JUMP, 99, 1)));
        }

        [TestMethod]
        public void OneThatNeverEndsSaysSo()
        {
            IsAbout(1000 - 60 + Round, Plane(Takeoff, At(1000, 0, MAVLink.MAV_CMD.LOITER_UNLIM), At(2000, 0)),
                MissionEstimate.Ending.Circling);

            var watch = Stopwatch.StartNew();
            var items = Enumerable.Range(1, 500).Select(i => At(i * 10, 0)).Concat(new[] {Here(MAVLink.MAV_CMD.DO_JUMP, 1, 30000)});
            Assert.AreEqual(MissionEstimate.Ending.Unknown, Copter(items.ToArray()).End);
            Assert.IsTrue(watch.ElapsedMilliseconds < 3000, "took " + watch.ElapsedMilliseconds + " ms");
        }

        [TestMethod]
        public void NothingIsFlownAfterLandingOrTheReturnHome()
        {
            IsAbout(1000, Copter(Takeoff, At(1000, 0, MAVLink.MAV_CMD.LAND), At(5000, 0)));
            IsAbout(2000, Copter(Takeoff, At(1000, 0), Rtl, At(5000, 0)));
            // but for a takeoff
            IsAbout(1000 + 500, Copter(Takeoff, At(1000, 0, MAVLink.MAV_CMD.LAND), Takeoff, At(1500, 0)));
        }

        [TestMethod]
        public void APlanesReturnGoesOnToTheLanding()
        {
            var items = new[]
            {
                Takeoff, At(1000, 0), Rtl, At(0, 1000, MAVLink.MAV_CMD.DO_LAND_START), At(0, 1000), At(0, 500, MAVLink.MAV_CMD.LAND)
            };
            Func<int?, MissionEstimate> with = autoland => MissionEstimate.Of(Home, items,
                autoland == null ? Known(VehicleClass.Plane) : Known(VehicleClass.Plane, ("RTL_AUTOLAND", autoland.Value)));
            IsAbout(2000, with(0));
            IsAbout(2000 + 1000 + 500, with(1));
            IsAbout(2000 + 1000 + 500, with(null));
            IsAbout(1000 + Math.Sqrt(2) * 1000 + 500, with(2));
            // a copter's doesn't
            IsAbout(2000, Copter(items));
        }

        [TestMethod]
        public void ACoptersClimbsAndWaitsTakeTime()
        {
            // up 50 m, 1000 m out, up to 15 m for the return (there already), back, 5 s over home, down 40 m and the last 10
            Assert.AreEqual(50 / 2.5 + 100 + 100 + 5 + 40 / 1.5 + 10 / 0.5, Copter(Takeoff, At(1000, 0), Rtl).Seconds, 1);
            // 400 m up takes longer than the 1000 m it is over
            Assert.AreEqual(50 / 2.5 + 400 / 2.5, Copter(Takeoff, At(1000, 0, alt: 450)).Seconds, 1);
            // a wait at a waypoint, one on its own, and two turns on the spot at 20 degrees a second
            Assert.AreEqual(50 / 2.5 + 100 + 30 + 45 + 100 + 36, Copter(Takeoff, At(1000, 0, p1: 30), Here(MAVLink.MAV_CMD.DELAY, 45),
                At(2000, 0, MAVLink.MAV_CMD.LOITER_TURNS, 2)).Seconds, 1);
            // a circle no faster than half its acceleration allows: 6.1 m/s round 30 m
            Assert.AreEqual(50 / 2.5 + 97 + 2 * Math.PI * 30 / Math.Sqrt(0.5 * 2.5 * 30),
                Copter(Takeoff, At(1000, 0, MAVLink.MAV_CMD.LOITER_TURNS, 1, 0, 30)).Seconds, 1);
            // a landing: there at its height, then down
            Assert.AreEqual(50 / 2.5 + 100 + 40 / 1.5 + 10 / 0.5, Copter(Takeoff, At(1000, 0, MAVLink.MAV_CMD.LAND, alt: 0)).Seconds, 1);
        }

        [TestMethod]
        public void APlaneClimbsOnItsWay()
        {
            Assert.AreEqual(2000 / 12.0, Plane(Takeoff, At(1000, 0, alt: 300), Rtl).Seconds, 1);
            // but a quadplane straight up, and down
            Assert.AreEqual(50 / 2.5 + 1000 / 12.0 + 44 / 1.5 + 6 / 0.5, Plane(Here(MAVLink.MAV_CMD.VTOL_TAKEOFF),
                At(1000, 0, MAVLink.MAV_CMD.VTOL_LAND, alt: 0)).Seconds, 1);
        }

        [TestMethod]
        public void TheSpeedsAreTheVehiclesByAnyOfTheirNames()
        {
            Func<VehicleClass, (string, double)[], double> seconds = (vehicleClass, param) =>
                MissionEstimate.Of(Home, new[] {At(1000, 0, alt: 0)}, Known(vehicleClass, param)).Seconds;
            Assert.AreEqual(1000 / 25.0, seconds(VehicleClass.Plane, new[] {("AIRSPEED_CRUISE", 25.0)}), 0.5);
            Assert.AreEqual(1000 / 18.0, seconds(VehicleClass.Plane, new[] {("TRIM_ARSPD_CM", 1800.0)}), 0.5);
            Assert.AreEqual(1000 / 5.0, seconds(VehicleClass.Copter, new[] {("WP_SPD", 5.0)}), 0.5);
            Assert.AreEqual(1000 / 8.0, seconds(VehicleClass.Copter, new[] {("WPNAV_SPEED", 800.0)}), 0.5);
            // a rover's cruise where its own for waypoints is 0
            Assert.AreEqual(1000 / 3.0, seconds(VehicleClass.Rover, new[] {("WP_SPEED", 0.0), ("CRUISE_SPEED", 3.0)}), 0.5);
            Assert.AreEqual(1000 / 2.0, seconds(VehicleClass.Rover, new (string, double)[0]), 0.5);
            // the mission's, then the vehicle's own again for the return
            Assert.AreEqual(1000 / 20.0 + 1000 / 12.0,
                Plane(Here(MAVLink.MAV_CMD.DO_CHANGE_SPEED, 0, 20), At(1000, 0), Rtl).Seconds, 1);
        }

        [TestMethod]
        public void TheLandingIsTheNearestOneEvenWithoutAPositionOfItsOwn()
        {
            // the first starts at its next waypoint, 5 km off, the second 1 km from home
            IsAbout(2000 + 1000 + 500, Plane(Takeoff, At(1000, 0), Rtl,
                Here(MAVLink.MAV_CMD.DO_LAND_START), At(0, -5000), At(0, -4500, MAVLink.MAV_CMD.LAND),
                Here(MAVLink.MAV_CMD.DO_LAND_START), At(0, 1000), At(0, 500, MAVLink.MAV_CMD.LAND)));
        }
    }
}
