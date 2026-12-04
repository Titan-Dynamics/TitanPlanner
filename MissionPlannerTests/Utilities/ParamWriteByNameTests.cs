using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MissionPlanner.Utilities.Tests
{
    [TestClass]
    public class ParamWriteByNameTests
    {
        /// <summary>
        /// A vehicle that takes writes to the parameters it has, refuses its read-only ones, and sets up the parameters
        /// an enable brings in after the pass that wrote it, as ArduPilot does on its next loop.
        /// </summary>
        private class FakeVehicle
        {
            public readonly HashSet<string> Has = new HashSet<string>();
            public readonly HashSet<string> ReadOnly = new HashSet<string>();
            public readonly Dictionary<string, string[]> Brings = new Dictionary<string, string[]>();
            public readonly List<List<string>> Passes = new List<List<string>>();

            public ParamWriteByName.BatchResult Write(IList<KeyValuePair<string, double>> batch, int pass)
            {
                Assert.AreEqual(Passes.Count + 1, pass);
                Passes.Add(batch.Select(a => a.Key).ToList());

                var result = new ParamWriteByName.BatchResult();
                var setUp = new List<string>();
                foreach (var item in batch)
                {
                    if (ReadOnly.Contains(item.Key))
                    {
                        result.Denied.Add(item.Key);
                    }
                    else if (Has.Contains(item.Key))
                    {
                        result.Written.Add(item.Key);
                        if (item.Value != 0 && Brings.TryGetValue(item.Key, out var brought))
                            setUp.AddRange(brought);
                    }
                }

                foreach (var name in setUp)
                    Has.Add(name);
                return result;
            }
        }

        private static Dictionary<string, double> Values(params string[] names)
        {
            return names.ToDictionary(a => a, a => 1.0);
        }

        [TestMethod]
        public void AnEnableBringsItsParametersInOnTheNextPass()
        {
            var vehicle = new FakeVehicle();
            vehicle.Has.UnionWith(new[] { "Q_TAILSIT_ENABLE", "Q_ASSIST_SPEED" });
            vehicle.Brings["Q_TAILSIT_ENABLE"] = new[] { "Q_M_PWM_MIN", "Q_A_RAT_RLL_P" };

            var outcome = ParamWriteByName.Run(
                Values("Q_ASSIST_SPEED", "Q_M_PWM_MIN", "Q_A_RAT_RLL_P", "Q_TAILSIT_ENABLE", "NOT_A_PARAM"),
                vehicle.Write);

            Assert.AreEqual(3, vehicle.Passes.Count);
            // enables first, as Write Params sends them
            Assert.AreEqual("Q_TAILSIT_ENABLE", vehicle.Passes[0][0]);
            Assert.AreEqual("Q_ASSIST_SPEED,Q_A_RAT_RLL_P,Q_M_PWM_MIN,Q_TAILSIT_ENABLE",
                string.Join(",", outcome.Written));
            Assert.AreEqual("NOT_A_PARAM", string.Join(",", outcome.Missing));
        }

        [TestMethod]
        public void AnyEnablesHiddenParametersGoInOnTheFirstPass()
        {
            // OSD2_ENABLE at 0 hides the screen's parameters from the list, but the vehicle has them; a battery
            // monitor's backend parameters only exist after the reboot that sets the backend up
            var vehicle = new FakeVehicle();
            vehicle.Has.UnionWith(new[] { "OSD2_ENABLE", "OSD2_ALTITUDE_EN", "OSD2_BAT_VOLT_EN", "BATT2_MONITOR" });

            var outcome = ParamWriteByName.Run(
                Values("OSD2_ALTITUDE_EN", "OSD2_BAT_VOLT_EN", "BATT2_MONITOR", "BATT2_VOLT_PIN"), vehicle.Write);

            Assert.AreEqual(2, vehicle.Passes.Count);
            Assert.AreEqual("BATT2_MONITOR,OSD2_ALTITUDE_EN,OSD2_BAT_VOLT_EN", string.Join(",", outcome.Written));
            Assert.AreEqual("BATT2_VOLT_PIN", string.Join(",", outcome.Missing));
        }

        [TestMethod]
        public void ReadOnlyParametersAreRefusedAndNotSentAgain()
        {
            var vehicle = new FakeVehicle();
            vehicle.Has.UnionWith(new[] { "A", "STAT_BOOTCNT" });
            vehicle.ReadOnly.Add("STAT_BOOTCNT");

            var outcome = ParamWriteByName.Run(Values("A", "STAT_BOOTCNT", "B"), vehicle.Write);

            Assert.AreEqual("STAT_BOOTCNT", string.Join(",", outcome.Denied));
            Assert.IsFalse(vehicle.Passes[1].Contains("STAT_BOOTCNT"));
            Assert.AreEqual("B", string.Join(",", outcome.Missing));
        }

        [TestMethod]
        public void APassWritingNothingEndsIt()
        {
            var vehicle = new FakeVehicle();

            var outcome = ParamWriteByName.Run(Values("A", "B"), vehicle.Write);

            Assert.AreEqual(1, vehicle.Passes.Count);
            Assert.AreEqual("A,B", string.Join(",", outcome.Missing));
        }

        [TestMethod]
        public void PassesStopAtTheMost()
        {
            // each enable brings the next
            var vehicle = new FakeVehicle();
            vehicle.Has.Add("E1_ENABLE");
            for (var i = 1; i < 8; i++)
                vehicle.Brings["E" + i + "_ENABLE"] = new[] { "E" + (i + 1) + "_ENABLE" };

            var outcome = ParamWriteByName.Run(
                Values(Enumerable.Range(1, 8).Select(i => "E" + i + "_ENABLE").ToArray()), vehicle.Write);

            Assert.AreEqual(ParamWriteByName.MaxPasses, vehicle.Passes.Count);
            Assert.AreEqual(ParamWriteByName.MaxPasses, outcome.Written.Count);
            Assert.AreEqual(8 - ParamWriteByName.MaxPasses, outcome.Missing.Count);
        }

        [TestMethod]
        public void CanceledBeforeAPassWritesNothing()
        {
            var vehicle = new FakeVehicle();
            vehicle.Has.Add("A");

            var outcome = ParamWriteByName.Run(Values("A"), vehicle.Write, () => true);

            Assert.IsTrue(outcome.Canceled);
            Assert.AreEqual(0, vehicle.Passes.Count);
            Assert.AreEqual("A", string.Join(",", outcome.Missing));
        }
    }
}
