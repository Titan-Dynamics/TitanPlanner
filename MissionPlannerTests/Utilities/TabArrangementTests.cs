using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MissionPlanner.Utilities.Tests
{
    /// <summary>
    /// The FLY screen's tabs under the HUD and under the map, from their defaults and the lists kept in the settings.
    /// </summary>
    [TestClass]
    public class TabArrangementTests
    {
        // the screen's order
        private static readonly string[] Tabs =
        {
            "tabQuick", "tabActions", "tabParams", "tabMessages", "tabTransponder", "tabGauges", "tabLiveData", "tab3DMap",
            "tabPlugin"
        };

        private static readonly string[] HudDefaults = {"tabActions", "tabQuick"};
        private static readonly string[] MapDefaults = {"tab3DMap", "tabMessages", "tabParams", "tabLiveData"};
        private static readonly string[] RemovedDefaults = {"tabTransponder", "tabGauges"};

        private static (System.Collections.Generic.List<string> Hud, System.Collections.Generic.List<string> Map)
            Arrange(string hud, string map, string removed, string[] tabs = null)
        {
            return TabArrangement.Arrange(tabs ?? Tabs, HudDefaults, MapDefaults, RemovedDefaults, hud, map, removed);
        }

        [TestMethod]
        public void AtFirstEachSideHasItsDefaultsInTheirOrder()
        {
            var sides = Arrange(null, null, null);

            CollectionAssert.AreEqual(new[] {"tabActions", "tabQuick", "tabPlugin"}, sides.Hud);
            CollectionAssert.AreEqual(new[] {"tab3DMap", "tabMessages", "tabParams", "tabLiveData"}, sides.Map);
        }

        [TestMethod]
        public void AtFirstATabTheDefaultsDontNameIsAtTheEndOfTheHuds()
        {
            var sides = Arrange(null, null, null);

            Assert.AreEqual("tabPlugin", sides.Hud[sides.Hud.Count - 1]);
            CollectionAssert.DoesNotContain(sides.Hud, "tabTransponder");
            CollectionAssert.DoesNotContain(sides.Hud, "tabGauges");
        }

        [TestMethod]
        public void TheKeptOrderIsKept()
        {
            var sides = Arrange("tabQuick;tabMessages;", "tabLiveData;tabActions;", "tabParams;tab3DMap;tabPlugin;");

            CollectionAssert.AreEqual(new[] {"tabQuick", "tabMessages"}, sides.Hud);
            CollectionAssert.AreEqual(new[] {"tabLiveData", "tabActions"}, sides.Map);
        }

        [TestMethod]
        public void ATabNoKeptListNamesGoesWhereItWouldByDefault()
        {
            // tabActions, tabTransponder, tabGauges, tabLiveData, tab3DMap and tabPlugin came after the lists were kept
            var sides = Arrange("tabQuick;", "tabParams;", "tabMessages;");

            CollectionAssert.AreEqual(new[] {"tabQuick", "tabActions", "tabPlugin"}, sides.Hud);
            CollectionAssert.AreEqual(new[] {"tabParams", "tabLiveData", "tab3DMap"}, sides.Map);
        }

        [TestMethod]
        public void ATabRemovedByDefaultStaysWhereTheUserPutIt()
        {
            var sides = Arrange("tabQuick;tabTransponder;", "tab3DMap;tabGauges;",
                "tabActions;tabParams;tabMessages;tabLiveData;tabPlugin;");

            CollectionAssert.AreEqual(new[] {"tabQuick", "tabTransponder"}, sides.Hud);
            CollectionAssert.AreEqual(new[] {"tab3DMap", "tabGauges"}, sides.Map);
        }

        [TestMethod]
        public void ATabOnBothSidesIsUnderTheMap()
        {
            var sides = Arrange("tabQuick;tabParams;tabActions;tabPlugin;", "tabParams;tabLiveData;tab3DMap;tabMessages;",
                "");

            CollectionAssert.AreEqual(new[] {"tabQuick", "tabActions", "tabPlugin"}, sides.Hud);
            CollectionAssert.AreEqual(new[] {"tabParams", "tabLiveData", "tab3DMap", "tabMessages"}, sides.Map);
        }

        [TestMethod]
        public void TabsThatCannotShowAreLeftOut()
        {
            var sides = Arrange("tabQuick;tabActions;", "tabParams;tab3DMap;", "", new[] {"tabQuick", "tabParams"});

            CollectionAssert.AreEqual(new[] {"tabQuick"}, sides.Hud);
            CollectionAssert.AreEqual(new[] {"tabParams"}, sides.Map);
        }

        [TestMethod]
        public void ASideLeftEmptyStaysEmpty()
        {
            var sides = Arrange("", "tabQuick;tabActions;tabParams;tabMessages;tabLiveData;tab3DMap;tabPlugin;",
                "tabTransponder;tabGauges;");

            Assert.AreEqual(0, sides.Hud.Count);
            Assert.AreEqual(7, sides.Map.Count);
        }

        [TestMethod]
        public void JoinEndsEveryNameWithASemicolon()
        {
            Assert.AreEqual("tabQuick;tabParams;", TabArrangement.Join(new[] {"tabQuick", "tabParams"}));
            Assert.AreEqual("", TabArrangement.Join(new string[0]));
        }
    }
}
