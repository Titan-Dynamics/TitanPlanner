using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MissionPlanner.Utilities.Mission;
using Cmd = MAVLink.MAV_CMD;
using Segment = MissionPlanner.Utilities.MissionSegmentizer.Segment;

namespace MissionPlanner.Utilities.Tests
{
    /// <summary>
    /// The lines the map draws for a mission, against how ArduPilot flies it (AP_Mission, AC_WPNav, SplineCurve and
    /// Plane's update_loiter). Distances are on a small patch of ground, east and north of home.
    /// </summary>
    [TestClass]
    public class MissionSegmentizerTests
    {
        private const double MetersPerDegree = 6371000 * Math.PI / 180;
        private static readonly PointLatLngAlt Home = At(0, 0, 600);

        private static PointLatLngAlt At(double east, double north, double alt = 50)
        {
            return new PointLatLngAlt(34 + north / MetersPerDegree,
                -118 + east / MetersPerDegree / Math.Cos(34 * Math.PI / 180), alt);
        }

        private static Locationwp Item(Cmd command, double east, double north, float p1 = 0, float p2 = 0, float p3 = 0,
            float p4 = 0)
        {
            var at = At(east, north);
            return new Locationwp
            {
                id = (ushort) command, lat = at.Lat, lng = at.Lng, alt = 50, p1 = p1, p2 = p2, p3 = p3, p4 = p4,
                frame = (byte) MAVLink.MAV_FRAME.GLOBAL_RELATIVE_ALT
            };
        }

        // an item at 0, 0: here, or one whose position is ignored
        private static Locationwp Here(Cmd command, float p1 = 0, float p2 = 0, float p3 = 0)
        {
            return new Locationwp {id = (ushort) command, alt = 50, p1 = p1, p2 = p2, p3 = p3};
        }

        private static Locationwp Waypoint(double east, double north)
        {
            return Item(Cmd.WAYPOINT, east, north);
        }

        private static List<Segment> Build(VehicleClass vehicle, PointLatLngAlt home, double radius, params Locationwp[] items)
        {
            return MissionSegmentizer.BuildSegments(MissionGraph.Create(home, items.ToList()), vehicle, radius);
        }

        private static List<Segment> Copter(params Locationwp[] items)
        {
            return Build(VehicleClass.Copter, Home, 0, items);
        }

        private static List<Segment> Plane(params Locationwp[] items)
        {
            return Build(VehicleClass.Plane, Home, 60, items);
        }

        private static bool IsAlternate(Segment segment)
        {
            return segment.Flags.HasFlag(SegmentFlags.Alternate);
        }

        private static bool Joins(Segment segment, PointLatLngAlt from, PointLatLngAlt to, double within = 1)
        {
            return segment.Path.Count > 1 && segment.Path[0].GetDistance2(from) < within &&
                   segment.Path[segment.Path.Count - 1].GetDistance2(to) < within;
        }

        private static Segment Leg(IEnumerable<Segment> segments, PointLatLngAlt from, PointLatLngAlt to, double within = 1)
        {
            var found = segments.Where(a => Joins(a, from, to, within)).ToList();
            Assert.AreEqual(1, found.Count, "legs between the two points");
            return found[0];
        }

        private static double Length(Segment segment)
        {
            double length = 0;
            for (int i = 1; i < segment.Path.Count; i++)
                length += segment.Path[i - 1].GetDistance2(segment.Path[i]);
            return length;
        }

        private static Segment Circle(IEnumerable<Segment> segments)
        {
            return segments.Single(a => a.Kind == SegmentKind.LoiterArc && !IsAlternate(a));
        }

        [TestMethod]
        public void ATimedLoiterOnlyHasADirection()
        {
            // there is no room for its radius on the vehicle, which gives back 1 or -1 for it
            Assert.AreEqual(60, CommandUtils.LoiterRadius(Item(Cmd.LOITER_TIME, 0, 0, p1: 30, p3: 1), 60));
            Assert.AreEqual(-60, CommandUtils.LoiterRadius(Item(Cmd.LOITER_TIME, 0, 0, p1: 30, p3: -1), 60));
            Assert.AreEqual(60, CommandUtils.LoiterRadius(Item(Cmd.LOITER_TIME, 0, 0, p1: 30, p3: 100), 60));
        }

