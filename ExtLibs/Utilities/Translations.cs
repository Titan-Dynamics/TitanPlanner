using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

namespace MissionPlanner
{
    /// <summary>
    /// The app's texts in the language chosen, from the catalogs in Translations/ (es.po, fr.po, de.po), looked up by the
    /// English as they are drawn. The code and the neutral .resx have the texts in English, and what isn't in the catalog
    /// stays so. Without a catalog for the language, every text is returned as it is.
    /// </summary>
    public static class Translations
    {
        // texts with values in them are ever new ones: past this many the ones known are forgotten
        private const int MostKnown = 20000;
        // what can be a list or a few sentences put together, and not a page of text
        private const int MostSplit = 300;
        private const int Deepest = 3;
        // a pattern of few letters ("{0} of {1}") takes only values that are numbers or known texts, and short ones
        private const int FewLetters = 6, SomeLetters = 12, LongValue = 60;

        private static volatile Catalog _catalog;

        /// <summary>Whether there is a catalog for the language in use.</summary>
        public static bool On => _catalog != null;

        /// <summary>The language chosen, which with a catalog isn't the threads' (they have the resources in English).</summary>
        public static CultureInfo Culture { get; private set; } = CultureInfo.CurrentUICulture;

        /// <summary>Uses the catalog of a language, whatever the country; returns whether there is one.</summary>
        public static bool Use(CultureInfo culture)
        {
            Culture = culture ?? CultureInfo.CurrentUICulture;
            var language = Culture.TwoLetterISOLanguageName;
            if (_catalog?.Language != language)
                _catalog = Load(language);
            return On;
        }

        /// <summary>A text in the language in use: one the app has, with values in it or not, or a few of them put together.</summary>
        public static string Of(string text)
        {
            var catalog = _catalog;
            if (catalog == null || !HasWord(text))
                return text;
            return catalog.Of(text);
        }

        /// <summary>
        /// A text in the language in use, only if it is one the app has word for word: for where the vehicle's own texts
        /// show too, which stay as they were sent.
        /// </summary>
        public static string Exact(string text)
        {
            var catalog = _catalog;
            return catalog != null && HasWord(text) && catalog.Texts.TryGetValue(text, out var said) ? said : text;
        }

        /// <summary>Whether a text has what is searched for, in English or as it shows.</summary>
        public static bool Has(string text, string search)
        {
            if (string.IsNullOrEmpty(search))
                return true;
            if (string.IsNullOrEmpty(text))
                return false;
            return text.IndexOf(search, StringComparison.CurrentCultureIgnoreCase) >= 0 ||
                   On && Of(text).IndexOf(search, StringComparison.CurrentCultureIgnoreCase) >= 0;
        }

        private static Catalog Load(string language)
        {
            if (string.IsNullOrEmpty(language))
                return null;
            using (var stream = typeof(Translations).GetTypeInfo().Assembly.GetManifestResourceStream("Translations." + language + ".po"))
            {
                if (stream == null)
                    return null;
                using (var reader = new StreamReader(stream, Encoding.UTF8))
                    return new Catalog(language, Read(reader));
            }
        }

        /// <summary>The texts of a .po file and what they are in its language, without the ones not translated.</summary>
        public static Dictionary<string, string> Read(TextReader reader)
        {
            var texts = new Dictionary<string, string>(StringComparer.Ordinal);
            StringBuilder text = new StringBuilder(), said = new StringBuilder(), into = null;

            void Keep()
            {
                if (text.Length > 0 && said.Length > 0)
                    texts[text.ToString()] = said.ToString();
                text.Clear();
                said.Clear();
            }

            string line;
            while ((line = reader.ReadLine()) != null)
            {
                line = line.Trim();
                if (line.StartsWith("msgid ", StringComparison.Ordinal))
                {
                    Keep();
                    into = text;
                }
                else if (line.StartsWith("msgstr ", StringComparison.Ordinal))
                    into = said;
                else if (!line.StartsWith("\"", StringComparison.Ordinal))
                    continue;

                int from = line.IndexOf('"'), to = line.LastIndexOf('"');
                if (into != null && to > from)
                    Unquote(line, from + 1, to, into);
            }

            Keep();
            return texts;
        }

