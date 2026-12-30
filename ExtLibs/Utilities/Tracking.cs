using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using log4net;
using Newtonsoft.Json;

namespace MissionPlanner.Utilities
{
    /// <summary>
    /// Anonymous usage statistics, sent to PostHog: the screens opened, firmware uploads, timings, exceptions and the
    /// app's own events (the vehicles' flights, <c>MissionPlanner.Utilities.FlightTracking</c>, and the runs, updates,
    /// features and transfers, <c>MissionPlanner.Utilities.UsageStats</c>), under the install's random id
    /// (<see cref="cid"/>) and without a person profile. Every event says which build sent it (<see cref="Channel"/>,
    /// <see cref="DebugBuild"/>) and whether a simulator was connected (<see cref="Simulator"/>). They wait in a queue
    /// and go in batches from the thread pool; a failed send is dropped, and nothing is sent while
    /// <see cref="OptOut"/> is set.
    /// </summary>
    public class Tracking
    {
        private static readonly ILog log =
     LogManager.GetLogger(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        // the PostHog project's API key: public and write-only, it can only add events
        const string ApiKey = "phc_pP9pQBtwqPpyX3efnSbPajeEwurroy9drLNTg9XgXcyb";

        // the project is on PostHog's US cloud
        const string Host = "https://us.i.posthog.com";

        static readonly Uri batchEndpoint = new Uri(Host + "/batch/");

        // events gather for batchDelay before they go, a send gets sendTimeout, and at exit the last ones get exitWait
        static readonly TimeSpan batchDelay = TimeSpan.FromSeconds(2);
        static readonly TimeSpan sendTimeout = TimeSpan.FromSeconds(10);
        static readonly TimeSpan exitWait = TimeSpan.FromSeconds(1);

        // a session ends after 30 minutes without events, or after a day
        static readonly TimeSpan sessionIdle = TimeSpan.FromMinutes(30);
        static readonly TimeSpan sessionLimit = TimeSpan.FromHours(24);

        const int maxQueued = 1000;
        const int maxBatch = 100;

        // each different exception is sent once a run, and no more than this many of them
        const int maxExceptions = 50;

        // and each event sent once a run (a feature used, a tab opened), no more than this many
        const int maxOnce = 500;

        // the events before it that an exception says
        const int maxRecent = 15;

        static string currentscreen = "";

        public static bool OptOut = false;

        /// <summary>
        /// The channel the build is for, which every event says: "release", "development", or "local" for one built
        /// elsewhere than the release builds.
        /// </summary>
        public static string Channel { get; set; }

        /// <summary>Whether the app is a debug build, which every event says.</summary>
        public static bool DebugBuild { get; set; }

        /// <summary>
        /// Whether the app is connected to a simulator (SITL) as an event happens, which it then says; null until the
        /// app can tell.
        /// </summary>
        public static Func<bool> Simulator { get; set; }

        /// <summary>
        /// What the app is doing as an exception happens, which it then says: whether it is connected, to what kind of
        /// vehicle and by what kind of link. Null until the app can tell.
        /// </summary>
        public static Func<IDictionary<string, object>> State { get; set; }

        public static Guid cid
        {
            get => _cid;
            set
            {
                _cid = value;
            }
        }

        private static Guid _cid = new Guid();

        static readonly object sync = new object();
        static List<QueuedEvent> queue = new List<QueuedEvent>();
        static bool sending;
        static Task inflight;
        static readonly HashSet<string> exceptionsSent = new HashSet<string>();
        static readonly HashSet<string> sentOnce = new HashSet<string>();
        static readonly Queue<KeyValuePair<DateTime, string>> recent = new Queue<KeyValuePair<DateTime, string>>();
        static readonly Stopwatch running = Stopwatch.StartNew();
        static string sessionId;
        static DateTime sessionStart;
        static DateTime lastEvent;

        static readonly object clientLock = new object();
        static HttpClient client;

        class QueuedEvent
        {
            public string Name;
            public string Timestamp;
            public Dictionary<string, object> Properties;
            public Exception Exception;
            public bool Handled;
        }

        static Tracking()
        {
            try
            {
                // the window has closed by then
                AppDomain.CurrentDomain.ProcessExit += (sender, e) => Flush();
            }
            catch
            {
            }
        }

        public static void AddEvent(string cat, string action, string label, string value)
        {
            try
            {
                var properties = new Dictionary<string, object> {{"action", action}};
                if (!string.IsNullOrEmpty(label))
                    properties["label"] = label;
                if (!string.IsNullOrEmpty(value))
                {
                    double number;
                    properties["value"] =
                        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out number)
                            ? (object) number
                            : value;
                }

                Capture(string.IsNullOrEmpty(cat) ? "event" : cat, properties);
            }
            catch
            {
            }
        }

