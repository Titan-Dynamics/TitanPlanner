using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace MissionPlanner.Utilities
{
    /// <summary>
    /// Sorts a parameter file's values against the vehicle's before Load puts them in the parameter table: those
    /// to load, the source file's calibration, the read-only and out-of-range ones, and those the vehicle doesn't list,
    /// so the page can say it all once.
    /// </summary>
    public static class ParamFileLoad
    {
        /// <summary>Values the vehicle keeps for itself (counts, versions, ground readings), never taken from a file.</summary>
        public static readonly HashSet<string> NotLoaded = new HashSet<string>(StringComparer.Ordinal)
        {
            "SYSID_SW_MREV", "WP_TOTAL", "CMD_TOTAL", "FENCE_TOTAL", "SYS_NUM_RESETS", "ARSPD_OFFSET",
            "GND_ABS_PRESS", "GND_TEMP", "CMD_INDEX", "LOG_LASTFILE", "FORMAT_VERSION"
        };

        // calibration, which belongs to the vehicle a file was saved from and doesn't carry over to another: its
        // sensors' calibration and the IDs of the sensors it was made for (accelerometers and gyros with their
        // temperature calibration, the level trim, compasses, barometers, airspeed)
        private static readonly Regex OwnPattern = new Regex(
            @"^(" +
            @"INS\d*_(ACC\d*(OFFS|SCAL)_[XYZ]|GYR\d*OFFS_[XYZ]|(ACC|GYR)\d*_(ID|CALTEMP)|TCAL\d+_.+)" +
            @"|AHRS_TRIM_[XYZ]" +
            @"|COMPASS_((OFS|DIA|ODI|MOT)\d*_[XYZ]|SCALE\d*|DEV_ID\d*|PRIO\d+_ID)" +
            @"|BARO\d*_(DEVID|GND_PRESS)" +
            @"|ARSPD\d*_OFFSET" +
            @")$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        /// <summary>
        /// Whether the parameter is calibration (accelerometer, gyro, level, compass, barometer, airspeed, and the
        /// sensors' IDs), which belongs to the vehicle a file was saved from, so the file shouldn't overwrite another's.
        /// </summary>
        public static bool IsOwn(string name)
        {
            return OwnPattern.IsMatch(name);
        }

        /// <summary>
        /// Whether the parameter is the vehicle's MAVLink system ID. ArduPilot takes a new one straight away, after
        /// which it no longer answers writes sent to the old one.
        /// </summary>
        public static bool IsSystemId(string name)
        {
            return name == "MAV_SYSID" || name == "SYSID_THISMAV";
        }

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

            /// <summary>
            /// Calibration values (<see cref="IsOwn"/>) that differ from the vehicle's, listed or not.
            /// </summary>
            public readonly List<KeyValuePair<string, double>> Own = new List<KeyValuePair<string, double>>();

            /// <summary>The <see cref="Own"/> parameters the vehicle doesn't list.</summary>
            public readonly HashSet<string> OwnMissing = new HashSet<string>(StringComparer.Ordinal);

            /// <summary>The vehicle's values, as the table shows them, of the parameters reported.</summary>
            public readonly Dictionary<string, string> Vehicle = new Dictionary<string, string>(StringComparer.Ordinal);

            /// <summary>Parameters already at the file's value.</summary>
            public int Unchanged;

            /// <summary>Whether there is anything to decide: calibration, out-of-range or missing values.</summary>
            public bool HasIssues => Own.Count + OutOfRange.Count + Missing.Count > 0;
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

                var own = IsOwn(item.Key);

                var now = current(item.Key);
                if (now == null)
                {
                    if (own)
                    {
                        result.Own.Add(item);
                        result.OwnMissing.Add(item.Key);
                    }
                    else
                    {
                        result.Missing[item.Key] = item.Value;
                    }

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
                    result.Vehicle[item.Key] = now;
                    continue;
                }

                if (own)
                {
                    result.Own.Add(item);
                    result.Vehicle[item.Key] = now;
                    continue;
                }

                if (range(item.Key, out var min, out var max) && (item.Value < min || item.Value > max))
                {
                    result.OutOfRange.Add(new OutOfRange { Name = item.Key, Value = item.Value, Min = min, Max = max });
                    result.Vehicle[item.Key] = now;
                    continue;
                }

                result.Load.Add(item);
            }

            return result;
        }

        /// <summary>Shown for a parameter the vehicle doesn't list, in its Vehicle column.</summary>
        public const string NotListed = "—";

        /// <summary>
        /// The calibration, out-of-range and missing values, a table each (in that order), with the file's value and
        /// the vehicle's. The read-only ones aren't shown: the vehicle keeps its value, so there is nothing to decide.
        /// </summary>
        public static List<ParamReportSection> Sections(Result result)
        {
            var calibration = new ParamReportSection
            {
                Title = "Calibration", Columns = new[] { "Parameter", "File", "Vehicle" }
            };
            foreach (var item in result.Own)
                calibration.Rows.Add(new[] { item.Key, Format(item.Value), VehicleValue(result, item.Key) });

            var outOfRange = new ParamReportSection
            {
                Title = "Out of range", Columns = new[] { "Parameter", "File", "Vehicle", "Range" }
            };
            foreach (var item in result.OutOfRange)
                outOfRange.Rows.Add(new[]
                {
                    item.Name, Format(item.Value), VehicleValue(result, item.Name),
                    Format(item.Min) + " to " + Format(item.Max)
                });

            var missing = new ParamReportSection
            {
                Title = "Not on the vehicle", Columns = new[] { "Parameter", "File" }
            };
            foreach (var item in result.Missing)
                missing.Rows.Add(new[] { item.Key, Format(item.Value) });

            return new List<ParamReportSection> { calibration, outOfRange, missing };
        }

        private static string VehicleValue(Result result, string name)
        {
            return result.Vehicle.TryGetValue(name, out var value) ? value : NotListed;
        }

        public static string Format(double value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }
    }

    /// <summary>
    /// One table of a <c>ParamReportDialog</c>: its title, columns and rows, and what to do about them (a choice ticked
    /// or not, or a short note).
    /// </summary>
    public class ParamReportSection
    {
        public string Title;
        public string[] Columns;
        public readonly List<string[]> Rows = new List<string[]>();

        /// <summary>A checkbox under the title, or null for none; <see cref="Chosen"/> is its state.</summary>
        public string Choice;

        public bool Chosen;

        /// <summary>A line under the title, or null.</summary>
        public string Note;
    }
}
