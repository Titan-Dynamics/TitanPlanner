using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MissionPlanner.Utilities.Tests
{
    [TestClass]
    public class ParamFileLoadTests
    {
        private static readonly Dictionary<string, string> Vehicle = new Dictionary<string, string>
        {
            ["SAME"] = "1", ["CHANGED"] = "3", ["STAT_BOOTCNT"] = "4", ["WIDE"] = "10", ["FORMAT_VERSION"] = "16"
        };

        private static ParamFileLoad.Result Sort(Dictionary<string, double> file)
        {
            return ParamFileLoad.Sort(file,
                name => Vehicle.TryGetValue(name, out var value) ? value : null,
                name => name == "STAT_BOOTCNT",
                (string name, out double min, out double max) =>
                {
                    min = 0;
                    max = 50;
                    return name == "WIDE";
                });
        }

        [TestMethod]
        public void SortsAFileAgainstTheVehicle()
        {
            var result = Sort(new Dictionary<string, double>
            {
                ["SAME"] = 1, ["CHANGED"] = 2, ["STAT_BOOTCNT"] = 5, ["WIDE"] = 100, ["Q_M_PWM_MIN"] = 1000,
                ["FORMAT_VERSION"] = 12
            });

            Assert.AreEqual(1, result.Unchanged);
            Assert.AreEqual("CHANGED", string.Join(",", result.Load.Select(a => a.Key)));
            Assert.AreEqual("STAT_BOOTCNT", string.Join(",", result.ReadOnly.Select(a => a.Key)));
            Assert.AreEqual("WIDE", string.Join(",", result.OutOfRange.Select(a => a.Name)));
            Assert.AreEqual(50, result.OutOfRange[0].Max);
            // the vehicle's own counters and versions are never taken from a file, nor reported
            Assert.AreEqual("Q_M_PWM_MIN", string.Join(",", result.Missing.Keys));
            Assert.IsTrue(result.HasIssues);
        }

        [TestMethod]
        public void ValuesAlreadyMatchingAreNotReported()
        {
            // read-only and out of range, but no change
            var result = Sort(new Dictionary<string, double> { ["STAT_BOOTCNT"] = 4, ["WIDE"] = 10 });

            Assert.AreEqual(2, result.Unchanged);
            Assert.IsFalse(result.HasIssues);
        }

        [TestMethod]
        public void ReportListsEachKindOnceWithItsCount()
        {
            var result = Sort(new Dictionary<string, double>
                { ["STAT_BOOTCNT"] = 5, ["Q_M_PWM_MIN"] = 1000, ["Q_A_RAT_RLL_P"] = 0.25 });

            var report = ParamFileLoad.Report(result);

            StringAssert.Contains(report, "Read-only, not loaded (1):");
            StringAssert.Contains(report, "    STAT_BOOTCNT = 5");
            StringAssert.Contains(report, "Not on the vehicle (2):");
            StringAssert.Contains(report, "    Q_A_RAT_RLL_P = 0.25");
            Assert.IsFalse(report.Contains("Out of range"));
        }
    }
}
