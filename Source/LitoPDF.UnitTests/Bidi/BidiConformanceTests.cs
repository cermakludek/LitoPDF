#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using AwesomeAssertions;
using LitoPDF.Drawing.Bidi;
using NUnit.Framework;

namespace LitoPDF.UnitTests.Bidi
{
    /// <summary>
    /// The conformance tests of the Unicode Bidirectional Algorithm (UAX #9) of the same Unicode version as the data
    /// tables: BidiTest.txt (sequences of bidi classes, every paragraph direction given by its bitset) and
    /// BidiCharacterTest.txt (code points, including paired brackets). Both check the resolved levels (characters
    /// removed by rule X9 excepted, they have no level) and the visual order of one line (rules L1 and L2). Every case
    /// of both files must pass; nothing is excluded.
    /// </summary>
    [TestFixture]
    public class BidiConformanceTests
    {
        private static readonly char[] Whitespace = [' ', '\t'];

        private static string ResourcePath(string name) =>
            Path.Combine(TestContext.CurrentContext.TestDirectory, "Resources", "Unicode", name);

        private static IEnumerable<string> ReadLines(string name)
        {
            using var file = File.OpenRead(ResourcePath(name));
            using var gzip = new GZipStream(file, CompressionMode.Decompress);
            using var reader = new StreamReader(gzip, Encoding.UTF8);

            while (reader.ReadLine() is { } line)
                yield return line;
        }

        [Test]
        public void TheDataIsOfTheUnicodeVersionOfTheTestFiles()
        {
            ReadLines("BidiTest.txt.gz").First().Should().Be($"# BidiTest-{BidiData.UnicodeVersion}.txt");
            ReadLines("BidiCharacterTest.txt.gz").First().Should().Be($"# BidiCharacterTest-{BidiData.UnicodeVersion}.txt");
        }

        [Test]
        public void BidiTest_AllCasesPass()
        {
            var classNames = Enum.GetNames<BidiClass>();
            string[] expectedLevels = [];
            int[] expectedOrder = [];
            var cases = 0;
            var failures = new List<string>();

            foreach (var rawLine in ReadLines("BidiTest.txt.gz"))
            {
                var line = rawLine.Split('#')[0].Trim();

                if (line.Length == 0)
                    continue;

                if (line.StartsWith("@Levels:", StringComparison.Ordinal))
                {
                    expectedLevels = line["@Levels:".Length..].Split(Whitespace, StringSplitOptions.RemoveEmptyEntries);
                    continue;
                }

                if (line.StartsWith("@Reorder:", StringComparison.Ordinal))
                {
                    expectedOrder = line["@Reorder:".Length..].Split(Whitespace, StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToArray();
                    continue;
                }

                if (line.StartsWith('@'))
                    continue;

                var fields = line.Split(';');
                var types = fields[0].Split(Whitespace, StringSplitOptions.RemoveEmptyEntries)
                    .Select(x => (BidiClass)Array.IndexOf(classNames, x))
                    .ToArray();
                var bitset = Convert.ToInt32(fields[1].Trim(), 16);

                foreach (var (bit, direction) in new[] { (1, -1), (2, 0), (4, 1) })
                {
                    if ((bitset & bit) == 0)
                        continue;

                    cases++;
                    var result = Run(types, [], direction, out _);

                    if (!Matches(result.Levels, result.Order, types, expectedLevels, expectedOrder) && failures.Count < 20)
                        failures.Add($"{fields[0].Trim()} (direction {direction}): levels {Format(result.Levels, types)}, order {string.Join(' ', result.Order)}; expected {string.Join(' ', expectedLevels)} / {string.Join(' ', expectedOrder)}");
                }
            }

            TestContext.Out.WriteLine($"BidiTest.txt: {cases} cases");
            cases.Should().BeGreaterThan(400_000);
            failures.Should().BeEmpty();
        }

        [Test]
        public void BidiCharacterTest_AllCasesPass()
        {
            var cases = 0;
            var failures = new List<string>();

            foreach (var rawLine in ReadLines("BidiCharacterTest.txt.gz"))
            {
                if (rawLine.Length == 0 || rawLine.StartsWith('#'))
                    continue;

                var fields = rawLine.Split(';');
                var codePoints = fields[0].Split(Whitespace, StringSplitOptions.RemoveEmptyEntries).Select(x => Convert.ToInt32(x, 16)).ToArray();
                var direction = int.Parse(fields[1]) switch { 0 => 0, 1 => 1, _ => -1 };
                var expectedParagraphLevel = int.Parse(fields[2]);
                var expectedLevels = fields[3].Split(Whitespace, StringSplitOptions.RemoveEmptyEntries);
                var expectedOrder = fields[4].Split(Whitespace, StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToArray();
                var types = codePoints.Select(BidiData.GetClass).ToArray();

                cases++;
                var result = Run(types, codePoints, direction, out var paragraphLevel);

                if ((paragraphLevel != expectedParagraphLevel || !Matches(result.Levels, result.Order, types, expectedLevels, expectedOrder)) && failures.Count < 20)
                    failures.Add($"{fields[0]} (direction {fields[1]}): paragraph {paragraphLevel}, levels {Format(result.Levels, types)}, order {string.Join(' ', result.Order)}; expected {fields[2]} / {fields[3]} / {fields[4]}");
            }

            TestContext.Out.WriteLine($"BidiCharacterTest.txt: {cases} cases");
            cases.Should().BeGreaterThan(90_000);
            failures.Should().BeEmpty();
        }

        /// <summary>Resolves one paragraph shown as one line: levels after L1, and the visual order without the removed characters.</summary>
        private static (byte[] Levels, int[] Order) Run(BidiClass[] types, int[] codePoints, int direction, out int paragraphLevel)
        {
            paragraphLevel = direction >= 0 ? direction : Math.Max(0, UnicodeBidi.FirstStrongDirection(types, 0, types.Length));

            var levels = new byte[types.Length];
            UnicodeBidi.ResolveParagraph(types, codePoints, (byte)paragraphLevel, levels);
            UnicodeBidi.ResetWhitespaceLevels(types, levels, (byte)paragraphLevel);

            var order = new int[types.Length];
            UnicodeBidi.Reorder(levels, order);

            return (levels, order.Where(i => !UnicodeBidi.IsRemovedByX9(types[i])).ToArray());
        }

        private static bool Matches(byte[] levels, int[] order, BidiClass[] types, string[] expectedLevels, int[] expectedOrder)
        {
            if (expectedLevels.Length != levels.Length)
                return false;

            for (var i = 0; i < levels.Length; i++)
            {
                if (expectedLevels[i] == "x")
                {
                    if (!UnicodeBidi.IsRemovedByX9(types[i]))
                        return false;

                    continue;
                }

                if (int.Parse(expectedLevels[i]) != levels[i])
                    return false;
            }

            return order.SequenceEqual(expectedOrder);
        }

        private static string Format(byte[] levels, BidiClass[] types) =>
            string.Join(' ', levels.Select((level, i) => UnicodeBidi.IsRemovedByX9(types[i]) ? "x" : level.ToString()));
    }
}
