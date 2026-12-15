using MissionPlanner.Joystick;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MissionPlanner.ArduPilot.Tests
{
    [TestClass]
    public class JoystickConfigFileTests
    {
        [TestMethod]
        public void ConfigurationsFromBeforeKeepTheirNames()
        {
            // Mission Planner's files, one per vehicle type, read as they are
            Assert.AreEqual("joystickaxisArduPlane.xml", JoystickBase.ConfigFileName("joystickaxis", "ArduPlane", ""));
            Assert.AreEqual("joystickbuttons.xml", JoystickBase.ConfigFileName("joystickbuttons", "", null));

            Assert.AreEqual(("ArduCopter2", ""), JoystickBase.ParseConfigFileName("joystickaxis", "joystickaxisArduCopter2.xml"));
            Assert.AreEqual(("", ""), JoystickBase.ParseConfigFileName("joystickbuttons", "joystickbuttons.xml"));
        }

        [TestMethod]
        public void EachJoystickHasItsOwnPerType()
        {
            var name = JoystickBase.ConfigFileName("joystickaxis", "ArduRover", "T-Flight Hotas X");
            Assert.AreEqual("joystickaxisArduRover-T-Flight Hotas X.xml", name);
            Assert.AreEqual(("ArduRover", "T-Flight Hotas X"), JoystickBase.ParseConfigFileName("joystickaxis", name));

            Assert.AreEqual(("", "Gamepad"), JoystickBase.ParseConfigFileName("joystickbuttons", "joystickbuttons-Gamepad.xml"));
        }

        [TestMethod]
        public void JoystickNamesAreMadeSafeForFiles()
        {
            Assert.AreEqual("Pad_1_ _x_", JoystickBase.ConfigFileDevice(" Pad/1: |x? "));
            var name = JoystickBase.ConfigFileName("joystickaxis", "ArduPlane", "Pad/1");
            Assert.AreEqual("joystickaxisArduPlane-Pad_1.xml", name);
        }

        [TestMethod]
        public void OtherFilesAreNotConfigurations()
        {
            Assert.IsNull(JoystickBase.ParseConfigFileName("joystickaxis", "joystickaxisArduSub.xml"));
            Assert.IsNull(JoystickBase.ParseConfigFileName("joystickaxis", "joystickbuttonsArduPlane.xml"));
            Assert.IsNull(JoystickBase.ParseConfigFileName("joystickaxis", "joystickaxisArduPlane.xml.tmp"));
        }
    }
}