        [TestMethod]
        public void ARadiusOfAMeterOrLessIsTheVehicles()
        {
            Assert.AreEqual(80, CommandUtils.LoiterRadius(Item(Cmd.LOITER_TURNS, 0, 0, p3: 80), 60));
            Assert.AreEqual(-80, CommandUtils.LoiterRadius(Item(Cmd.LOITER_TURNS, 0, 0, p3: -80), 60));
            Assert.AreEqual(60, CommandUtils.LoiterRadius(Item(Cmd.LOITER_TURNS, 0, 0, p3: 1), 60));
            Assert.AreEqual(-60, CommandUtils.LoiterRadius(Item(Cmd.LOITER_UNLIM, 0, 0, p3: -1), 60));
            Assert.AreEqual(-60, CommandUtils.LoiterRadius(Item(Cmd.LOITER_UNLIM, 0, 0), -60));
            Assert.AreEqual(90, CommandUtils.LoiterRadius(Item(Cmd.LOITER_TO_ALT, 0, 0, p2: 90, p3: 5), 60));
        }

        [TestMethod]
        public void ReturningToLaunchIsDrawnToHome()
        {
            var segments = Copter(Here(Cmd.TAKEOFF), Waypoint(0, 200), Here(Cmd.RETURN_TO_LAUNCH));
            Leg(segments, At(0, 200), Home);

            // but not to 0, 0 while home isn't known, nor a takeoff from it
            segments = Build(VehicleClass.Copter, new PointLatLngAlt(), 0, Here(Cmd.TAKEOFF), Waypoint(0, 200),
                Waypoint(100, 200), Here(Cmd.RETURN_TO_LAUNCH));
            Assert.AreEqual(1, segments.Count);
            Leg(segments, At(0, 200), At(100, 200));
        }

        [TestMethod]
        public void AnOutAndBackLoiterIsAWholeCircle()
        {
            // entered from home and left for it at the same point
            var segments = Plane(Here(Cmd.TAKEOFF), Item(Cmd.LOITER_TURNS, 0, 500, p1: 3), Here(Cmd.RETURN_TO_LAUNCH));
            Assert.AreEqual(2 * Math.PI * 60, Length(Circle(segments)), 4);
            Leg(segments, Home, At(0, 440));
            Leg(segments, At(0, 440), Home);
            // the first leg's dashes aren't the circle's
            Assert.IsFalse(Circle(segments).Flags.HasFlag(SegmentFlags.FromTakeoff));
        }

        [TestMethod]
        public void ALoiterIsLeftTowardsHomeByAReturnToLaunch()
        {
            var segments = Plane(Waypoint(-500, 500), Item(Cmd.LOITER_TURNS, 0, 500, p1: 1), Here(Cmd.RETURN_TO_LAUNCH));
            Leg(segments, At(-500, 500), At(-60, 500));
            Leg(segments, At(0, 440), Home);
        }

        [TestMethod]
        public void ALoiterWithNothingBeforeOrAfterIsACircle()
        {
            Assert.AreEqual(2 * Math.PI * 60, Length(Circle(Plane(Item(Cmd.LOITER_UNLIM, 0, 500)))), 4);
            // Plane's own default, where its parameter is 0 or hasn't been read
            Assert.AreEqual(2 * Math.PI * 60,
                Length(Circle(Build(VehicleClass.Plane, Home, 0, Item(Cmd.LOITER_UNLIM, 0, 500)))), 4);
        }

        [TestMethod]
        public void ACopterCirclesFromTheEdge()
        {
            var segments = Copter(Waypoint(0, 0), Item(Cmd.LOITER_TURNS, 0, 200, p1: 2, p3: 50), Waypoint(0, 400));
            Assert.AreEqual(2 * Math.PI * 50, Length(Circle(segments)), 4);
            Leg(segments, At(0, 0), At(0, 150));
            // whole turns end where they started
            Leg(segments, At(0, 150), At(0, 400));

            // clockwise by a quarter from the south is the west
            segments = Copter(Waypoint(0, 0), Item(Cmd.LOITER_TURNS, 0, 200, p1: 1.25f, p3: 50), Waypoint(0, 400));
            Leg(segments, At(-50, 200), At(0, 400));

            // no radius is turning on the spot, and the other loiters hover
            segments = Copter(Waypoint(0, 0), Item(Cmd.LOITER_TURNS, 0, 200, p1: 1), Item(Cmd.LOITER_TIME, 100, 200, p1: 9, p3: 50));
            Assert.IsFalse(segments.Any(a => a.Kind == SegmentKind.LoiterArc));
            Leg(segments, At(0, 0), At(0, 200));
            Leg(segments, At(0, 200), At(100, 200));
        }

        [TestMethod]
        public void ATakeoffAfterLandingOnTheSpotLeavesFromThere()
        {
            var segments = Copter(Here(Cmd.TAKEOFF), Waypoint(0, 100), Here(Cmd.LAND), Here(Cmd.TAKEOFF), Waypoint(100, 100));
            Assert.IsTrue(Leg(segments, At(0, 100), At(100, 100)).Flags.HasFlag(SegmentFlags.FromTakeoff));
            Leg(segments, Home, At(0, 100));
            Assert.AreEqual(2, segments.Count);
        }

