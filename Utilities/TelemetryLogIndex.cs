using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace MissionPlanner.Utilities
{
    /// <summary>
    /// The telemetry logs in the log folder, grouped as the planner sorts them (<c>LogSort</c>): a folder for each
    /// vehicle type with one for each system ID in it (and one for each board serial number in that), the simulator's
    /// the same under SITL, logs too small to hold anything under SMALL and those without a vehicle's heartbeat under
    /// BAD. The newest, not sorted yet, are in the log folder itself. Pure: it is handed the files found.
    /// </summary>
    public static class TelemetryLogIndex
    {
        /// <summary>A file found: its path under the log folder, its size and when it was last written.</summary>
        public sealed class Entry
        {
            public Entry(string relativePath, long size, DateTime lastWrite)
            {
                RelativePath = relativePath ?? "";
                Size = size;
                LastWrite = lastWrite;
            }

            public string RelativePath { get; }
            public long Size { get; }
            public DateTime LastWrite { get; }
        }

        /// <summary>A log: its file, the system it came from, when it started, how long it ran (if known), its size.</summary>
        public sealed class Log
        {
            public string RelativePath { get; internal set; }

            /// <summary>The system ID's folder, and the board serial number's after it ("1", "1 · 12345"), or "".</summary>
            public string System { get; internal set; }

            /// <summary>When it started, from its name; its last write if its name doesn't say.</summary>
            public DateTime Start { get; internal set; }

            /// <summary>From its start to its last write, when its name gives its start.</summary>
            public TimeSpan? Duration { get; internal set; }

            public long Size { get; internal set; }
        }

        /// <summary>A group: its folder's key, its name, whether it is set aside (last, and folded at first), its logs.</summary>
        public sealed class Group
        {
            public string Key { get; internal set; }
            public string Name { get; internal set; }
            public bool Aside { get; internal set; }
            public List<Log> Logs { get; } = new List<Log>();
        }

        public const string NotSorted = "Not sorted yet";
        public const string TooSmall = "Too small to play";
        public const string NoHeartbeat = "Without a heartbeat";

        // longer than this, a last write is from something else than the recording
        private static readonly TimeSpan LongestRun = TimeSpan.FromDays(2);

        private static readonly HashSet<string> Acronyms = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "VTOL", "GCS", "ADSB", "SITL", "UAV", "IMU", "GPS", "ODID"
        };

        private static readonly char[] Separators = {'\\', '/'};

        /// <summary>
        /// The logs in their groups: the group with the newest log first, those set aside after the rest, and each
        /// group's logs newest first.
        /// </summary>
        public static List<Group> Build(IEnumerable<Entry> entries)
        {
            var groups = new Dictionary<string, Group>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in entries ?? Enumerable.Empty<Entry>())
            {
                var folders = (Path.GetDirectoryName(entry.RelativePath) ?? "")
                    .Split(Separators, StringSplitOptions.RemoveEmptyEntries);

                string key, name, system;
                bool aside = false;
                if (folders.Length == 0)
                {
                    key = "";
                    name = NotSorted;
                    system = "";
                }
                else if (Is(folders[0], "SMALL") || Is(folders[0], "BAD"))
                {
                    key = folders[0].ToUpperInvariant();
                    name = key == "SMALL" ? TooSmall : NoHeartbeat;
                    aside = true;
                    system = Rest(folders, 1);
                }
                else if (Is(folders[0], "SITL") && folders.Length > 1)
                {
                    key = "SITL/" + folders[1];
                    name = "SITL · " + TypeName(folders[1]);
                    system = Rest(folders, 2);
                }
                else
                {
                    key = folders[0];
                    name = TypeName(folders[0]);
                    system = Rest(folders, 1);
                }

                if (!groups.TryGetValue(key, out var group))
                    groups[key] = group = new Group {Key = key, Name = name, Aside = aside};

                bool named = TryParseStart(Path.GetFileName(entry.RelativePath), out var start);
                TimeSpan? duration = null;
                if (named)
                {
                    var run = entry.LastWrite - start;
                    if (run > TimeSpan.Zero && run <= LongestRun)
                        duration = run;
                }

                group.Logs.Add(new Log
                {
                    RelativePath = entry.RelativePath,
                    System = system,
                    Start = named ? start : entry.LastWrite,
                    Duration = duration,
                    Size = entry.Size
                });
            }

            foreach (var group in groups.Values)
            {
                group.Logs.Sort((a, b) =>
                {
                    int byStart = b.Start.CompareTo(a.Start);
                    return byStart != 0
                        ? byStart
                        : string.Compare(a.RelativePath, b.RelativePath, StringComparison.OrdinalIgnoreCase);
                });
            }

            return groups.Values
                .OrderBy(a => a.Aside)
                .ThenByDescending(a => a.Logs[0].Start)
                .ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        /// <summary>
        /// When a log started, from the name the planner gives it: "2026-12-14 00-55-01.tlog", with "-1" after the time
        /// for a second log in the same second.
        /// </summary>
        public static bool TryParseStart(string fileName, out DateTime start)
        {
            start = DateTime.MinValue;
            var name = Path.GetFileNameWithoutExtension(fileName ?? "");
            return name.Length >= 19 && DateTime.TryParseExact(name.Substring(0, 19), "yyyy-MM-dd HH-mm-ss",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out start);
        }

        /// <summary>
        /// A vehicle type's folder as words: FIXED_WING as Fixed Wing, VTOL_TAILSITTER as VTOL Tailsitter. A folder not
        /// named in capitals, one of the user's, is named as it is.
        /// </summary>
        public static string TypeName(string folder)
        {
            if (string.IsNullOrEmpty(folder) || folder.Any(char.IsLower))
                return folder;

            return string.Join(" ", folder.Split(new[] {'_'}, StringSplitOptions.RemoveEmptyEntries)
                .Select(word => Acronyms.Contains(word) || word.Any(char.IsDigit)
                    ? word
                    : word.Substring(0, 1) + word.Substring(1).ToLowerInvariant()));
        }

        private static bool Is(string folder, string name)
        {
            return string.Equals(folder, name, StringComparison.OrdinalIgnoreCase);
        }

        // the folders from the one at index on, as the system and board they are
        private static string Rest(string[] folders, int index)
        {
            return string.Join(" · ", folders.Skip(index));
        }
    }
}
