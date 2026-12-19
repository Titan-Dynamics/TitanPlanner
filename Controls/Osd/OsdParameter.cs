using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using MissionPlanner.Utilities;
using OSDConfigurator.GUI.Osd56ItemsSetup;

namespace MissionPlanner.Controls.Osd
{
    /// <summary>
    /// How one of the OSD's parameters is shown: what it is called, what it does and what it can be, from what ArduPilot
    /// documents of it.
    /// </summary>
    public sealed class OsdParameter
    {
        // what to call those documented by their own name, by that without the OSD's or the screen's
        private static readonly Dictionary<string, string> Names = new Dictionary<string, string>
        {
            {"ENABLE", "Use this screen"},
            {"CHAN_MIN", "Channel minimum"},
            {"CHAN_MAX", "Channel maximum"},
            {"TXT_RES", "Text resolution"},
            {"FONT", "Font"},
            {"ESC_IDX", "ESC"},
            {"SAVE_X", "Save button's column"},
            {"SAVE_Y", "Save button's row"}
        };

        // ArduPilot documents how many there are, not which
        private static readonly string[] Fonts = {"Clarity", "Clarity medium", "BF style", "Bold", "Digital"};

        private readonly double _least = double.MinValue, _most = double.MaxValue;

        private OsdParameter(string parameter)
        {
            string vehicle = MainV2.comPort.MAV.cs.firmware.ToString();
            string Known(string what) => ParameterMetaDataRepository.GetParameterMetaData(parameter, what, vehicle) ?? "";

            var parts = Regex.Match(parameter, @"^OSD(\d?)_(.+)$");
            bool ofScreen = parts.Groups[1].Length > 0;
            string own = parts.Success ? parts.Groups[2].Value : parameter;

            IsTick = own == "ENABLE" || own.EndsWith("_EN");
            if (ofScreen && Names.TryGetValue(own, out var name))
                Name = name;
            else if (ofScreen && own.EndsWith("_EN"))
                Name = "Shown";
            else if (ofScreen && own.EndsWith("_X"))
                Name = "Column";
            else if (ofScreen && own.EndsWith("_Y"))
                Name = "Row";
            else
                Name = Words(Regex.Replace(Known(ParameterMetaDataConstants.DisplayName), "^OSD ", ""));

            if (Name.Length == 0)
                Name = parameter;
            string units = Known(ParameterMetaDataConstants.Units);
            if (units.Length > 0 && !Name.Contains("("))
                Name += " (" + units + ")";

            About = Known(ParameterMetaDataConstants.Description);
            if (ParameterMetaDataRepository.GetParameterRebootRequired(parameter, vehicle))
                About = (About.TrimEnd(' ', '.') + ". Takes effect after a restart.").TrimStart('.', ' ');

            if (IsTick)
                return;

            if (own == "FONT" && !ofScreen)
                Choices = Numbered(Fonts);
            else if (Regex.IsMatch(own, @"^PARAM\d_TYPE$"))
                Choices = Numbered(ItemControl.ItemTypes);
            else
                Choices = Listed(ParameterMetaDataRepository.GetParameterOptionsInt(parameter, vehicle));
            Bits = Listed(ParameterMetaDataRepository.GetParameterBitMaskInt(parameter, vehicle));

            double step = 0;
            if (ParameterMetaDataRepository.GetParameterIncrement(parameter, ref step, vehicle) && step > 0)
                Step = step;
            ParameterMetaDataRepository.GetParameterRange(parameter, ref _least, ref _most, vehicle);
        }

        public static OsdParameter Of(string parameter)
        {
            return new OsdParameter(parameter);
        }

        public string Name { get; }

        /// <summary>What it does, or empty.</summary>
        public string About { get; }

        /// <summary>Whether it is on or off.</summary>
        public bool IsTick { get; }

        /// <summary>What it can be, by its values; empty for a number.</summary>
        public IList<KeyValuePair<int, string>> Choices { get; } = new KeyValuePair<int, string>[0];

        /// <summary>What each of its bits turns on; empty where it has none.</summary>
        public IList<KeyValuePair<int, string>> Bits { get; } = new KeyValuePair<int, string>[0];

        public bool IsNumber => !IsTick && Choices.Count == 0 && Bits.Count == 0;

        /// <summary>How much an arrow changes it by, or null where that isn't documented.</summary>
        public double? Step { get; }

        /// <summary>The least and most it can be, as documented, or no limit.</summary>
        public double Least => _least;

        public double Most => _most;

        /// <summary>A number in what it can be.</summary>
        public double Within(double value)
        {
            return Math.Max(_least, Math.Min(_most, value));
        }

        /// <summary>What an item shows, by what ArduPilot documents of its parameter: "Displays the main battery's voltage".</summary>
        public static string Shows(string parameter)
        {
            var about = ParameterMetaDataRepository.GetParameterMetaData(parameter, ParameterMetaDataConstants.Description,
                MainV2.comPort.MAV.cs.firmware.ToString()) ?? "";
            return Capital(Regex.Replace(about, "^(Enables display of|Displays) ((the|an?) )?", ""));
        }

        private static IList<KeyValuePair<int, string>> Numbered(IEnumerable<string> names)
        {
            return names.Select((a, i) => new KeyValuePair<int, string>(i, Words(a))).ToList();
        }

        private static IList<KeyValuePair<int, string>> Listed(IEnumerable<KeyValuePair<int, string>> known)
        {
            return known.Select(a => new KeyValuePair<int, string>(a.Key, Words(Regex.Replace(a.Value, @"^Chan(\d+)$", "Channel $1"))))
                .ToList();
        }

        /// <summary>A name as words of a sentence: "UseDecimalPack" is "Use decimal pack", and "Display Units" "Display units".</summary>
        internal static string Words(string name)
        {
            var words = Regex.Replace(name.Trim(), "(?<=[a-z])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])", " ");
            return Capital(Regex.Replace(words, @"(?<=\S )[A-Z](?=[a-z]+\b)", a => a.Value.ToLowerInvariant()));
        }

        private static string Capital(string text)
        {
            return text.Length == 0 ? text : char.ToUpper(text[0]) + text.Substring(1);
        }
    }
}
