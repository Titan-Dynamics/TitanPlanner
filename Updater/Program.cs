using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Principal;

namespace Updater
{
    internal static class Program
    {
        private static bool MAC = false;

        // given to the copy of the updater started as admin, so it doesn't ask again
        private const string ElevatedArg = "--elevated";

        // the planner's file on the update (--result=<path>), which the copy started as admin adds "elevated" to, for the
        // planner's usage statistics as it next starts (AppRuns)
        private const string ResultArg = "--result=";

        // set when a file couldn't be moved for want of permission
        private static bool accessDenied;

        /// <summary>
        /// The main entry point for the application.
        /// </summary>
        [STAThread]
        private static void Main(string[] args)
        {
            bool elevated = args.Contains(ElevatedArg);
            if (elevated)
                NoteElevated(args);

            OperatingSystem os = Environment.OSVersion;

            Console.WriteLine(os.VersionString.ToString());

            if (os.VersionString.ToString().ToUpper().Contains("UNIX"))
            {
                MAC = true;
            }

            string path = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);

            // the planner holds its files (open .pdb files can't be moved) until it has exited
            WaitForPlannerExit(args, path);

            // give 1 second grace
            System.Threading.Thread.Sleep(1000);

            //UpdateFiles(path);

            if (!UpdateFiles(path))
            {
                // The updater runs as the user, which the install folder normally allows. Where it refuses, ask once
                // to do it as admin; that copy carries on from the files left to move.
                if (accessDenied && !elevated && !MAC && RestartElevated(args, path))
                    return;

                Console.WriteLine("Update failed, please try it later.");
                Console.WriteLine("Press any key to continue.");
                Console.ReadKey();
            }
            else
            {
                try
                {
                    Directory.GetFiles(path, "*.old").ForEach(a =>
                    {
                        try
                        {
                            File.SetAttributes(a, FileAttributes.Normal);
                            File.Delete(a);
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine(ex);
                        }
                    });

                    System.Diagnostics.Process P = new System.Diagnostics.Process();
                    if (MAC)
                    {
                        P.StartInfo.WorkingDirectory = path;
                        P.StartInfo.FileName = "mono";
                        P.StartInfo.Arguments =
                            " \"" + Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) +
                            Path.DirectorySeparatorChar + "MissionPlanner.exe\"";
                    }
                    else if (elevated || RunningAsAdmin())
                    {
                        // Through Explorer, which starts it as the signed-in user rather than as admin. Also when this
                        // updater was started by a planner running as admin, so the planner doesn't stay that way.
                        P.StartInfo.WorkingDirectory = path;
                        P.StartInfo.FileName = "explorer.exe";
                        P.StartInfo.Arguments = "\"" + Path.Combine(path, "MissionPlanner.exe") + "\"";
                    }
                    else
                    {
                        P.StartInfo.WorkingDirectory = path;
                        P.StartInfo.FileName = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) +
                                               Path.DirectorySeparatorChar + "MissionPlanner.exe";
                        P.StartInfo.Arguments = "";
                    }

