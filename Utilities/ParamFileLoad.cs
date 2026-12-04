using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace MissionPlanner.Utilities
{
    /// <summary>
    /// Sorts a parameter file's values against the vehicle's before Load File puts them in the parameter table: those
    /// to load, the read-only and out-of-range ones, and those the vehicle doesn't list, so the page can say it all once.
    /// </summary>
    public static class ParamFileLoad
    {
        /// <summary>Values the vehicle keeps for itself (counts, versions, ground readings), never taken from a file.</summary>
        public static readonly HashSet<string> NotLoaded = new HashSet<string>(StringComparer.Ordinal)
        {
            "SYSID_SW_MREV", "WP_TOTAL", "CMD_TOTAL", "FENCE_TOTAL", "SYS_NUM_RESETS", "ARSPD_OFFSET",
            "GND_ABS_PRESS", "GND_TEMP", "CMD_INDEX", "LOG_LASTFILE", "FORMAT_VERSION"
        };

        public delegate bool RangeLookup(string name, out double min, out double max);

        public class OutOfRange
        {
            public string Name;
            public double Value;
            public double Min;
            public double Max;
        }

        public class Result
        {
            /// <summary>Values that differ from the vehicle's and can go straight in the table.</summary>
            public readonly List<KeyValuePair<string, double>> Load = new List<KeyValuePair<string, double>>();

            /// <summary>Values that differ from the vehicle's on parameters marked read-only: not loaded.</summary>
            public readonly List<KeyValuePair<string, double>> ReadOnly = new List<KeyValuePair<string, double>>();

            /// <summary>Values that differ from the vehicle's and are outside the parameter's range.</summary>
            public readonly List<OutOfRange> OutOfRange = new List<OutOfRange>();

            /// <summary>Parameters the vehicle doesn't list.</summary>
            public readonly SortedDictionary<string, double> Missing =
                new SortedDictionary<string, double>(StringComparer.Ordinal);

            /// <summary>Parameters already at the file's value.</summary>
            public int Unchanged;

            public bool HasIssues => ReadOnly.Count + OutOfRange.Count + Missing.Count > 0;
        }

        /// <param name="file">The file's values.</param>
        /// <param name="current">The vehicle's value as the table shows it, or null for a parameter it doesn't list.</param>
        /// <param name="isReadOnly">Whether the parameter is marked read-only.</param>
        /// <param name="range">The parameter's range, when it has one.</param>
        public static Result Sort(IDictionary<string, double> file, Func<string, string> current,
            Func<string, bool> isReadOnly, RangeLookup range)
        {
            var result = new Result();

            foreach (var item in file.OrderBy(a => a.Key, StringComparer.Ordinal))
            {
                if (NotLoaded.Contains(item.Key))
                    continue;

                var now = current(item.Key);
                if (now == null)
                {
                    result.Missing[item.Key] = item.Value;
                    continue;
                }

                // as the table compares them
                if (now == item.Value.ToString())
                {
                    result.Unchanged++;
                    continue;
                }

                if (isReadOnly(item.Key))
                {
                    result.ReadOnly.Add(item);
                    continue;
                }

                if (range(item.Key, out var min, out var max) && (item.Value < min || item.Value > max))
                {
                    result.OutOfRange.Add(new OutOfRange { Name = item.Key, Value = item.Value, Min = min, Max = max });
                    continue;
                }

                result.Load.Add(item);
            }

            return result;
        }

        /// <summary>The read-only, out-of-range and missing parameters, a section each, one per line.</summary>
        public static string Report(Result result)
        {
            var text = new StringBuilder();

            Section(text, "Read-only, not loaded", result.ReadOnly.Select(a => Line(a.Key, a.Value)));
            Section(text, "Out of range", result.OutOfRange.Select(a =>
                Line(a.Name, a.Value) + "  (range " + Format(a.Min) + " to " + Format(a.Max) + ")"));
            Section(text, "Not on the vehicle", result.Missing.Select(a => Line(a.Key, a.Value)));

            return text.ToString().TrimEnd();
        }

        /// <summary>A section of a report: a heading with the count, then the lines, indented.</summary>
        public static void Section(StringBuilder text, string heading, IEnumerable<string> lines)
        {
            var list = lines.ToList();
            if (list.Count == 0)
                return;

            text.Append(heading).Append(" (").Append(list.Count).AppendLine("):");
            foreach (var line in list)
                text.Append("    ").AppendLine(line);
            text.AppendLine();
        }

        public static string Line(string name, double value)
        {
            return name + " = " + Format(value);
        }

        public static string Format(double value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }
    }
}
