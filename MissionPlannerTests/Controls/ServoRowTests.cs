using Microsoft.VisualStudio.TestTools.UnitTesting;
using MissionPlanner.Controls;

namespace MissionPlannerTests.Controls
{
    [TestClass]
    public class ServoRowTests
    {
        private static ServoRow Row(int min, int trim, int max)
        {
            var row = new ServoRow {Min = min, Trim = trim, Max = max};
            row.FindOffset();
            return row;
        }

        [DataTestMethod]
        [DataRow(1100, 1500, 1900, 400)]
        [DataRow(1500, 1500, 1500, 0)]
        [DataRow(1100, 1550, 1900, null)]
        [DataRow(1900, 1500, 1100, null)]
        // even, but beyond what an output can be set to here
        [DataRow(400, 1500, 2600, null)]
        public void FindsWhetherItIsEven(int min, int trim, int max, int? offset)
        {
            Assert.AreEqual(offset, Row(min, trim, max).Offset);
        }

        [DataTestMethod]
        [DataRow(1100, 1550, 1900, 1150, 1950)]
        // a throttle, its trim at its min
        [DataRow(1000, 1000, 2000, 500, 1500)]
        [DataRow(1900, 1500, 1100, 1100, 1900)]
        // as much of it as there is room for
        [DataRow(800, 2300, 2400, 2100, 2500)]
        public void CentersItsRangeOnTrim(int min, int trim, int max, int newMin, int newMax)
        {
            var row = Row(min, trim, max);
            row.Center();
            Assert.AreEqual((newMin, trim, newMax), (row.Min, row.Trim, row.Max));
            Assert.AreEqual(newMax - trim, row.Offset);
        }

        [TestMethod]
        public void SpreadsNoFartherThanBothCanBe()
        {
            var row = Row(1100, 1500, 1900);
            row.Spread(5000);
            Assert.AreEqual((500, 2500, 1000), (row.Min, row.Max, row.Offset));
            row.Spread(-5);
            Assert.AreEqual((1500, 1500, 0), (row.Min, row.Max, row.Offset));
        }
    }
}
