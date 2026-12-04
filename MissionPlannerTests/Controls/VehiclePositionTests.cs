using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MissionPlanner.Controls.Scene3D.Tests
{
    [TestClass]
    public class VehiclePositionTests
    {
        static readonly DateTime Now = new DateTime(2026, 12, 4, 12, 0, 0);
        const int Lat = 514000000, Lon = -9000000;

        static VehiclePosition.Report At(double secondsAgo, int lat = Lat, int lon = Lon, int fix = 0)
        {
            return new VehiclePosition.Report { Time = Now.AddSeconds(-secondsAgo), Lat = lat, Lon = lon, FixType = fix };
        }

        [TestMethod]
        public void NothingSaidIsNoPosition()
        {
            Assert.IsFalse(VehiclePosition.Known(Now, null, null, null));
        }

        [TestMethod]
        public void AnEstimateAwayFromZeroIsAPosition()
        {
            Assert.IsTrue(VehiclePosition.Known(Now, At(1), null, null));
            // before the EKF has a position it reports 0, 0
            Assert.IsFalse(VehiclePosition.Known(Now, At(1, 0, 0), null, null));
            Assert.IsFalse(VehiclePosition.Known(Now, At(1, int.MaxValue, int.MaxValue), null, null));
        }

        [TestMethod]
        public void AGpsCountsOnlyWithAFix()
        {
            // a receiver without a fix can still report a position (its last, or one it guesses)
            Assert.IsFalse(VehiclePosition.Known(Now, At(1, 0, 0), At(1, fix: 1), null));
            Assert.IsTrue(VehiclePosition.Known(Now, At(1, 0, 0), At(1, fix: 2), null));
            Assert.IsTrue(VehiclePosition.Known(Now, null, At(1, fix: 3), null));
        }

        [TestMethod]
        public void AnOldReportIsNoPosition()
        {
            // as one left from an earlier connection
            Assert.IsFalse(VehiclePosition.Known(Now, At(60), At(60, fix: 3), null));
            Assert.IsTrue(VehiclePosition.Known(Now, At(VehiclePosition.FreshSeconds - 1), null, null));
        }

        [TestMethod]
        public void AHighLatencyReportLastsLonger()
        {
            Assert.IsTrue(VehiclePosition.Known(Now, null, null, At(60)));
            Assert.IsFalse(VehiclePosition.Known(Now, null, null, At(VehiclePosition.HighLatencyFreshSeconds + 1)));
            Assert.IsFalse(VehiclePosition.Known(Now, null, null, At(1, 0, 0)));
        }
    }
}
