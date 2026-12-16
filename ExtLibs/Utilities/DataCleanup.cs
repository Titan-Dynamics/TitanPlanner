using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using log4net;

namespace MissionPlanner.Utilities
{
    /// <summary>
    /// Clears what the app writes to its data folder and never reads again, which would otherwise only grow: its own logs
    /// beyond <see cref="LogLimit"/>, and downloads that have been unpacked. Flight logs, map tiles and elevation data are
    /// the user's, and are left alone.
    /// </summary>
    public static class DataCleanup
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        /// <summary>How much each kind of log may take up.</summary>
        public const long LogLimit = 100L * 1024 * 1024;

        // the web requests', by the name app.config gives it; a second copy of the app puts an id before it
        private const string NetworkLog = "*network.log";

        // log4net keeps 30 a day, of every day
        private static readonly string[] OtherLogs = {"MissionPlanner.log*", "trace.log"};

        /// <summary>
        /// Clears them once a launch. Before the network is first used, as its log is open from then on; the rest on
        /// another thread.
        /// </summary>
        public static void Start()
        {
            var folder = Settings.GetDataDirectory();
            ClearLogs(folder, new[] {NetworkLog}, LogLimit);
            Task.Run(() =>
            {
                ClearLogs(folder, OtherLogs, LogLimit);
                ClearUnpacked(folder);
            });
        }

        /// <summary>Whether a file is one of the app's own logs, by its name.</summary>
        public static bool IsLog(string path)
        {
            var name = Path.GetFileName(path);
            return name.EndsWith("network.log", StringComparison.OrdinalIgnoreCase) ||
                   name.StartsWith("MissionPlanner.log", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("trace.log", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Deletes the oldest logs of each kind until the rest are within the limit.</summary>
        public static void ClearLogs(string folder, IEnumerable<string> kinds, long limit)
        {
            foreach (var kind in kinds)
            {
                Delete(kind, () =>
                {
                    long kept = 0;
                    // all from the first that doesn't fit, so none is left that is older than one deleted
                    return new DirectoryInfo(folder).GetFiles(kind).OrderByDescending(a => a.LastWriteTimeUtc)
                        .SkipWhile(a => (kept += a.Length) <= limit);
                });
            }
        }

        /// <summary>Deletes the zips of elevation tiles and of GStreamer whose contents are beside them.</summary>
        public static void ClearUnpacked(string folder)
        {
            Delete("unpacked elevation data", () =>
            {
                var tiles = new DirectoryInfo(Path.Combine(folder, "srtm"));
                return !tiles.Exists
                    ? Enumerable.Empty<FileInfo>()
                    : tiles.GetFiles("*.hgt.zip").Where(a =>
                    {
                        var tile = new FileInfo(Path.ChangeExtension(a.FullName, null));
                        return tile.Exists && tile.Length > 0;
                    });
            });

            Delete("unpacked GStreamer", () => Directory.Exists(Path.Combine(folder, "gstreamer"))
                ? new DirectoryInfo(folder).GetFiles("gstreamer-*.zip")
                : Enumerable.Empty<FileInfo>());
        }

        private static void Delete(string what, Func<IEnumerable<FileInfo>> find)
        {
            try
            {
                int count = 0;
                long size = 0;
                foreach (var file in find())
                {
                    try
                    {
                        long length = file.Length;
                        file.Delete();
                        count++;
                        size += length;
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                    {
                        // another copy of the app has it open
                        log.Debug("Left " + file.Name + ": " + ex.Message);
                    }
                }

                if (count > 0)
                    log.InfoFormat("Cleared {0}: {1} files, {2:0.0} MB", what, count, size / 1048576.0);
            }
            catch (Exception ex)
            {
                log.Warn("Couldn't clear " + what, ex);
            }
        }
    }
}
