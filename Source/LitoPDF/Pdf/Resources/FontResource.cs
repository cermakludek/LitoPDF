using System;
using System.Collections.Generic;
using System.Linq;
using LitoPDF.Drawing;
using LitoPDF.Pdf.Fonts;
using LitoPDF.Pdf.Objects;
using SkiaSharp;

namespace LitoPDF.Pdf.Resources
{
    /// <summary>
    /// One typeface of the document as a font resource: its reserved Type0 font object, the resource name used in the
    /// content streams, and the glyphs drawn with it (with the characters of their first use, for the ToUnicode map).
    /// The font itself is written after the last page, when every glyph is known (<see cref="Write"/>).
    /// </summary>
    internal sealed class FontResource
    {
        private readonly bool[] _used = new bool[ushort.MaxValue + 1];
        private readonly Dictionary<ushort, string> _glyphText = new();

        public FontResource(SKTypeface typeface, PdfReference reference, string name)
        {
            Typeface = typeface;
            Reference = reference;
            Name = name;
            NameBytes = System.Text.Encoding.ASCII.GetBytes(name);
            Advances = GlyphAdvances.Read(typeface);
        }

        public SKTypeface Typeface { get; }
        public PdfReference Reference { get; }
        public string Name { get; }
        public byte[] NameBytes { get; }
        public GlyphAdvances Advances { get; }

        /// <summary>The page that last listed this font in its resources (see <c>PdfDocumentCanvas</c>).</summary>
        public int LastPage { get; set; } = -1;

        /// <summary>
        /// Records a drawn glyph; the first non-empty characters a glyph stands for are kept (they become its ToUnicode
        /// entry). False when the glyph already stands for other non-empty characters: the ToUnicode map cannot give this
        /// use its text (one glyph for two characters, e.g. a small capital drawn for "a" and for "A"); only asked with
        /// <paramref name="check"/>, else true.
        /// </summary>
        public bool Use(ushort glyph, ReadOnlySpan<char> characters, bool check = false)
        {
            if (_used[glyph])
            {
                if (characters.Length == 0)
                    return true;

                var known = _glyphText[glyph];

                // a glyph first seen as a further glyph of a cluster (no characters of its own) takes characters from a later use
                if (known.Length == 0)
                {
                    _glyphText[glyph] = characters.ToString();
                    return true;
                }

                return !check || characters.SequenceEqual(known);
            }

            _used[glyph] = true;
            _glyphText[glyph] = characters.Length == 0 ? string.Empty : characters.ToString();
            return true;
        }

        public IReadOnlyDictionary<ushort, string> GlyphText => _glyphText;

        /// <summary>
        /// Writes the font (ISO 32000-1 section 9.7): the Type0 font into the reserved object, its CIDFont, the font
        /// descriptor, the font program and the ToUnicode CMap.
        /// </summary>
        /// <param name="writer">The writer.</param>
        /// <param name="font">The embedded font data.</param>
        /// <param name="flateProgram">
        /// The font program already Flate-compressed at the writer's <see cref="PdfFileWriter.Compression"/> (a font written
        /// into many documents, the form font), used instead of compressing it again; ignored without compression.
        /// </param>
        public void Write(PdfFileWriter writer, EmbeddedFont font, byte[]? flateProgram = null)
        {
            var programDictionary = new PdfDictionary();
            string fontFileKey;
            string cidFontSubtype;

            switch (font.ProgramKind)
            {
                case EmbeddedFontProgramKind.TrueType:
                    fontFileKey = "FontFile2";
                    cidFontSubtype = "CIDFontType2";
                    programDictionary.Set("Length1", new PdfInteger(font.Program.Length));
                    break;
                case EmbeddedFontProgramKind.CffCid:
                    fontFileKey = "FontFile3";
                    cidFontSubtype = "CIDFontType0";
                    programDictionary.SetName("Subtype", "CIDFontType0C");
                    break;
                case EmbeddedFontProgramKind.OpenTypeCff:
                    fontFileKey = "FontFile3";
                    cidFontSubtype = "CIDFontType0";
                    programDictionary.SetName("Subtype", "OpenType");
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(font), font.ProgramKind, "Unknown font program kind.");
            }

