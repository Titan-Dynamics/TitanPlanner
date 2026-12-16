using System;
using System.Globalization;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MissionPlanner.Utilities.Tests
{
    /// <summary>The Log Index's times, distances and dates, and how it breaks a folder over lines.</summary>
    [TestClass]
    public class LogIndexTextTests
    {
        // every character as wide as any other
        private static string[] Wrap(string path, int width)
        {
            return LogIndexText.WrapPath(path, width, a => a.Length).ToArray();
        }

        [TestMethod]
        public void TimesAreHoursMinutesAndSeconds()
        {
            Assert.AreEqual("00:00:00", LogIndexText.Duration(0));
            Assert.AreEqual("00:53:16", LogIndexText.Duration(3196));
            Assert.AreEqual("01:14:51", LogIndexText.Duration(4490.9));
            Assert.AreEqual("01:00:00", LogIndexText.Duration(3599.5));
            Assert.AreEqual("30:00:05", LogIndexText.Duration(30 * 3600 + 5));
            Assert.AreEqual("00:00:00", LogIndexText.Duration(-5));
            Assert.AreEqual("00:00:00", LogIndexText.Duration(double.NaN));
        }

        [TestMethod]
        public void DatesAreWrittenAsTheSystemWritesThem()
        {
            var date = new DateTime(2026, 12, 15, 16, 5, 30);
            // without the user's own changes to the formats; newer Windows puts a narrow space before AM and PM
            Assert.AreEqual("12/15/2026 4:05 PM",
                LogIndexText.Date(date, new CultureInfo("en-US", false)).Replace('\u202f', ' '));
            Assert.AreEqual("15.12.2026 16:05", LogIndexText.Date(date, new CultureInfo("de-DE", false)));
            Assert.AreEqual("", LogIndexText.Date(DateTime.MinValue));
        }

        [TestMethod]
        public void LongDistancesAreKilometers()
        {
            Assert.AreEqual("2,685 m", LogIndexText.Distance(2685.2, CultureInfo.InvariantCulture));
            Assert.AreEqual("143.9 km", LogIndexText.Distance(143883.8, CultureInfo.InvariantCulture));
        }

        [TestMethod]
        public void APathThatFitsIsOneLine()
        {
            CollectionAssert.AreEqual(new[] {@"C:\logs\SITL"}, Wrap(@"C:\logs\SITL", 12));
            Assert.AreEqual(0, Wrap("", 10).Length);
            Assert.AreEqual(0, Wrap(null, 10).Length);
        }

        [TestMethod]
        public void APathBreaksAfterItsSlashes()
        {
            CollectionAssert.AreEqual(new[] {@"C:\Users\", @"Documents\", @"logs\SITL\1"},
                Wrap(@"C:\Users\Documents\logs\SITL\1", 12));
            CollectionAssert.AreEqual(new[] {@"\\server\", @"share\logs"}, Wrap(@"\\server\share\logs", 10));
        }

        [TestMethod]
        public void ANameTooWideIsBrokenAndNothingIsLost()
        {
            const string path = @"C:\averyveryverylongfolder\x";
            for (int width = 0; width < 30; width++)
            {
                var lines = Wrap(path, width);
                Assert.AreEqual(path, string.Concat(lines));
                Assert.IsTrue(lines.All(a => a.Length <= Math.Max(1, width)), "width " + width);
            }
        }
    }
}
