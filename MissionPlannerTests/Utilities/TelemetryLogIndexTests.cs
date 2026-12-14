using System;
using System.Globalization;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MissionPlanner.Utilities.Tests
{
    /// <summary>The telemetry logs in the log folder, grouped as the planner sorts them.</summary>
    [TestClass]
    public class TelemetryLogIndexTests
    {
        private static TelemetryLogIndex.Entry Entry(string path, string lastWrite, long size = 4096)
        {
            return new TelemetryLogIndex.Entry(path, size,
                DateTime.ParseExact(lastWrite, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
        }

        [TestMethod]
        public void ALogInTheFolderItselfIsNotSortedYet()
        {
            var groups = TelemetryLogIndex.Build(new[] {Entry("2026-12-14 00-55-01.tlog", "2026-12-14 01:10:00")});

            Assert.AreEqual(1, groups.Count);
            Assert.AreEqual("", groups[0].Key);
            Assert.AreEqual(TelemetryLogIndex.NotSorted, groups[0].Name);
            Assert.AreEqual("", groups[0].Logs[0].System);
        }

        [TestMethod]
        public void AVehicleTypesFolderNamesTheGroupAndTheFolderInItTheSystem()
        {
            var groups = TelemetryLogIndex.Build(new[]
            {
                Entry(@"QUADROTOR\1\2026-12-14 00-55-01.tlog", "2026-12-14 01:10:00"),
                Entry(@"QUADROTOR\2\2026-12-13 10-00-00.tlog", "2026-12-13 10:30:00"),
                Entry(@"FIXED_WING\1\2026-12-12 09-00-00.tlog", "2026-12-12 09:45:00")
            });

            Assert.AreEqual(2, groups.Count);
            Assert.AreEqual("QUADROTOR", groups[0].Key);
            Assert.AreEqual("Quadrotor", groups[0].Name);
            CollectionAssert.AreEqual(new[] {"1", "2"}, groups[0].Logs.Select(a => a.System).ToArray());
            Assert.AreEqual("Fixed Wing", groups[1].Name);
        }

        [TestMethod]
        public void ABoardSerialNumbersFolderFollowsTheSystem()
        {
            var log = TelemetryLogIndex.Build(new[]
            {
                Entry(@"HEXAROTOR\1\12345\2026-12-14 00-55-01.tlog", "2026-12-14 01:10:00")
            })[0].Logs[0];

            Assert.AreEqual("1 · 12345", log.System);
        }

        [TestMethod]
        public void TheSimulatorsLogsAreAGroupForEachVehicleType()
        {
            var groups = TelemetryLogIndex.Build(new[]
            {
                Entry(@"SITL\QUADROTOR\1\2026-12-14 00-55-01.tlog", "2026-12-14 01:10:00"),
                Entry(@"SITL\FIXED_WING\1\2026-12-13 00-55-01.tlog", "2026-12-13 01:10:00"),
                Entry(@"QUADROTOR\1\2026-12-12 00-55-01.tlog", "2026-12-12 01:10:00")
            });

            CollectionAssert.AreEqual(new[] {"SITL/QUADROTOR", "SITL/FIXED_WING", "QUADROTOR"},
                groups.Select(a => a.Key).ToArray());
            Assert.AreEqual("SITL · Quadrotor", groups[0].Name);
            Assert.AreEqual("1", groups[0].Logs[0].System);
        }

        [TestMethod]
        public void SmallLogsAndThoseWithoutAHeartbeatAreSetAsideAfterTheRest()
        {
            var groups = TelemetryLogIndex.Build(new[]
            {
                Entry(@"SMALL\2026-12-14 00-55-01.tlog", "2026-12-14 00:55:02", 200),
                Entry(@"BAD\2026-12-14 00-56-01.tlog", "2026-12-14 00:58:00"),
                Entry(@"QUADROTOR\1\2026-12-01 00-55-01.tlog", "2026-12-01 01:10:00")
            });

            Assert.AreEqual("QUADROTOR", groups[0].Key);
            Assert.IsFalse(groups[0].Aside);
            CollectionAssert.AreEquivalent(new[] {"SMALL", "BAD"}, groups.Skip(1).Select(a => a.Key).ToArray());
            Assert.IsTrue(groups.Skip(1).All(a => a.Aside));
            Assert.AreEqual(TelemetryLogIndex.TooSmall, groups.First(a => a.Key == "SMALL").Name);
            Assert.AreEqual(TelemetryLogIndex.NoHeartbeat, groups.First(a => a.Key == "BAD").Name);
        }

        [TestMethod]
        public void TheGroupWithTheNewestLogComesFirstAndItsLogsAreNewestFirst()
        {
            var groups = TelemetryLogIndex.Build(new[]
            {
                Entry(@"FIXED_WING\1\2026-12-10 08-00-00.tlog", "2026-12-10 09:00:00"),
                Entry(@"QUADROTOR\1\2026-12-01 08-00-00.tlog", "2026-12-01 09:00:00"),
                Entry(@"QUADROTOR\1\2026-12-12 08-00-00.tlog", "2026-12-12 09:00:00"),
                Entry(@"QUADROTOR\1\2026-12-05 08-00-00.tlog", "2026-12-05 09:00:00")
            });

            CollectionAssert.AreEqual(new[] {"QUADROTOR", "FIXED_WING"}, groups.Select(a => a.Key).ToArray());
            CollectionAssert.AreEqual(new[] {12, 5, 1}, groups[0].Logs.Select(a => a.Start.Day).ToArray());
        }

        [TestMethod]
        public void ALogStartsAtTheTimeInItsNameAndRunsToItsLastWrite()
        {
            var log = TelemetryLogIndex.Build(new[]
            {
                Entry(@"QUADROTOR\1\2026-12-14 00-55-01-1.tlog", "2026-12-14 01:07:31")
            })[0].Logs[0];

            Assert.AreEqual(new DateTime(2026, 12, 14, 0, 55, 1), log.Start);
            Assert.AreEqual(TimeSpan.FromSeconds(12 * 60 + 30), log.Duration);
        }

        [TestMethod]
        public void ALogNotNamedByItsStartIsDatedByItsLastWriteAndHasNoLength()
        {
            var log = TelemetryLogIndex.Build(new[] {Entry(@"QUADROTOR\1\flight.tlog", "2026-12-14 01:07:31")})[0].Logs[0];

            Assert.AreEqual(new DateTime(2026, 12, 14, 1, 7, 31), log.Start);
            Assert.IsNull(log.Duration);
        }

        [TestMethod]
        public void ALastWriteBeforeTheStartOrDaysAfterItGivesNoLength()
        {
            var logs = TelemetryLogIndex.Build(new[]
            {
                Entry("2026-12-14 00-55-01.tlog", "2026-12-14 00:50:00"),
                Entry("2026-12-10 00-55-01.tlog", "2026-12-14 00:50:00")
            })[0].Logs;

            Assert.IsTrue(logs.All(a => a.Duration == null));
        }

        [TestMethod]
        public void TheStartIsReadOnlyFromAPlannersName()
        {
            Assert.IsTrue(TelemetryLogIndex.TryParseStart("2026-12-14 00-55-01.tlog", out var start));
            Assert.AreEqual(new DateTime(2026, 12, 14, 0, 55, 1), start);
            Assert.IsFalse(TelemetryLogIndex.TryParseStart("flight 12.tlog", out _));
            Assert.IsFalse(TelemetryLogIndex.TryParseStart("2026-13-14 00-55-01.tlog", out _));
            Assert.IsFalse(TelemetryLogIndex.TryParseStart(null, out _));
        }

        [TestMethod]
        public void VehicleTypesReadAsWords()
        {
            Assert.AreEqual("Quadrotor", TelemetryLogIndex.TypeName("QUADROTOR"));
            Assert.AreEqual("Fixed Wing", TelemetryLogIndex.TypeName("FIXED_WING"));
            Assert.AreEqual("Ground Rover", TelemetryLogIndex.TypeName("GROUND_ROVER"));
            Assert.AreEqual("VTOL Tailsitter Quadrotor", TelemetryLogIndex.TypeName("VTOL_TAILSITTER_QUADROTOR"));
            Assert.AreEqual("My Flights", TelemetryLogIndex.TypeName("My Flights"));
        }
    }
}
