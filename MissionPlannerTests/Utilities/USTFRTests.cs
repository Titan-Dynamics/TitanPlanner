using System;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MissionPlanner.Utilities.nfz;

namespace MissionPlanner.Utilities.Tests
{
    /// <summary>The US TFRs, as the FAA's map server and notices' files give them.</summary>
    [TestClass]
    public class USTFRTests
    {
        private static DateTime Utc(int month, int day, int hour, int minute = 0, int year = 2026)
        {
            return new DateTime(year, month, day, hour, minute, 0, DateTimeKind.Utc);
        }

        private static string Feature(string key, string geometry)
        {
            return "{\"type\":\"Feature\",\"geometry\":" + geometry + ",\"properties\":{\"NOTAM_KEY\":\"" + key +
                   "\",\"LAST_MODIFICATION_DATETIME\":\"202612160213\"}}";
        }

        private static string Features(params string[] features)
        {
            return "{\"type\":\"FeatureCollection\",\"features\":[" + string.Join(",", features) + "]}";
        }

        private const string Triangle =
            "{\"type\":\"Polygon\",\"coordinates\":[[[-80.5,28.5],[-80.0,28.5],[-80.0,29.0],[-80.5,28.5]]]}";

        private static string Group(string schedule, string points = null)
        {
            return "<TFRAreaGroup><abdMergedArea>" + (points ??
                       "<Avx><geoLat>39.35990574N</geoLat><geoLong>077.03638889W</geoLong></Avx>" +
                       "<Avx><geoLat>14.50000000S</geoLat><geoLong>144.75000000E</geoLong></Avx>" +
                       "<Avx><geoLat>39.00000000N</geoLat><geoLong>077.50000000W</geoLong></Avx>") +
                   "</abdMergedArea>" + schedule + "</TFRAreaGroup>";
        }

        private static string Schedule(string from, string to, string dailyFrom = null, string dailyTo = null)
        {
            return "<ScheduleGroup><isTimeSeparate>" + (dailyFrom != null ? "TRUE" : "FALSE") + "</isTimeSeparate>" +
                   (from != null ? "<dateEffective>" + from + "</dateEffective>" : "") +
                   (to != null ? "<dateExpire>" + to + "</dateExpire>" : "") +
                   (dailyFrom != null ? "<startTime>" + dailyFrom + "</startTime><endTime>" + dailyTo + "</endTime>" : "") +
                   "</ScheduleGroup>";
        }

        private static USTFR.Area Area(string schedule)
        {
            return USTFR.ParseNotice("<XNOTAM-Update>" + Group(schedule) + "</XNOTAM-Update>").Single();
        }

        [TestMethod]
        public void TheMapServersAreasAreGroupedByNotice()
        {
            var notices = USTFR.ParseAreas(Features(Feature("6/3494-1-FDC-F", Triangle),
                Feature("6/2481-1-FDC-F", Triangle), Feature("6/2481-1-FDC-F", Triangle)));

            CollectionAssert.AreEqual(new[] {"6/3494", "6/2481"}, notices.Select(a => a.Id).ToArray());
            CollectionAssert.AreEqual(new[] {1, 2}, notices.Select(a => a.Areas.Count).ToArray());
            Assert.AreEqual("202612160213", notices[0].Modified);
            // latitude first, where GeoJSON has longitude first
            CollectionAssert.AreEqual(new[] {28.5, -80.5}, notices[0].Areas[0].Points[0]);
        }

        [TestMethod]
        public void AMultiPolygonIsAnAreaForEachAndANoticeWithoutOneIsLeftOut()
        {
            var notices = USTFR.ParseAreas(Features(
                Feature("6/1-1-FDC-F", "{\"type\":\"MultiPolygon\",\"coordinates\":[[[[1,2],[3,4],[5,6]]],[[[1,2],[3,4],[5,6]]]]}"),
                Feature("6/2-1-FDC-F", "null")));

            Assert.AreEqual(2, notices.Single().Areas.Count);
        }

        [TestMethod]
        public void AnAnswerWithNoTfrsIsAnError()
        {
            Assert.ThrowsException<InvalidDataException>(() => USTFR.ParseAreas(Features()));
            Assert.ThrowsException<InvalidDataException>(() => USTFR.ParseAreas("{\"error\":\"down\"}"));
        }

        [TestMethod]
        public void OnlyTheMapServersOutlineCountsAsInEffect()
        {
            var area = USTFR.ParseAreas(Features(Feature("6/1-1-FDC-F", Triangle)))[0].Areas[0];

            Assert.IsTrue(area.InEffect(Utc(12, 16, 0)));
            Assert.IsFalse(area.Over(Utc(12, 16, 0)));
        }