        [TestMethod]
        public void ATakeoffInTheAirClimbsWhereItIs()
        {
            // ArduPilot ignores its position, so the next leg is from the waypoint before
            var segments = Copter(Here(Cmd.TAKEOFF), Waypoint(0, 100), Here(Cmd.TAKEOFF), Waypoint(100, 100));
            Leg(segments, Home, At(0, 100));
            Leg(segments, At(0, 100), At(100, 100));
            Assert.AreEqual(2, segments.Count);
        }

        [TestMethod]
        public void AMissionThatJumpsBackToItsTakeoff()
        {
            // from the air it only climbs, then goes on to the first waypoint
            var segments = Copter(Here(Cmd.TAKEOFF), Waypoint(0, 100), Waypoint(100, 100), Here(Cmd.DO_JUMP, 1, -1));
            Assert.IsFalse(IsAlternate(Leg(segments, Home, At(0, 100))));
            Assert.IsTrue(IsAlternate(Leg(segments, At(100, 100), At(0, 100))));
            Assert.AreEqual(3, segments.Count);

            // landed elsewhere, it takes off from home the first time and from there after
            segments = Copter(Here(Cmd.TAKEOFF), Waypoint(0, 100), Item(Cmd.LAND, 100, 100), Here(Cmd.DO_JUMP, 1, -1));
            Assert.IsFalse(IsAlternate(Leg(segments, Home, At(0, 100))));
            Assert.IsTrue(IsAlternate(Leg(segments, At(100, 100), At(0, 100))));
            Assert.AreEqual(3, segments.Count);
        }

        [TestMethod]
        public void JumpsAreFollowedThroughOtherJumps()
        {
            // 3 jumps to 5, which jumps on to 1 and never falls through to 6
            var graph = MissionGraph.Create(Home, new List<Locationwp>
            {
                Waypoint(0, 0), Waypoint(0, 100), Here(Cmd.DO_JUMP, 5, 2), Waypoint(100, 100), Here(Cmd.DO_JUMP, 1, -1),
                Waypoint(200, 0)
            });
            CollectionAssert.AreEquivalent(new[] {"0-1", "1-3", "1-0 jump", "3-0 jump"},
                graph.Edges.Select(a => a.FromNode.MissionIndex + "-" + a.ToNode.MissionIndex + (a.IsJump ? " jump" : ""))
                    .ToArray());
        }

        [TestMethod]
        public void AJumpAfterOneThatNeverEndsIsNotReached()
        {
            var graph = MissionGraph.Create(Home, new List<Locationwp>
            {
                Waypoint(0, 0), Waypoint(0, 100), Here(Cmd.DO_JUMP, 1, -1), Here(Cmd.DO_JUMP, 5, 1), Waypoint(100, 100)
            });
            CollectionAssert.AreEquivalent(new[] {"0-1", "1-0"},
                graph.Edges.Select(a => a.FromNode.MissionIndex + "-" + a.ToNode.MissionIndex).ToArray());
        }

        [TestMethod]
        public void JumpsThatGoRoundEachOtherEnd()
        {
            var items = new List<Locationwp>
                {Waypoint(0, 0), Here(Cmd.DO_JUMP, 3, -1), Here(Cmd.DO_JUMP, 2, 5), Here(Cmd.DO_JUMP_TAG, 7, 1), Waypoint(0, 9)};
            Assert.AreEqual(1, MissionGraph.Create(Home, items).Edges.Count);
        }

        [TestMethod]
        public void AHairpinSplineDoesNotBalloon()
        {
            // in and out the same way, whose tangents cancel as vectors
            var segments = Copter(Waypoint(0, 0), Waypoint(0, 1000), Item(Cmd.SPLINE_WAYPOINT, 50, 1000), Waypoint(50, 0));
            var spline = segments.Single(a => a.Kind == SegmentKind.Spline);
            Assert.IsTrue(spline.Path.Max(a => a.Lat) < At(0, 1060).Lat, "north to " +
                (spline.Path.Max(a => a.Lat) - 34) * MetersPerDegree);
        }

        [TestMethod]
        public void ASplineFromATakeoffIgnoresHomesAltitude()
        {
            // home's is above the sea, the waypoints' above home
            var low = Build(VehicleClass.Copter, At(0, 0, 0), 0, Here(Cmd.TAKEOFF), Waypoint(0, 100),
                Item(Cmd.SPLINE_WAYPOINT, 100, 100), Item(Cmd.SPLINE_WAYPOINT, 100, 0)).Where(a => a.Kind == SegmentKind.Spline).ToList();
            var high = Build(VehicleClass.Copter, At(0, 0, 3000), 0, Here(Cmd.TAKEOFF), Waypoint(0, 100),
                Item(Cmd.SPLINE_WAYPOINT, 100, 100), Item(Cmd.SPLINE_WAYPOINT, 100, 0)).Where(a => a.Kind == SegmentKind.Spline).ToList();
            Assert.AreEqual(2, low.Count);
            for (int i = 0; i < low.Count; i++)
                Assert.AreEqual(0, low[i].Path.Zip(high[i].Path, (a, b) => a.GetDistance2(b)).Max(), 0.01);
        }

