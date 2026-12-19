using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using log4net;

namespace MissionPlanner.Utilities
{
    /// <summary>
    /// The app's runs, for the usage statistics (<see cref="UsageStats"/>). Each run keeps a file of its own in a folder
    /// while it runs (run-&lt;process id&gt;.txt, its version), deleted as it closes, so one left by a process that has
    /// gone is a run that didn't close: it crashed, was killed, or the computer went off. The folder also keeps the
    /// version of the run that started last (last-version.txt), and an update handed to the Updater (update.txt: the
    /// versions it is from and to, then the Updater's <see cref="Elevated"/> if it had to ask for admin), for the next
    /// run to read.
    /// </summary>
    public class AppRuns
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        const string RunPrefix = "run-";
        const string LastVersionFile = "last-version.txt";
        const string UpdateFile = "update.txt";

        /// <summary>The line the Updater adds to the update's file when it moved the files as admin.</summary>
        public const string Elevated = "elevated";

        readonly string _folder;
        readonly Func<int, bool> _isRunning;
        string _own;

        /// <param name="folder">Where the files are kept.</param>
        /// <param name="isRunning">Whether a process is one of this app's, running.</param>
        public AppRuns(string folder, Func<int, bool> isRunning)
        {
            _folder = folder;
            _isRunning = isRunning;
        }

        /// <summary>The versions of the runs before this one that didn't close, as it started.</summary>
        public List<string> Unclosed { get; } = new List<string>();

        /// <summary>
        /// The version of the run that started before this one; null where none started since runs were kept.
        /// </summary>
        public string PreviousVersion { get; private set; }

        /// <summary>The update's file, for the Updater to add its line to.</summary>
        public string UpdatePath => Path.Combine(_folder, UpdateFile);

        /// <summary>
        /// This run starting: what the runs before it left is read (those that didn't close, which are then forgotten,
        /// and the last one's version), then this run's file and version are written.
        /// </summary>
        public void Start(int processId, string version)
        {
            try
            {
                Directory.CreateDirectory(_folder);

                foreach (var file in Directory.GetFiles(_folder, RunPrefix + "*.txt"))
                {
                    int id;
                    if (!int.TryParse(Path.GetFileNameWithoutExtension(file).Substring(RunPrefix.Length), out id))
                        continue;
                    // another run going on; one with this run's id is from before, its id given to this one since
                    if (id != processId && _isRunning(id))
                        continue;

                    Unclosed.Add(FirstLine(file) ?? "");
                    Delete(file);
                }

                var last = Path.Combine(_folder, LastVersionFile);
                PreviousVersion = FirstLine(last);

                _own = Path.Combine(_folder, RunPrefix + processId + ".txt");
                File.WriteAllText(_own, version + Environment.NewLine);
                File.WriteAllText(last, version + Environment.NewLine);
            }
            catch (Exception ex)
            {
                log.Warn("Keeping the run", ex);
            }
        }

        /// <summary>This run closing: its file deleted.</summary>
        public void Closed()
        {
            if (_own != null)
                Delete(_own);
            _own = null;
        }

        /// <summary>An update about to be put in place by the Updater once this run has closed.</summary>
        public void UpdateStarting(string from, string to)
        {
            try
            {
                Directory.CreateDirectory(_folder);
                File.WriteAllLines(UpdatePath, new[] {from ?? "", to ?? ""});
            }
            catch (Exception ex)
            {
                log.Warn("Keeping the update", ex);
            }
        }

        /// <summary>The update a run before handed to the Updater, read and forgotten; null if there is none.</summary>
        public UpdateRecord TakeUpdate()
        {
            var path = UpdatePath;
            string[] lines;
            try
            {
                if (!File.Exists(path))
                    return null;
                lines = File.ReadAllLines(path);
            }
            catch (Exception ex)
            {
                log.Warn("Reading the update", ex);
                return null;
            }

            Delete(path);
            return new UpdateRecord
            {
                From = lines.Length > 0 ? lines[0].Trim() : "",
                To = lines.Length > 1 ? lines[1].Trim() : "",
                Elevated = lines.Skip(2).Any(a => a.Trim() == Elevated)
            };
        }

        /// <summary>An update handed to the Updater: the versions it is from and to, and whether it needed admin.</summary>
        public class UpdateRecord
        {
            public string From;
            public string To;
            public bool Elevated;

            /// <summary>Whether this run is the update's version (else the one it was from, the update not made).</summary>
            public bool Installed(string version)
            {
                return To != "" ? version == To : version != From;
            }
        }

        static string FirstLine(string path)
        {
            try
            {
                if (!File.Exists(path))
                    return null;
                var line = File.ReadLines(path).FirstOrDefault()?.Trim();
                return string.IsNullOrEmpty(line) ? null : line;
            }
            catch
            {
                return null;
            }
        }

        static void Delete(string path)
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception ex)
            {
                log.Debug(ex);
            }
        }
    }
}
