using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using LitoPDF.Drawing;
using LitoPDF.Pdf.Fonts;
using LitoPDF.Pdf.Objects;
using SkiaSharp;

namespace LitoPDF.Pdf.Forms
{
    /// <summary>
    /// The font of the text in form fields (WI-07357): Lato Regular, the library's default font, loaded from its own embedded
    /// resource so it does not depend on the fonts a document registers. The writer embeds a subset of it into every
    /// document with a text field: the <see cref="Charset"/> plus the glyphs of the default values.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Why a subset and why this one: a value a reader types later needs letters no layout has used yet, so the subset of the
    /// drawn glyphs is not enough; the full font (657 kB, about 3 000 glyphs incl. Greek, Cyrillic and Vietnamese) would make
    /// a one-page protocol ten times larger. The charset (Basic Latin, Latin-1 Supplement, Latin Extended-A and common
    /// punctuation, 328 glyphs) covers Czech, Slovak, Polish, German, Hungarian and the other Central and Western
    /// European languages of the documents LitoPDF writes, at about 28 kB in the file (62 kB before compression).
    /// </para>
    /// <para>
    /// The font is a CIDFont with Identity-H like every font of the writer, with a ToUnicode entry for each glyph of the
    /// charset, so a viewer can map typed characters to glyphs. Viewers draw typed values themselves: one that cannot use the
    /// embedded font substitutes its own. Appearances LitoPDF writes use only embedded glyphs, as PDF/A requires
    /// (ISO 19005-2 clause 6.2.11.4.1).
    /// </para>
    /// </remarks>
    internal static class FormFont
    {
        /// <summary>The resource name of the form font in the AcroForm's <c>/DR</c> and in the appearance streams.</summary>
        public const string ResourceName = "Lato";

        private const string ResourcePath = "LitoPDF.Resources.DefaultFont.Lato-Regular.ttf";

        private static readonly Lazy<SKTypeface> LazyTypeface = new(Load);
        private static readonly Lazy<IReadOnlyList<(ushort Glyph, string Text)>> LazyCharsetGlyphs = new(MapCharset);

        private static readonly Lazy<EmbeddedFont> LazyCharsetSubset = new(() =>
            FontEmbedder.Embed(Typeface, CharsetGlyphs.ToDictionary(x => x.Glyph, x => x.Text)));

        public static SKTypeface Typeface => LazyTypeface.Value;

        /// <summary>
        /// The subset of exactly the <see cref="Charset"/>, the form font of every document whose default values need no
        /// further glyph; made once per process (the subset is deterministic, and the data is only read when written).
        /// </summary>
        public static EmbeddedFont CharsetSubset => LazyCharsetSubset.Value;

        private static readonly ConcurrentDictionary<PdfCompression, byte[]> FlatePrograms = new();

        /// <summary>
        /// The program of <see cref="CharsetSubset"/> Flate-compressed at <paramref name="compression"/> exactly as the writer
        /// compresses it (zlib format, the same level), made once per process: compressing 62 kB for every document took
        /// a few milliseconds of each protocol.
        /// </summary>
        public static byte[] CharsetFlateProgram(PdfCompression compression) => FlatePrograms.GetOrAdd(compression, level =>
        {
            using var output = new MemoryStream();
            using (var zlib = new ZLibStream(output, PdfFileWriter.ToCompressionLevel(level), leaveOpen: true))
                zlib.Write(CharsetSubset.Program);

            return output.ToArray();
        });

        /// <summary>The glyphs of <see cref="Charset"/> with their characters, in code point order (a glyph shared by two characters once).</summary>
        public static IReadOnlyList<(ushort Glyph, string Text)> CharsetGlyphs => LazyCharsetGlyphs.Value;

        /// <summary>
        /// The code points every form font subset holds: Basic Latin (U+0020–U+007E), Latin-1 Supplement (U+00A0–U+00FF
        /// without the soft hyphen), Latin Extended-A (U+0100–U+017F), and dashes, quotes, the bullet, the ellipsis and the
        /// euro sign.
        /// </summary>
        public static IEnumerable<int> Charset
        {
            get
            {
                for (var c = 0x20; c <= 0x7E; c++)
                    yield return c;

                for (var c = 0xA0; c <= 0x17F; c++)
                {
                    if (c != 0xAD)
                        yield return c;
                }

                foreach (var c in new[] { 0x2013, 0x2014, 0x2018, 0x2019, 0x201A, 0x201C, 0x201D, 0x201E, 0x2022, 0x2026, 0x20AC })
                    yield return c;
            }
        }

        private static SKTypeface Load()
        {
            using var stream = typeof(FormFont).Assembly.GetManifestResourceStream(ResourcePath)
                ?? throw new InvalidOperationException($"Cannot load the form font from the embedded resource {ResourcePath}.");
            using var data = SKData.Create(stream);

            return SKTypeface.FromData(data)
                ?? throw new InvalidOperationException($"The embedded resource {ResourcePath} is not a font.");
        }

        private static IReadOnlyList<(ushort Glyph, string Text)> MapCharset()
        {
            var result = new List<(ushort, string)>();
            var seen = new HashSet<ushort>();
            using var font = new SKFont(Typeface);

            foreach (var codepoint in Charset)
            {
                var glyph = font.GetGlyph(codepoint);

                if (glyph != 0 && seen.Add(glyph))
                    result.Add((glyph, char.ConvertFromUtf32(codepoint)));
            }

            return result;
        }

        /// <summary>The glyphs of <paramref name="text"/> (one per code point, no shaping: form values are plain text).</summary>
        /// <exception cref="InvalidOperationException">The form font has no glyph for a character.</exception>
        public static List<(ushort Glyph, string Text)> Glyphs(string text)
        {
            var result = new List<(ushort, string)>(text.Length);
            using var font = new SKFont(Typeface);

            for (var i = 0; i < text.Length; i += char.IsSurrogatePair(text, i) ? 2 : 1)
            {
                var codepoint = char.ConvertToUtf32(text, i);
                var glyph = font.GetGlyph(codepoint);

                if (glyph == 0)
                {
                    throw new InvalidOperationException(
                        $"The form font (Lato) has no glyph for the character U+{codepoint:X4} of the form field value '{text}'.");
                }

                result.Add((glyph, char.ConvertFromUtf32(codepoint)));
            }

            return result;
        }
    }
}