        /// <summary>
        /// An event of the app's own by its name, such as vehicle_armed, with its properties: numbers, text, yes or
        /// no, and lists of them. Nothing in them may say who or where the user is.
        /// </summary>
        public static void AddEvent(string name, IDictionary<string, object> properties)
        {
            try
            {
                if (string.IsNullOrEmpty(name))
                    return;

                Capture(name,
                    properties == null
                        ? new Dictionary<string, object>()
                        : new Dictionary<string, object>(properties));
            }
            catch
            {
            }
        }

        /// <summary>
        /// An event of the app's own, as <see cref="AddEvent(string, IDictionary{string, object})"/>, sent once a run
        /// for the same properties: a tab opened, a feature used.
        /// </summary>
        public static void AddOnce(string name, IDictionary<string, object> properties)
        {
            try
            {
                if (string.IsNullOrEmpty(name) || OptOut)
                    return;

                var key = name;
                if (properties != null)
                    foreach (var property in properties.OrderBy(a => a.Key, StringComparer.Ordinal))
                        key += "|" + property.Key + "=" +
                               Convert.ToString(property.Value, CultureInfo.InvariantCulture);

                lock (sync)
                {
                    if (sentOnce.Count >= maxOnce || !sentOnce.Add(key))
                        return;
                }

                AddEvent(name, properties);
            }
            catch
            {
            }
        }

        /// <summary>
        /// A feature used (feature_used), once a run: its name, and its kind where it has kinds (a survey's).
        /// </summary>
        public static void AddFeature(string feature, IDictionary<string, object> properties = null)
        {
            var all = properties == null
                ? new Dictionary<string, object>()
                : new Dictionary<string, object>(properties);
            all["feature"] = feature;
            AddOnce("feature_used", all);
        }

        public static string productVersion
        {
            get; set;
        }

        public static string productName
        {
            get; set;
        }

        public static int boundsHeight
        {
            get; set;
        }

        public static int boundsWidth
        {
            get; set;
        }

        public static int primaryScreenBitsPerPixel
        {
            get; set;
        }

        public static string currentCultureName { get; set; }

        public static void AddPage(string page, string title)
        {
            try
            {
                // check if we are already here
                if (currentscreen == page)
                    return;

                currentscreen = page;

                Console.WriteLine("Open " + page + " " + title);

                var properties = new Dictionary<string, object> {{"$screen_name", page}};
                if (!string.IsNullOrEmpty(title))
                    properties["title"] = title;

                Capture("$screen", properties);
            }
            catch
            {
            }
        }

        public static void AddException(Exception ex)
        {
            AddException(ex, null);
        }

        /// <summary>
        /// An exception, once a run for each place it is thrown from: with its stack and what caused it
        /// (<see cref="ExceptionReport"/>), where it was caught, on what thread, how long the app had run, what it was
        /// doing (<see cref="State"/>) and the events just before it.
        /// </summary>
        /// <param name="caughtBy">What caught it, such as "data_loop"; null where that isn't said.</param>
        /// <param name="handled">
        /// Whether the app caught it where it happened: false for one only its handler of last resort got.
        /// </param>
        public static void AddException(Exception ex, string caughtBy, bool handled = true)
        {
            try
            {
                if (ex == null || OptOut)
                    return;

                // one thrown again and again, by a loop say, is sent the first time
                var key = ExceptionReport.Key(ex);
                lock (sync)
                {
                    if (exceptionsSent.Count >= maxExceptions || !exceptionsSent.Add(key))
                        return;
                }

                var properties = new Dictionary<string, object>
                {
                    {"$exception_level", handled ? "error" : "fatal"},
                    {"thread", ThreadName()},
                    {"uptime_s", (long) running.Elapsed.TotalSeconds},
                    {"memory_mb", Environment.WorkingSet / (1024 * 1024)},
                    {"recent_events", Recent()}
                };
                if (!string.IsNullOrEmpty(caughtBy))
                    properties["caught_by"] = caughtBy;

                try
                {
                    var state = State?.Invoke();
                    if (state != null)
                        foreach (var property in state)
                            properties[property.Key] = property.Value;
                }
                catch
                {
                }

                // described on the thread that sends it, as reading its stack can load symbol files
                Capture("$exception", properties, ex, handled);
            }
            catch
            {
            }
        }

