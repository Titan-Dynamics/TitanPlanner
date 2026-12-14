using log4net;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace MissionPlanner.Utilities
{
    /// <summary>
    /// Downloads a set of files, counting the bytes so a window can show how far it has got (<c>DownloadDialog</c>).
    /// It first asks the server about each file (a HEAD each): one whose copy on disk is as long as the server's and
    /// newer is kept, as <see cref="Download.getFilefromNetAsync"/> keeps it. Then it fetches the rest, one at a time.
    /// A file the server can't be asked about or can't send is fine while a copy of it is on disk, so it works offline
    /// once it has the files.
    /// </summary>
    public class FileSetDownload : IDownloadProgress
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        // a download that sends nothing for this long has stalled; a check that gets no answer in this long, the
        // server can't be asked (as offline)
        private const int StallSeconds = 30;
        private const int CheckSeconds = 10;

        private static readonly HttpClient client = Client();

        public enum Stage
        {
            Checking,
            Downloading,
            Done,
            Failed,
            Canceled
        }

        public class Item
        {
            public string Url;
            public string Path;

            /// <summary>The server's size, once known.</summary>
            public long? Size;

            /// <summary>When the server's copy last changed (UTC), once known.</summary>
            public DateTime? Modified;

            /// <summary>Whether it is to be fetched: true until the check says the copy on disk will do.</summary>
            public bool Needed = true;

            public string Name => System.IO.Path.GetFileName(Path);
        }

        public readonly IReadOnlyList<Item> Items;

        private volatile Stage _state = Stage.Checking;
        private volatile string _current;
        private volatile string _error;
        private long _done, _total, _currentDone, _currentSize;
        private int _filesDone, _filesToGet;
        private long _downloadTicks;

        public FileSetDownload(IEnumerable<Item> items)
        {
            Items = items.ToList();
        }

        public Stage State => _state;

        public string CheckingLine => "Looking for newer files (" + Items.Count + ")";

        /// <summary>The file being fetched, or null.</summary>
        public string Current => _current;

        /// <summary>What went wrong, when <see cref="State"/> is <see cref="Stage.Failed"/>.</summary>
        public string Error => _error;

        /// <summary>Bytes fetched so far, of <see cref="Total"/>.</summary>
        public long Done => Interlocked.Read(ref _done);

        /// <summary>The size of the files to fetch.</summary>
        public long Total => Interlocked.Read(ref _total);

        public long CurrentDone => Interlocked.Read(ref _currentDone);

        public long CurrentSize => Interlocked.Read(ref _currentSize);

        public int FilesDone => Volatile.Read(ref _filesDone);

        public int FilesToGet => Volatile.Read(ref _filesToGet);

        /// <summary>The time since the downloading (after the check) began.</summary>
        public TimeSpan Downloading
        {
            get
            {
                var start = Interlocked.Read(ref _downloadTicks);
                return start == 0 ? TimeSpan.Zero : TimeSpan.FromTicks(DateTime.UtcNow.Ticks - start);
            }
        }

        /// <summary>The share fetched, 0 to 100, or -1 while it is still checking.</summary>
        public int Percent => State == Stage.Checking ? -1 : PercentOf(Done, Total);

        /// <summary>
        /// Checks, then fetches. Doesn't throw: it ends with <see cref="State"/> Done, Failed or Canceled.
        /// </summary>
        public async Task RunAsync(CancellationToken cancel)
        {
            try
            {
                _state = Stage.Checking;
                await Task.WhenAll(Items.Select(item => Check(item, cancel))).ConfigureAwait(false);
                cancel.ThrowIfCancellationRequested();

                var get = Items.Where(a => a.Needed).ToList();
                Volatile.Write(ref _filesToGet, get.Count);
                Interlocked.Exchange(ref _total, get.Sum(a => a.Size ?? 0));
                Interlocked.Exchange(ref _downloadTicks, DateTime.UtcNow.Ticks);
                _state = Stage.Downloading;

                foreach (var item in get)
                {
                    _current = item.Name;
                    var before = Done;
                    try
                    {
                        await Fetch(item, cancel).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (!cancel.IsCancellationRequested)
                    {
                        log.Warn("Download of " + item.Url + " failed", ex);
                        if (!File.Exists(item.Path))
                        {
                            _error = "Couldn't download " + item.Name + ": " + Reason(ex);
                            _state = Stage.Failed;
                            return;
                        }

                        // the copy on disk will do; count the file as handled
                        Interlocked.Exchange(ref _done, before + (item.Size ?? 0));
                    }

                    Interlocked.Increment(ref _filesDone);
                }

                _current = null;
                _state = Stage.Done;
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested)
            {
                _state = Stage.Canceled;
            }
            catch (Exception ex)
            {
                log.Error(ex);
                _error = Reason(ex);
                _state = Stage.Failed;
            }
        }

        /// <summary>Asks the server about the file, and settles whether the copy on disk will do.</summary>
        private static async Task Check(Item item, CancellationToken cancel)
        {
            var asked = false;
            try
            {
                using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel))
                using (var request = new HttpRequestMessage(HttpMethod.Head, item.Url))
                {
                    timeout.CancelAfter(TimeSpan.FromSeconds(CheckSeconds));
                    using (var response = await client.SendAsync(request, timeout.Token).ConfigureAwait(false))
                    {
                        if (response.IsSuccessStatusCode)
                        {
                            item.Size = response.Content.Headers.ContentLength;
                            item.Modified = response.Content.Headers.LastModified?.UtcDateTime;
                            asked = true;
                        }
                    }
                }
            }
            catch (Exception ex) when (!cancel.IsCancellationRequested)
            {
                log.Info("Couldn't check " + item.Url + ": " + ex.Message);
            }

            var local = new FileInfo(item.Path);
            item.Needed = asked
                ? !IsCurrent(local.Exists, local.Exists ? local.Length : 0,
                    local.Exists ? local.LastWriteTimeUtc : DateTime.MinValue, item.Size, item.Modified)
                // the server can't say: a copy on disk will do
                : !local.Exists;
        }

        /// <summary>Fetches the file into a .new beside it, then puts it in place of the old one.</summary>
        private async Task Fetch(Item item, CancellationToken cancel)
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(item.Path));
            var temp = item.Path + ".new";

            Interlocked.Exchange(ref _currentDone, 0);
            Interlocked.Exchange(ref _currentSize, item.Size ?? 0);

            try
            {
                using (var stall = CancellationTokenSource.CreateLinkedTokenSource(cancel))
                {
                    stall.CancelAfter(TimeSpan.FromSeconds(StallSeconds));
                    using (var response = await client
                               .GetAsync(item.Url, HttpCompletionOption.ResponseHeadersRead, stall.Token)
                               .ConfigureAwait(false))
                    {
                        if (!response.IsSuccessStatusCode)
                            throw new HttpRequestException((int)response.StatusCode + " " + response.ReasonPhrase);

                        // the size the server sends now, if it differs from what the check was told
                        var size = response.Content.Headers.ContentLength;
                        if (size.HasValue && size != item.Size)
                        {
                            Interlocked.Add(ref _total, size.Value - (item.Size ?? 0));
                            item.Size = size;
                            Interlocked.Exchange(ref _currentSize, size.Value);
                        }

                        // a cancel or a stall ends a read that is waiting
                        using (stall.Token.Register(response.Dispose))
                        using (var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        using (var file = new FileStream(temp, FileMode.Create, FileAccess.Write))
                        {
                            var buffer = new byte[64 * 1024];
                            while (true)
                            {
                                stall.CancelAfter(TimeSpan.FromSeconds(StallSeconds));
                                int read;
                                try
                                {
                                    read = await stream.ReadAsync(buffer, 0, buffer.Length, stall.Token)
                                        .ConfigureAwait(false);
                                }
                                catch (Exception) when (stall.IsCancellationRequested)
                                {
                                    cancel.ThrowIfCancellationRequested();
                                    throw new TimeoutException("nothing arrived for " + StallSeconds + " s");
                                }

                                if (read == 0)
                                    break;

                                file.Write(buffer, 0, read);
                                Interlocked.Add(ref _currentDone, read);
                                Interlocked.Add(ref _done, read);
                            }
                        }
                    }
                }

                if (File.Exists(item.Path))
                {
                    File.SetAttributes(item.Path, FileAttributes.Normal);
                    File.Delete(item.Path);
                }

                File.Move(temp, item.Path);
            }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
            {
                // the stall's timeout, not a cancel
                throw new TimeoutException("no answer for " + StallSeconds + " s");
            }
            finally
            {
                try
                {
                    if (File.Exists(temp))
                        File.Delete(temp);
                }
                catch
                {
                    // left for the next download to overwrite
                }
            }
        }

        /// <summary>
        /// Whether a copy on disk will do: as long as the server's and written after the server's last changed.
        /// </summary>
        public static bool IsCurrent(bool exists, long localLength, DateTime localWrittenUtc, long? remoteLength,
            DateTime? remoteModifiedUtc)
        {
            return exists && remoteLength.HasValue && remoteLength.Value == localLength &&
                   (remoteModifiedUtc ?? DateTime.MinValue) < localWrittenUtc;
        }

        public static int PercentOf(long done, long total)
        {
            if (total <= 0)
                return 100;
            return (int)Math.Max(0, Math.Min(100, done * 100 / total));
        }

        /// <summary>A size as KB under a megabyte, else MB to one place.</summary>
        public static string FormatSize(long bytes)
        {
            if (bytes < 1024 * 1024)
                return Math.Max(0, (bytes + 512) / 1024).ToString(CultureInfo.InvariantCulture) + " KB";
            return (bytes / (1024.0 * 1024.0)).ToString("0.0", CultureInfo.InvariantCulture) + " MB";
        }

        /// <summary>
        /// How much of a total is done, short enough for a narrow column: both in the total's unit, which is written
        /// once ("4.5/30.4 MB", "200/512 KB"); only what's done while the total isn't known.
        /// </summary>
        public static string FormatProgress(long done, long total)
        {
            if (total <= 0)
                return FormatSize(done);
            if (total < 1024 * 1024)
                return Kilobytes(done) + "/" + Kilobytes(total) + " KB";
            return Megabytes(done) + "/" + Megabytes(total) + " MB";
        }

        private static string Kilobytes(long bytes)
        {
            return Math.Max(0, (bytes + 512) / 1024).ToString(CultureInfo.InvariantCulture);
        }

        private static string Megabytes(long bytes)
        {
            return (Math.Max(0, bytes) / (1024.0 * 1024.0)).ToString("0.0", CultureInfo.InvariantCulture);
        }

        private static string Reason(Exception ex)
        {
            while (ex.InnerException != null && (ex is HttpRequestException || ex is AggregateException))
                ex = ex.InnerException;
            return ex.Message;
        }

        private static HttpClient Client()
        {
            var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
            try
            {
                if (!string.IsNullOrEmpty(Settings.Instance.UserAgent))
                    http.DefaultRequestHeaders.Add("User-Agent", Settings.Instance.UserAgent);
            }
            catch (Exception ex)
            {
                log.Warn(ex);
            }

            return http;
        }
    }
}
