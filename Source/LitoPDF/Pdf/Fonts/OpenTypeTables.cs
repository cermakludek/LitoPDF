using System;
using System.Buffers.Binary;
using System.Text;
using SkiaSharp;

namespace LitoPDF.Pdf.Fonts
{
    /// <summary>
    /// The values of the OpenType tables head, hhea, hmtx, OS/2, post and name that a PDF font descriptor and the
    /// glyph widths need (OpenType specification, Microsoft). Read through <c>SKTypeface.TryGetTableData</c>,
    /// which also resolves a font inside a TrueType collection. Missing optional tables give neutral values.
    /// </summary>
    internal sealed class OpenTypeTables
    {
        public const uint GlyfTag = 0x676C7966; // 'glyf'
        public const uint CffTag = 0x43464620; // 'CFF '
        public const uint Cff2Tag = 0x43464632; // 'CFF2'

        public int UnitsPerEm { get; private init; }
        public short XMin { get; private init; }
        public short YMin { get; private init; }
        public short XMax { get; private init; }
        public short YMax { get; private init; }
        public ushort MacStyle { get; private init; }

        public short HheaAscender { get; private init; }
        public short HheaDescender { get; private init; }

        public bool HasOs2 { get; private init; }
        public ushort Os2Version { get; private init; }
        public ushort WeightClass { get; private init; } = 400;
        public byte PanoseFamilyType { get; private init; }
        public byte PanoseSerifStyle { get; private init; }
        public ushort FsSelection { get; private init; }
        public short TypoAscender { get; private init; }
        public short TypoDescender { get; private init; }
        public short XHeight { get; private init; }
        public short CapHeight { get; private init; }

        public double ItalicAngle { get; private init; }
        public bool IsFixedPitch { get; private init; }

        public string? PostScriptName { get; private init; }

        private readonly byte[] _hmtx;
        private readonly int _numberOfHMetrics;

        private OpenTypeTables(byte[] hmtx, int numberOfHMetrics)
        {
            _hmtx = hmtx;
            _numberOfHMetrics = numberOfHMetrics;
        }

        /// <summary>Advance width of a glyph in font units (hmtx; glyphs past numberOfHMetrics repeat the last advance).</summary>
        public int AdvanceWidth(ushort glyph)
        {
            if (_numberOfHMetrics == 0)
                return 0;

            var index = Math.Min(glyph, _numberOfHMetrics - 1);
            var offset = index * 4;
            return offset + 2 <= _hmtx.Length ? BinaryPrimitives.ReadUInt16BigEndian(_hmtx.AsSpan(offset)) : 0;
        }