        // the app's own threads have names; a plugin's could too, of its author's making
        static string ThreadName()
        {
            var thread = Thread.CurrentThread;
            if (thread.IsThreadPoolThread)
                return "pool";
            switch (thread.Name)
            {
                case "Base Thread":
                    return "window";
                case "FD Mainloop":
                    return "data_loop";
                default:
                    return "other";
            }
        }

        // the last events, oldest first, by how long ago they were
        static List<string> Recent()
        {
            var now = DateTime.UtcNow;
            lock (sync)
                return recent.Select(a =>
                    ((long) (now - a.Key).TotalSeconds).ToString(CultureInfo.InvariantCulture) + " s ago: " + a.Value).ToList();
        }

        // an event in the recent ones: its name, and which screen, tab, feature or exception it is of
        static string Brief(string name, Dictionary<string, object> properties, Exception exception)
        {
            if (exception != null)
                return name + " " + ExceptionReport.TypeName(exception);
            foreach (var which in new[] {"tab", "feature", "result", "$screen_name"})
                if (properties.TryGetValue(which, out var value))
                    return name + " " + Convert.ToString(value, CultureInfo.InvariantCulture);
            return name;
        }

        public static void AddFW(string name, string board)
        {
            AddFW(name, board, null);
        }

        /// <summary>
        /// A firmware flashed, or not: its name and board, and how it went: "done", "failed", or "download_failed"
        /// when the firmware didn't arrive to be flashed.
        /// </summary>
        public static void AddFW(string name, string board, string result)
        {
            try
            {
                var properties = new Dictionary<string, object> {{"firmware", name}, {"board", board}};
                if (!string.IsNullOrEmpty(result))
                    properties["result"] = result;
                Capture("firmware_upload", properties);
            }
            catch
            {
            }
        }

        public static void AddTiming(string cat, string name, double timeinms, string label)
        {
            try
            {
                var properties = new Dictionary<string, object> {{"category", cat}, {"variable", name}};
                if (!double.IsNaN(timeinms) && !double.IsInfinity(timeinms))
                    properties["duration_ms"] = (long) Math.Round(timeinms);
                if (!string.IsNullOrEmpty(label))
                    properties["label"] = label;

                Capture("timing", properties);
            }
            catch
            {
            }
        }

        static void Capture(string name, Dictionary<string, object> properties, Exception exception = null,
            bool handled = true)
        {
            if (OptOut)
                return;

            var now = DateTime.UtcNow;
            // before the screen it happened on is added, which isn't what it is of
            var brief = Brief(name, properties, exception);

            // the screen it happened on
            var screen = currentscreen;
            if (!properties.ContainsKey("$screen_name") && !string.IsNullOrEmpty(screen))
                properties["$screen_name"] = screen;

            // and whether on a simulator's link (a flight's event says it of its own vehicle)
            var simulator = Simulator;
            if (simulator != null && !properties.ContainsKey("sitl"))
            {
                try
                {
                    properties["sitl"] = simulator();
                }
                catch
                {
                }
            }

            lock (sync)
            {
                if (queue.Count >= maxQueued)
                    return;

                if (sessionId == null || now - lastEvent > sessionIdle || now - sessionStart > sessionLimit)
                {
                    sessionId = NewSessionId(now);
                    sessionStart = now;
                }

                lastEvent = now;
                properties["$session_id"] = sessionId;

                recent.Enqueue(new KeyValuePair<DateTime, string>(now, brief));
                while (recent.Count > maxRecent)
                    recent.Dequeue();

                queue.Add(new QueuedEvent
                {
                    Name = name,
                    Timestamp = Iso8601(now),
                    Properties = properties,
                    Exception = exception,
                    Handled = handled
                });

                if (sending)
                    return;
                sending = true;
            }

            Task.Run(() => SendQueued());
        }

