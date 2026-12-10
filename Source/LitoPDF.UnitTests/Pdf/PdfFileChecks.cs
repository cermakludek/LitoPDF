#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using AwesomeAssertions;

namespace LitoPDF.UnitTests.Pdf
{
    /// <summary>Checks of the file structure of a PDF written by LitoPDF's writer, read from its own bytes.</summary>
    internal static class PdfFileChecks
    {
        /// <summary>
        /// Reads the classic cross-reference table through <c>startxref</c> and checks that every in-use entry points at
        /// <c>n 0 obj</c> of its own number; returns the offsets by object number.
        /// </summary>
        public static IReadOnlyDictionary<int, long> CheckCrossReferenceTable(byte[] pdf)
        {
            var text = Encoding.Latin1.GetString(pdf);
            text.Should().StartWith("%PDF-1.7\n%");
            text.Should().EndWith("%%EOF\n");

            var startxref = Regex.Match(text, @"startxref\n(\d+)\n%%EOF\n$");
            startxref.Success.Should().BeTrue("the file ends with startxref and %%EOF");
            var xrefOffset = int.Parse(startxref.Groups[1].Value, CultureInfo.InvariantCulture);
            text.Substring(xrefOffset, 5).Should().Be("xref\n");

            var header = Regex.Match(text.Substring(xrefOffset), @"^xref\n0 (\d+)\n");
            header.Success.Should().BeTrue();
            var count = int.Parse(header.Groups[1].Value, CultureInfo.InvariantCulture);
            var entriesStart = xrefOffset + header.Length;

            var offsets = new Dictionary<int, long>();
            text.Substring(entriesStart, 20).Should().Be("0000000000 65535 f \n");

            for (var number = 1; number < count; number++)
            {
                var entry = text.Substring(entriesStart + number * 20, 20);
                entry.Should().MatchRegex(@"^\d{10} 00000 n \n$", $"entry {number} has the fixed 20-byte form");
                var offset = long.Parse(entry.Substring(0, 10), CultureInfo.InvariantCulture);
                text.Substring((int)offset).Should().StartWith($"{number} 0 obj\n", $"object {number} starts at its xref offset");
                offsets[number] = offset;
            }

            var trailer = text.Substring(entriesStart + count * 20);
            trailer.Should().StartWith("trailer\n");
            trailer.Should().Contain($"/Size {count}");
            return offsets;
        }
    }
}
