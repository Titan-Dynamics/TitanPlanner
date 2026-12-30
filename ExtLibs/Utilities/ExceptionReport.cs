using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace MissionPlanner.Utilities
{
    /// <summary>
    /// What the usage statistics say of an exception (<see cref="Tracking.AddException(Exception, string, bool)"/>): in
    /// PostHog's form the exception and what caused it, each with its message and its stack, and the same again as text
    /// (exception_stack), for an export. Files go by their names only, messages without paths, IP addresses or the user's
    /// name, and what a plugin or a script of the user's is called isn't said: its methods are "plugin" and "script".
    /// </summary>
    public static class ExceptionReport
    {
        // the exception, what caused it, what caused that: no more than this many
        const int maxCauses = 5;

        // of each one's stack, the methods nearest to where it was thrown
        const int maxFrames = 50;

        const int maxMessage = 1000;
        const int maxStackText = 8000;

        // the methods that say whether an exception is one that was sent already
        const int keyFrames = 8;

        // the plugins that come with the app, which are in the folder the user's go in
        static readonly HashSet<string> ownPlugins = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Bulb", "FaceMap", "MavlinkMessagePlugin", "MissionPlanner.Gridv2", "MissionPlanner.SimpleGrid",
            "MissionPlanner.Stats", "opendroneid", "TerrainMakerPlugin", "TrackerHome"
        };

        static readonly ConcurrentDictionary<Assembly, bool> shipped = new ConcurrentDictionary<Assembly, bool>();

        /// <summary>A method an exception came through.</summary>
        sealed class Frame
        {
            public string Module, Function, File;
            public int Line;

            // where in the method, for one whose line isn't known: from these and the build's symbols it can be found
            public int Position = StackFrame.OFFSET_UNKNOWN, NativePosition = StackFrame.OFFSET_UNKNOWN, Token;

            // the app's own code, or a plugin's
            public bool InApp;

            public string Name => string.IsNullOrEmpty(Module) ? Function : Module + "." + Function;

            public override string ToString()
            {
                if (Line > 0)
                    return Name + " in " + File + ":line " + Line.ToString(CultureInfo.InvariantCulture);
                if (!InApp || Token == 0)
                    return Name;
                return Name + (Position != StackFrame.OFFSET_UNKNOWN
                           ? " (IL 0x" + Position.ToString("x", CultureInfo.InvariantCulture)
                           : " (native 0x" + NativePosition.ToString("x", CultureInfo.InvariantCulture)) +
                       ", method 0x" + Token.ToString("x8", CultureInfo.InvariantCulture) + ")";
            }
        }

        /// <summary>The properties of the exception's event.</summary>
        /// <param name="handled">Whether the app caught it where it happened, not in its handler of last resort.</param>
        public static Dictionary<string, object> Properties(Exception ex, bool handled)
        {
            var causes = Causes(ex);
            var stacks = causes.Select(Frames).ToList();

            // PostHog's order: the exception that was caught first, what caused it after it
            var list = new List<object>();
            for (int i = 0; i < causes.Count; i++)
            {
                var mechanism = new Dictionary<string, object>
                {
                    {"type", i == 0 ? "generic" : "chained"},
                    {"synthetic", false},
                    {"exception_id", i}
                };
                if (i == 0)
                {
                    mechanism["handled"] = handled;
                }
                else
                {
                    mechanism["source"] = "cause";
                    mechanism["parent_id"] = i - 1;
                }

                var entry = new Dictionary<string, object>
                {
                    {"type", TypeName(causes[i])},
                    {"value", Message(causes[i])},
                    {"mechanism", mechanism}
                };

                // and the methods from the one called first to the one that threw
                if (stacks[i].Count > 0)
                    entry["stacktrace"] = new Dictionary<string, object>
                    {
                        {"type", "raw"},
                        {"frames", stacks[i].AsEnumerable().Reverse().Select(ForPostHog).ToList()}
                    };

                list.Add(entry);
            }

            var cause = causes[causes.Count - 1];
            var properties = new Dictionary<string, object>
            {
                {"$exception_list", list},
                {"exception_stack", StackText(causes, stacks)},
                // in every language, unlike the message, and Windows' own error's number for what Windows refused
                {"exception_hresult", "0x" + cause.HResult.ToString("x8", CultureInfo.InvariantCulture)}
            };

            var at = ThrownAt(stacks);
            if (at != null)
            {
                properties["exception_at"] = at.ToString();
                // one issue for each kind of exception in each method, whatever the build, the message's language and the
                // way there
                properties["$exception_fingerprint"] = TypeName(cause) + "|" + at.Name;
            }

            return properties;
        }

        /// <summary>
        /// What an exception is told by from others: its kind and what caused it, their message but for the numbers in it,
        /// and where it was thrown. One a loop throws again and again has the same.
        /// </summary>
        public static string Key(Exception ex)
        {
            var causes = Causes(ex);
            var cause = causes[causes.Count - 1];
            var key = new StringBuilder(ex.GetType().FullName).Append('|').Append(cause.GetType().FullName).Append('|')
                .Append(Regex.Replace(cause.Message ?? "", @"\d+", "#"));

            try
            {
                // without the files and lines, which take reading the symbols
                var frames = new StackTrace(cause, false).GetFrames();
                if (frames != null)
                    foreach (var frame in frames.Take(keyFrames))
                        key.Append('|').Append(frame.GetMethod()?.Name).Append('+').Append(frame.GetNativeOffset());
            }
            catch
            {
            }

            return key.ToString();
        }

        /// <summary>The exception, what caused it, what caused that, and so on.</summary>
        public static List<Exception> Causes(Exception ex)
        {
            var causes = new List<Exception>();
            while (ex != null && causes.Count < maxCauses && !causes.Contains(ex))
            {
                causes.Add(ex);
                // for types that can't be loaded, which file is missing
                ex = ex.InnerException ??
                     (ex as ReflectionTypeLoadException)?.LoaderExceptions?.FirstOrDefault(a => a != null);
            }

            return causes;
        }

        /// <summary>
        /// A method as the source has it, the same from build to build: what the compiler makes of lambdas, local functions
        /// and async methods has names of its own, with numbers that change ("&lt;Load&gt;b__12_0" is "Load lambda").
        /// </summary>
        /// <param name="type">Its type's full name.</param>
        public static (string Module, string Function) SourceName(string type, string method)
        {
            type = type ?? "";
            method = method ?? "";

            // without its type arguments
            int arguments = type.IndexOf('[');
            if (arguments >= 0)
                type = type.Substring(0, arguments);

            int made = type.IndexOf("+<", StringComparison.Ordinal);
            var within = made < 0 ? "" : type.Substring(made);
            var module = (made < 0 ? type : type.Substring(0, made)).Replace('+', '.');

            var local = Regex.Match(method, @"^<([^<>]+)>g__([^|]+)\|");
            if (local.Success)
                return (module, local.Groups[1].Value + "." + local.Groups[2].Value);

            var lambda = Regex.Match(method, @"^<+([^<>]+)>");
            if (lambda.Success)
                return (module, lambda.Groups[1].Value + " lambda");

            if (method == "MoveNext")
            {
                var names = Regex.Matches(within, @"<([^<>]+)>");
                if (names.Count > 0)
                    return (module, names[names.Count - 1].Groups[1].Value);
            }

            return (module, method);
        }

        static string Message(Exception ex)
        {
            try
            {
                var text = Tracking.Scrub(ex.Message);
                return text.Length > maxMessage ? text.Substring(0, maxMessage) : text;
            }
            catch
            {
                return "";
            }
        }

        /// <summary>The exception's kind, but for one a plugin has of its own.</summary>
        internal static string TypeName(Exception ex)
        {
            var type = ex.GetType();
            return CameWithTheApp(type.Assembly) ? type.FullName : "plugin exception";
        }

        // from where it was thrown outward
        static List<Frame> Frames(Exception ex)
        {
            var read = new List<Frame>();
            try
            {
                var frames = new StackTrace(ex, true).GetFrames();
                if (frames != null)
                    foreach (var frame in frames.Take(maxFrames))
                    {
                        var method = frame.GetMethod();
                        if (method != null)
                            read.Add(Read(frame, method));
                    }
            }
            catch
            {
                // those read so far
            }

            return read;
        }

        static Frame Read(StackFrame frame, MethodBase method)
        {
            var type = method.DeclaringType;
            if (type == null || type.Assembly.IsDynamic)
                return new Frame {Function = "script"};
            if (!CameWithTheApp(type.Assembly))
                return new Frame {Function = "plugin", InApp = true};

            var name = SourceName(type.FullName, method.Name);
            var read = new Frame
            {
                Module = name.Module,
                Function = name.Function,
                Position = frame.GetILOffset(),
                NativePosition = frame.GetNativeOffset(),
                Token = method.MetadataToken
            };

            var file = frame.GetFileName();
            if (!string.IsNullOrEmpty(file) && frame.GetFileLineNumber() > 0)
            {
                read.File = file.Substring(file.LastIndexOfAny(new[] {'\\', '/'}) + 1);
                read.Line = frame.GetFileLineNumber();
            }

            // the app comes with the symbols of its own code, not of others' libraries
            read.InApp = read.Line > 0 || read.Module.StartsWith("MissionPlanner", StringComparison.Ordinal);
            return read;
        }

        /// <summary>
        /// Whether the code is the app's, a library's it comes with, or .NET's: not a plugin's or a script's of the user's.
        /// </summary>
        static bool CameWithTheApp(Assembly assembly)
        {
            return shipped.GetOrAdd(assembly, a =>
            {
                try
                {
                    if (a.IsDynamic)
                        return false;
                    if (a.GlobalAssemblyCache || a == typeof(object).Assembly || a == typeof(ExceptionReport).Assembly ||
                        ownPlugins.Contains(a.GetName().Name))
                        return true;
                    // compiled as the app runs, as plugins that are source files are
                    if (string.IsNullOrEmpty(a.Location))
                        return false;

                    var folder = Folder(Path.GetDirectoryName(a.Location));
                    return string.Equals(folder, Folder(AppDomain.CurrentDomain.BaseDirectory), StringComparison.OrdinalIgnoreCase) ||
                           folder.StartsWith(Folder(RuntimeEnvironment.GetRuntimeDirectory()), StringComparison.OrdinalIgnoreCase);
                }
                catch
                {
                    return false;
                }
            });
        }

        static string Folder(string path)
        {
            return Path.GetFullPath(path).TrimEnd('\\', '/');
        }

        /// <summary>
        /// The first of the app's own methods it came through, where what caused it was thrown; one of .NET's where none was
        /// the app's, or null.
        /// </summary>
        static Frame ThrownAt(List<List<Frame>> stacks)
        {
            var inward = stacks.AsEnumerable().Reverse().SelectMany(a => a).ToList();
            return inward.FirstOrDefault(a => a.InApp) ?? inward.FirstOrDefault();
        }

        static Dictionary<string, object> ForPostHog(Frame frame)
        {
            var sent = new Dictionary<string, object>
            {
                {"platform", "custom"},
                {"lang", "dotnet"},
                {"function", frame.Function},
                {"in_app", frame.InApp},
                {"resolved", true}
            };
            if (!string.IsNullOrEmpty(frame.Module))
                sent["module"] = frame.Module;
            if (frame.Line > 0)
            {
                sent["filename"] = frame.File;
                sent["lineno"] = frame.Line;
            }

            return sent;
        }

        static string StackText(List<Exception> causes, List<List<Frame>> stacks)
        {
            var text = new StringBuilder();
            for (int i = 0; i < causes.Count; i++)
            {
                if (i > 0)
                    text.Append("caused by ");
                text.Append(TypeName(causes[i])).Append(": ").Append(Message(causes[i])).Append('\n');
                foreach (var frame in stacks[i])
                    text.Append("  at ").Append(frame).Append('\n');
            }

            return text.Length > maxStackText ? text.ToString(0, maxStackText) : text.ToString();
        }
    }
}