        static async Task SendQueued()
        {
            try
            {
                // what happens together, a screen and its load time say, goes in one request
                await Task.Delay(batchDelay).ConfigureAwait(false);

                while (true)
                {
                    string distinctId;
                    var batch = Take(maxBatch, out distinctId);
                    if (batch == null)
                        return;

                    var send = Send(batch, distinctId);
                    inflight = send;
                    await send.ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                log.Debug(ex);
                lock (sync)
                    sending = false;
            }
        }

        /// <summary>
        /// The next events to send, or null when there are none to send now: none queued, opted out (which drops
        /// them), or the install's id not set yet. The sender stops then, and the next event starts it again.
        /// </summary>
        static List<QueuedEvent> Take(int count, out string distinctId)
        {
            lock (sync)
            {
                distinctId = null;

                if (OptOut)
                    queue.Clear();

                if (queue.Count == 0 || cid == Guid.Empty)
                {
                    sending = false;
                    return null;
                }

                distinctId = cid.ToString();
                count = Math.Min(count, queue.Count);
                var batch = queue.GetRange(0, count);
                queue.RemoveRange(0, count);
                return batch;
            }
        }

        static async Task Send(List<QueuedEvent> batch, string distinctId)
        {
            try
            {
                var body = Serialize(batch, distinctId);
                log.Debug(body);

                using (var content = new StringContent(body, Encoding.UTF8, "application/json"))
                using (var response = await Client().PostAsync(batchEndpoint, content).ConfigureAwait(false))
                {
                    if (!response.IsSuccessStatusCode)
                        log.Debug("PostHog batch " + (int) response.StatusCode + " " + response.ReasonPhrase);
                }
            }
            catch (Exception ex)
            {
                // offline, a proxy or TLS: the batch is dropped
                log.Debug("PostHog batch not sent: " + ex.Message);
            }
        }

        /// <summary>
        /// At exit, after the window has closed: the batch on its way and the events still queued get exitWait
        /// between them to go, and are left there.
        /// </summary>
        static void Flush()
        {
            try
            {
                var tasks = new List<Task>();

                var sendingNow = inflight;
                if (sendingNow != null && !sendingNow.IsCompleted)
                    tasks.Add(sendingNow);

                string distinctId;
                var batch = Take(maxQueued, out distinctId);
                if (batch != null)
                    tasks.Add(Task.Run(() => Send(batch, distinctId)));

                if (tasks.Count > 0)
                    Task.WaitAll(tasks.ToArray(), exitWait);
            }
            catch
            {
            }
        }

        static HttpClient Client()
        {
            lock (clientLock)
            {
                if (client == null)
                {
                    client = new HttpClient {Timeout = sendTimeout};
                    client.DefaultRequestHeaders.ExpectContinue = false;
                    client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent",
                        productName + " " + productVersion + " (" + Environment.OSVersion.VersionString + ")");
                }

                return client;
            }
        }

        /// <summary>
        /// PostHog's batch request: each event with the install's id, its time, and person-less properties.
        /// </summary>
        static string Serialize(List<QueuedEvent> batch, string distinctId)
        {
            var common = CommonProperties();
            var events = new List<object>();

            foreach (var item in batch)
            {
                var properties = new Dictionary<string, object>(common);
                foreach (var property in item.Properties)
                    properties[property.Key] = property.Value;
                if (item.Exception != null)
                    Describe(item, properties);
                properties["$process_person_profile"] = false;

                events.Add(new Dictionary<string, object>
                {
                    {"event", item.Name},
                    {"distinct_id", distinctId},
                    {"timestamp", item.Timestamp},
                    {"properties", properties}
                });
            }

            var body = new Dictionary<string, object>
            {
                {"api_key", ApiKey},
                {"historical_migration", false},
                {"sent_at", Iso8601(DateTime.UtcNow)},
                {"batch", events}
            };

            // a serializer of its own, which JsonConvert.DefaultSettings don't apply to
            using (var writer = new StringWriter(CultureInfo.InvariantCulture))
            {
                JsonSerializer.Create(new JsonSerializerSettings()).Serialize(writer, body);
                return writer.ToString();
            }
        }

        // on its own, so an exception that can't be read leaves the batch's other events to go
        static void Describe(QueuedEvent item, Dictionary<string, object> properties)
        {
            try
            {
                foreach (var property in ExceptionReport.Properties(item.Exception, item.Handled))
                    properties[property.Key] = property.Value;
            }
            catch (Exception ex)
            {
                log.Debug(ex);
                properties["$exception_list"] = new List<object>
                {
                    new Dictionary<string, object> {{"type", ExceptionReport.TypeName(item.Exception)}, {"value", ""}}
                };
            }
        }

