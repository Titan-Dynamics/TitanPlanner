using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MissionPlanner.Controls.Scene3D.Tests
{
    [TestClass]
    public class ChaseClearanceTests
    {
        [TestMethod]
        public void ASmallModelKeepsTheLeastMargin()
        {
            // the copter model at scale 1: its reach is the 0.15 m under its middle
            Assert.AreEqual(0.15 + ChaseClearance.MinMargin,
                ChaseClearance.Least(new[] { -0.144, -0.144, -0.150 }, new[] { 0.144, 0.144, 0.083 }), 1e-9);
        }

        [TestMethod]
        public void TheLongestSideSetsIt()
        {
            // the plane: its wings, not its length
            Assert.AreEqual(0.505 + ChaseClearance.MinMargin,
                ChaseClearance.Least(new[] { -0.505, -0.494, -0.054 }, new[] { 0.505, 0.202, 0.167 }), 1e-9);
        }

        [TestMethod]
        public void ItCountsFromWhereTheCameraLooks()
        {
            // a model whose origin is near its nose reaches as far as its tail
            Assert.AreEqual(0.9 + ChaseClearance.MinMargin,
                ChaseClearance.Least(new[] { -0.1, -0.9, -0.1 }, new[] { 0.1, 0.1, 0.1 }), 1e-9);
        }

        [TestMethod]
        public void ALargeModelHasAMarginInProportion()
        {
            // the 2 m wide quadplane drawn twice its size
            Assert.AreEqual(2.012 * (1 + ChaseClearance.MarginShare),
                ChaseClearance.Least(new[] { -2.012, -1.33, -0.146 }, new[] { 2.012, 0.86, 0.45 }), 1e-9);
        }
    }
}
