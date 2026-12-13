using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MissionPlanner.Utilities
{
    /// <summary>
    /// One of the Command Center's graphs, as it is remembered: a Status value by name ("status:alt"), or a MAVLink
    /// field by system, component, message id and field ("mavlink:1:1:30:roll"), and whether it shows the derivative
    /// (";d" after it). The list is kept in one setting, the graphs separated by '|'.
    /// </summary>
    public sealed class CommandCenterGraph
    {
        private const string StatusPrefix = "status:";
        private const string MavlinkPrefix = "mavlink:";
        private const string DerivativeSuffix = ";d";

        /// <summary>A Status value's name, or null for a MAVLink field.</summary>
        public string Status { get; private set; }

        public uint Sysid { get; private set; }
        public byte Compid { get; private set; }
        public uint Msgid { get; private set; }
        public string Field { get; private set; }

        public bool Derivative { get; set; }

        public bool IsStatus => Status != null;

        public static CommandCenterGraph ForStatus(string name)
        {
            return new CommandCenterGraph {Status = name};
        }

        public static CommandCenterGraph ForField(uint sysid, byte compid, uint msgid, string field)
        {
            return new CommandCenterGraph {Sysid = sysid, Compid = compid, Msgid = msgid, Field = field};
        }

        /// <summary>What it graphs, without the derivative: the same for two graphs of the same thing.</summary>
        public string Id => IsStatus
            ? StatusPrefix + Status
            : MavlinkPrefix + string.Join(":", Sysid.ToString(CultureInfo.InvariantCulture),
                Compid.ToString(CultureInfo.InvariantCulture), Msgid.ToString(CultureInfo.InvariantCulture), Field);

        public override string ToString()
        {
            return Id + (Derivative ? DerivativeSuffix : "");
        }

        /// <summary>A graph from its <see cref="ToString"/>, or null if the text isn't one.</summary>
        public static CommandCenterGraph Parse(string text)
        {
            text = (text ?? "").Trim();
            var derivative = text.EndsWith(DerivativeSuffix, StringComparison.Ordinal);
            if (derivative)
                text = text.Substring(0, text.Length - DerivativeSuffix.Length);

            CommandCenterGraph graph = null;
            if (text.StartsWith(StatusPrefix, StringComparison.Ordinal))
            {
                var name = text.Substring(StatusPrefix.Length);
                if (IsName(name))
                    graph = ForStatus(name);
            }
            else if (text.StartsWith(MavlinkPrefix, StringComparison.Ordinal))
            {
                var parts = text.Substring(MavlinkPrefix.Length).Split(':');
                if (parts.Length == 4 &&
                    uint.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var sysid) &&
                    byte.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var compid) &&
                    uint.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var msgid) &&
                    IsName(parts[3]))
                    graph = ForField(sysid, compid, msgid, parts[3]);
            }

            if (graph != null)
                graph.Derivative = derivative;
            return graph;
        }

        /// <summary>The graphs in a saved list, in order, leaving out any that can't be read.</summary>
        public static List<CommandCenterGraph> ParseAll(string saved)
        {
            return (saved ?? "").Split(new[] {'|'}, StringSplitOptions.RemoveEmptyEntries)
                .Select(Parse)
                .Where(a => a != null)
                .ToList();
        }

        public static string FormatAll(IEnumerable<CommandCenterGraph> graphs)
        {
            return string.Join("|", graphs.Select(a => a.ToString()));
        }

        // a property or field name: what the saved form can hold without its separators
        private static bool IsName(string name)
        {
            return name.Length > 0 && name.All(c => char.IsLetterOrDigit(c) || c == '_');
        }
    }
}
