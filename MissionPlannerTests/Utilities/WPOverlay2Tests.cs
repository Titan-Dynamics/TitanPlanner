using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using GMap.NET.WindowsForms.Markers;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MissionPlanner.Maps;
using MissionPlanner.Utilities.Mission;

namespace MissionPlanner.Utilities.Tests
{
    /// <summary>The mission as the map has it: its length, its lines' pens and the styles read from a file.</summary>
    [TestClass]
    public class WPOverlay2Tests
    {
        private const double MetersPerDegree = 6371000 * Math.PI / 180;

        private static Locationwp North(double meters, MAVLink.MAV_CMD command = MAVLink.MAV_CMD.WAYPOINT, float p1 = 0)
        {
            return new Locationwp {id = (ushort) command, lat = 34 + meters / MetersPerDegree, lng = -118, alt = 50, p1 = p1};
        }

        private static Locationwp Here(MAVLink.MAV_CMD command, float p1 = 0, float p2 = 0)
        {
            return new Locationwp {id = (ushort) command, alt = 50, p1 = p1, p2 = p2};
        }

        private static WPOverlay2 Build(VehicleClass vehicle, params Locationwp[] items)
        {
            var overlay = new WPOverlay2 {VehicleClass = vehicle, ShowPlusMarkers = true};
            overlay.CreateOverlay(new PointLatLngAlt(34, -118, 600, "H"), items.ToList(), 30, 60, 1);
            return overlay;
        }

        [TestMethod]
        public void TheDistanceIsOfWhatIsFlownOnce()
        {
            var overlay = Build(VehicleClass.Copter, Here(MAVLink.MAV_CMD.TAKEOFF), North(1000), North(2000),
                Here(MAVLink.MAV_CMD.DO_JUMP, 2, 3), North(3000), Here(MAVLink.MAV_CMD.RETURN_TO_LAUNCH));
            Assert.AreEqual(6000, overlay.PathDistance, 10);

            // with the loiter once round, entered and left 60 m short of its center
            overlay = Build(VehicleClass.Plane, Here(MAVLink.MAV_CMD.TAKEOFF), North(1000, MAVLink.MAV_CMD.LOITER_TURNS, 5),
                Here(MAVLink.MAV_CMD.RETURN_TO_LAUNCH));
            Assert.AreEqual(2 * 940 + 2 * Math.PI * 60, overlay.PathDistance, 10);
        }

        [TestMethod]
        public void EveryLegCanBeSplitAndNamesWhatItIsBefore()
        {
            var overlay = Build(VehicleClass.Copter, Here(MAVLink.MAV_CMD.TAKEOFF), North(1000), North(2000),
                Here(MAVLink.MAV_CMD.RETURN_TO_LAUNCH));
            CollectionAssert.AreEqual(new[] {"2", "3", "4"}, overlay.overlay.Markers.OfType<GMapMarkerPlus>()
                .Select(a => ((midline) a.Tag).next.Tag).ToArray());
        }

        [TestMethod]
        public void LinesThatLookTheSameShareAPen()
        {
            var routes = Build(VehicleClass.Copter, North(0), North(1000), North(2000), Here(MAVLink.MAV_CMD.DO_JUMP, 1, 1))
                .overlay.Routes.ToList();
            Assert.AreEqual(3, routes.Count);
            Assert.AreSame(routes[0].Stroke, routes[1].Stroke);
            Assert.AreNotSame(routes[0].Stroke, routes[2].Stroke);
            Assert.AreEqual(DashStyle.Dash, routes[2].Stroke.DashStyle);
        }

        [TestMethod]
        public void AnRoiThatIsCanceledIsNowhere()
        {
            var points = Build(VehicleClass.Copter, North(1000), Here(MAVLink.MAV_CMD.DO_SET_ROI), North(2000)).pointlist;
            Assert.AreEqual(4, points.Count);
            Assert.IsNull(points[2]);
        }

        private static MissionStyleConfig Load(string json)
        {
            var file = Path.GetTempFileName();
            try
            {
                File.WriteAllText(file, json);
                return MissionStyle.LoadConfig(file);
            }
            finally
            {
                File.Delete(file);
            }
        }

        [TestMethod]
        public void AStyleFileEditedByHandStillDraws()
        {
            Assert.IsNull(Load(""));
            Assert.IsNull(Load("not a style"));

            var config = Load("{\"SegmentRules\":[null,{\"StrokeColor\":\"#FF8000\",\"StrokeWidth\":-3},{\"StrokeColor\":\"oragne\"}],\"MarkerRules\":null}");
            Assert.AreEqual(2, config.SegmentRules.Count);
            Assert.AreEqual(0, config.MarkerRules.Count);
            var style = new MissionStyle(config).GetSegmentStyle(new MissionSegmentizer.Segment());
            // opaque, and neither a color nor a width that can't be drawn
            Assert.AreEqual(Color.FromArgb(255, 255, 128, 0).ToArgb(), style.StrokeColor.ToArgb());
            Assert.AreEqual(3f, style.StrokeWidth);
        }

        [TestMethod]
        public void ASavedStyleComesBack()
        {
            var config = MissionStyleConfig.CreateDefault();
            config.SegmentRules[0].ShowArrow = false;
            config.SegmentRules[0].StrokeColor = Color.FromArgb(40, 1, 2, 3);
            var file = Path.GetTempFileName();
            try
            {
                MissionStyle.SaveConfig(file, config);
                var back = MissionStyle.LoadConfig(file);
                Assert.AreEqual(config.SegmentRules.Count, back.SegmentRules.Count);
                Assert.AreEqual(false, back.SegmentRules[0].ShowArrow);
                Assert.AreEqual(Color.FromArgb(40, 1, 2, 3).ToArgb(), back.SegmentRules[0].StrokeColor.Value.ToArgb());
                Assert.AreEqual(Color.Transparent.ToArgb(), back.MarkerRules[1].CircleColor.Value.ToArgb());
            }
            finally
            {
                File.Delete(file);
            }
        }
    }
}
