using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace LitoPDF.Drawing
{
    /// <summary>
    /// Hyphenation patterns for automatic hyphenation (<c>TextStyle.Hyphenate(language)</c>), applied with Liang's
    /// algorithm (the TeX hyphenation algorithm). Polish (<c>pl</c>) and Slovak (<c>sk</c>) patterns of the hyph-utf8
    /// project are built in (MIT licence, see NOTICE.md); patterns of other languages, Czech included, are registered by
    /// the application with <see cref="RegisterPatterns"/>.
    /// </summary>
    public static class Hyphenation
    {
        private static readonly ConcurrentDictionary<string, HyphenationPatternSet> Registered = new(StringComparer.OrdinalIgnoreCase);

        // language → resource name and the minimum characters before and after a hyphen given by the pattern authors
        private static readonly Dictionary<string, (string Resource, int LeftMin, int RightMin)> BuiltIn = new(StringComparer.OrdinalIgnoreCase)
        {
            ["pl"] = ("LitoPDF.Resources.Hyphenation.hyph-pl.tex", 2, 2),
            ["sk"] = ("LitoPDF.Resources.Hyphenation.hyph-sk.tex", 2, 3)
        };

        /// <summary>The languages with built-in patterns: <c>pl</c> (Polish) and <c>sk</c> (Slovak).</summary>
        public static IReadOnlyCollection<string> BuiltInLanguages { get; } = ["pl", "sk"];

        /// <summary>
        /// Registers hyphenation patterns for a language (a BCP 47 tag such as <c>cs</c> or <c>cs-CZ</c>; a text
        /// hyphenated with <c>cs-CZ</c> uses <c>cs-CZ</c> patterns, else <c>cs</c> patterns). Replaces patterns
        /// registered before for the same tag, built-in ones included.
        /// </summary>
        /// <param name="language">Language tag.</param>
        /// <param name="patterns">
        /// Liang patterns separated by white space (such as <c>.ne1b a1b2c</c>), or a whole TeX pattern file with a
        /// <c>\patterns{…}</c> group and an optional <c>\hyphenation{…}</c> group of exceptions; <c>%</c> starts a comment.
        /// </param>
        /// <param name="exceptions">Words with their hyphens (<c>ta-ble</c>), separated by white space; optional.</param>
        /// <param name="leftMin">The least number of characters before a hyphen (at least 1).</param>
        /// <param name="rightMin">The least number of characters after a hyphen (at least 1).</param>
        public static void RegisterPatterns(string language, string patterns, string? exceptions = null, int leftMin = 2, int rightMin = 2)
        {
            if (string.IsNullOrWhiteSpace(language))
                throw new ArgumentException("The language tag is empty.", nameof(language));

            if (patterns == null)
                throw new ArgumentNullException(nameof(patterns));

            if (leftMin < 1)
                throw new ArgumentOutOfRangeException(nameof(leftMin), "At least one character must precede a hyphen.");

            if (rightMin < 1)
                throw new ArgumentOutOfRangeException(nameof(rightMin), "At least one character must follow a hyphen.");

            Registered[language.Trim()] = HyphenationPatternSet.Parse(patterns, exceptions, leftMin, rightMin);
        }

        /// <summary>Whether patterns for <paramref name="language"/> (or its primary language) are built in or registered.</summary>
        public static bool IsAvailable(string language) => Resolve(language) != null;

        internal static HyphenationPatternSet? Resolve(string? language)
        {
            if (string.IsNullOrWhiteSpace(language))
                return null;

            language = language.Trim();

            if (Registered.TryGetValue(language, out var set))
                return set;

            var dash = language.IndexOfAny(['-', '_']);
            var primary = dash > 0 ? language[..dash] : language;

            if (dash > 0 && Registered.TryGetValue(primary, out set))
                return set;

            if (!BuiltIn.TryGetValue(primary, out var builtIn))
                return null;

            // loaded once; a concurrent first use may parse twice, one result wins (no closure: this method runs for
            // every shaped text)
            return Registered.GetOrAdd(primary, static (_, source) => LoadBuiltIn(source), builtIn);
        }

        private static HyphenationPatternSet LoadBuiltIn((string Resource, int LeftMin, int RightMin) source)
        {
            var (resource, leftMin, rightMin) = source;

            using var stream = typeof(Hyphenation).Assembly.GetManifestResourceStream(resource)
                               ?? throw new InvalidOperationException($"The hyphenation resource {resource} is missing.");
            using var reader = new StreamReader(stream, Encoding.UTF8);
            return HyphenationPatternSet.Parse(reader.ReadToEnd(), null, leftMin, rightMin);
        }
    }

    /// <summary>Liang patterns of one language with exceptions and the minimum lengths around a hyphen.</summary>
    internal sealed class HyphenationPatternSet
    {
        // letters of a pattern → its digits (one more than the letters)
        private readonly Dictionary<string, byte[]> _patterns;
        private readonly Dictionary<string, byte[]>.AlternateLookup<ReadOnlySpan<char>> _lookup;
        private readonly Dictionary<string, bool[]> _exceptions;
        private readonly Dictionary<string, bool[]>.AlternateLookup<ReadOnlySpan<char>> _exceptionLookup;
        private readonly int _maxPatternLength;

        public int LeftMin { get; }
        public int RightMin { get; }

        private HyphenationPatternSet(Dictionary<string, byte[]> patterns, Dictionary<string, bool[]> exceptions, int leftMin, int rightMin)
        {
            _patterns = patterns;
            _lookup = patterns.GetAlternateLookup<ReadOnlySpan<char>>();
            _exceptions = exceptions;
            _exceptionLookup = exceptions.GetAlternateLookup<ReadOnlySpan<char>>();
            LeftMin = leftMin;
            RightMin = rightMin;

            foreach (var key in patterns.Keys)
                _maxPatternLength = Math.Max(_maxPatternLength, key.Length);
        }

        public int PatternCount => _patterns.Count;

        internal static HyphenationPatternSet Parse(string source, string? exceptions, int leftMin, int rightMin)
        {
            var patternText = source;
            string? exceptionText = null;

            if (source.Contains(@"\patterns{", StringComparison.Ordinal))
            {
                patternText = Group(source, @"\patterns{") ?? string.Empty;
                exceptionText = Group(source, @"\hyphenation{");
            }

            var patterns = new Dictionary<string, byte[]>(StringComparer.Ordinal);

            foreach (var token in Tokens(patternText))
            {
                var letters = new StringBuilder(token.Length);
                var digits = new List<byte> { 0 };

                foreach (var c in token)
                {
                    if (c is >= '0' and <= '9')
                    {
                        digits[^1] = (byte)(c - '0');
                        continue;
                    }

                    letters.Append(char.ToLowerInvariant(c));
                    digits.Add(0);
                }

                if (letters.Length == 0)
                    throw new FormatException($"The hyphenation pattern '{token}' has no letters.");

                patterns[letters.ToString()] = digits.ToArray();
            }

            if (patterns.Count == 0)
                throw new FormatException("No hyphenation patterns were found.");

            var exceptionWords = new Dictionary<string, bool[]>(StringComparer.Ordinal);

            foreach (var source2 in new[] { exceptionText, exceptions })
            {
                if (source2 == null)
                    continue;

                foreach (var token in Tokens(source2))
                {
                    var word = new StringBuilder(token.Length);
                    var points = new List<bool> { false };

                    foreach (var c in token)
                    {
                        if (c == '-')
                        {
                            points[^1] = true;
                            continue;
                        }

                        word.Append(char.ToLowerInvariant(c));
                        points.Add(false);
                    }

                    exceptionWords[word.ToString()] = points.ToArray();
                }
            }

            return new HyphenationPatternSet(patterns, exceptionWords, leftMin, rightMin);
        }

        private static string? Group(string source, string start)
        {
            var index = source.IndexOf(start, StringComparison.Ordinal);

            if (index < 0)
                return null;

            index += start.Length;
            var builder = new StringBuilder();

            // the group ends at its closing brace; comments may contain braces
            foreach (var line in source[index..].Split('\n'))
            {
                var comment = line.IndexOf('%');
                var content = comment >= 0 ? line[..comment] : line;
                var close = content.IndexOf('}');

                if (close >= 0)
                {
                    builder.Append(content[..close]);
                    return builder.ToString();
                }

                builder.Append(content).Append('\n');
            }

            return builder.ToString();
        }

        private static IEnumerable<string> Tokens(string text)
        {
            foreach (var line in text.Split('\n'))
            {
                var comment = line.IndexOf('%');
                var content = comment >= 0 ? line[..comment] : line;

                foreach (var token in content.Split([' ', '\t', '\r'], StringSplitOptions.RemoveEmptyEntries))
                    yield return token;
            }
        }

        /// <summary>
        /// Marks in <paramref name="points"/>[p] (1 ≤ p &lt; word length) whether the lower-case
        /// <paramref name="word"/> may be hyphenated before its character p, honouring the minimum lengths.
        /// </summary>
        public void Hyphenate(ReadOnlySpan<char> word, Span<bool> points)
        {
            points.Slice(0, word.Length).Clear();

            if (word.Length < LeftMin + RightMin)
                return;

            if (_exceptionLookup.TryGetValue(word, out var exception))
            {
                for (var p = LeftMin; p <= word.Length - RightMin; p++)
                    points[p] = exception[p];

                return;
            }

            // the word between two dots (word boundaries of the patterns)
            var length = word.Length + 2;
            Span<char> dotted = length <= 128 ? stackalloc char[length] : new char[length];
            dotted[0] = '.';
            word.CopyTo(dotted.Slice(1));
            dotted[length - 1] = '.';

            Span<byte> values = length < 128 ? stackalloc byte[length + 1] : new byte[length + 1];
            values.Clear();

            for (var start = 0; start < length; start++)
            {
                var maxLength = Math.Min(_maxPatternLength, length - start);

                for (var patternLength = 1; patternLength <= maxLength; patternLength++)
                {
                    if (!_lookup.TryGetValue(dotted.Slice(start, patternLength), out var digits))
                        continue;

                    for (var d = 0; d < digits.Length; d++)
                    {
                        if (digits[d] > values[start + d])
                            values[start + d] = digits[d];
                    }
                }
            }

            // between word[p - 1] and word[p] lies dotted position p + 1
            for (var p = LeftMin; p <= word.Length - RightMin; p++)
                points[p] = (values[p + 1] & 1) == 1;
        }

        /// <summary>Hyphenates a word for tests and diagnostics: "hy-phen-ation".</summary>
        internal string Show(string word)
        {
            var lower = word.ToLower(CultureInfo.InvariantCulture);
            var points = new bool[lower.Length];
            Hyphenate(lower, points);

            var builder = new StringBuilder();
            for (var i = 0; i < word.Length; i++)
            {
                if (points[i])
                    builder.Append('-');

                builder.Append(word[i]);
            }

            return builder.ToString();
        }
    }
}