        private static void Unquote(string line, int from, int to, StringBuilder into)
        {
            for (int i = from; i < to; i++)
            {
                if (line[i] != '\\' || i + 1 >= to)
                {
                    into.Append(line[i]);
                    continue;
                }

                i++;
                into.Append(line[i] == 'n' ? '\n' : line[i] == 't' ? '\t' : line[i]);
            }
        }

        // the same in every language, as numbers and signs are
        private static readonly HashSet<string> Units = new HashSet<string>(StringComparer.Ordinal)
        {
            "km", "mi", "ft", "nm", "cm", "mm", "um", "deg", "rad", "mAh", "Ah", "Wh", "mV", "kV", "mW", "kW", "rpm", "mph", "kph", "kts", "fpm",
            "fps", "Hz", "kHz", "MHz", "GHz", "dB", "dBm", "kB", "MB", "GB", "kbps", "Mbps", "bps", "px", "min", "hr", "ms", "us", "ns", "hPa",
            "Pa", "kPa", "inHg", "kg", "lb", "gal", "ml", "mg", "mG", "psi"
        };

        // letters side by side that aren't units
        private static bool HasWord(string text)
        {
            if (text == null)
                return false;
            for (int i = 0; i < text.Length; i++)
            {
                if (!char.IsLetter(text[i]))
                    continue;
                int start = i;
                while (i < text.Length && char.IsLetter(text[i]))
                    i++;
                if (i - start > 4 || i - start > 1 && !Units.Contains(text.Substring(start, i - start)))
                    return true;
            }

            return false;
        }

        /// <summary>One language's texts.</summary>
        private sealed class Catalog
        {
            public readonly string Language;
            public readonly Dictionary<string, string> Texts;

            // the texts with values in them, the ones with the most letters first: by the character they start with, and the
            // ones that start with a value
            private readonly Dictionary<char, List<Pattern>> _patterns = new Dictionary<char, List<Pattern>>();
            private readonly List<Pattern> _open = new List<Pattern>();
            private readonly ConcurrentDictionary<string, string> _known = new ConcurrentDictionary<string, string>(StringComparer.Ordinal);

            public Catalog(string language, Dictionary<string, string> texts)
            {
                Language = language;
                Texts = texts;
                foreach (var pattern in texts.Select(a => Pattern.Of(a.Key, a.Value)).Where(a => a != null).OrderByDescending(a => a.Letters))
                {
                    if (pattern.Start.Length == 0)
                    {
                        _open.Add(pattern);
                        continue;
                    }

                    if (!_patterns.TryGetValue(pattern.Start[0], out var some))
                        _patterns[pattern.Start[0]] = some = new List<Pattern>();
                    some.Add(pattern);
                }
            }

            public string Of(string text)
            {
                if (_known.TryGetValue(text, out var said))
                    return said;
                if (!Find(text, 0, out said))
                    said = text;
                if (_known.Count > MostKnown)
                    _known.Clear();
                _known[text] = said;
                return said;
            }

