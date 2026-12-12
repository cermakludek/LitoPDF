using System;
using SkiaSharp;

namespace LitoPDF.Drawing
{
    /// <summary>
    /// One line fragment of shaped text in one font, as a canvas draws it.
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

        /// <summary>
        /// Whether the run was shaped right to left: its glyphs are listed in the logical order of their characters, each
        /// placed further left. A PDF writer adds the logical text (<c>ActualText</c>) for copy and search: extractors
        /// that read such a run by position, or that reverse right-to-left text objects, and mirrored glyphs (a ')'
        /// drawn for '(' has the ToUnicode text of its first use) would otherwise give the wrong text.
        /// </summary>
        public bool IsRightToLeft { get; set; }

        /// <summary>
        /// Whether the last glyph is the hyphen of a line broken at a soft hyphen or a hyphenation point: it stands for no
        /// character. A PDF writer adds the logical text (<c>ActualText</c>, without the hyphen): the hyphen glyph is also
        /// the glyph of a real hyphen-minus, whose ToUnicode text it would otherwise share wherever the document draws one.
        /// </summary>
        public bool EndsWithBreakHyphen { get; set; }

        /// <summary>
        /// The characters glyph <paramref name="index"/> shows, for the ToUnicode map: in a right-to-left run a mirrored
        /// character (rule L4, e.g. '(') drawn with the glyph of its Bidi_Mirroring_Glyph (')') shows that mirror, so the
        /// glyph keeps the same text as in left-to-right text; the logical character is in the ActualText of the run.
        /// </summary>
        public ReadOnlySpan<char> ShownCharactersOf(int index)
        {
            var characters = CharactersOf(index);

            if (!IsRightToLeft)
                return characters;

            int codePoint;

            if (characters.Length == 1)
                codePoint = characters[0];
            else if (characters.Length == 2 && char.IsSurrogatePair(characters[0], characters[1]))
                codePoint = char.ConvertToUtf32(characters[0], characters[1]);
            else
                return characters;

            var mirror = Bidi.BidiData.GetMirror(codePoint);

            return mirror >= 0 && Font.GetGlyph(mirror) == Glyphs[index] && Glyphs[index] != Font.GetGlyph(codePoint)
                ? char.ConvertFromUtf32(mirror)
                : characters;
        }

        /// <summary>
        /// The characters of the glyphs in logical order (a right-to-left run's text as it is stored), without the
        /// characters that are not drawn (soft hyphens, zero width spaces, bidi controls).
        /// </summary>
        public string LogicalText()
        {
            var start = int.MaxValue;
            var end = 0;

            for (var i = 0; i < Count; i++)
            {
                if (CharacterLengths[i] == 0)
                    continue;

                start = Math.Min(start, CharacterStarts[i]);
                end = Math.Max(end, CharacterStarts[i] + CharacterLengths[i]);
            }

            if (start >= end)
                return string.Empty;

            var builder = new System.Text.StringBuilder(end - start);

            foreach (var c in Text.AsSpan(start, end - start))
            {
                if (c is not ('\u00AD' or '\u200B' or '\u200E' or '\u200F' or '\u061C' or (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069')))
                    builder.Append(c);
            }

            return builder.ToString();
        }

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
        /// A run of <paramref name="count"/> glyphs in arrays from the shared pools: a run lives only while a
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

        /// <summary>Builds the Skia text blob of this run, for the Skia canvases (raster, SVG and the Skia PDF).</summary>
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
