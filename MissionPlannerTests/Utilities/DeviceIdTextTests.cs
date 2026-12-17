using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MissionPlanner.Utilities.Tests
{
    [TestClass]
    public class DeviceIdTextTests
    {
        private static string NameOf(string param)
        {
            return DeviceIdText.SensorOf(param)?.Name;
        }

        private static void Check(string param, uint id, string type, string bus, string address)
        {
            Assert.AreEqual(type, DeviceIdText.TypeOf(param, id), param);
            Assert.AreEqual(bus, DeviceIdText.BusOf(id), param);
            Assert.AreEqual(address, DeviceIdText.AddressOf(id), param);
        }

        [TestMethod]
        public void SensorsAreNamedFromTheirParameters()
        {
            Assert.AreEqual("Accelerometer 1", NameOf("INS_ACC_ID"));
            Assert.AreEqual("Accelerometer 2", NameOf("INS_ACC2_ID"));
            Assert.AreEqual("Accelerometer 4", NameOf("INS4_ACC_ID"));
            Assert.AreEqual("Gyro 3", NameOf("INS_GYR3_ID"));
            Assert.AreEqual("Compass 1", NameOf("COMPASS_DEV_ID"));
            Assert.AreEqual("Compass 8", NameOf("COMPASS_DEV_ID8"));
            Assert.AreEqual("Compass priority 2", NameOf("COMPASS_PRIO2_ID"));
            Assert.AreEqual("Barometer 1", NameOf("BARO1_DEVID"));
            Assert.AreEqual("Airspeed sensor", NameOf("ARSPD_DEVID"));
            Assert.AreEqual("Airspeed sensor 2", NameOf("ARSPD2_DEVID"));
        }

        [TestMethod]
        public void OnesWithoutANameKeepTheirParameters()
        {
            Assert.AreEqual("CAL_MAG0_ID", NameOf("CAL_MAG0_ID"));
            Assert.AreEqual("FLOW_DEVID", NameOf("FLOW_DEVID"));
        }

        [TestMethod]
        public void ParametersThatHoldNoDeviceAreLeftOut()
        {
            foreach (var param in new[]
                {"TKOFF_THR_IDLE", "ADSB_ICAO_ID", "TEMP1_SRC_ID", "RNGFND1_RECV_ID", "GRIP_CAN_ID", "SIM_MAG1_DEVID", "SIM_MAG_SAVE_IDS"})
                Assert.IsNull(NameOf(param), param);
        }

        [TestMethod]
        public void SensorsAreListedByKindAndNumber()
        {
            int Place(string param) => DeviceIdText.SensorOf(param).Value.Place;

            Assert.IsTrue(Place("INS_ACC3_ID") < Place("INS_GYR_ID"));
            Assert.IsTrue(Place("COMPASS_DEV_ID") < Place("COMPASS_DEV_ID2"));
            Assert.IsTrue(Place("COMPASS_DEV_ID8") < Place("BARO1_DEVID"));
            Assert.IsTrue(Place("ARSPD2_DEVID") < Place("FLOW_DEVID"));
        }

        [TestMethod]
        public void AnIdSaysWhatTheSensorIsAndWhere()
        {
            Check("INS_ACC_ID", 0x34 << 16 | 1 << 8 | 4 << 3 | 2, "ICM42688", "SPI 4", "1");
            Check("COMPASS_DEV_ID2", 0x0A << 16 | 0x0E << 8 | 1 << 3 | 1, "IST8310", "I2C 1", "0x0E");
            Check("COMPASS_DEV_ID", 97539, "DroneCAN sensor 1", "CAN 1", "Node 125");
            Check("BARO1_DEVID", 65540, "Simulated", "Simulator 0", "0");
            Check("ARSPD_DEVID", 524288, "Analog", "", "");
            Check("MAV2_DEVID", 65798, "Serial port", "Serial", "1");
            Check("BARO2_DEVID", 0xF0 << 16 | 0x76 << 8 | 1, "Type 240", "I2C 0", "0x76");
        }
    }
}