                    Console.WriteLine("Start " + P.StartInfo.FileName + " with " + P.StartInfo.Arguments);
                    P.Start();
                }
                catch
                {
                } // likely file didnt exist
            }
        }

        /// <summary>Adds "elevated" to the planner's file on the update, where it gave one.</summary>
        private static void NoteElevated(string[] args)
        {
            var arg = args.FirstOrDefault(a => a.StartsWith(ResultArg));
            if (arg == null)
                return;

            try
            {
                File.AppendAllText(arg.Substring(ResultArg.Length), Environment.NewLine + "elevated" + Environment.NewLine);
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex.Message);
            }
        }

        /// <summary>Whether this process has admin rights (with UAC on, only when elevated).</summary>
        private static bool RunningAsAdmin()
        {
            try
            {
                using (var identity = WindowsIdentity.GetCurrent())
                    return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Starts this updater again as admin (Windows asks), with the same arguments; false when that is declined or
        /// can't be done.
        /// </summary>
        private static bool RestartElevated(string[] args, string path)
        {
            try
            {
                var start = new ProcessStartInfo(Assembly.GetExecutingAssembly().Location,
                    string.Join(" ", args.Select(a => "\"" + a + "\"")) + " " + ElevatedArg)
                {
                    UseShellExecute = true,
                    Verb = "runas",
                    WorkingDirectory = path
                };
                Console.WriteLine("The install folder needs admin to update: asking for it");
                Process.Start(start);
                return true;
            }
            catch (Exception ex)
            {
                // declined at the prompt (Win32Exception 1223), or no way to ask
                Console.WriteLine(ex.Message);
                return false;
            }
        }

        /// <summary>
        /// Waits up to a minute for the planner that started the update to exit: the one given by --pid=, or else
        /// every MissionPlanner.exe running from this folder (a planner that passes no pid).
        /// </summary>
        private static void WaitForPlannerExit(string[] args, string path)
        {
            var planners = new List<Process>();

            var pidArg = args.FirstOrDefault(a => a.StartsWith("--pid="));
            int pid;
            if (pidArg != null && int.TryParse(pidArg.Substring("--pid=".Length), out pid))
            {
                try
                {
                    planners.Add(Process.GetProcessById(pid));
                }
                catch (ArgumentException)
                {
                } // already exited
            }
            else
            {
                foreach (var process in Process.GetProcessesByName("MissionPlanner"))
                {
                    try
                    {
                        if (string.Equals(Path.GetDirectoryName(process.MainModule.FileName), path,
                                StringComparison.OrdinalIgnoreCase))
                            planners.Add(process);
                    }
                    catch
                    {
                    } // can't read its path
                }
            }

            var deadline = DateTime.Now.AddMinutes(1);
            foreach (var planner in planners)
            {
                Console.WriteLine("Waiting for MissionPlanner (" + planner.Id + ") to exit");
                var left = (int) Math.Max(0, (deadline - DateTime.Now).TotalMilliseconds);
                if (!planner.WaitForExit(left))
                    Console.WriteLine("Still running, updating anyway");
            }
        }

        private static bool UpdateFiles(string directory)
        {
            bool all_done = true;
            try
            {
                string[] files = Directory.GetFiles(directory);

                Console.WriteLine("dir: " + directory);

                //cleanup old
                foreach (string file in files)
                {
                    if (file.ToLower().EndsWith(".old"))
                    {
                        try
                        {
                            File.Delete(file);
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine(ex);
                            try
                            {
                                File.SetAttributes(file, FileAttributes.Normal);
                                File.Delete(file);
                            }
                            catch (Exception ex2)
                            {
                                Console.WriteLine(ex2);
                            }
                        }
                    }
                }

                foreach (string file in files)
                {
                    if (file.ToLower().EndsWith(".new") && file.ToLower() != ".new") // cant move ".new" to ""
                    {
                        Console.WriteLine("\t file: " + file);

                        bool done = false;
                        for (int try_count = 0; try_count < 10 && !done; try_count++) // try no more than 5 times
                        {
                            if (file.ToLower().Contains("updater.exe"))
                            {
                                // cant self update on windows
                                done = true;
                                break;
                            }

                            try
                            {
                                var oldfile = file.Remove(file.Length - 4) + ".old";
                                var newfile = file.Remove(file.Length - 4);


                                Console.Write("Move: " + file + " TO " + newfile);
                                // move existing to .old
                                if (File.Exists(newfile))
                                    File.Move(newfile, oldfile);
                                // move .new to existing
                                File.Move(file, newfile);
                                done = true;
                                Console.WriteLine(" Done.");
                            }
                            catch (Exception ex)
                            {
                                if (ex is UnauthorizedAccessException)
                                    accessDenied = true;
                                Console.WriteLine(file + " Failed.");
                                Console.WriteLine(ex);
                                System.Threading.Thread.Sleep(500);
                                // normally in use by explorer.exe
                                if (file.ToLower().Contains("tlogthumbnailhandler"))
                                    done = true;
                            }
                        }

                        all_done = all_done && done;
                    }
                }
            }
            catch
            {
            }

            foreach (string subdir in Directory.GetDirectories(directory))
                all_done = all_done && UpdateFiles(subdir);

            return all_done;
            //P.StartInfo.RedirectStandardOutput = true;
        }

        public static void ForEach<T>(this IEnumerable<T> enumerable, Action<T> action)
        {
            foreach (T obj in enumerable)
                action(obj);
        }
    }
}