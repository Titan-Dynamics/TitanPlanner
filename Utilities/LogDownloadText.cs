using System;

namespace MissionPlanner.Utilities
{
    /// <summary>The Logs tab's words for a download, how long something takes, and how many there are.</summary>
    public static class LogDownloadText
    {
        /// <summary>What goes between the parts of a line of status.</summary>
        public const string Dot = "  ·  ";

        /// <summary>
        /// A download's progress: the log coming and its place among those downloading, how much of them all has come,
        /// and once a second has passed, how fast and how long is left ("Downloading log 12 (2 of 3)  ·  4.5/30.4 MB  ·
        /// 152 KB/s  ·  3:21 left").
        /// </summary>
        public static string Progress(int log, int index, int count, long done, long total, double seconds)
        {
            var text = "Downloading log " + log + (count > 1 ? " (" + index + " of " + count + ")" : "") + Dot +
                       FileSetDownload.FormatProgress(done, total);
            if (done > 0 && seconds >= 1)
            {
                var speed = done / seconds;
                text += Dot + FileSetDownload.FormatSize((long) speed) + "/s" + Dot +
                        Duration(Math.Max(0, total - done) / speed) + " left";
            }

            return text;
        }

        /// <summary>Seconds as m:ss, or h:mm:ss from an hour, rounded up.</summary>
        public static string Duration(double seconds)
        {
            var span = TimeSpan.FromSeconds(Math.Max(0, Math.Ceiling(seconds)));
            return span.TotalHours >= 1
                ? string.Format("{0}:{1:00}:{2:00}", (int) span.TotalHours, span.Minutes, span.Seconds)
                : string.Format("{0}:{1:00}", span.Minutes, span.Seconds);
        }

        /// <summary>A count and its noun: 1 log, 3 logs.</summary>
        public static string Count(int count, string noun)
        {
            return count + " " + noun + (count == 1 ? "" : "s");
        }
    }
}
