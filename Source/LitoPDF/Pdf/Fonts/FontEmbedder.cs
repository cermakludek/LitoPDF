using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using SkiaSharp;

namespace LitoPDF.Pdf.Fonts
{
    /// <summary>
    /// Turns a typeface and the glyphs a document draws with it into an <see cref="EmbeddedFont"/> (WI-07352):
    /// a subset keeping the original glyph IDs, widths, the ToUnicode CMap and the font descriptor values.
    /// </summary>
    /// <remarks>
    /// TrueType fonts (glyf) are embedded as the subset sfnt file (FontFile2, CIDFontType2). CFF-flavoured OpenType
    /// fonts are embedded as the bare subset CFF program (FontFile3 /CIDFontType0C, CIDFontType0): the most widely
    /// supported CFF form (PDF 1.3+, PDF/A-1 and later). A CFF without CID keying is addressed with CID = glyph ID
    /// (ISO 32000-1, 9.7.4.2); a CID-keyed one is accepted when its charset maps every used glyph to the same CID.
    /// CFF2 (variable CFF) is not supported.
    /// Output depends only on the input and the native HarfBuzz version, so it is the same on every platform.
    /// </remarks>
    internal static class FontEmbedder
    {
        // ISO 32000-1, table 123 (font flags)
        private const int FixedPitchFlag = 1 << 0;
        private const int SerifFlag = 1 << 1;
        private const int SymbolicFlag = 1 << 2;
        private const int ScriptFlag = 1 << 3;
        private const int ItalicFlag = 1 << 6;

        /// <summary>
        /// Tables a PDF viewer does not use from an embedded font: layout (shaping is done already), vertical metrics
        /// (the writer is horizontal only), colour and bitmap glyphs, kerning, device metrics and the digital signature
        /// (invalid after subsetting). Kept: head, hhea, hmtx, maxp, loca, glyf, cvt, fpgm, prep, gasp, OS/2, name, post,
        /// cmap (as far as hb-subset keeps it) and CFF; HarfBuzz drops further tables by default.
        /// </summary>
        internal static readonly uint[] DroppedTables = new[]
        {
            "GSUB", "GPOS", "GDEF", "BASE", "JSTF", "MATH", "kern", "kerx", "morx", "mort", "feat", "trak",
            "vhea", "vmtx", "VORG", "COLR", "CPAL", "SVG ", "sbix", "CBDT", "CBLC", "EBDT", "EBLC", "EBSC",
            "DSIG", "hdmx", "VDMX", "LTSH", "PCLT", "meta", "STAT",
        }.Select(Tag).ToArray();

        /// <param name="typeface">The typeface the glyph runs use (<c>GlyphRun.Font.Typeface</c>).</param>
        /// <param name="glyphText">
        /// Every glyph ID the document draws with this typeface, with the characters of its first use
        /// (empty string for a glyph that stands for no character of its own, e.g. a second glyph of a cluster).
        /// </param>
        /// <returns>A subset keeping the original glyph IDs, with widths, ToUnicode and descriptor values.</returns>
        /// <exception cref="NotSupportedException">The typeface has no outlines a PDF can embed (CFF2, bitmap only), or is damaged.</exception>
        public static EmbeddedFont Embed(SKTypeface typeface, IReadOnlyDictionary<ushort, string> glyphText)
        {
            ArgumentNullException.ThrowIfNull(typeface);
            ArgumentNullException.ThrowIfNull(glyphText);

            var glyphCount = typeface.GlyphCount;
            var glyphs = glyphText.Keys.OrderBy(x => x).ToArray();
            if (glyphs.Length > 0 && glyphs[^1] >= glyphCount)
                throw new ArgumentException($"The glyph {glyphs[^1]} is outside the typeface '{typeface.FamilyName}' ({glyphCount} glyphs).", nameof(glyphText));

            var kind = DetectProgramKind(typeface);
            var tables = OpenTypeTables.Read(typeface);

            var subset = HarfBuzzSubsetter.Subset(typeface, glyphs, DroppedTables);
            var program = kind == EmbeddedFontProgramKind.TrueType ? subset : ExtractCff(subset, glyphs, typeface);

            var widths = new SortedDictionary<ushort, int>();
            foreach (var glyph in glyphs)
                widths[glyph] = Scale(tables.AdvanceWidth(glyph), tables.UnitsPerEm);

            var postScriptName = SanitizePostScriptName(tables.PostScriptName, typeface);

            return new EmbeddedFont
            {
                BaseFont = SubsetTag(program, postScriptName) + "+" + postScriptName,
                ProgramKind = kind,
                Program = program,
                Widths = widths,
                DefaultWidth = DefaultWidth(widths.Values, Scale(tables.AdvanceWidth(0), tables.UnitsPerEm)),
                ToUnicode = ToUnicodeCMap.Build(glyphText),
                Descriptor = CreateDescriptor(tables, typeface),
            };
        }

