using System.Threading;
using System.Threading.Tasks;

namespace MissionPlanner.Utilities
{
    /// <summary>
    /// A download <c>DownloadDialog</c> shows: a check first, then the files, counted in files and bytes. Read from the
    /// window's thread while it runs on another.
    /// </summary>
    public interface IDownloadProgress
    {
        FileSetDownload.Stage State { get; }

        /// <summary>What it is doing while <see cref="State"/> is Checking.</summary>
        string CheckingLine { get; }

        /// <summary>The file being fetched, or null.</summary>
        string Current { get; }

        /// <summary>Bytes of <see cref="Current"/> fetched, of <see cref="CurrentSize"/>.</summary>
        long CurrentDone { get; }

        long CurrentSize { get; }

        /// <summary>What went wrong, when <see cref="State"/> is Failed.</summary>
        string Error { get; }

        /// <summary>Bytes fetched so far, of <see cref="Total"/>.</summary>
        long Done { get; }

        long Total { get; }

        int FilesDone { get; }

        int FilesToGet { get; }

        /// <summary>The share fetched, 0 to 100, or -1 while it is still checking.</summary>
        int Percent { get; }

        /// <summary>Checks, then fetches. Doesn't throw: it ends with <see cref="State"/> Done, Failed or Canceled.</summary>
        Task RunAsync(CancellationToken cancel);
    }
}
