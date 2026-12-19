using System;
using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MissionPlanner.Utilities.Tests
{
    [TestClass]
    public class MotorReversalTests
    {
        static Func<string, double?> Vehicle(Dictionary<string, double> param)
        {
            return name => param.TryGetValue(name, out var value) ? value : (double?)null;
        }

        [TestMethod]
        public void AFirmwareWithoutTheMaskCantReverse()
        {
            Assert.IsFalse(MotorReversal.Can(Vehicle(new Dictionary<string, double> { ["MOT_PWM_TYPE"] = 6 })));
            Assert.IsTrue(MotorReversal.Can(Vehicle(new Dictionary<string, double> { [MotorReversal.Mask] = 0 })));
        }

        [TestMethod]
        public void AnOutputIsReversedByItsBit()
        {
            var param = Vehicle(new Dictionary<string, double> { [MotorReversal.Mask] = 0b1010 });
            Assert.IsFalse(MotorReversal.IsReversed(param, 1));
            Assert.IsTrue(MotorReversal.IsReversed(param, 2));
            Assert.IsFalse(MotorReversal.IsReversed(param, 3));
            Assert.IsTrue(MotorReversal.IsReversed(param, 4));
            // no output
            Assert.IsFalse(MotorReversal.IsReversed(param, 0));
        }

        [TestMethod]
        public void SettingABitLeavesTheOthers()
        {
            Assert.AreEqual(0b1011, MotorReversal.With(0b1010, 1, true));
            Assert.AreEqual(0b1000, MotorReversal.With(0b1010, 2, false));
            Assert.AreEqual(0b1010, MotorReversal.With(0b1010, 2, true));
            Assert.AreEqual(0b1010, MotorReversal.With(0b1010, 3, false));
        }

        [TestMethod]
        public void TheLastOutputIsTheSignBit()
        {
            // the vehicle's int32
            Assert.AreEqual(int.MinValue, MotorReversal.With(0, 32, true));
            Assert.AreEqual(int.MinValue + 1, MotorReversal.With(int.MinValue, 1, true));
            Assert.AreEqual(1, MotorReversal.With(int.MinValue + 1, 32, false));
            Assert.IsTrue(MotorReversal.IsReversed(Vehicle(new Dictionary<string, double> { [MotorReversal.Mask] = int.MinValue }), 32));
        }

        [TestMethod]
        public void CopterMotorsAreOnDShotByTheirPwmType()
        {
            foreach (var type in new[] { 4, 5, 6, 7 })
                Assert.IsTrue(MotorReversal.OnDShot(Vehicle(new Dictionary<string, double> { ["MOT_PWM_TYPE"] = type }), 3, true, false),
                    "type " + type);
            foreach (var type in new[] { 0, 1, 2, 3, 8, 9 })
                Assert.IsFalse(MotorReversal.OnDShot(Vehicle(new Dictionary<string, double> { ["MOT_PWM_TYPE"] = type }), 3, true, false),
                    "type " + type);
        }

        [TestMethod]
        public void AQuadplanesMotorsGoByItsOwnPwmType()
        {
            var param = Vehicle(new Dictionary<string, double> { ["Q_M_PWM_TYPE"] = 6 });
            Assert.IsTrue(MotorReversal.OnDShot(param, 5, true, false));
            // its forward motor isn't one of them
            Assert.IsFalse(MotorReversal.OnDShot(param, 3, false, false));
        }

        [TestMethod]
        public void ARoversPwmTypesAreNumberedApart()
        {
            // Normal, OneShot, OneShot125, BrushedWithRelay, BrushedBiPolar, then DShot150 to DShot1200
            Assert.IsFalse(MotorReversal.OnDShot(Vehicle(new Dictionary<string, double> { ["MOT_PWM_TYPE"] = 4 }), 1, true, true));
            Assert.IsTrue(MotorReversal.OnDShot(Vehicle(new Dictionary<string, double> { ["MOT_PWM_TYPE"] = 5 }), 1, true, true));
            Assert.IsTrue(MotorReversal.OnDShot(Vehicle(new Dictionary<string, double> { ["MOT_PWM_TYPE"] = 8 }), 1, true, true));
        }

        [TestMethod]
        public void OtherOutputsAreOnDShotByTheBLHeliMask()
        {
            var param = Vehicle(new Dictionary<string, double> { ["SERVO_BLH_MASK"] = 0b100, ["SERVO_BLH_OTYPE"] = 5, ["MOT_PWM_TYPE"] = 0 });
            Assert.IsTrue(MotorReversal.OnDShot(param, 3, false, false));
            Assert.IsTrue(MotorReversal.OnDShot(param, 3, true, false));
            Assert.IsFalse(MotorReversal.OnDShot(param, 2, false, false));
            Assert.IsFalse(MotorReversal.OnDShot(param, 2, true, false));

            // OneShot isn't DShot
            var oneShot = Vehicle(new Dictionary<string, double> { ["SERVO_BLH_MASK"] = 0b100, ["SERVO_BLH_OTYPE"] = 1 });
            Assert.IsFalse(MotorReversal.OnDShot(oneShot, 3, false, false));
        }

        [TestMethod]
        public void CommandsAreOnForAnyEscType()
        {
            Assert.IsFalse(MotorReversal.CommandsAreOn(Vehicle(new Dictionary<string, double>())));
            Assert.IsFalse(MotorReversal.CommandsAreOn(Vehicle(new Dictionary<string, double> { [MotorReversal.Commands] = 0 })));
            foreach (var type in new[] { 1, 2, 3, 4 })
                Assert.IsTrue(MotorReversal.CommandsAreOn(Vehicle(new Dictionary<string, double> { [MotorReversal.Commands] = type })));
        }
    }
}
