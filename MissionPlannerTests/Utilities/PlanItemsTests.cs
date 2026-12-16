using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MissionPlanner.Utilities.Tests
{
    [TestClass]
    public class PlanItemsTests
    {
        private static List<Locationwp> Plan(double lat = 34.9840544, float alt = 100, float p1 = 0, byte frame = 3)
        {
            return new List<Locationwp>
            {
                new Locationwp {id = (ushort) MAVLink.MAV_CMD.TAKEOFF, alt = 60, frame = 3},
                new Locationwp {id = (ushort) MAVLink.MAV_CMD.WAYPOINT, lat = lat, lng = -117.86, alt = alt, p1 = p1, frame = frame}
            };
        }

        [TestMethod]
        public void TheSameAfterTheWayThereAndBack()
        {
            // a position is sent in 1e-7 degrees and an altitude as a float
            Assert.IsTrue(PlanItems.Same(Plan(), Plan(34.98405441, 100.004f), true));
            Assert.IsTrue(PlanItems.Same(new List<Locationwp>(), new List<Locationwp>(), true));
            // and an item's frame by either of its names
            Assert.IsTrue(PlanItems.Same(Plan(), Plan(frame: (byte) MAVLink.MAV_FRAME.GLOBAL_RELATIVE_ALT_INT), true));
            Assert.IsTrue(PlanItems.Same(Plan(p1: float.NaN), Plan(p1: float.NaN), true));
        }

        [TestMethod]
        public void AnotherWithAnythingChanged()
        {
            Assert.IsFalse(PlanItems.Same(Plan(), Plan(34.98407), true));
            Assert.IsFalse(PlanItems.Same(Plan(), Plan(alt: 101), true));
            Assert.IsFalse(PlanItems.Same(Plan(), Plan(p1: 5), true));
            Assert.IsFalse(PlanItems.Same(Plan(), Plan(p1: float.NaN), true));
            Assert.IsFalse(PlanItems.Same(Plan(), Plan().GetRange(0, 1), true));
            Assert.IsFalse(PlanItems.Same(Plan(), new List<Locationwp>(), true));
        }

        [TestMethod]
        public void IdenticalIsButForTheTablesText()
        {
            Assert.IsTrue(PlanItems.Identical(Plan(), Plan()));
            Assert.IsTrue(PlanItems.Identical(Plan(p1: float.NaN), Plan(p1: float.NaN)));
            Assert.IsTrue(PlanItems.Identical(Plan(34.984054412345), Plan(34.9840544123450001)));
            // an edit too small to send a vehicle is still one to undo
            Assert.IsFalse(PlanItems.Identical(Plan(), Plan(34.98405441)));
            Assert.IsFalse(PlanItems.Identical(Plan(), Plan(alt: 100.01f)));
            Assert.IsFalse(PlanItems.Identical(Plan(), Plan(p1: 0.005f)));
            Assert.IsFalse(PlanItems.Identical(Plan(), Plan(frame: (byte) MAVLink.MAV_FRAME.GLOBAL)));
            Assert.IsFalse(PlanItems.Identical(Plan(), Plan().GetRange(0, 1)));
        }

        [TestMethod]
        public void AFencesFrameIsNotItsOwn()
        {
            var written = Plan(frame: (byte) MAVLink.MAV_FRAME.GLOBAL);
            Assert.IsFalse(PlanItems.Same(Plan(), written, true));
            Assert.IsTrue(PlanItems.Same(Plan(), written, false));
        }
    }
}