        [TestMethod]
        public void EveryWayOnFromASplineIsDrawn()
        {
            // on to the return to launch, which it stops for, or back to the start, which it doesn't
            var segments = Copter(Waypoint(0, 0), Item(Cmd.SPLINE_WAYPOINT, 0, 100), Here(Cmd.DO_JUMP, 1, 1),
                Here(Cmd.RETURN_TO_LAUNCH));
            Assert.AreEqual(2, segments.Count(a => a.Kind == SegmentKind.Spline));
            Assert.AreEqual(1, segments.Count(a => a.Kind == SegmentKind.Spline && !IsAlternate(a)));
        }

        [TestMethod]
        public void AVehicleStopsForADelayBetweenSplines()
        {
            Func<Locationwp[], Segment> first = items => Copter(items).First(a => a.Kind == SegmentKind.Spline);
            var stopped = first(new[]
                {Waypoint(0, 0), Item(Cmd.SPLINE_WAYPOINT, 0, 100), Here(Cmd.DELAY, 5), Item(Cmd.SPLINE_WAYPOINT, 100, 100)});
            // straight, as with nothing after it
            Assert.AreEqual(100, Length(stopped), 0.1);
            Assert.IsTrue(Length(first(new[]
                {Waypoint(0, 0), Item(Cmd.SPLINE_WAYPOINT, 0, 100), Item(Cmd.SPLINE_WAYPOINT, 100, 100)})) > 101);
        }

        [TestMethod]
        public void AnArcEndsAtItsWaypoint()
        {
            foreach (var angle in new[] {3f, -3f, 90f, 180f, -270f, 355f, 540f, 3000f})
            {
                var arc = Copter(Waypoint(0, 0), Item(Cmd.ARC_WAYPOINT, 3000, 4000, p1: angle)).Single();
                Assert.AreEqual(SegmentKind.ArcTurn, arc.Kind);
                Assert.IsTrue(Joins(arc, At(0, 0), At(3000, 4000), 0.1), "angle " + angle);
            }

            // clockwise from south to north goes round by the west
            var half = Copter(Waypoint(0, 0), Item(Cmd.ARC_WAYPOINT, 0, 100, p1: 180)).Single();
            Assert.AreEqual(0, half.Midpoint.GetDistance2(At(-50, 50)), 1);
            Assert.AreEqual(Math.PI * 50, Length(half), 1);
        }

        [TestMethod]
        public void AnArcWithoutAnAngleIsStraight()
        {
            foreach (var angle in new[] {0f, 0.5f, 360f, -720f, float.NaN, float.PositiveInfinity})
                Assert.AreEqual(SegmentKind.Straight,
                    Copter(Waypoint(0, 0), Item(Cmd.ARC_WAYPOINT, 0, 100, p1: angle)).Single().Kind, "angle " + angle);
        }

        [TestMethod]
        public void StackedLoitersKeepTheWaysIntoEach()
        {
            // up in the same circle, then back to the second one from further on
            var segments = Plane(Waypoint(0, 0), Item(Cmd.LOITER_TO_ALT, 0, 500, p2: 80), Item(Cmd.LOITER_TO_ALT, 0, 500, p2: 80),
                Waypoint(500, 500), Here(Cmd.DO_JUMP, 2, 1), Here(Cmd.RETURN_TO_LAUNCH));
            Assert.AreEqual(1, segments.Count(a => a.Kind == SegmentKind.LoiterArc && !IsAlternate(a)));
            Leg(segments, At(0, 0), At(0, 420));
            Leg(segments, At(80, 500), At(500, 500));
        }

        [TestMethod]
        public void ADifferentRadiusIsAnotherCircle()
        {
            var circles = Plane(Item(Cmd.LOITER_TURNS, 0, 500, p1: 1, p3: 80), Item(Cmd.LOITER_TURNS, 0, 500, p1: 1, p3: 150))
                .Where(a => a.Kind == SegmentKind.LoiterArc && !IsAlternate(a)).Select(Length).OrderBy(a => a).ToList();
            Assert.AreEqual(2, circles.Count);
            Assert.AreEqual(2 * Math.PI * 80, circles[0], 5);
            Assert.AreEqual(2 * Math.PI * 150, circles[1], 9);
        }
    }
}