        [TestMethod]
        public void ANoticesPointsTakeTheirHemispheres()
        {
            var points = Area("").Points;

            CollectionAssert.AreEqual(new[] {39.35990574, -77.03638889}, points[0]);
            CollectionAssert.AreEqual(new[] {-14.5, 144.75}, points[1]);
        }

        [TestMethod]
        public void AnAreaIsInEffectFromItsStartUntilItsEndInUtc()
        {
            var area = Area(Schedule("2026-12-20T08:22:00", "2026-12-20T11:49:00"));

            Assert.IsFalse(area.InEffect(Utc(12, 20, 8, 21)));
            Assert.IsTrue(area.InEffect(Utc(12, 20, 8, 22)));
            Assert.IsFalse(area.Over(Utc(12, 20, 11, 48)));
            Assert.IsFalse(area.InEffect(Utc(12, 20, 11, 49)));
            Assert.IsTrue(area.Over(Utc(12, 20, 11, 49)));
        }

        [TestMethod]
        public void AMissingStartOrEndIsNoLimit()
        {
            var started = Area(Schedule("2025-05-06T23:30:00", null));
            Assert.IsTrue(started.InEffect(Utc(1, 1, 0, 0, 2030)));
            Assert.IsFalse(started.Over(Utc(1, 1, 0, 0, 2030)));
            Assert.IsTrue(Area(Schedule(null, "2027-01-01T05:59:00")).InEffect(Utc(1, 1, 0, 0, 2020)));
            Assert.IsTrue(Area("").InEffect(Utc(12, 16, 0)));
        }

        [TestMethod]
        public void DailyHoursAreInEffectEachDayBetweenItsDates()
        {
            // "2611301200 UNTIL 2612182200 DLY 1200-2200", the file's hours on other dates
            var area = Area(Schedule("2026-11-30T12:00:00", "2026-12-18T22:00:00", "2026-11-29T12:00:00",
                "2026-12-17T22:00:00"));

            Assert.IsTrue(area.InEffect(Utc(12, 5, 12)));
            Assert.IsFalse(area.InEffect(Utc(12, 5, 22)));
            Assert.IsFalse(area.Over(Utc(12, 5, 22)));
            Assert.IsFalse(area.InEffect(Utc(11, 29, 13)));
            Assert.IsTrue(area.Over(Utc(12, 18, 22)));
        }

        [TestMethod]
        public void DailyHoursCanPassMidnight()
        {
            var area = Area(Schedule("2026-12-14T14:00:00", "2026-12-19T02:00:00", "2026-12-14T14:00:00",
                "2026-12-19T02:00:00"));

            Assert.IsTrue(area.InEffect(Utc(12, 15, 23)));
            Assert.IsTrue(area.InEffect(Utc(12, 16, 1)));
            Assert.IsFalse(area.InEffect(Utc(12, 16, 2)));
        }

        [TestMethod]
        public void ANoticeWithAnAreaInWordsOnlyGivesNone()
        {
            Assert.AreEqual(0, USTFR.ParseNotice("<XNOTAM-Update>" + Group("") + Group("", "<txtRmk/>") +
                                                 "</XNOTAM-Update>").Count);
        }

        [TestMethod]
        public void TheUsAndItsTerritoriesAreCovered()
        {
            Assert.IsTrue(USTFR.Covers(38.9, -77.0), "Washington, DC");
            Assert.IsTrue(USTFR.Covers(64.3, -149.2), "Alaska");
            Assert.IsTrue(USTFR.Covers(21.3, -157.9), "Hawaii");
            Assert.IsTrue(USTFR.Covers(18.4, -66.1), "Puerto Rico");
            Assert.IsTrue(USTFR.Covers(13.5, 144.8), "Guam");
            Assert.IsFalse(USTFR.Covers(51.5, -0.1), "London");
            Assert.IsFalse(USTFR.Covers(-35.4, 149.2), "Canberra");
        }

        [TestMethod]
        public void TheStatusSaysHowOldTheyAreAndWhenTheFaaCantBeReached()
        {
            var updated = Utc(12, 16, 6);
            var time = updated.ToLocalTime().ToString("g");

            StringAssert.Contains(USTFR.StatusText(updated, false), time);
            StringAssert.Contains(USTFR.StatusText(updated, true), "can't be reached");
            StringAssert.Contains(USTFR.StatusText(updated, true), time);
            StringAssert.Contains(USTFR.StatusText(null, true), "no TFRs");
        }
    }
}