        private static EmbeddedFontProgramKind DetectProgramKind(SKTypeface typeface)
        {
            var tags = typeface.GetTableTags();

            if (tags.Contains(OpenTypeTables.GlyfTag))
                return EmbeddedFontProgramKind.TrueType;
            if (tags.Contains(OpenTypeTables.CffTag))
                return EmbeddedFontProgramKind.CffCid;
            if (tags.Contains(OpenTypeTables.Cff2Tag))
                throw new NotSupportedException($"The typeface '{typeface.FamilyName}' has CFF2 (variable CFF) outlines, which LitoPDF cannot embed into a PDF yet. Use a TrueType or CFF version of the font.");

            throw new NotSupportedException($"The typeface '{typeface.FamilyName}' has neither TrueType (glyf) nor CFF outlines, so it cannot be embedded into a PDF.");
        }

        private static byte[] ExtractCff(byte[] subset, IReadOnlyList<ushort> glyphs, SKTypeface typeface)
        {
            var cff = CffProgram.ExtractTable(subset, OpenTypeTables.CffTag);

            var mismatch = CffProgram.FindGlyphWithDifferentCid(cff, glyphs);
            if (mismatch is not null)
                throw new NotSupportedException($"The typeface '{typeface.FamilyName}' is a CID-keyed CFF font whose glyph {mismatch} has a different CID; LitoPDF cannot embed such a font yet.");

            return cff;
        }

        private static FontDescriptorValues CreateDescriptor(OpenTypeTables tables, SKTypeface typeface)
        {
            var unitsPerEm = tables.UnitsPerEm;

            // Ascent and descent as the font asks for them: typographic metrics when OS/2 says USE_TYPO_METRICS (bit 7),
            // otherwise hhea, which is also what Skia lays the lines out with
            var useTypo = tables.HasOs2 && ((tables.FsSelection & (1 << 7)) != 0 || (tables.HheaAscender == 0 && tables.HheaDescender == 0));
            var ascent = useTypo ? tables.TypoAscender : tables.HheaAscender;
            var descent = useTypo ? tables.TypoDescender : tables.HheaDescender;

            var capHeight = Scale(tables.CapHeight, unitsPerEm);
            var xHeight = Scale(tables.XHeight, unitsPerEm);

            if (capHeight <= 0 || xHeight <= 0)
            {
                // OS/2 before version 2 has no cap height or x-height: take Skia's (measured from the glyphs)
                using var font = new SKFont(typeface, 1000);
                var metrics = font.Metrics;
                if (capHeight <= 0)
                    capHeight = (int)Math.Round(Math.Abs(metrics.CapHeight), MidpointRounding.AwayFromZero);
                if (xHeight <= 0)
                    xHeight = (int)Math.Round(Math.Abs(metrics.XHeight), MidpointRounding.AwayFromZero);
            }

            var scaledAscent = Scale(ascent, unitsPerEm);

            return new FontDescriptorValues
            {
                Flags = Flags(tables),
                FontBBox = (
                    (int)Math.Floor(tables.XMin * 1000.0 / unitsPerEm),
                    (int)Math.Floor(tables.YMin * 1000.0 / unitsPerEm),
                    (int)Math.Ceiling(tables.XMax * 1000.0 / unitsPerEm),
                    (int)Math.Ceiling(tables.YMax * 1000.0 / unitsPerEm)),
                ItalicAngle = (float)Math.Round(tables.ItalicAngle, 2, MidpointRounding.AwayFromZero),
                Ascent = scaledAscent,
                Descent = -Math.Abs(Scale(descent, unitsPerEm)),
                CapHeight = capHeight > 0 ? capHeight : scaledAscent,
                XHeight = Math.Max(0, xHeight),
                StemV = StemV(tables.WeightClass),
            };
        }

