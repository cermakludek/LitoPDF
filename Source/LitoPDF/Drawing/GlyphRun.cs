using System;
using SkiaSharp;

namespace LitoPDF.Drawing
{
    /// <summary>
    /// One line fragment of shaped text in one font, as a canvas draws it (WI-07352).
    /// Unlike an <see cref="SKTextBlob"/> it keeps the link between glyphs and the characters they stand for,
    /// which a PDF writer needs for the ToUnicode map (copy, search and accessibility of the text).
    /// </summary>
    internal sealed class GlyphRun
    {
        /// <summary>The font the glyphs belong to: typeface, size, horizontal scale, skew and fake bold.</summary>
        public SKFont Font { get; }

        /// <summary>Glyph IDs of <see cref="SKFont.Typeface"/>, in drawing (visual) order.</summary>
        public ushort[] Glyphs { get; }

        /// <summary>Origin of each glyph relative to the run origin, in points; Y grows downwards.</summary>
        public SKPoint[] Positions { get; }

        /// <summary>The text the run was shaped from (the whole span, not only this run).</summary>
        public string Text { get; }

        /// <summary>
        /// For each glyph, the start (UTF-16 index into <see cref="Text"/>) of the characters it represents.
        /// Glyphs of one cluster (e.g. a base letter and a separate accent glyph) share the start;
        /// only the first glyph of a cluster in this array carries the characters, see <see cref="CharacterLengths"/>.
        /// </summary>
        public int[] CharacterStarts { get; }

        /// <summary>
        /// For each glyph, how many UTF-16 characters of <see cref="Text"/> it represents;
        /// 0 for the further glyphs of a cluster whose characters are already given to an earlier glyph.
        /// </summary>
        public int[] CharacterLengths { get; }

        /// <summary>The number of glyphs; the arrays may be longer (pooled arrays, see <see cref="Rent"/>).</summary>
        public int Count { get; }

        private readonly bool _pooled;

        public GlyphRun(SKFont font, ushort[] glyphs, SKPoint[] positions, string text, int[] characterStarts, int[] characterLengths)
            : this(font, glyphs, positions, text, characterStarts, characterLengths, glyphs.Length, pooled: false)
        {
            if (positions.Length != glyphs.Length || characterStarts.Length != glyphs.Length || characterLengths.Length != glyphs.Length)
                throw new ArgumentException("Every glyph needs a position, a character start and a character length.");
        }

        private GlyphRun(SKFont font, ushort[] glyphs, SKPoint[] positions, string text, int[] characterStarts, int[] characterLengths, int count, bool pooled)
        {
            Font = font;
            Glyphs = glyphs;
            Positions = positions;
            Text = text;
            CharacterStarts = characterStarts;
            CharacterLengths = characterLengths;
            Count = count;
            _pooled = pooled;
        }

        /// <summary>
        /// A run of <paramref name="count"/> glyphs in arrays from the shared pools (WI-07358): a run lives only while a
        /// canvas draws it, so the drawing code gives the arrays back with <see cref="Return"/> afterwards.
        /// </summary>
        internal static GlyphRun Rent(SKFont font, string text, int count) => new(font,
            System.Buffers.ArrayPool<ushort>.Shared.Rent(count), System.Buffers.ArrayPool<SKPoint>.Shared.Rent(count), text,
            System.Buffers.ArrayPool<int>.Shared.Rent(count), System.Buffers.ArrayPool<int>.Shared.Rent(count), count, pooled: true);

        /// <summary>Gives the arrays of a rented run back; the run must not be used afterwards.</summary>
        internal void Return()
        {
            if (!_pooled)
                return;

            System.Buffers.ArrayPool<ushort>.Shared.Return(Glyphs);
            System.Buffers.ArrayPool<SKPoint>.Shared.Return(Positions);
            System.Buffers.ArrayPool<int>.Shared.Return(CharacterStarts);
            System.Buffers.ArrayPool<int>.Shared.Return(CharacterLengths);
        }

        /// <summary>The characters glyph <paramref name="index"/> stands for (empty for a non-first glyph of a cluster).</summary>
        public ReadOnlySpan<char> CharactersOf(int index) => Text.AsSpan(CharacterStarts[index], CharacterLengths[index]);

        /// <summary>Builds the Skia text blob of this run, for the Skia canvases (raster, SVG, XPS and the Skia PDF).</summary>
        public SKTextBlob ToSkTextBlob()
        {
            using var builder = new SKTextBlobBuilder();
            var buffer = builder.AllocatePositionedRun(Font, Count);
            Glyphs.AsSpan(0, Count).CopyTo(buffer.Glyphs);
            Positions.AsSpan(0, Count).CopyTo(buffer.Positions);

            // the builder holds one non-empty run, so it always builds a blob
            return builder.Build() ?? throw new InvalidOperationException("Cannot build the text blob.");
        }
    }
}
