using System;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MissionPlanner.Utilities;

namespace MissionPlannerTests.Utilities
{
    /// <summary>What is cleared from the data folder, on a folder of its own.</summary>
    [TestClass]
    public class DataCleanupTests
    {
        private string _folder;

        [TestInitialize]
        public void MakeFolder()
        {
            _folder = Path.Combine(Path.GetTempPath(), "DataCleanupTests-" + Guid.NewGuid());
            Directory.CreateDirectory(_folder);
        }

        [TestCleanup]
        public void RemoveFolder()
        {
            Directory.Delete(_folder, true);
        }

        private string Make(string name, int size, int daysOld = 0)
        {
            var path = Path.Combine(_folder, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path, new byte[size]);
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-daysOld));
            return path;
        }

        private string[] Left()
        {
            return Directory.GetFiles(_folder, "*", SearchOption.AllDirectories)
                .Select(a => a.Substring(_folder.Length + 1).Replace('\\', '/')).OrderBy(a => a, StringComparer.Ordinal).ToArray();
        }

        [TestMethod]
        public void ALogOverTheLimitGoesAndOneWithinItStays()
        {
            Make("network.log", 1001);
            Make("trace.log", 1000);
            DataCleanup.ClearLogs(_folder, new[] {"*network.log", "trace.log"}, 1000);
            CollectionAssert.AreEqual(new[] {"trace.log"}, Left());
        }

        [TestMethod]
        public void TheOldestGoFirst()
        {
            Make("MissionPlanner.log", 100);
            Make("MissionPlanner.log.1", 400);
            Make("MissionPlanner.log.2026-12-14", 400, 2);
            Make("MissionPlanner.log.2026-12-13.1", 400, 3);
            // small enough to fit, but older than one that went
            Make("MissionPlanner.log.2026-11-03", 10, 40);
            DataCleanup.ClearLogs(_folder, new[] {"MissionPlanner.log*"}, 1000);
            CollectionAssert.AreEqual(
                new[] {"MissionPlanner.log", "MissionPlanner.log.1", "MissionPlanner.log.2026-12-14"}, Left());
        }

        [TestMethod]
        public void OneThatIsOpenIsLeft()
        {
            var log = Make("network.log", 2000);
            Make("0f-network.log", 2000, 1);
            using (File.Open(log, FileMode.Open, FileAccess.Write, FileShare.Read))
                DataCleanup.ClearLogs(_folder, new[] {"*network.log"}, 1000);
            CollectionAssert.AreEqual(new[] {"network.log"}, Left());
        }

        [TestMethod]
        public void OnlyZipsThatWereUnpackedGo()
        {
            Make("srtm/N34W119.hgt", 10);
            Make("srtm/N34W119.hgt.zip", 10);
            // not unpacked, or not whole
            Make("srtm/N35W119.hgt.zip", 10);
            Make("srtm/N36W119.hgt", 0);
            Make("srtm/N36W119.hgt.zip", 10);
            Make("gstreamer-1.0-x86_64-1.14.4.zip", 10);
            Make("gmapcache/offline.zip", 10);
            DataCleanup.ClearUnpacked(_folder);
            CollectionAssert.AreEqual(new[]
            {
                "gmapcache/offline.zip", "gstreamer-1.0-x86_64-1.14.4.zip", "srtm/N34W119.hgt", "srtm/N35W119.hgt.zip",
                "srtm/N36W119.hgt", "srtm/N36W119.hgt.zip"
            }, Left());

            Make("gstreamer/1.0/bin/a.dll", 10);
            DataCleanup.ClearUnpacked(_folder);
            Assert.IsFalse(Left().Contains("gstreamer-1.0-x86_64-1.14.4.zip"));
            Assert.IsTrue(Left().Contains("gmapcache/offline.zip"));
        }

        [TestMethod]
        public void AFolderWithNoneOfItIsNoTrouble()
        {
            DataCleanup.ClearLogs(_folder, new[] {"*network.log"}, 0);
            DataCleanup.ClearLogs(Path.Combine(_folder, "missing"), new[] {"*network.log"}, 0);
            DataCleanup.ClearUnpacked(_folder);
            Assert.AreEqual(0, Left().Length);
        }

        [TestMethod]
        public void TheAppsLogsAreKnownByName()
        {
            foreach (var log in new[] {"network.log", "d0890db0-6f0anetwork.log", "MissionPlanner.log.2026-11-03.4", "trace.log"})
                Assert.IsTrue(DataCleanup.IsLog(Path.Combine(_folder, log)), log);
            foreach (var other in new[] {"2026-12-16 13-10-18.tlog", "00000012.BIN", "poi.txt", "offlinemaps.json", "flight.log"})
                Assert.IsFalse(DataCleanup.IsLog(Path.Combine(_folder, other)), other);
        }
    }
}
