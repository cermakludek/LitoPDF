using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using AwesomeAssertions;
using LitoPDF.Drawing;
using NUnit.Framework;

namespace LitoPDF.UnitTests
{
    /// <summary>
    /// The official conformance test of UAX #14, <c>LineBreakTest.txt</c> of the Unicode Character Database 18.0.0
    /// (Resources/Unicode, Unicode License v3): every case must give exactly its break opportunities. LitoPDF has no
    /// tailoring of the default rules, so no case is excluded.
    /// </summary>
    public class LineBreakConformanceTests
    {
        private sealed record Case(int Line, string Text, int[] Boundaries, bool[] Expected, string Source);

        private static readonly Lazy<IReadOnlyList<Case>> Cases = new(Load);

        private static IReadOnlyList<Case> Load()
        {
            var path = Path.Combine(TestContext.CurrentContext.TestDirectory, "Resources", "Unicode", "LineBreakTest.txt");
            var cases = new List<Case>();
            var lineNumber = 0;

            foreach (var raw in File.ReadLines(path))
            {
                lineNumber++;
                var hash = raw.IndexOf('#');
                var line = (hash >= 0 ? raw[..hash] : raw).Trim();

                if (line.Length == 0)
                    continue;

                var text = new StringBuilder();
                var boundaries = new List<int>();
                var expected = new List<bool>();

                foreach (var token in line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    if (token is "×" or "÷")
                    {
                        boundaries.Add(text.Length);
                        expected.Add(token == "÷");
                        continue;
                    }

                    text.Append(char.ConvertFromUtf32(int.Parse(token, NumberStyles.HexNumber)));
                }

                cases.Add(new Case(lineNumber, text.ToString(), boundaries.ToArray(), expected.ToArray(), raw));
            }

            return cases;
        }

        [Test]
        public void UnicodeVersion_Is18()
        {
            LineBreakData.UnicodeVersion.Should().Be("18.0.0");
            File.ReadLines(Path.Combine(TestContext.CurrentContext.TestDirectory, "Resources", "Unicode", "LineBreakTest.txt"))
                .First().Should().Be("# LineBreakTest-18.0.0.txt");
        }

        [Test]
        public void LineBreakTest_AllCasesPass()
        {
            var failures = new List<string>();
            var cases = Cases.Value;

            foreach (var test in cases)
            {
                var breaks = new byte[test.Text.Length];
                LineBreaking.FindBreaks(test.Text, breaks);

                for (var b = 0; b < test.Boundaries.Length; b++)
                {
                    var position = test.Boundaries[b];

                    // sot (LB2: no break) and eot (LB3: break) are not positions inside the text
                    if (position == 0 || position == test.Text.Length)
                    {
                        (position == 0 ? !test.Expected[b] : test.Expected[b]).Should().BeTrue();
                        continue;
                    }

                    var actual = breaks[position] != LineBreaking.NoBreak;

                    if (actual != test.Expected[b])
                    {
                        failures.Add($"line {test.Line}, boundary {b}: expected {(test.Expected[b] ? "÷" : "×")}: {test.Source}");
                        break;
                    }
                }
            }

            TestContext.Out.WriteLine($"{cases.Count - failures.Count} of {cases.Count} cases pass");
            cases.Count.Should().BeGreaterThan(19000);
            failures.Should().BeEmpty(string.Join(Environment.NewLine, failures.Take(30)));
        }
    }
}