        /// <summary>
        /// What every event carries: the app and its build, the operating system and .NET, the language, the screen and
        /// the processors.
        /// </summary>
        static Dictionary<string, object> CommonProperties()
        {
            var properties = new Dictionary<string, object>();

            if (!string.IsNullOrEmpty(productName))
                properties["$app_name"] = productName;
            if (!string.IsNullOrEmpty(productVersion))
                properties["$app_version"] = productVersion;
            if (!string.IsNullOrEmpty(Channel))
                properties["channel"] = Channel;
            properties["debug_build"] = DebugBuild;

            try
            {
                properties["$os"] = OSName();
                properties["$os_version"] = Environment.OSVersion.Version.ToString();
                // .NET Framework's version, or Mono's
                properties["runtime"] = RuntimeInformation.FrameworkDescription;
            }
            catch
            {
            }

            if (!string.IsNullOrEmpty(currentCultureName))
                properties["$locale"] = currentCultureName;

            if (boundsWidth > 0 && boundsHeight > 0)
            {
                properties["$screen_width"] = boundsWidth;
                properties["$screen_height"] = boundsHeight;
            }

            if (primaryScreenBitsPerPixel > 0)
                properties["screen_color_depth"] = primaryScreenBitsPerPixel;

            properties["processor_count"] = Environment.ProcessorCount;

            return properties;
        }

        static string OSName()
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                return "Windows";
            if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
                return "Mac OS X";
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
                return "Linux";
            return Environment.OSVersion.Platform.ToString();
        }

        // a file path (C:\..., \\server\share\..., file:///..., /home/..., ~/...) up to a closing quote or the line's end
        const string pathPattern =
            @"(?<!\w)(?:file:/+|[A-Za-z]:[\\/]|\\\\[^\\/\s""'<>|]+[\\/]|(?<![.:/\\~-])~?/[^\s/""'<>|]+/)(?:[^""<>|\r\n']|'(?![\s.,;:)\]]|$))*";

        // an IPv4 address; not a version, as in "Version=4.0.0.0"
        const string ipv4Pattern =
            @"(?<![\w.=])(?:(?:25[0-5]|2[0-4]\d|1?\d?\d)\.){3}(?:25[0-5]|2[0-4]\d|1?\d?\d)(?!\w|\.\d)";

        // hex digits and colons, replaced if they parse as an IPv6 address
        const string ipv6Pattern = @"(?<![\w:.])[0-9A-Fa-f]{0,4}(?::[0-9A-Fa-f]{0,4}){2,7}(?:%\w+)?(?![\w:])";

        /// <summary>
        /// An exception's message without the file paths, IP addresses and user name it may hold.
        /// </summary>
        internal static string Scrub(string text)
        {
            if (string.IsNullOrEmpty(text))
                return "";

            text = Regex.Replace(text, pathPattern, "<path>");
            text = Regex.Replace(text, ipv4Pattern, "<ip>");
            text = Regex.Replace(text, ipv6Pattern, m =>
            {
                // parsed without its zone (%12, %eth0)
                var zone = m.Value.IndexOf('%');
                IPAddress address;
                return IPAddress.TryParse(zone < 0 ? m.Value : m.Value.Substring(0, zone), out address) &&
                       address.AddressFamily == AddressFamily.InterNetworkV6
                    ? "<ip>"
                    : m.Value;
            });

            try
            {
                var user = Environment.UserName;
                if (!string.IsNullOrEmpty(user) && user.Length >= 3)
                    text = Regex.Replace(text, @"(?<!\w)" + Regex.Escape(user) + @"(?!\w)", "<user>",
                        RegexOptions.IgnoreCase);
            }
            catch
            {
            }

            return text;
        }

        static string Iso8601(DateTime utc)
        {
            return utc.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// A random UUID version 7 (its first 48 bits the time in milliseconds), the form PostHog's sessions take.
        /// </summary>
        static string NewSessionId(DateTime utcNow)
        {
            var bytes = Guid.NewGuid().ToByteArray();
            var ms = (long) (utcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
            for (var i = 0; i < 6; i++)
                bytes[i] = (byte) (ms >> (40 - 8 * i));
            bytes[6] = (byte) (0x70 | (bytes[6] & 0x0F));
            bytes[8] = (byte) (0x80 | (bytes[8] & 0x3F));

            var hex = BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();
            return hex.Substring(0, 8) + "-" + hex.Substring(8, 4) + "-" + hex.Substring(12, 4) + "-" +
                   hex.Substring(16, 4) + "-" + hex.Substring(20, 12);
        }
    }
}
