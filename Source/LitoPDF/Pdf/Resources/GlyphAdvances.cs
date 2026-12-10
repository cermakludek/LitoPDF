using System;
using System.Buffers.Binary;
using SkiaSharp;

namespace LitoPDF.Pdf.Resources
{
    /// <summary>
    /// Horizontal advances of every glyph of a typeface, in 1/1000 em, read from the font's own tables
    /// (OpenType <c>hhea.numberOfHMetrics</c> and <c>hmtx</c>, <c>head.unitsPerEm</c>). The writer uses the same numbers for
    /// the <c>W</c> array of the CIDFont and for the <c>TJ</c> adjustments that put each glyph where the layout placed it,
    /// so the two always agree and the glyph positions are exact whatever the widths are rounded to.
    /// </summary>
    internal sealed class GlyphAdvances
    {
        /// <summary>Decimal places of the advances (and so of the W array).</summary>
        public const int Decimals = 3;

        private readonly double[] _advances;

        private GlyphAdvances(double[] advances)
        {
            _advances = advances;
        }

        public int GlyphCount => _advances.Length;

        /// <summary>The advance of <paramref name="glyph"/> in 1/1000 em (0 for a glyph ID beyond the font).</summary>
        public double this[ushort glyph] => glyph < _advances.Length ? _advances[glyph] : 0;

        public static GlyphAdvances Read(SKTypeface typeface)
        {
            return TryReadHmtx(typeface) ?? ReadFromSkia(typeface);
        }

        private static GlyphAdvances? TryReadHmtx(SKTypeface typeface)
        {
            var unitsPerEm = typeface.UnitsPerEm;
            var glyphCount = typeface.GlyphCount;

            if (unitsPerEm <= 0 || glyphCount <= 0)
                return null;

            if (!typeface.TryGetTableData(Tag("hhea"), out var hhea) || hhea.Length < 36)
                return null;

            if (!typeface.TryGetTableData(Tag("hmtx"), out var hmtx))
                return null;

            int metricCount = BinaryPrimitives.ReadUInt16BigEndian(hhea.AsSpan(34));
            metricCount = Math.Min(metricCount, hmtx.Length / 4);

            if (metricCount == 0)
                return null;

            var advances = new double[glyphCount];
            var scale = 1000.0 / unitsPerEm;
            double last = 0;

            for (var glyph = 0; glyph < glyphCount; glyph++)
            {
                // glyphs after the last long metric share its advance (OpenType hmtx)
                if (glyph < metricCount)
                    last = Math.Round(BinaryPrimitives.ReadUInt16BigEndian(hmtx.AsSpan(glyph * 4)) * scale, Decimals);

                advances[glyph] = last;
            }

            return new GlyphAdvances(advances);
        }

        private static GlyphAdvances ReadFromSkia(SKTypeface typeface)
        {
            var glyphCount = Math.Max(typeface.GlyphCount, 0);
            var glyphs = new ushort[glyphCount];
            for (var i = 0; i < glyphCount; i++)
                glyphs[i] = (ushort)i;

            using var font = new SKFont(typeface, 1000) { LinearMetrics = true, Hinting = SKFontHinting.None, Subpixel = true };
            var widths = font.GetGlyphWidths(glyphs);
            var advances = new double[glyphCount];

            for (var i = 0; i < glyphCount; i++)
                advances[i] = Math.Round(widths[i], Decimals);

            return new GlyphAdvances(advances);
        }

        private static uint Tag(string tag) => (uint)(tag[0] << 24 | tag[1] << 16 | tag[2] << 8 | tag[3]);
    }
}
