using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace LitoPDF.Pdf.Fonts
{
    /// <summary>
    /// The little of the sfnt container and of a CFF font program (Adobe Technical Note #5176) the embedder needs:
    /// cutting the 'CFF ' table out of an OpenType file, and checking that a CID-keyed CFF maps every used glyph ID
    /// to the same CID, so the PDF can address glyphs by glyph ID (ISO 32000-1, 9.7.4.2).
    /// </summary>
    internal static class CffProgram
    {
        /// <summary>Returns the bytes of the table <paramref name="tag"/> of an sfnt file (not a collection).</summary>
        public static byte[] ExtractTable(byte[] sfnt, uint tag)
        {
            if (sfnt.Length < 12)
                throw new InvalidOperationException("The subset font file is too short.");

            var numTables = BinaryPrimitives.ReadUInt16BigEndian(sfnt.AsSpan(4));
            for (var i = 0; i < numTables; i++)
            {
                var record = 12 + i * 16;
                if (record + 16 > sfnt.Length)
                    break;

                if (BinaryPrimitives.ReadUInt32BigEndian(sfnt.AsSpan(record)) != tag)
                    continue;

                var offset = (int)BinaryPrimitives.ReadUInt32BigEndian(sfnt.AsSpan(record + 8));
                var length = (int)BinaryPrimitives.ReadUInt32BigEndian(sfnt.AsSpan(record + 12));
                if (offset < 0 || length < 0 || offset + length > sfnt.Length)
                    throw new InvalidOperationException("The subset font file has a table outside the file.");

                return sfnt.AsSpan(offset, length).ToArray();
            }

            throw new InvalidOperationException($"The subset font file has no table 0x{tag:X8}.");
        }

        /// <summary>
        /// For a CID-keyed CFF (Top DICT with ROS), returns the first used glyph whose CID differs from its glyph ID,
        /// or null when the program is not CID-keyed or all used glyphs have CID = glyph ID.
        /// </summary>
        public static ushort? FindGlyphWithDifferentCid(byte[] cff, IEnumerable<ushort> glyphs)
        {
            var topDict = ReadTopDict(cff, out var isCidKeyed);
            if (!isCidKeyed)
                return null;

            if (!topDict.TryGetValue(15, out var charsetOffset) || !topDict.TryGetValue(17, out var charStringsOffset))
                throw new NotSupportedException("The CID-keyed CFF font program has no charset or CharStrings.");

            var glyphCount = BinaryPrimitives.ReadUInt16BigEndian(cff.AsSpan(charStringsOffset));
            var cids = ReadCharset(cff, charsetOffset, glyphCount);

            foreach (var glyph in glyphs)
            {
                if (glyph < cids.Length && cids[glyph] != glyph)
                    return glyph;
            }

            return null;
        }

        // operator (12 x as 1200 + x) -> first operand as an integer; only the operators with integer operands are needed
        private static Dictionary<int, int> ReadTopDict(byte[] cff, out bool isCidKeyed)
        {
            var headerSize = cff[2];
            var position = SkipIndex(cff, headerSize); // Name INDEX
            var (start, end) = FirstIndexEntry(cff, position); // Top DICT INDEX

            var result = new Dictionary<int, int>();
            var operands = new List<int>();
            isCidKeyed = false;

            var p = start;
            while (p < end)
            {
                int b0 = cff[p];

                if (b0 <= 21)
                {
                    var op = b0;
                    p++;
                    if (b0 == 12)
                        op = 1200 + cff[p++];

                    if (op == 1230)
                        isCidKeyed = true;
                    if (operands.Count > 0)
                        result[op] = operands[0];
                    operands.Clear();
                }
                else if (b0 == 28)
                {
                    operands.Add(BinaryPrimitives.ReadInt16BigEndian(cff.AsSpan(p + 1)));
                    p += 3;
                }
                else if (b0 == 29)
                {
                    operands.Add(BinaryPrimitives.ReadInt32BigEndian(cff.AsSpan(p + 1)));
                    p += 5;
                }
                else if (b0 == 30)
                {
                    // real number: nibbles up to the end nibble 0xf; its value is not needed
                    p++;
                    while (p < end && (cff[p] & 0x0F) != 0x0F && (cff[p] & 0xF0) != 0xF0)
                        p++;
                    p++;
                    operands.Add(0);
                }
                else if (b0 >= 32 && b0 <= 246)
                {
                    operands.Add(b0 - 139);
                    p++;
                }
                else if (b0 >= 247 && b0 <= 250)
                {
                    operands.Add((b0 - 247) * 256 + cff[p + 1] + 108);
                    p += 2;
                }
                else if (b0 >= 251 && b0 <= 254)
                {
                    operands.Add(-(b0 - 251) * 256 - cff[p + 1] - 108);
                    p += 2;
                }
                else
                {
                    throw new NotSupportedException("The CFF font program has an invalid Top DICT.");
                }
            }

            return result;
        }

        private static ushort[] ReadCharset(byte[] cff, int offset, int glyphCount)
        {
            var cids = new ushort[glyphCount];
            var format = cff[offset];
            var p = offset + 1;
            var glyph = 1;

            if (format == 0)
            {
                for (; glyph < glyphCount; glyph++, p += 2)
                    cids[glyph] = BinaryPrimitives.ReadUInt16BigEndian(cff.AsSpan(p));
            }
            else if (format is 1 or 2)
            {
                while (glyph < glyphCount)
                {
                    var first = BinaryPrimitives.ReadUInt16BigEndian(cff.AsSpan(p));
                    int left = format == 1 ? cff[p + 2] : BinaryPrimitives.ReadUInt16BigEndian(cff.AsSpan(p + 2));
                    p += format == 1 ? 3 : 4;

                    for (var i = 0; i <= left && glyph < glyphCount; i++, glyph++)
                        cids[glyph] = (ushort)(first + i);
                }
            }
            else
            {
                throw new NotSupportedException($"The CFF font program has an unknown charset format {format}.");
            }

            return cids;
        }

        private static int SkipIndex(byte[] cff, int position)
        {
            var count = BinaryPrimitives.ReadUInt16BigEndian(cff.AsSpan(position));
            if (count == 0)
                return position + 2;

            var offSize = cff[position + 2];
            var lastOffset = ReadOffset(cff, position + 3 + count * offSize, offSize);
            return position + 3 + (count + 1) * offSize + lastOffset - 1;
        }

        private static (int Start, int End) FirstIndexEntry(byte[] cff, int position)
        {
            var count = BinaryPrimitives.ReadUInt16BigEndian(cff.AsSpan(position));
            if (count == 0)
                throw new NotSupportedException("The CFF font program has no Top DICT.");

            var offSize = cff[position + 2];
            var dataStart = position + 3 + (count + 1) * offSize - 1;
            return (dataStart + ReadOffset(cff, position + 3, offSize), dataStart + ReadOffset(cff, position + 3 + offSize, offSize));
        }

        private static int ReadOffset(byte[] data, int position, int size)
        {
            var value = 0;
            for (var i = 0; i < size; i++)
                value = (value << 8) | data[position + i];
            return value;
        }
    }
}
