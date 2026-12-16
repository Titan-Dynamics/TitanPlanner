namespace MissionPlanner.Utilities.nfz
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Threading.Tasks;
    using System.Xml;
    using System.Xml.Linq;
    using Flurl.Http;
    using log4net;
    using Newtonsoft.Json;
    using Newtonsoft.Json.Linq;

    /// <summary>
    /// The US temporary flight restrictions (TFRs), from the FAA (tfr.faa.gov). Its map server gives the areas of every
    /// notice in one request, and each notice's own file its areas again with their times, which are fetched once for
    /// each version of the notice. Asked for again every <see cref="RefreshEvery"/>, and kept on disk, so the last ones
    /// are there for a day without internet. Where something isn't known, an area counts as in effect.
    /// </summary>
    public static class USTFR
    {
        private static readonly ILog log =
            LogManager.GetLogger(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        /// <summary>The map server behind tfr.faa.gov's own map.</summary>
        private const string AreasUrl =
            "https://tfr.faa.gov/geoserver/TFR/ows?service=WFS&version=1.1.0&request=GetFeature" +
            "&typeName=TFR:V_TFR_LOC&maxFeatures=1000&outputFormat=application/json&srsname=EPSG:4326";

        private const string NoticeUrl = "https://tfr.faa.gov/download/detail_{0}.xml";

        public static readonly TimeSpan RefreshEvery = TimeSpan.FromMinutes(15);
        private static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(2);
        // without an answer from the FAA for this long, the ones held are too old to show
        private static readonly TimeSpan KeepFor = TimeSpan.FromDays(1);
        private const int TimeoutSeconds = 30;
        // notices' files failing one after another: the rest wait for the next refresh
        private const int GiveUpAfter = 3;

        private static string CacheFile => Path.Combine(Settings.GetDataDirectory(), "ustfr.json");

        /// <summary>When an area is in effect: between two times (UTC; null for no limit), all day or for hours of each day.</summary>
        public sealed class Window
        {
            public DateTime? Start { get; set; }
            public DateTime? End { get; set; }
            public TimeSpan? DailyFrom { get; set; }
            public TimeSpan? DailyTo { get; set; }

            public bool Contains(DateTime utc)
            {
                if (utc < Start || utc >= End)
                    return false;
                if (DailyFrom == null || DailyTo == null || DailyFrom == DailyTo)
                    return true;

                var time = utc.TimeOfDay;
                return DailyFrom < DailyTo
                    ? time >= DailyFrom && time < DailyTo
                    // past midnight UTC
                    : time >= DailyFrom || time < DailyTo;
            }
        }

        /// <summary>An area's outline, each point its latitude and longitude, and its times (none: always in effect).</summary>
        public sealed class Area
        {
            public List<double[]> Points { get; set; } = new List<double[]>();
            public List<Window> Windows { get; set; } = new List<Window>();

            public bool InEffect(DateTime utc) => Windows.Count == 0 || Windows.Any(a => a.Contains(utc));

            /// <summary>Whether its times are all past.</summary>
            public bool Over(DateTime utc) => Windows.Count > 0 && Windows.All(a => utc >= a.End);
        }

        public sealed class Notice
        {
            /// <summary>Its NOTAM number, "6/3494".</summary>
            public string Id { get; set; }

            /// <summary>When the FAA last changed it, as the FAA writes it.</summary>
            public string Modified { get; set; }

            /// <summary>Whether its areas are from its own file, with their times, or only the map server's outlines.</summary>
            public bool Detailed { get; set; }

            public List<Area> Areas { get; set; } = new List<Area>();
        }

        private sealed class Held
        {
            public DateTime Updated { get; set; }
            public List<Notice> Notices { get; set; } = new List<Notice>();
        }

        private static volatile Held _held;
        private static volatile bool _failed;
        private static long _nextTicks;

        /// <summary>Whether it's time to ask the FAA again.</summary>
        public static bool Due(DateTime utc) => utc.Ticks >= System.Threading.Interlocked.Read(ref _nextTicks);

        /// <summary>The notices held, none once they are too old to show.</summary>
        public static IReadOnlyList<Notice> Notices(DateTime utc)
        {
            var held = _held;
            return Fresh(held, utc, KeepFor) ? held.Notices : new List<Notice>();
        }

        /// <summary>Where the TFRs shown are from and how old they are, for the settings.</summary>
        public static string Status(DateTime utc)
        {
            var held = _held;
            return StatusText(Fresh(held, utc, KeepFor) ? held.Updated : (DateTime?) null, _failed);
        }

        public static string StatusText(DateTime? updated, bool failed)
        {
            if (updated == null)
                return failed
                    ? "The FAA can't be reached, so no TFRs are shown."
                    : "TFRs load from the FAA while the map is over the US.";

            var time = updated.Value.ToLocalTime().ToString("g");
            return failed
                ? "The FAA can't be reached: the TFRs shown are from " + time + "."
                : "TFRs from the FAA at " + time + ", refreshed every " + RefreshEvery.TotalMinutes + " minutes.";
        }

        /// <summary>Whether a place is in or near the US or its territories, where there can be TFRs.</summary>
        public static bool Covers(double lat, double lng)
        {
            return In(23.5, 50.5, -126, -65.5) // the contiguous states
                   || In(50, 72.5, -180, -129) || In(50, 55, 171, 180) // Alaska, its islands past the date line
                   || In(17.5, 23.5, -162, -153.5) // Hawaii
                   || In(16.5, 19.5, -69, -63.5) // Puerto Rico and the Virgin Islands
                   || In(12, 21.5, 143.5, 147) // Guam and the Northern Marianas
                   || In(-15.5, -10, -172, -167); // American Samoa

            bool In(double south, double north, double west, double east)
            {
                return lat >= south && lat <= north && lng >= west && lng <= east;
            }
        }

        /// <summary>
        /// Asks the FAA for the TFRs, the ones kept on disk first. Run it on a worker, one at a time; a failure keeps
        /// those held and asks again sooner.
        /// </summary>
        public static async Task Refresh()
        {
            var now = DateTime.UtcNow;
            var held = _held ?? (_held = Read());
            // another run of the planner asked just now
            if (Fresh(held, now, RefreshEvery))
            {
                Next(held.Updated + RefreshEvery);
                return;
            }

            try
            {
                var notices = ParseAreas(await Get(AreasUrl).ConfigureAwait(false));
                var known = new Dictionary<string, Notice>();
                foreach (var notice in held?.Notices ?? new List<Notice>())
                {
                    if (notice.Detailed)
                        known[notice.Id + " " + notice.Modified] = notice;
                }

                int failures = 0;
                for (int i = 0; i < notices.Count; i++)
                {
                    var notice = notices[i];
                    if (known.TryGetValue(notice.Id + " " + notice.Modified, out var same))
                    {
                        notices[i] = same;
                        continue;
                    }

                    if (failures >= GiveUpAfter)
                        continue;

                    try
                    {
                        var url = string.Format(NoticeUrl, Uri.EscapeDataString(notice.Id.Replace('/', '_')));
                        var areas = ParseNotice(await Get(url).ConfigureAwait(false));
                        failures = 0;
                        // else the map server's outlines stay, as in effect
                        if (areas.Count > 0)
                        {
                            notice.Areas = areas;
                            notice.Detailed = true;
                        }
                    }
                    catch (Exception ex)
                    {
                        failures++;
                        log.Warn("TFR " + notice.Id + ": " + ex.Message);
                    }
                }

                held = new Held {Updated = now, Notices = notices};
                _held = held;
                _failed = false;
                Next(now + RefreshEvery);
                Write(held);
                log.Info(notices.Count + " TFR notices from the FAA");
            }
            catch (Exception ex)
            {
                _failed = true;
                Next(DateTime.UtcNow + RetryAfter);
                log.Warn("TFRs: " + ex.Message);
            }
        }

        private static void Next(DateTime utc) => System.Threading.Interlocked.Exchange(ref _nextTicks, utc.Ticks);

        // a time ahead of the clock isn't fresh: the clock was set back
        private static bool Fresh(Held held, DateTime utc, TimeSpan age)
        {
            return held != null && held.Updated <= utc && utc - held.Updated < age;
        }

        private static Task<string> Get(string url) => url.WithTimeout(TimeoutSeconds).GetStringAsync();

        private static Held Read()
        {
            try
            {
                return File.Exists(CacheFile) ? JsonConvert.DeserializeObject<Held>(File.ReadAllText(CacheFile)) : null;
            }
            catch (Exception ex)
            {
                log.Warn(ex);
                return null;
            }
        }

        private static void Write(Held held)
        {
            try
            {
                File.WriteAllText(CacheFile, JsonConvert.SerializeObject(held));
            }
            catch (Exception ex)
            {
                log.Warn(ex);
            }
        }

        /// <summary>
        /// The notices and their outlines from the map server's GeoJSON, without times. There are always some (Washington,
        /// DC), so an answer with none is an error.
        /// </summary>
        public static List<Notice> ParseAreas(string geojson)
        {
            var notices = new Dictionary<string, Notice>();
            foreach (var feature in JObject.Parse(geojson)["features"] as JArray ?? new JArray())
            {
                // "6/3494-1-FDC-F"
                var id = ((string) feature["properties"]?["NOTAM_KEY"] ?? "").Split('-')[0].Trim();
                var geometry = feature["geometry"] as JObject;
                if (id == "" || geometry == null)
                    continue;

                // the outer ring of each polygon
                var coordinates = geometry["coordinates"];
                var rings = (string) geometry["type"] == "Polygon" ? new[] {coordinates?.First}
                    : (string) geometry["type"] == "MultiPolygon" ? coordinates?.Select(a => a.First).ToArray()
                    : null;
                foreach (var ring in rings ?? new JToken[0])
                {
                    var points = ring?.Select(a => new[] {(double) a[1], (double) a[0]}).ToList();
                    if (points == null || points.Count < 3)
                        continue;

                    if (!notices.TryGetValue(id, out var notice))
                        notices[id] = notice = new Notice
                        {
                            Id = id,
                            Modified = (string) feature["properties"]["LAST_MODIFICATION_DATETIME"] ?? ""
                        };
                    notice.Areas.Add(new Area {Points = points});
                }
            }

            if (notices.Count == 0)
                throw new InvalidDataException("no TFRs in the FAA's answer");
            return notices.Values.ToList();
        }

        /// <summary>A notice's areas and their times from its own file; none if any of its areas has no outline.</summary>
        public static List<Area> ParseNotice(string xml)
        {
            var areas = new List<Area>();
            using (var reader = XmlReader.Create(new StringReader(xml),
                new XmlReaderSettings {DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null}))
            {
                foreach (var group in XDocument.Load(reader).Descendants("TFRAreaGroup"))
                {
                    var points = (group.Element("abdMergedArea")?.Elements("Avx") ?? new XElement[0])
                        .Select(a => new[] {Degrees((string) a.Element("geoLat")), Degrees((string) a.Element("geoLong"))})
                        .ToList();
                    if (points.Count < 3)
                        return new List<Area>();

                    areas.Add(new Area
                    {
                        Points = points,
                        Windows = group.Descendants("ScheduleGroup").Select(ParseWindow).ToList()
                    });
                }
            }

            return areas;
        }

        private static Window ParseWindow(XElement schedule)
        {
            var window = new Window
            {
                Start = Time((string) schedule.Element("dateEffective")),
                End = Time((string) schedule.Element("dateExpire"))
            };
            // "DLY 1200-2200": the hours of each day, on dates that don't matter
            if (string.Equals((string) schedule.Element("isTimeSeparate"), "TRUE", StringComparison.OrdinalIgnoreCase))
            {
                window.DailyFrom = Time((string) schedule.Element("startTime"))?.TimeOfDay;
                window.DailyTo = Time((string) schedule.Element("endTime"))?.TimeOfDay;
            }

            return window;
        }

        // "2026-12-20T08:22:00": UTC, whatever time zone the file names beside it
        private static DateTime? Time(string text)
        {
            return DateTime.TryParseExact(text, "yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var time)
                ? time
                : (DateTime?) null;
        }

        // "39.35990574N", "077.03638889W"
        private static double Degrees(string text)
        {
            var hemisphere = text[text.Length - 1];
            var degrees = double.Parse(text.Substring(0, text.Length - 1), NumberStyles.Float, CultureInfo.InvariantCulture);
            return hemisphere == 'S' || hemisphere == 'W' ? -degrees : degrees;
        }
    }
}