        /// <summary>
        /// Font flags (ISO 32000-1, 9.8.2). Symbolic is always set: the glyphs of a CIDFont are addressed by CID,
        /// not through the standard Latin character set, which is what Nonsymbolic promises. FixedPitch from post,
        /// Serif and Script from the OS/2 PANOSE classification, Italic from post, head or OS/2.
        /// AllCap, SmallCap and ForceBold are not set: TrueType and CFF fonts carry no such information for a viewer.
        /// </summary>
        private static int Flags(OpenTypeTables tables)
        {
            var flags = SymbolicFlag;

            if (tables.IsFixedPitch)
                flags |= FixedPitchFlag;

            // PANOSE family 2 (Latin Text): serif styles 2..10 are serifed (cove .. rounded), 11..13 sans serif
            if (tables.PanoseFamilyType == 2 && tables.PanoseSerifStyle is >= 2 and <= 10)
                flags |= SerifFlag;

            // PANOSE family 3: Latin Hand Written
            if (tables.PanoseFamilyType == 3)
                flags |= ScriptFlag;

            var italic = tables.ItalicAngle != 0 || (tables.MacStyle & 0x02) != 0 || (tables.FsSelection & 0x01) != 0;
            if (italic)
                flags |= ItalicFlag;

            return flags;
        }

        /// <summary>
        /// Estimated dominant vertical stem width in 1/1000 em. TrueType and CFF2 fonts carry no stem value, so it is
        /// derived from the OS/2 weight class: <c>StemV = 10 + 0.18 × weight</c>. The line is fitted to the StdVW of the
        /// standard 14 fonts in Adobe's published AFM metrics (Helvetica 88 / Bold 140, Times 85 / Bold 139 at weights
        /// 400 / 700): weight 400 gives 82, 700 gives 136, 100 gives 28 and 900 gives 172. Viewers use it only to pick
        /// a substitute font when the embedded one cannot be used.
        /// </summary>
        internal static int StemV(int weightClass)
        {
            var weight = Math.Clamp(weightClass == 0 ? 400 : weightClass, 1, 1000);
            return (int)Math.Round(10 + 0.18 * weight, MidpointRounding.AwayFromZero);
        }

        /// <summary>The most common width of the used glyphs (on a tie the smaller one), so /W lists fewer glyphs.</summary>
        private static int DefaultWidth(IEnumerable<int> widths, int fallback)
        {
            var best = widths
                .GroupBy(x => x)
                .OrderByDescending(x => x.Count())
                .ThenBy(x => x.Key)
                .FirstOrDefault();

            return best?.Key ?? fallback;
        }

        /// <summary>
        /// Six uppercase letters identifying this subset (ISO 32000-1, 9.6.4), derived from the subset program and the
        /// PostScript name, so the same glyphs of the same font always get the same tag and different subsets differ.
        /// </summary>
        internal static string SubsetTag(byte[] program, string postScriptName)
        {
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            sha.AppendData(Encoding.UTF8.GetBytes(postScriptName));
            sha.AppendData(program);
            var hash = sha.GetHashAndReset();

            var tag = new char[6];
            for (var i = 0; i < tag.Length; i++)
                tag[i] = (char)('A' + hash[i] % 26);

            return new string(tag);
        }

        /// <summary>
        /// A PostScript name usable as a PDF name and BaseFont: printable ASCII without spaces and PDF/PostScript
        /// delimiters, at most 63 characters (OpenType name ID 6 rules). Falls back to the family name.
        /// </summary>
        internal static string SanitizePostScriptName(string? name, SKTypeface typeface)
        {
            var result = Clean(name);
            if (result.Length > 0)
                return result;

            result = Clean(typeface.FamilyName);
            return result.Length > 0 ? result : "Font";

            static string Clean(string? value)
            {
                if (string.IsNullOrEmpty(value))
                    return string.Empty;

                var builder = new StringBuilder(value.Length);
                foreach (var c in value)
                {
                    if (c is > ' ' and <= '~' && "[](){}<>/%#".IndexOf(c) < 0)
                        builder.Append(c);
                    if (builder.Length == 63)
                        break;
                }

                return builder.ToString();
            }
        }

        private static int Scale(int value, int unitsPerEm) => (int)Math.Round(value * 1000.0 / unitsPerEm, MidpointRounding.AwayFromZero);

        private static uint Tag(string tag) => (uint)(tag[0] << 24 | tag[1] << 16 | tag[2] << 8 | tag[3]);
    }
}