        public static OpenTypeTables Read(SKTypeface typeface)
        {
            var head = Required(typeface, 0x68656164, "head"); // 'head'
            var hhea = Required(typeface, 0x68686561, "hhea"); // 'hhea'
            typeface.TryGetTableData(0x686D7478, out var hmtx); // 'hmtx'
            typeface.TryGetTableData(0x4F532F32, out var os2); // 'OS/2'
            typeface.TryGetTableData(0x706F7374, out var post); // 'post'
            typeface.TryGetTableData(0x6E616D65, out var name); // 'name'

            if (head.Length < 54 || hhea.Length < 36)
                throw new NotSupportedException($"The typeface '{typeface.FamilyName}' has a damaged head or hhea table.");

            var unitsPerEm = BinaryPrimitives.ReadUInt16BigEndian(head.AsSpan(18));
            if (unitsPerEm == 0)
                throw new NotSupportedException($"The typeface '{typeface.FamilyName}' has no units per em.");

            var hasOs2 = os2 is { Length: >= 78 };
            var hasOs2V2 = hasOs2 && os2!.Length >= 90 && BinaryPrimitives.ReadUInt16BigEndian(os2) >= 2;
            var hasPost = post is { Length: >= 16 };

            return new OpenTypeTables(hmtx ?? [], BinaryPrimitives.ReadUInt16BigEndian(hhea.AsSpan(34)))
            {
                UnitsPerEm = unitsPerEm,
                XMin = BinaryPrimitives.ReadInt16BigEndian(head.AsSpan(36)),
                YMin = BinaryPrimitives.ReadInt16BigEndian(head.AsSpan(38)),
                XMax = BinaryPrimitives.ReadInt16BigEndian(head.AsSpan(40)),
                YMax = BinaryPrimitives.ReadInt16BigEndian(head.AsSpan(42)),
                MacStyle = BinaryPrimitives.ReadUInt16BigEndian(head.AsSpan(44)),

                HheaAscender = BinaryPrimitives.ReadInt16BigEndian(hhea.AsSpan(4)),
                HheaDescender = BinaryPrimitives.ReadInt16BigEndian(hhea.AsSpan(6)),

                HasOs2 = hasOs2,
                Os2Version = hasOs2 ? BinaryPrimitives.ReadUInt16BigEndian(os2) : (ushort)0,
                WeightClass = hasOs2 ? BinaryPrimitives.ReadUInt16BigEndian(os2.AsSpan(4)) : (ushort)400,
                PanoseFamilyType = hasOs2 ? os2![32] : (byte)0,
                PanoseSerifStyle = hasOs2 ? os2![33] : (byte)0,
                FsSelection = hasOs2 ? BinaryPrimitives.ReadUInt16BigEndian(os2.AsSpan(62)) : (ushort)0,
                TypoAscender = hasOs2 ? BinaryPrimitives.ReadInt16BigEndian(os2.AsSpan(68)) : (short)0,
                TypoDescender = hasOs2 ? BinaryPrimitives.ReadInt16BigEndian(os2.AsSpan(70)) : (short)0,
                XHeight = hasOs2V2 ? BinaryPrimitives.ReadInt16BigEndian(os2.AsSpan(86)) : (short)0,
                CapHeight = hasOs2V2 ? BinaryPrimitives.ReadInt16BigEndian(os2.AsSpan(88)) : (short)0,

                ItalicAngle = hasPost ? BinaryPrimitives.ReadInt32BigEndian(post.AsSpan(4)) / 65536.0 : 0,
                IsFixedPitch = hasPost && BinaryPrimitives.ReadUInt32BigEndian(post.AsSpan(12)) != 0,

                PostScriptName = name is null ? null : ReadPostScriptName(name),
            };
        }

        private static byte[] Required(SKTypeface typeface, uint tag, string name)
        {
            return typeface.TryGetTableData(tag, out var data) && data is not null
                ? data
                : throw new NotSupportedException($"The typeface '{typeface.FamilyName}' has no {name} table, so it cannot be embedded into a PDF.");
        }

        /// <summary>Name ID 6 (PostScript name): Windows Unicode (English first), then Macintosh Roman, then Unicode platform.</summary>
        private static string? ReadPostScriptName(byte[] name)
        {
            if (name.Length < 6)
                return null;

            var count = BinaryPrimitives.ReadUInt16BigEndian(name.AsSpan(2));
            var storage = BinaryPrimitives.ReadUInt16BigEndian(name.AsSpan(4));

            string? best = null;
            var bestRank = int.MaxValue;

            for (var i = 0; i < count; i++)
            {
                var record = 6 + i * 12;
                if (record + 12 > name.Length)
                    break;

                var platform = BinaryPrimitives.ReadUInt16BigEndian(name.AsSpan(record));
                var encoding = BinaryPrimitives.ReadUInt16BigEndian(name.AsSpan(record + 2));
                var language = BinaryPrimitives.ReadUInt16BigEndian(name.AsSpan(record + 4));
                var nameId = BinaryPrimitives.ReadUInt16BigEndian(name.AsSpan(record + 6));
                var length = BinaryPrimitives.ReadUInt16BigEndian(name.AsSpan(record + 8));
                var offset = BinaryPrimitives.ReadUInt16BigEndian(name.AsSpan(record + 10));

                if (nameId != 6 || storage + offset + length > name.Length)
                    continue;

                var rank = (platform, encoding) switch
                {
                    (3, 1) or (3, 0) => language == 0x0409 ? 0 : 1,
                    (1, 0) => 2,
                    (0, _) => 3,
                    _ => int.MaxValue
                };

                if (rank >= bestRank)
                    continue;

                var bytes = name.AsSpan(storage + offset, length);
                best = platform == 1 ? Encoding.Latin1.GetString(bytes) : Encoding.BigEndianUnicode.GetString(bytes);
                bestRank = rank;
            }

            return best;
        }
    }
}
