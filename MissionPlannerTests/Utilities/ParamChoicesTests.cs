using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MissionPlanner.Utilities.Tests
{
    [TestClass]
    public class ParamChoicesTests
    {
        [TestMethod]
        public void AnOptionIsNamed()
        {
            var choices = ParamChoices.Parse("-1:Auto,0:Disabled,1:ICE: Throttle,0.8:Default", false);

            Assert.AreEqual("Disabled", choices.NameOf(0));
            Assert.AreEqual("Auto", choices.NameOf(-1));
            Assert.AreEqual("ICE: Throttle", choices.NameOf(1));
            Assert.AreEqual("Default", choices.NameOf(0.8));
            Assert.IsNull(choices.NameOf(7));
            Assert.AreEqual("-1: Auto, 0: Disabled, 1: ICE: Throttle, 0.8: Default", choices.Listed);
        }

        [TestMethod]
        public void NothingListedIsNone()
        {
            Assert.IsNull(ParamChoices.Parse("", true));
            Assert.IsNull(ParamChoices.Parse(null, false));
        }

        [TestMethod]
        public void TheBitsSetAreNamed()
        {
            var bits = ParamChoices.Parse("0:GPS, 1:Baro, 3:Compass", true);

            Assert.AreEqual("None", bits.NameOf(0));
            Assert.AreEqual("GPS, Compass", bits.NameOf(9));
            // all of them
            Assert.AreEqual("GPS, Baro, Compass", bits.NameOf(-1));
        }

        [TestMethod]
        public void ABitIsShownByWhatItAdds()
        {
            var bits = ParamChoices.Parse("0:GPS, 1:Baro, 3:Compass, 31:Last", true);

            Assert.AreEqual("1", bits.NumberText(0));
            Assert.AreEqual("8", bits.NumberText(3));
            Assert.AreEqual("2147483648", bits.NumberText(31));
            Assert.AreEqual("1: GPS, 2: Baro, 8: Compass, 2147483648: Last", bits.Listed);
            // an option by its value
            Assert.AreEqual("0.8", ParamChoices.Parse("0.8:Default", false).NumberText(0.8));
        }

        [TestMethod]
        public void ABitIsTurnedOverAsItsTypeHoldsIt()
        {
            Assert.AreEqual(5, ParamChoices.Toggle(1, 2, MAVLink.MAV_PARAM_TYPE.INT32));
            Assert.AreEqual(1, ParamChoices.Toggle(5, 2, MAVLink.MAV_PARAM_TYPE.INT32));
            Assert.AreEqual(-1, ParamChoices.Toggle(127, 7, MAVLink.MAV_PARAM_TYPE.INT8));
            Assert.AreEqual(127, ParamChoices.Toggle(-1, 7, MAVLink.MAV_PARAM_TYPE.INT8));
            Assert.AreEqual(int.MinValue, ParamChoices.Toggle(0, 31, MAVLink.MAV_PARAM_TYPE.INT32));
            Assert.AreEqual(2147483648, ParamChoices.Toggle(0, 31, MAVLink.MAV_PARAM_TYPE.REAL32));
            // every bit of a large one is kept
            Assert.AreEqual(16777217, ParamChoices.Toggle(16777216, 0, MAVLink.MAV_PARAM_TYPE.INT32));
        }
    }
}
