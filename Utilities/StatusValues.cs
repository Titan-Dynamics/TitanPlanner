using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;

namespace MissionPlanner.Utilities
{
    /// <summary>
    /// The Status tab's values (<see cref="CurrentState"/>'s properties) as numbers to graph: which can be, each one's
    /// reading and its units.
    /// </summary>
    public static class StatusValues
    {
        private static readonly ConcurrentDictionary<string, PropertyInfo> Properties =
            new ConcurrentDictionary<string, PropertyInfo>();

        /// <summary>The values that are numbers (or yes/no, as 1 and 0), by name, sorted as the Status tab sorts them.</summary>
        public static List<string> Graphable()
        {
            return typeof(CurrentState).GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(a => a.CanRead && a.GetIndexParameters().Length == 0 && IsGraphable(a.PropertyType))
                .Select(a => a.Name)
                .OrderBy(a => a, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public static bool IsGraphable(string name)
        {
            var property = Property(name);
            return property != null && IsGraphable(property.PropertyType);
        }

        /// <summary>The value's reading from <paramref name="cs"/>, or null when it isn't one that can be graphed.</summary>
        public static double? Read(CurrentState cs, string name)
        {
            var property = Property(name);
            if (cs == null || property == null || !IsGraphable(property.PropertyType))
                return null;

            object value;
            try
            {
                value = property.GetValue(cs);
            }
            catch
            {
                return null;
            }

            if (value is bool flag)
                return flag ? 1 : 0;
            return value == null ? (double?) null : Convert.ToDouble(value, CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// The value's units from its Status name ("m" for "Altitude (m)", in the units the planner is set to), or "".
        /// </summary>
        public static string Units(CurrentState cs, string name)
        {
            string text;
            try
            {
                text = cs?.GetNameandUnit(name) ?? "";
            }
            catch
            {
                return "";
            }

            return UnitsOf(text);
        }

        /// <summary>The text in the brackets that end <paramref name="text"/> ("m" for "Altitude (m)"), or "".</summary>
        public static string UnitsOf(string text)
        {
            text = (text ?? "").Trim();
            if (!text.EndsWith(")", StringComparison.Ordinal))
                return "";
            var open = text.LastIndexOf('(');
            return open < 0 ? "" : text.Substring(open + 1, text.Length - open - 2).Trim();
        }

        private static PropertyInfo Property(string name)
        {
            if (string.IsNullOrEmpty(name))
                return null;
            return Properties.GetOrAdd(name, a => typeof(CurrentState).GetProperty(a,
                BindingFlags.Public | BindingFlags.Instance));
        }

        private static bool IsGraphable(Type type)
        {
            return type == typeof(bool) ||
                   type.IsPrimitive && type != typeof(char) && type != typeof(IntPtr) && type != typeof(UIntPtr);
        }
    }
}
