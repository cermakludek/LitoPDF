using System.Collections.Generic;

namespace LitoPDF.Pdf.Fonts
{
    /// <summary>
    /// Everything the PDF writer needs to write one font of a document (WI-07352, see docs/adr/0001-own-pdf-writer.md):
    /// a Type0 font with Identity-H encoding, one CIDFont descendant, its font descriptor, the embedded font program
    /// and the ToUnicode CMap. CID = glyph ID of the original font (glyph IDs are kept by subsetting), so the writer
    /// writes glyph IDs into content streams as two-byte codes and uses <c>/CIDToGIDMap /Identity</c> for TrueType.
    /// Pure data: produced by <see cref="FontEmbedder"/>, serialised by the writer.
    /// </summary>
    internal sealed class EmbeddedFont
    {
        /// <summary>PostScript name with the six-letter subset tag, e.g. <c>ABCDEF+Lato-Regular</c>; deterministic.</summary>
        public required string BaseFont { get; init; }

        public required EmbeddedFontProgramKind ProgramKind { get; init; }

        /// <summary>The font program to embed (already subset), written as FontFile2 or FontFile3.</summary>
        public required byte[] Program { get; init; }

        /// <summary>Advance widths in 1/1000 em, by CID (= glyph ID); only glyphs the document draws.</summary>
        public required IReadOnlyDictionary<ushort, int> Widths { get; init; }

        /// <summary>Default width (DW) in 1/1000 em, for CIDs missing in <see cref="Widths"/>.</summary>
        public int DefaultWidth { get; init; } = 1000;

        /// <summary>The ToUnicode CMap stream content (CID → Unicode), complete and ready to compress.</summary>
        public required byte[] ToUnicode { get; init; }

        public required FontDescriptorValues Descriptor { get; init; }
    }

    internal enum EmbeddedFontProgramKind
    {
        /// <summary>TrueType outlines (glyf): CIDFontType2, written as /FontFile2.</summary>
        TrueType,

        /// <summary>Bare CFF (CID-keyed or not): CIDFontType0, written as /FontFile3 /Subtype /CIDFontType0C.</summary>
        CffCid,

        /// <summary>OpenType with CFF outlines kept whole: CIDFontType0, written as /FontFile3 /Subtype /OpenType.</summary>
        OpenTypeCff,
    }

    /// <summary>Font descriptor entries (ISO 32000-1, 9.8), in glyph space units of 1/1000 em.</summary>
    internal sealed class FontDescriptorValues
    {
        public required int Flags { get; init; }
        public required (int Left, int Bottom, int Right, int Top) FontBBox { get; init; }
        public required float ItalicAngle { get; init; }
        public required int Ascent { get; init; }
        public required int Descent { get; init; }
        public required int CapHeight { get; init; }
        public int XHeight { get; init; }
        public required int StemV { get; init; }
    }
}
