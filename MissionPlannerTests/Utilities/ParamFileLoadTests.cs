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
        public void SensorCalibrationAndIdsAreTheFlightControllersOwn()
        {
            foreach (var name in new[]
                     {
                         "INS_ACCOFFS_X", "INS_ACC2SCAL_Z", "INS_ACC3OFFS_Y", "INS_GYROFFS_Z", "INS_GYR2OFFS_X",
                         "INS_ACC_ID", "INS_GYR3_ID", "INS_ACC1_CALTEMP", "INS_GYR2_CALTEMP", "INS_TCAL1_ENABLE",
                         "INS4_ACC_ID", "AHRS_TRIM_X", "COMPASS_OFS_X", "COMPASS_OFS3_Z", "COMPASS_DIA2_Y",
                         "COMPASS_ODI_Z", "COMPASS_MOT3_X", "COMPASS_SCALE", "COMPASS_SCALE2", "COMPASS_DEV_ID",
                         "COMPASS_DEV_ID8", "COMPASS_PRIO1_ID", "BARO1_DEVID", "BARO2_GND_PRESS", "ARSPD2_OFFSET"
                     })
                Assert.IsTrue(ParamFileLoad.IsOwn(name), name);

            // the vehicle's settings, which carry over, battery monitor calibration among them
            foreach (var name in new[]
                     {
                         "INS_ACCEL_FILTER", "INS_GYRO_FILTER", "INS_TCAL_OPTIONS", "INS_POS1_X", "INS_GYR_CAL",
                         "INS_USE2", "INS_HNTCH_ENABLE", "COMPASS_ORIENT", "COMPASS_MOTCT", "COMPASS_OFFS_MAX",
                         "COMPASS_USE", "COMPASS_EXTERNAL", "BARO_PRIMARY", "BARO1_WCF_ENABLE", "ARSPD_TYPE",
                         "BATT_MONITOR", "BATT_CAPACITY", "BATT_VOLT_MULT", "BATT2_AMP_PERVLT", "BATT_AMP_OFFSET",
                         "STAT_FLTTIME", "MAV_SYSID", "MAV_GCS_SYSID", "SYSID_THISMAV", "BRD_SERIAL_NUM", "RC1_MIN"
                     })
                Assert.IsFalse(ParamFileLoad.IsOwn(name), name);
        }

        [TestMethod]
        public void SystemIdUnderEitherName()
        {
            Assert.IsTrue(ParamFileLoad.IsSystemId("MAV_SYSID"));
            Assert.IsTrue(ParamFileLoad.IsSystemId("SYSID_THISMAV"));
            Assert.IsFalse(ParamFileLoad.IsSystemId("MAV_GCS_SYSID"));
            Assert.IsFalse(ParamFileLoad.IsSystemId("SYSID_MYGCS"));
        }

        [TestMethod]
        public void TheFlightControllersOwnValuesAreKeptApart()
        {
            var vehicle = new Dictionary<string, string>
            {
                ["INS_ACCOFFS_X"] = "0.1", ["MAV_SYSID"] = "2", ["INS_ACCEL_FILTER"] = "20", ["AHRS_TRIM_X"] = "0"
            };
            var file = new Dictionary<string, double>
            {
                ["INS_ACCOFFS_X"] = 0.25, ["MAV_SYSID"] = 1, ["INS_ACCEL_FILTER"] = 10, ["AHRS_TRIM_X"] = 0,
                ["COMPASS_OFS3_X"] = 100
            };

            var result = ParamFileLoad.Sort(file,
                name => vehicle.TryGetValue(name, out var value) ? value : null,
                name => false,
                (string name, out double min, out double max) =>
                {
                    min = max = 0;
                    return false;
                });

            Assert.AreEqual("COMPASS_OFS3_X,INS_ACCOFFS_X", string.Join(",", result.Own.Select(a => a.Key)));
            Assert.AreEqual("COMPASS_OFS3_X", string.Join(",", result.OwnMissing));
            Assert.AreEqual("INS_ACCEL_FILTER,MAV_SYSID", string.Join(",", result.Load.Select(a => a.Key)));
            Assert.AreEqual(0, result.Missing.Count);
            // already matching (as restoring its own backup): nothing to ask
            Assert.AreEqual(1, result.Unchanged);
            Assert.IsTrue(result.HasIssues);

            // the file's value and the vehicle's, a dash for one it doesn't list
            var calibration = ParamFileLoad.Sections(result)[0];
            Assert.AreEqual("Calibration", calibration.Title);
            CollectionAssert.AreEqual(new[] { "Parameter", "File", "Vehicle" }, calibration.Columns);
            Assert.AreEqual("COMPASS_OFS3_X|100|" + ParamFileLoad.NotListed + "; INS_ACCOFFS_X|0.25|0.1",
                Rows(calibration));
        }

        [TestMethod]
        public void ATableForEachThingToDecide()
        {
            var result = Sort(new Dictionary<string, double>
                { ["STAT_BOOTCNT"] = 5, ["WIDE"] = 100, ["Q_M_PWM_MIN"] = 1000, ["Q_A_RAT_RLL_P"] = 0.25 });

            var sections = ParamFileLoad.Sections(result);

            // calibration, out of range, not on the vehicle; the read-only value has nothing to decide
            Assert.AreEqual("Calibration,Out of range,Not on the vehicle",
                string.Join(",", sections.Select(a => a.Title)));
            Assert.AreEqual(0, sections[0].Rows.Count);
            CollectionAssert.AreEqual(new[] { "Parameter", "File", "Vehicle", "Range" }, sections[1].Columns);
            Assert.AreEqual("WIDE|100|10|0 to 50", Rows(sections[1]));
            CollectionAssert.AreEqual(new[] { "Parameter", "File" }, sections[2].Columns);
            Assert.AreEqual("Q_A_RAT_RLL_P|0.25; Q_M_PWM_MIN|1000", Rows(sections[2]));
        }

        [TestMethod]
        public void OnlyReadOnlyValuesAskNothing()
        {
            var result = Sort(new Dictionary<string, double> { ["STAT_BOOTCNT"] = 5 });

            Assert.AreEqual(1, result.ReadOnly.Count);
            Assert.IsFalse(result.HasIssues);
        }

        private static string Rows(ParamReportSection section)
        {
            return string.Join("; ", section.Rows.Select(a => string.Join("|", a)));
        }
    }
}
