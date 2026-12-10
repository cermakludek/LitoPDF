using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace LitoPDF.UnitTests.Pdf.Fonts
{
    /// <summary>
    /// An independent reader of ToUnicode CMaps for the tests (two-byte codes, bfchar and bfrange with a destination
    /// string, ISO 32000-1 9.10.3). Fails on blocks of more than 100 entries and on a missing code space range.
    /// </summary>
    internal static class ToUnicodeCMapParser
    {
        public static Dictionary<ushort, string> Parse(byte[] cmap)
        {
            var text = Encoding.ASCII.GetString(cmap);
            if (!text.Contains("begincodespacerange\n<0000> <FFFF>\nendcodespacerange"))
                throw new FormatException("The CMap has no two-byte code space range.");

            var result = new Dictionary<ushort, string>();

            foreach (Match block in Regex.Matches(text, @"(\d+) beginbfchar\n(.*?)endbfchar", RegexOptions.Singleline))
            {
                var entries = Regex.Matches(block.Groups[2].Value, @"<([0-9A-F]{4})> <([0-9A-F]+)>");
                CheckCount(block, entries.Count);
                foreach (Match entry in entries)
                    Add(result, Code(entry.Groups[1].Value), Utf16(entry.Groups[2].Value));
            }

            foreach (Match block in Regex.Matches(text, @"(\d+) beginbfrange\n(.*?)endbfrange", RegexOptions.Singleline))
            {
                var entries = Regex.Matches(block.Groups[2].Value, @"<([0-9A-F]{4})> <([0-9A-F]{4})> <([0-9A-F]+)>");
                CheckCount(block, entries.Count);
                foreach (Match entry in entries)
                {
                    var first = Code(entry.Groups[1].Value);
                    var last = Code(entry.Groups[2].Value);
                    var target = Utf16(entry.Groups[3].Value);
                    if (first >> 8 != last >> 8 || last < first)
                        throw new FormatException("A bfrange crosses the last byte of its codes.");
                    if (target.Length != 1 || (target[0] & 0xFF) + (last - first) > 0xFF)
                        throw new FormatException("A bfrange destination overflows its last byte.");

                    for (var code = first; code <= last; code++)
                        Add(result, code, ((char)(target[0] + (code - first))).ToString());
                }
            }

            return result;
        }

        public static List<ushort> CodesInFileOrder(byte[] cmap)
        {
            return Regex.Matches(Encoding.ASCII.GetString(cmap), @"^<([0-9A-F]{4})>", RegexOptions.Multiline)
                .Select(x => Code(x.Groups[1].Value))
                .ToList();
        }

        private static void CheckCount(Match block, int count)
        {
            var declared = int.Parse(block.Groups[1].Value, CultureInfo.InvariantCulture);
            if (declared != count || count > 100)
                throw new FormatException($"A block declares {declared} entries, holds {count} (at most 100 allowed).");
        }

        private static void Add(Dictionary<ushort, string> map, ushort code, string target)
        {
            if (!map.TryAdd(code, target))
                throw new FormatException($"The code {code:X4} is mapped twice.");
        }

        private static ushort Code(string hex) => ushort.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture);

        private static string Utf16(string hex)
        {
            if (hex.Length % 4 != 0)
                throw new FormatException("A destination is not UTF-16BE.");

            return new string(Enumerable.Range(0, hex.Length / 4).Select(i => (char)Code(hex.Substring(i * 4, 4))).ToArray());
        }
    }
}
