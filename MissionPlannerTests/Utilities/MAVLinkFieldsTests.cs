using System.Linq;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MissionPlanner.Utilities.Tests
{
    [TestClass]
    public class MAVLinkFieldsTests
    {
        private static System.Reflection.FieldInfo Field<T>(string name)
        {
            return MAVLinkFields.Of(typeof(T)).Single(a => a.Name == name);
        }

        [TestMethod]
        public void ANumberIsItsValueAndUnits()
        {
            object data = new MAVLink.mavlink_attitude_t {roll = 0.5f};
            var roll = Field<MAVLink.mavlink_attitude_t>("roll");

            Assert.AreEqual("0.5", MAVLinkFields.Format(roll, data));
            CollectionAssert.AreEqual(new[] {0.5}, MAVLinkFields.Values(roll, data));
            Assert.AreEqual("rad", MAVLinkFields.Units(roll));
            Assert.AreNotEqual("", MAVLinkFields.Description(roll));
        }

        [TestMethod]
        public void WhatCanBeGraphedIsKnownFromTheFieldsType()
        {
            Assert.IsTrue(MAVLinkFields.IsGraphable(Field<MAVLink.mavlink_attitude_t>("roll")));
            Assert.IsTrue(MAVLinkFields.IsGraphable(Field<MAVLink.mavlink_esc_telemetry_1_to_4_t>("temperature")));
            Assert.IsFalse(MAVLinkFields.IsGraphable(Field<MAVLink.mavlink_param_value_t>("param_id")));
            Assert.IsFalse(MAVLinkFields.IsGraphable(Field<MAVLink.mavlink_file_transfer_protocol_t>("payload")));
        }

        [TestMethod]
        public void TextIsReadToItsEndAndNotGraphed()
        {
            var id = new byte[16];
            Encoding.ASCII.GetBytes("RATE_RLL_P").CopyTo(id, 0);
            object data = new MAVLink.mavlink_param_value_t {param_id = id};
            var field = Field<MAVLink.mavlink_param_value_t>("param_id");

            Assert.IsTrue(MAVLinkFields.IsText(field));
            Assert.AreEqual("RATE_RLL_P", MAVLinkFields.Format(field, data));
            Assert.IsNull(MAVLinkFields.Values(field, data));
        }

        [TestMethod]
        public void AnArrayIsALinePerElement()
        {
            var voltages = Enumerable.Range(1, 10).Select(a => (ushort) (a * 1000)).ToArray();
            object data = new MAVLink.mavlink_battery_status_t {voltages = voltages};
            var field = Field<MAVLink.mavlink_battery_status_t>("voltages");

            CollectionAssert.AreEqual(voltages.Select(a => (double) a).ToArray(), MAVLinkFields.Values(field, data));
            Assert.IsTrue(MAVLinkFields.Format(field, data).StartsWith("1000, 2000, 3000"));
        }

        [TestMethod]
        public void APayloadIsListedInPartAndNotGraphed()
        {
            object data = new MAVLink.mavlink_file_transfer_protocol_t {payload = new byte[251]};
            var field = Field<MAVLink.mavlink_file_transfer_protocol_t>("payload");

            Assert.IsNull(MAVLinkFields.Values(field, data));
            Assert.IsTrue(MAVLinkFields.Format(field, data).EndsWith("… (251)"));
        }

        [TestMethod]
        public void UnixTimeIsADate()
        {
            object data = new MAVLink.mavlink_system_time_t {time_unix_usec = 1700000000000000};
            var field = Field<MAVLink.mavlink_system_time_t>("time_unix_usec");

            Assert.AreEqual("2023-11-14 22:13:20.000 UTC", MAVLinkFields.Format(field, data));
        }

        [TestMethod]
        public void AGraphIsTitledByItsFieldAndSender()
        {
            var key = new MAVLinkFieldKey(1, 1, 30, "ATTITUDE", Field<MAVLink.mavlink_attitude_t>("roll"));

            Assert.AreEqual("ATTITUDE.roll", key.Name);
            Assert.AreEqual("ATTITUDE.roll, System 1, Comp 1 AUTOPILOT1", key.Title);
            Assert.AreEqual("AUTOPILOT1", MAVLinkFields.ComponentName(1));
        }
    }
}