            var program = flateProgram != null && writer.Compression != PdfCompression.None
                ? writer.WriteStream(programDictionary.SetName("Filter", "FlateDecode"), flateProgram)
                : writer.WriteCompressedStream(programDictionary, font.Program);
            var toUnicode = writer.WriteCompressedStream(new PdfDictionary(), font.ToUnicode);

            var values = font.Descriptor;
            var descriptor = new PdfDictionary()
                .SetName("Type", "FontDescriptor")
                .SetName("FontName", font.BaseFont)
                .Set("Flags", new PdfInteger(values.Flags))
                .Set("FontBBox", new PdfArray(
                    new PdfInteger(values.FontBBox.Left), new PdfInteger(values.FontBBox.Bottom),
                    new PdfInteger(values.FontBBox.Right), new PdfInteger(values.FontBBox.Top)))
                .Set("ItalicAngle", new PdfReal(values.ItalicAngle, 2))
                .Set("Ascent", new PdfInteger(values.Ascent))
                .Set("Descent", new PdfInteger(values.Descent))
                .Set("CapHeight", new PdfInteger(values.CapHeight))
                .Set("XHeight", values.XHeight != 0 ? new PdfInteger(values.XHeight) : null)
                .Set("StemV", new PdfInteger(values.StemV))
                .Set(fontFileKey, program);
            var descriptorReference = writer.WriteObject(descriptor);

            var cidFont = new PdfDictionary()
                .SetName("Type", "Font")
                .SetName("Subtype", cidFontSubtype)
                .SetName("BaseFont", font.BaseFont)
                .Set("CIDSystemInfo", new PdfDictionary()
                    .Set("Registry", PdfString.FromText("Adobe"))
                    .Set("Ordering", PdfString.FromText("Identity"))
                    .Set("Supplement", new PdfInteger(0)))
                .Set("FontDescriptor", descriptorReference)
                .Set("DW", new PdfInteger(font.DefaultWidth))
                .Set("W", BuildWidths());

            if (font.ProgramKind == EmbeddedFontProgramKind.TrueType)
                cidFont.SetName("CIDToGIDMap", "Identity");

            var cidFontReference = writer.WriteObject(cidFont);

            var type0 = new PdfDictionary()
                .SetName("Type", "Font")
                .SetName("Subtype", "Type0")
                .SetName("BaseFont", font.BaseFont)
                .SetName("Encoding", "Identity-H")
                .Set("DescendantFonts", new PdfArray(cidFontReference))
                .Set("ToUnicode", toUnicode);

            writer.WriteObject(Reference, type0);
        }

        /// <summary>
        /// The W array (9.7.4.3) of the drawn glyphs: runs of consecutive CIDs as <c>c [w1 w2 …]</c>. The widths are the
        /// advances the content streams were positioned with (<see cref="Advances"/>), not <see cref="EmbeddedFont.Widths"/>:
        /// the pages are written before the font, so the writer must know the widths while it writes them.
        /// </summary>
        private PdfArray BuildWidths()
        {
            var array = new PdfArray();
            PdfArray? run = null;
            var previous = -2;

            for (var glyph = 0; glyph <= ushort.MaxValue; glyph++)
            {
                if (!_used[glyph])
                    continue;

                if (glyph != previous + 1 || run == null)
                {
                    run = new PdfArray();
                    array.Add(new PdfInteger(glyph)).Add(run);
                }

                run.Add(new PdfReal(Advances[(ushort)glyph], GlyphAdvances.Decimals));
                previous = glyph;
            }

            return array;
        }

        public int GlyphCount => _glyphText.Count;

        internal IEnumerable<ushort> UsedGlyphs => _glyphText.Keys.OrderBy(x => x);
    }
}
