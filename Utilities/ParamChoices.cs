using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MissionPlanner.Utilities
{
    /// <summary>
    /// What a parameter's numbers stand for, by its documentation: options, of which its value is one, or bits, of which its
    /// value has some set.
    /// </summary>
    public sealed class ParamChoices
    {
        private ParamChoices(List<KeyValuePair<double, string>> all, bool areBits)
        {
            All = all;
            AreBits = areBits;
            Listed = string.Join(", ", all.Select(a => NumberText(a.Key) + ": " + a.Value));
        }

        /// <summary>A parameter's, or null where it has none.</summary>
        public static ParamChoices Of(string name, string vehicle)
        {
            return Parse(ParameterMetaDataRepository.GetParameterMetaData(name, ParameterMetaDataConstants.Bitmask, vehicle), true) ??
                   Parse(ParameterMetaDataRepository.GetParameterMetaData(name, ParameterMetaDataConstants.Values, vehicle), false);
        }

        /// <summary>Those listed as the documentation has them, "0:Disabled,1:Enabled", or null for none.</summary>
        public static ParamChoices Parse(string listed, bool areBits)
        {
            var all = new List<KeyValuePair<double, string>>();
            foreach (var one in (listed ?? "").Split(','))
            {
                var parts = one.Split(new[] {':'}, 2);
                if (double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
                    all.Add(new KeyValuePair<double, string>(number, parts[parts.Length - 1].Trim()));
            }

            return all.Count > 0 ? new ParamChoices(all, areBits) : null;
        }

        /// <summary>The options or the bits, each by its number.</summary>
        public IList<KeyValuePair<double, string>> All { get; }

        public bool AreBits { get; }

        /// <summary>All of them on a line, each by its <see cref="NumberText"/>.</summary>
        public string Listed { get; }

        /// <summary>
        /// The number a choice is shown by: an option's value, or what a bit adds to the value (1, 2, 4 and on), so those
        /// ticked add up to it. The documentation has a bit by its place (0, 1, 2 and on).
        /// </summary>
        public string NumberText(double key)
        {
            if (AreBits && key >= 0 && key < 64 && key == Math.Floor(key))
                return (1UL << (int) key).ToString(CultureInfo.InvariantCulture);
            return key.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>The option a value is, or the bits set in it; null for a value that is none of the options.</summary>
        public string NameOf(double value)
        {
            if (!AreBits)
                return All.Where(a => a.Key == value).Select(a => a.Value).FirstOrDefault();

            var set = All.Where(a => IsSet(value, (int) a.Key)).Select(a => a.Value).ToList();
            return set.Count == 0 ? "None" : string.Join(", ", set);
        }

        public static bool IsSet(double value, int bit)
        {
            return ((long) value >> bit & 1) != 0;
        }

        /// <summary>
        /// A value with one of its bits turned over, as a parameter of the type holds it: an INT8's 255 is -1.
        /// </summary>
        public static double Toggle(double value, int bit, MAVLink.MAV_PARAM_TYPE type)
        {
            long bits = (long) value ^ 1L << bit;
            switch (type)
            {
                case MAVLink.MAV_PARAM_TYPE.INT8:
                    return unchecked((sbyte) bits);
                case MAVLink.MAV_PARAM_TYPE.INT16:
                    return unchecked((short) bits);
                case MAVLink.MAV_PARAM_TYPE.INT32:
                    return unchecked((int) bits);
                default:
                    return bits;
            }
        }

        /// <summary>A number as the parameter list has it, with a point or a comma; 0 for what isn't one.</summary>
        public static double Number(string text)
        {
            double.TryParse((text ?? "").Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var value);
            return value;
        }
    }
}
