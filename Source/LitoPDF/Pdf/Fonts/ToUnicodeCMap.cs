using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace LitoPDF.Pdf.Fonts
{
    /// <summary>
    /// Writes the ToUnicode CMap of a Type0 font with two-byte codes (ISO 32000-1, 9.10.3; Adobe Technical Note #5411,
    /// ToUnicode Mapping File Tutorial; Adobe Technical Note #5099, CMap and CIDFont Files Specification).
    /// Targets are UTF-16BE, with surrogate pairs and several characters for a glyph of a cluster or a ligature.
    /// Output is deterministic: entries in ascending code order, at most 100 entries per block.
    /// </summary>
    internal static class ToUnicodeCMap
    {
        private const int MaxEntriesPerBlock = 100;

        // longest target, in UTF-16 code units (a bfchar destination may have at most 512 bytes)
        private const int MaxTargetLength = 256;

        public static byte[] Build(IReadOnlyDictionary<ushort, string> glyphText)
        {
            var entries = glyphText
                .Where(x => !string.IsNullOrEmpty(x.Value))
                .OrderBy(x => x.Key)
                .Select(x => (Code: x.Key, Target: ToUtf16(x.Value)))
                .ToList();

            var singles = new List<(ushort Code, char[] Target)>();
            var ranges = new List<(ushort First, ushort Last, char Target)>();

            for (var i = 0; i < entries.Count;)
            {
                var end = i;
                while (end + 1 < entries.Count && ContinuesRange(entries[end], entries[end + 1]))
                    end++;

                if (end > i)
                    ranges.Add((entries[i].Code, entries[end].Code, entries[i].Target[0]));
                else
                    singles.Add(entries[i]);

                i = end + 1;
            }

            var text = new StringBuilder();
            text.Append("/CIDInit /ProcSet findresource begin\n");
            text.Append("12 dict begin\n");
            text.Append("begincmap\n");
            text.Append("/CIDSystemInfo << /Registry (Adobe) /Ordering (UCS) /Supplement 0 >> def\n");
            text.Append("/CMapName /Adobe-Identity-UCS def\n");
            text.Append("/CMapType 2 def\n");
            text.Append("1 begincodespacerange\n<0000> <FFFF>\nendcodespacerange\n");

            foreach (var block in singles.Chunk(MaxEntriesPerBlock))
            {
                text.Append(block.Length).Append(" beginbfchar\n");
                foreach (var (code, target) in block)
                    text.Append('<').Append(Hex(code)).Append("> <").Append(Hex(target)).Append(">\n");
                text.Append("endbfchar\n");
            }

            foreach (var block in ranges.Chunk(MaxEntriesPerBlock))
            {
                text.Append(block.Length).Append(" beginbfrange\n");
                foreach (var (first, last, target) in block)
                    text.Append('<').Append(Hex(first)).Append("> <").Append(Hex(last)).Append("> <").Append(Hex(target)).Append(">\n");
                text.Append("endbfrange\n");
            }

            text.Append("endcmap\n");
            text.Append("CMapName currentdict /CMap defineresource pop\n");
            text.Append("end\n");
            text.Append("end\n");

            return Encoding.ASCII.GetBytes(text.ToString());
        }

        // A range maps consecutive codes to consecutive single BMP characters. Its codes and targets differ only in the
        // last byte (Technical Note #5411: the last byte of the destination is incremented and must not overflow).
        private static bool ContinuesRange((ushort Code, char[] Target) previous, (ushort Code, char[] Target) next)
        {
            return previous.Target.Length == 1 && next.Target.Length == 1
                && !char.IsSurrogate(previous.Target[0]) && !char.IsSurrogate(next.Target[0])
                && next.Code == previous.Code + 1 && (next.Code >> 8) == (previous.Code >> 8)
                && next.Target[0] == previous.Target[0] + 1 && (next.Target[0] >> 8) == (previous.Target[0] >> 8);
        }

        // UTF-16 code units of the text; an unpaired surrogate becomes U+FFFD, the length is capped without splitting a pair
        private static char[] ToUtf16(string text)
        {
            var result = new List<char>(Math.Min(text.Length, MaxTargetLength));

            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];

                if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                {
                    if (result.Count + 2 > MaxTargetLength)
                        break;
                    result.Add(c);
                    result.Add(text[++i]);
                    continue;
                }

                if (result.Count + 1 > MaxTargetLength)
                    break;
                result.Add(char.IsSurrogate(c) ? '�' : c);
            }

            return result.ToArray();
        }

        private static string Hex(ushort value) => value.ToString("X4");

        private static string Hex(char value) => ((ushort)value).ToString("X4");

        private static string Hex(char[] values) => string.Concat(values.Select(Hex));
    }
}