            // false for one that isn't in the catalog, or not all of it: said is then as much of it as is
            private bool Find(string text, int depth, out string said)
            {
                if (Texts.TryGetValue(text, out said))
                    return true;
                if (!HasWord(text))
                {
                    said = text;
                    return true;
                }

                // as the catalog has it, and what is put back round it
                int from = 0, to = text.Length;
                while (from < to && char.IsWhiteSpace(text[from]))
                    from++;
                while (to > from && char.IsWhiteSpace(text[to - 1]))
                    to--;
                string bare = text.Substring(from, to - from), before = text.Substring(0, from), after = text.Substring(to);
                bool breaks = bare.IndexOf('\r') >= 0;
                if (breaks)
                    bare = bare.Replace("\r\n", "\n").Replace('\r', '\n');
                bool keys = HasKey(bare), doubled = keys && bare.Contains("&&");
                if (keys)
                    bare = WithoutKeys(bare);

                bool found = Whole(bare, depth, out said);
                if (!found)
                {
                    int end = EndOf(bare);
                    if (end < bare.Length && Whole(bare.Substring(0, end), depth, out said))
                    {
                        var sign = bare.Substring(end).TrimStart();
                        said += (sign == ":" && Language == "fr" ? "\u00a0" : "") + sign;
                        found = true;
                    }
                }

                if (!found)
                    found = Parts(bare, depth, out said);
                if (said == null)
                    said = text;
                else
                {
                    if (doubled)
                        said = said.Replace("&", "&&");
                    if (breaks)
                        said = said.Replace("\n", "\r\n");
                    said = before + said + after;
                }

                return found;
            }

            private bool Whole(string text, int depth, out string said)
            {
                if (Texts.TryGetValue(text, out said))
                    return true;
                if (text.Length == 0 || depth >= Deepest)
                    return false;
                return _patterns.TryGetValue(text[0], out var some) && Match(some, text, depth, out said) || Match(_open, text, depth, out said);
            }

            private bool Match(List<Pattern> patterns, string text, int depth, out string said)
            {
                foreach (var pattern in patterns)
                {
                    var values = pattern.ValuesIn(text);
                    if (values == null)
                        continue;
                    bool fits = true;
                    for (int i = 0; i < values.Length && fits; i++)
                    {
                        bool known = Find(values[i], depth + 1, out var value);
                        if (pattern.Letters < SomeLetters && !known && (values[i].Length > LongValue || values[i].Contains(". ")))
                            fits = false;
                        else if (pattern.Letters < FewLetters && !known && !values[i].Any(char.IsDigit))
                            fits = false;
                        values[i] = known ? value : values[i];
                    }

                    if (!fits)
                        continue;
                    said = pattern.With(values);
                    return true;
                }

                said = null;
                return false;
            }

            // a text put together from others: line by line, each on its own, or sentences or a list, if all of it is known
            private bool Parts(string text, int depth, out string said)
            {
                said = null;
                if (depth >= Deepest)
                    return false;
                if (text.IndexOf('\n') >= 0)
                {
                    bool all = true;
                    said = string.Join("\n", text.Split('\n').Select(a =>
                    {
                        all &= Find(a, depth + 1, out var line);
                        return line;
                    }));
                    return all;
                }

                if (text.Length > MostSplit)
                    return false;
                foreach (var between in new[] {". ", "! ", "? ", " \u00b7 ", ", ", " / "})
                {
                    int at = text.IndexOf(between, StringComparison.Ordinal);
                    // the end of a sentence stays with it
                    int stays = between.Length == 2 && between[0] != ',' ? 1 : 0;
                    while (at > 0)
                    {
                        string first = text.Substring(0, at + stays), rest = text.Substring(at + between.Length);
                        if (Find(first, depth + 1, out var one) && Find(rest, depth + 1, out var other))
                        {
                            said = one + between.Substring(stays) + other;
                            return true;
                        }

                        at = text.IndexOf(between, at + between.Length, StringComparison.Ordinal);
                    }
                }

                return false;
            }

            // where a colon or dots after a text start
            private static int EndOf(string text)
            {
                int end = text.EndsWith("...", StringComparison.Ordinal) ? text.Length - 3
                    : text.EndsWith(":", StringComparison.Ordinal) || text.EndsWith("\u2026", StringComparison.Ordinal) ? text.Length - 1 : text.Length;
                while (end > 0 && end < text.Length && char.IsWhiteSpace(text[end - 1]))
                    end--;
                return end;
            }

            private static bool HasKey(string text)
            {
                for (int i = text.IndexOf('&'); i >= 0 && i + 1 < text.Length; i = text.IndexOf('&', i + 1))
                {
                    if (text[i + 1] == '&' || text[i + 1] < 128 && char.IsLetter(text[i + 1]))
                        return true;
                }

                return false;
            }

