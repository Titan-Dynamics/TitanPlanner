using System;
using System.Collections.Generic;
using System.Globalization;

namespace MissionPlanner.Utilities
{
    /// <summary>The Log Index's times, distances and dates as text, and its folders broken over lines.</summary>
    public static class LogIndexText
    {
        /// <summary>Seconds as hh:mm:ss, to the nearest second, the hours going on past a day.</summary>
        public static string Duration(double seconds)
        {
            if (double.IsNaN(seconds) || seconds < 0)
                seconds = 0;
            long whole = (long) Math.Floor(seconds + 0.5);
            return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}:{2:00}", whole / 3600, whole / 60 % 60,
                whole % 60);
        }

        /// <summary>Meters, or kilometers from ten of them.</summary>
        public static string Distance(double meters, CultureInfo culture = null)
        {
            culture = culture ?? CultureInfo.CurrentCulture;
            return meters < 10000
                ? meters.ToString("N0", culture) + " m"
                : (meters / 1000).ToString("N1", culture) + " km";
        }

        /// <summary>A date and time as Windows is set to write them, without the seconds; empty for none.</summary>
        public static string Date(DateTime date, CultureInfo culture = null)
        {
            return date == DateTime.MinValue ? "" : date.ToString("g", culture ?? CultureInfo.CurrentCulture);
        }

        /// <summary>
        /// A path over as many lines as it needs to fit a width, broken after its slashes, and inside a name only where
        /// the name alone is too wide.
        /// </summary>
        /// <param name="measure">The width of a piece of text.</param>
        public static List<string> WrapPath(string path, int width, Func<string, int> measure)
        {
            var slashes = new[] {'\\', '/'};
            var lines = new List<string>();
            var line = "";
            int start = 0;
            while (path != null && start < path.Length)
            {
                int slash = path.IndexOfAny(slashes, start);
                // the two slashes a network path starts with stay together
                while (slash >= 0 && slash + 1 < path.Length && Array.IndexOf(slashes, path[slash + 1]) >= 0)
                    slash++;
                var part = slash < 0 ? path.Substring(start) : path.Substring(start, slash + 1 - start);
                start += part.Length;

                if (line.Length > 0 && measure(line + part) > width)
                {
                    lines.Add(line);
                    line = "";
                }

                line += part;
                while (line.Length > 1 && measure(line) > width)
                {
                    int fits = line.Length - 1;
                    while (fits > 1 && measure(line.Substring(0, fits)) > width)
                        fits--;
                    lines.Add(line.Substring(0, fits));
                    line = line.Substring(fits);
                }
            }

            if (line.Length > 0)
                lines.Add(line);
            return lines;
        }
    }
}
