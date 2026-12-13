using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace MissionPlanner.Utilities
{
    /// <summary>
    /// A MAVLink message's fields as the MAVLink Inspector shows them: each one's value as text, its units and
    /// description, and the numbers to graph (one per element of an array).
    /// </summary>
    public static class MAVLinkFields
    {
        /// <summary>The most elements of an array field graphed, a line each; a longer array (a payload) isn't.</summary>
        public const int MaxSeries = 32;

        // the most elements of an array written out
        private const int MaxListed = 16;

        private static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        // char arrays, which the generated structs hold as byte arrays
        private static readonly HashSet<string> TextFields = new HashSet<string>(StringComparer.Ordinal)
        {
            "param_id", "text", "name", "model_name", "vendor_name", "uri", "cam_definition_uri", "callsign",
            "custom_mode_name", "mode_name"
        };

        private static readonly ConcurrentDictionary<Type, FieldInfo[]> FieldsOf =
            new ConcurrentDictionary<Type, FieldInfo[]>();

        /// <summary>A message type's fields, by name.</summary>
        public static FieldInfo[] Of(Type type)
        {
            return FieldsOf.GetOrAdd(type, t => t.GetFields(BindingFlags.Public | BindingFlags.Instance)
                .OrderBy(a => a.Name, StringComparer.Ordinal).ToArray());
        }

        /// <summary>The field's units without the brackets ("rad" for "[rad]"), or "".</summary>
        public static string Units(FieldInfo field)
        {
            var units = field.GetCustomAttributes(typeof(MAVLink.Units), false).OfType<MAVLink.Units>()
                .FirstOrDefault()?.Unit ?? "";
            return units.Trim().TrimStart('[').TrimEnd(']').Trim();
        }

        public static string Description(FieldInfo field)
        {
            return field.GetCustomAttributes(typeof(MAVLink.Description), false).OfType<MAVLink.Description>()
                .FirstOrDefault()?.Text ?? "";
        }

        public static bool IsText(FieldInfo field)
        {
            return field.FieldType == typeof(char[]) ||
                   field.FieldType == typeof(byte[]) && TextFields.Contains(field.Name);
        }

        /// <summary>The field's value in <paramref name="data"/> (a message's struct) as text.</summary>
        public static string Format(FieldInfo field, object data)
        {
            object value;
            try
            {
                value = field.GetValue(data);
            }
            catch
            {
                return "";
            }

            if (value == null)
                return "";
            if (IsText(field))
                return Text(value);

            if (field.Name == "time_unix_usec" && value is ulong usec && usec > 0)
            {
                try
                {
                    return Epoch.AddTicks(checked((long) usec * 10))
                        .ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture) + " UTC";
                }
                catch (Exception)
                {
                    // not a date: the number
                }
            }

            if (value is Array array)
            {
                var text = string.Join(", ", array.Cast<object>().Take(MaxListed).Select(Number));
                return array.Length > MaxListed ? text + ", … (" + array.Length + ")" : text;
            }

            return Number(value);
        }

        /// <summary>
        /// The numbers to graph from the field: its value, or each element of an array. Null if it isn't numbers
        /// (text, or an array too long to graph).
        /// </summary>
        public static double[] Values(FieldInfo field, object data)
        {
            if (IsText(field))
                return null;

            object value;
            try
            {
                value = field.GetValue(data);
            }
            catch
            {
                return null;
            }

            if (value is Array array)
            {
                if (array.Length == 0 || array.Length > MaxSeries || !IsNumber(array.GetType().GetElementType()))
                    return null;
                var values = new double[array.Length];
                for (int i = 0; i < array.Length; i++)
                    values[i] = Convert.ToDouble(array.GetValue(i), CultureInfo.InvariantCulture);
                return values;
            }

            return value != null && IsNumber(value.GetType())
                ? new[] {Convert.ToDouble(value, CultureInfo.InvariantCulture)}
                : null;
        }

        /// <summary>A component's name ("AUTOPILOT1" for MAV_COMP_ID_AUTOPILOT1), or "" for one MAVLink doesn't name.</summary>
        public static string ComponentName(byte compid)
        {
            var name = ((MAVLink.MAV_COMPONENT) compid).ToString();
            if (name == compid.ToString(CultureInfo.InvariantCulture))
                return "";
            return name.StartsWith("MAV_COMP_ID_", StringComparison.Ordinal) ? name.Substring(12) : name;
        }

        /// <summary>
        /// Whether the field can be graphed, from its type: a number, or an array of numbers no longer than
        /// <see cref="MaxSeries"/> (by its declared size; one without a size is taken to be short enough).
        /// </summary>
        public static bool IsGraphable(FieldInfo field)
        {
            if (IsText(field))
                return false;

            var type = field.FieldType;
            if (!type.IsArray)
                return IsNumber(type);
            if (!IsNumber(type.GetElementType()))
                return false;

            var size = field.GetCustomAttributes(typeof(MarshalAsAttribute), false).OfType<MarshalAsAttribute>()
                .FirstOrDefault()?.SizeConst ?? 0;
            return size <= MaxSeries;
        }

        private static bool IsNumber(Type type)
        {
            return type != null && type.IsPrimitive && type != typeof(bool) && type != typeof(char) &&
                   type != typeof(IntPtr) && type != typeof(UIntPtr);
        }

        private static string Number(object value)
        {
            switch (value)
            {
                case float f:
                    return f.ToString("G7", CultureInfo.InvariantCulture);
                case double d:
                    return d.ToString("G10", CultureInfo.InvariantCulture);
                case IFormattable formattable:
                    return formattable.ToString(null, CultureInfo.InvariantCulture);
                default:
                    return value.ToString();
            }
        }

        private static string Text(object value)
        {
            if (value is char[] chars)
                return new string(chars).Split('\0')[0];
            if (!(value is byte[] bytes))
                return value.ToString();

            int end = Array.IndexOf(bytes, (byte) 0);
            return Encoding.ASCII.GetString(bytes, 0, end < 0 ? bytes.Length : end);
        }
    }

    /// <summary>One field of one message from one system and component: what a graph follows.</summary>
    public class MAVLinkFieldKey
    {
        public MAVLinkFieldKey(uint sysid, byte compid, uint msgid, string message, FieldInfo field)
        {
            Sysid = sysid;
            Compid = compid;
            Msgid = msgid;
            Message = message;
            Field = field;
        }

        public uint Sysid { get; }
        public byte Compid { get; }
        public uint Msgid { get; }

        /// <summary>The message's name ("ATTITUDE").</summary>
        public string Message { get; }

        public FieldInfo Field { get; }

        /// <summary>"ATTITUDE.roll"</summary>
        public string Name => Message + "." + Field.Name;

        /// <summary>"ATTITUDE.roll, System 1, Comp 1 AUTOPILOT1"</summary>
        public string Title
        {
            get
            {
                var component = MAVLinkFields.ComponentName(Compid);
                return Name + ", System " + Sysid + ", Comp " + Compid + (component.Length > 0 ? " " + component : "");
            }
        }

        public bool Matches(MAVLink.MAVLinkMessage message)
        {
            return message.msgid == Msgid && message.sysid == Sysid && message.compid == Compid;
        }
    }
}
