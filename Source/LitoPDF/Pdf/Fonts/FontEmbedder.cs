using System;
using System.Collections.Generic;
using SkiaSharp;

namespace LitoPDF.Pdf.Fonts
{
    /// <summary>
    /// Turns a typeface and the glyphs a document draws with it into an <see cref="EmbeddedFont"/> (WI-07352).
    /// Contract for the writer; the implementation is the fonts part of B1.
    /// </summary>
    internal static class FontEmbedder
    {
        /// <param name="typeface">The typeface the glyph runs use (<c>GlyphRun.Font.Typeface</c>).</param>
        /// <param name="glyphText">
        /// Every glyph ID the document draws with this typeface, with the characters of its first use
        /// (empty string for a glyph that stands for no character of its own, e.g. a second glyph of a cluster).
        /// </param>
        /// <returns>A subset keeping the original glyph IDs, with widths, ToUnicode and descriptor values.</returns>
        public static EmbeddedFont Embed(SKTypeface typeface, IReadOnlyDictionary<ushort, string> glyphText)
        {
            throw new NotImplementedException("WI-07352 fonts part");
        }
    }
}