            private static string WithoutKeys(string text)
            {
                var said = new StringBuilder(text.Length);
                for (int i = 0; i < text.Length; i++)
                {
                    if (text[i] == '&' && i + 1 < text.Length && text[i + 1] != '\n')
                        i++;
                    said.Append(text[i]);
                }

                return said.ToString();
            }
        }

        /// <summary>A text with values in it: "{0} logs in {1}".</summary>
        private sealed class Pattern
        {
            // what is before, between and after the values, and which one is at each place
            private readonly List<string> _pieces;
            private readonly List<int> _numbers;
            private readonly List<string> _saidPieces;
            private readonly List<int> _saidNumbers;

            public string Start => _pieces[0];

            public int Letters { get; }

            private Pattern(string text, string said)
            {
                Split(text, out _pieces, out _numbers);
                Split(said, out _saidPieces, out _saidNumbers);
                Letters = _pieces.Sum(a => a.Count(char.IsLetter));
            }

            /// <summary>Null for a text without values.</summary>
            public static Pattern Of(string text, string said)
            {
                if (text.IndexOf('{') < 0)
                    return null;
                var pattern = new Pattern(text, said);
                return pattern._numbers.Count == 0 || pattern._saidNumbers.Any(a => !pattern._numbers.Contains(a)) ? null : pattern;
            }

            private static void Split(string text, out List<string> pieces, out List<int> numbers)
            {
                pieces = new List<string>();
                numbers = new List<int>();
                int from = 0;
                for (int at = text.IndexOf('{'); at >= 0; at = text.IndexOf('{', at + 1))
                {
                    int end = text.IndexOf('}', at);
                    if (end < 0 || !int.TryParse(text.Substring(at + 1, end - at - 1), NumberStyles.None, CultureInfo.InvariantCulture, out int number))
                        continue;
                    pieces.Add(text.Substring(from, at - from));
                    numbers.Add(number);
                    from = end + 1;
                }

                pieces.Add(text.Substring(from));
            }

            /// <summary>What a text has in each place of the pattern's values, or null for a text that isn't one of it.</summary>
            public string[] ValuesIn(string text)
            {
                string first = _pieces[0], last = _pieces[_pieces.Count - 1];
                if (text.Length < first.Length + last.Length || !text.StartsWith(first, StringComparison.Ordinal) ||
                    !text.EndsWith(last, StringComparison.Ordinal))
                    return null;
                var values = new string[_numbers.Count];
                int at = first.Length, end = text.Length - last.Length;
                for (int i = 0; i < values.Length; i++)
                {
                    int next = i == values.Length - 1 ? end : text.IndexOf(_pieces[i + 1], at, end - at, StringComparison.Ordinal);
                    if (next < 0)
                        return null;
                    values[i] = text.Substring(at, next - at);
                    if (!Fits(values[i], _pieces[i], _pieces[i + 1]))
                        return null;
                    at = next + (i == values.Length - 1 ? 0 : _pieces[i + 1].Length);
                }

                return values;
            }

            // a value right after or before a letter is a number, or the ending of a plural: not the rest of another word
            private static bool Fits(string value, string before, string after)
            {
                bool joined = before.Length > 0 && char.IsLetter(before[before.Length - 1]);
                if (joined && (value.Length == 0 || value == "s" || value == "es"))
                    return true;
                if (value.Length == 0 || joined && char.IsLetter(value[0]))
                    return false;
                return after.Length == 0 || !char.IsLetter(after[0]) || !char.IsLetter(value[value.Length - 1]);
            }

            public string With(string[] values)
            {
                var text = new StringBuilder(_saidPieces[0]);
                for (int i = 0; i < _saidNumbers.Count; i++)
                    text.Append(values[_numbers.IndexOf(_saidNumbers[i])]).Append(_saidPieces[i + 1]);
                return text.ToString();
            }
        }
    }
}
