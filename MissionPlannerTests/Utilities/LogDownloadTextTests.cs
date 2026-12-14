using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MissionPlanner.Utilities.Tests
{
    /// <summary>The Logs tab's line of status for a download, and its lengths of time.</summary>
    [TestClass]
    public class LogDownloadTextTests
    {
        private const long MB = 1024 * 1024;

        [TestMethod]
        public void OneLogSaysWhichAndHowMuchHasCome()
        {
            Assert.AreEqual("Downloading log 12  ·  0.0/30.0 MB",
                LogDownloadText.Progress(12, 1, 1, 0, 30 * MB, 0));
        }

        [TestMethod]
        public void SeveralSayWhichOfThemIsComing()
        {
            StringAssert.StartsWith(LogDownloadText.Progress(7, 2, 3, MB, 30 * MB, 0.5),
                "Downloading log 7 (2 of 3)  ·  1.0/30.0 MB");
        }

        [TestMethod]
        public void AfterASecondTheSpeedAndTheTimeLeftFollow()
        {
            // 3 MB in 8 s: 384 KB/s, and the 27 MB more take 72 s
            Assert.AreEqual("Downloading log 3  ·  3.0/30.0 MB  ·  384 KB/s  ·  1:12 left",
                LogDownloadText.Progress(3, 1, 1, 3 * MB, 30 * MB, 8));
        }

        [TestMethod]
        public void TheSpeedWaitsForASecondAndForBytes()
        {
            Assert.IsFalse(LogDownloadText.Progress(3, 1, 1, 3 * MB, 30 * MB, 0.9).Contains("/s"));
            Assert.IsFalse(LogDownloadText.Progress(3, 1, 1, 0, 30 * MB, 10).Contains("/s"));
        }

        [TestMethod]
        public void DurationsAreMinutesAndSecondsOrHoursFromAnHour()
        {
            Assert.AreEqual("0:59", LogDownloadText.Duration(59));
            Assert.AreEqual("1:02", LogDownloadText.Duration(61.2));
            Assert.AreEqual("1:00:00", LogDownloadText.Duration(3600));
            Assert.AreEqual("26:00:05", LogDownloadText.Duration(26 * 3600 + 5));
            Assert.AreEqual("0:00", LogDownloadText.Duration(-4));
        }

        [TestMethod]
        public void ACountTakesItsNounsPlural()
        {
            Assert.AreEqual("1 log", LogDownloadText.Count(1, "log"));
            Assert.AreEqual("3 logs", LogDownloadText.Count(3, "log"));
            Assert.AreEqual("0 logs", LogDownloadText.Count(0, "log"));
        }
    }
}
