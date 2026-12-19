using System;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MissionPlanner.Utilities.Tests
{
    [TestClass]
    public class UsageStatsTests
    {
        string _folder;

        [TestInitialize]
        public void MakeFolder()
        {
            _folder = Path.Combine(Path.GetTempPath(), "UsageStatsTests-" + Guid.NewGuid().ToString("N"));
        }

        [TestCleanup]
        public void RemoveFolder()
        {
            try
            {
                Directory.Delete(_folder, true);
            }
            catch
            {
            }
        }

        // the runs kept in the test's folder, with these processes running
        AppRuns Runs(params int[] running)
        {
            return new AppRuns(_folder, id => running.Contains(id));
        }

        [TestMethod]
        public void TheFirstRunHasNoneBefore()
        {
            var runs = Runs();
            runs.Start(100, "1.3.1.1");

            Assert.IsNull(runs.PreviousVersion);
            Assert.AreEqual(0, runs.Unclosed.Count);
        }

        [TestMethod]
        public void ARunThatClosedLeavesItsVersion()
        {
            var first = Runs();
            first.Start(100, "1.3.1.1");
            first.Closed();

            var next = Runs();
            next.Start(200, "1.3.2.2");

            Assert.AreEqual("1.3.1.1", next.PreviousVersion);
            Assert.AreEqual(0, next.Unclosed.Count);
        }

        [TestMethod]
        public void ARunThatDidntCloseIsToldOnce()
        {
            Runs().Start(100, "1.3.1.1");

            var next = Runs();
            next.Start(200, "1.3.1.1");
            CollectionAssert.AreEqual(new[] {"1.3.1.1"}, next.Unclosed);
            next.Closed();

            var after = Runs();
            after.Start(300, "1.3.1.1");
            Assert.AreEqual(0, after.Unclosed.Count);
        }

        [TestMethod]
        public void ARunGoingOnIsntUnclosedUntilItHasGone()
        {
            Runs().Start(100, "1.3.1.1");

            var second = Runs(100);
            second.Start(200, "1.3.1.1");
            Assert.AreEqual(0, second.Unclosed.Count);

            // 100 gone without closing, 200 going on
            var third = Runs(200);
            third.Start(300, "1.3.1.1");
            CollectionAssert.AreEqual(new[] {"1.3.1.1"}, third.Unclosed);
        }

        [TestMethod]
        public void ARunsFileWithThisRunsIdIsFromBefore()
        {
            Runs().Start(100, "1.3.1.1");

            var next = Runs(100);
            next.Start(100, "1.3.2.2");

            CollectionAssert.AreEqual(new[] {"1.3.1.1"}, next.Unclosed);
        }

        [TestMethod]
        public void AnUpdateIsReadOnce()
        {
            var runs = Runs();
            runs.Start(100, "1.3.1.1");
            runs.UpdateStarting("1.3.1.1", "1.3.2.2");
            runs.Closed();

            var next = Runs();
            next.Start(200, "1.3.2.2");
            var update = next.TakeUpdate();

            Assert.AreEqual("1.3.1.1", update.From);
            Assert.AreEqual("1.3.2.2", update.To);
            Assert.IsFalse(update.Elevated);
            Assert.IsTrue(update.Installed("1.3.2.2"));
            Assert.IsFalse(update.Installed("1.3.1.1"));
            Assert.IsNull(next.TakeUpdate());
        }

        [TestMethod]
        public void TheUpdatersLineSaysItNeededAdmin()
        {
            var runs = Runs();
            runs.UpdateStarting("1.3.1.1", "1.3.2.2");
            // as the Updater started as admin adds it
            File.AppendAllText(runs.UpdatePath, Environment.NewLine + AppRuns.Elevated + Environment.NewLine);

            Assert.IsTrue(Runs().TakeUpdate().Elevated);
        }

        [TestMethod]
        public void AnUpdateWithoutItsVersionIsInstalledWhereTheVersionChanged()
        {
            var update = new AppRuns.UpdateRecord {From = "1.3.1.1", To = ""};

            Assert.IsTrue(update.Installed("1.3.2.2"));
            Assert.IsFalse(update.Installed("1.3.1.1"));
        }

        [TestMethod]
        public void ThemesThatComeWithTheAppByTheirNamesOnly()
        {
            Assert.AreEqual("titandynamics", UsageStats.ThemeName("TitanDynamics.mpsystheme"));
            Assert.AreEqual("custom", UsageStats.ThemeName("Mine.mpusertheme"));
            Assert.AreEqual("default", UsageStats.ThemeName(null));
        }
    }
}
