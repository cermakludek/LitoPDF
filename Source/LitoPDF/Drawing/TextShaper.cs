using System;
using System.Buffers;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HarfBuzzSharp;
using LitoPDF.Infrastructure;
using SkiaSharp;
using Buffer = HarfBuzzSharp.Buffer;

namespace LitoPDF.Drawing
{
    public class TextShaper
    {
        private readonly DocumentSpecificFontManager _fontManager;
        public const int FontShapingScale = 512;

        private TextStyle TextStyle { get; }

        private Font ShaperFont => _fontManager.ToShaperFont(TextStyle);
        private SKFont SkFont => _fontManager.ToFont(TextStyle);

        public TextShaper(TextStyle textStyle, DocumentSpecificFontManager fontManager)
        {
            _fontManager = fontManager;
            TextStyle = textStyle;
        }

        // Glyph extents never change for a shaper font: ask HarfBuzz once per distinct glyph, not once per shaped glyph.
        private readonly Dictionary<uint, (bool HasExtents, int XBearing, int Width)> _glyphExtents = new();

        // One shaping buffer per shaper, reused by every Shape call; disposed with the other font objects.
        private Buffer? _buffer;

        private Buffer CreateBuffer()
        {
            var buffer = new Buffer();
            _fontManager.SafeToDisposeAtSubsetTime.Add(buffer);
            return buffer;
        }

        // Standard and contextual ligatures are off: the PDF output does not map a ligature glyph back to its letters,
        // so text extraction, search and copy would lose them (Lato 2 turns "tt" into one glyph). Required ligatures
        // of scripts such as Arabic (rlig) stay on.
        private static readonly Feature[] ShapingFeatures = [Feature.Parse("-liga"), Feature.Parse("-clig")];

        private ushort? _spaceGlyph;

        /// <summary>The glyph this shaper's font draws a space with.</summary>
        internal ushort SpaceGlyph => _spaceGlyph ??= SkFont.Typeface.GetGlyphs(" ")[0];

        public TextShapingResult Shape(string text)
        {
            // each of these is a dictionary lookup keyed by the whole TextStyle record: resolve them once per call
            var shaperFont = ShaperFont;
            var skFont = SkFont;

            var buffer = _buffer ??= CreateBuffer();
            buffer.ClearContents();

            PopulateBufferWithText(buffer, text);
            buffer.GuessSegmentProperties();

            if (TextStyle.Direction == TextDirection.LeftToRight)
                buffer.Direction = Direction.LeftToRight;

            if (TextStyle.Direction == TextDirection.RightToLeft)
                buffer.Direction = Direction.RightToLeft;

            shaperFont.Shape(buffer, ShapingFeatures);

            var length = buffer.Length;
            var glyphInfos = buffer.GetGlyphInfoSpan();
            var glyphPositions = buffer.GetGlyphPositionSpan();

            shaperFont.GetScale(out _, out var fontScale);
            var scaleY = skFont.Size / fontScale;
            var scaleX = scaleY * skFont.ScaleX;

            var xOffset = 0f;
            var yOffset = 0f;

            // used for letter spacing calculation
            var lastCluster = length > 0 ? glyphInfos[length - 1].Cluster : 0;
            var letterSpacing = (TextStyle.LetterSpacing ?? 0) * (TextStyle.Size ?? 16);

            // pooled per document: the result is given back when its text is drawn (TextShapingResult.Release)
            var glyphs = length == 0 ? [] : _fontManager.GlyphArrays.Rent(length);

            for (var i = 0; i < length; i++)
            {
                var glyphId = glyphInfos[i].Codepoint;

                if (!_glyphExtents.TryGetValue(glyphId, out var extents))
                {
                    var found = shaperFont.TryGetGlyphExtents(glyphId, out var nativeExtents);
                    extents = (found, nativeExtents.XBearing, nativeExtents.Width);
                    _glyphExtents[glyphId] = extents;
                }

                var hasExtents = extents.HasExtents;
                float? lBearing = hasExtents ? scaleX * extents.XBearing : null;
                float? rBearing = hasExtents
                    ? scaleX * (glyphPositions[i].XAdvance - (extents.Width + extents.XBearing))
                    : null;

                // if (isFirstGlyphCluster)
                // {
                //     xOffset -= lBearing ?? 0;
                //     widthAdjustment = lBearing ?? 0;
                // }

                // letter spacing should be applied between glyph clusters, not between individual glyphs,
                // different cluster id indicates the end of the glyph cluster
                var spacingBefore = 0f;

                if (lastCluster != glyphInfos[i].Cluster)
                {
                    lastCluster = glyphInfos[i].Cluster;
                    xOffset += letterSpacing;
                    spacingBefore = letterSpacing;
                }

                glyphs[i] = new ShapedGlyph
                {
                    Codepoint = (ushort)glyphId,
                    Cluster = glyphInfos[i].Cluster,
                    Position = new SKPoint(xOffset + glyphPositions[i].XOffset * scaleX,
                        yOffset - glyphPositions[i].YOffset * scaleY),
                    Width = glyphPositions[i].XAdvance * scaleX,
                    SpacingBefore = spacingBefore,
                    LBearing = lBearing,
                    RBearing = rBearing,
                };
                xOffset += glyphPositions[i].XAdvance * scaleX;
                yOffset += glyphPositions[i].YAdvance * scaleY;
            }

            if (length > 0)
            {
                // normalise all the glyphs so they start at no further to the left than X=0
                var minX = glyphs[0].Position.X;
                for (var i = 1; i < length; i++)
                    minX = Math.Min(minX, glyphs[i].Position.X);

                for (var i = 0; i < length; i++)
                {
                    glyphs[i].Position.X -= minX;
                }
            }

            // automatic hyphenation: left-to-right text only (the hyphen is drawn at the right end of the line)
            var hyphenation = buffer.Direction == Direction.LeftToRight ? Hyphenation.Resolve(TextStyle.HyphenationLanguage) : null;

            return new TextShapingResult(buffer.Direction, glyphs, length, scaleX, scaleY, _fontManager, text, pooled: length > 0)
            {
                // a line broken at a soft hyphen or a hyphenation point shows a hyphen (left-to-right text only)
                BreakHyphen = buffer.Direction == Direction.LeftToRight && (hyphenation != null || text.Contains(LineBreaking.SoftHyphenCharacter))
                    ? Hyphen(shaperFont, scaleX, letterSpacing, hyphenation)
                    : null
            };
        }

        private BreakHyphenGlyph? _hyphen;

        /// <summary>
        /// The glyph of U+002D (else U+2010) with its advance and the letter spacing before it, and the hyphenation
        /// patterns of this shaper's style (one style per shaper, so both are the same for every text).
        /// </summary>
        private BreakHyphenGlyph? Hyphen(Font shaperFont, float scaleX, float letterSpacing, HyphenationPatternSet? hyphenation)
        {
            if (_hyphen != null)
                return _hyphen;

            if (!shaperFont.TryGetNominalGlyph('-', out var glyph) && !shaperFont.TryGetNominalGlyph('\u2010', out glyph))
                return null;

            return _hyphen = new BreakHyphenGlyph((ushort)glyph, shaperFont.GetHorizontalGlyphAdvance(glyph) * scaleX, letterSpacing, hyphenation);
        }

        void PopulateBufferWithText(Buffer buffer, string text)
        {
            // UTF-16, so the cluster of every glyph is an index into the .NET string (needed for ToUnicode);
            // the encoding does not change the shaping result
            buffer.AddUtf16(text);
        }
    }

    /// <summary>
    /// The hyphen drawn at the end of a line broken at a soft hyphen or a hyphenation point: glyph, advance and letter
    /// spacing before it; with the patterns of automatic hyphenation of the style (null: none).
    /// </summary>
    internal sealed record BreakHyphenGlyph(ushort Glyph, float Advance, float SpacingBefore, HyphenationPatternSet? Hyphenation)
    {
        public float Width => SpacingBefore + Advance;
    }

    public struct ShapedGlyph
    {
        public ushort Codepoint;

        // which bearings are known: 32 bytes per glyph instead of 40 with two nullable floats; the shaping
        // results of a document are kept until its text is drawn
        private byte _bearings;
        private const byte HasRBearing = 1, HasLBearing = 2;

        /// <summary>UTF-16 index of the first character of the cluster this glyph belongs to.</summary>
        public uint Cluster;
        public SKPoint Position;
        public float Width;

        /// <summary>
        /// Letter spacing inserted between the previous glyph (in buffer order) and this one.
        /// </summary>
        public float SpacingBefore;

        private float _rBearing;
        private float _lBearing;

        public float? RBearing
        {
            readonly get => (_bearings & HasRBearing) != 0 ? _rBearing : null;
            set
            {
                _rBearing = value ?? 0;
                _bearings = (byte)(value.HasValue ? _bearings | HasRBearing : _bearings & ~HasRBearing);
            }
        }

        public float? LBearing
        {
            readonly get => (_bearings & HasLBearing) != 0 ? _lBearing : null;
            set
            {
                _lBearing = value ?? 0;
                _bearings = (byte)(value.HasValue ? _bearings | HasLBearing : _bearings & ~HasLBearing);
            }
        }
    }

    public class TextShapingResult : IEnumerable<ShapedGlyph>
    {
        private Direction Direction { get; }
        private ShapedGlyph[] Glyphs { get; }
        public float ScaleX { get; }
        public float ScaleY { get; }

        public int Length { get; }

        // the glyphs and the cluster ends come from the document's array pools; Release gives them back
        private readonly bool _pooled;

        private DocumentSpecificFontManager FontManager { get; }

        public ShapedGlyph this[int index] =>
            Direction == Direction.LeftToRight
                ? Glyphs[index]
                : Glyphs[Length - 1 - index];

        /// <summary>The text that was shaped; glyph clusters are UTF-16 indexes into it.</summary>
        private string Text { get; }

        /// <summary>The hyphen shown when a line breaks at a soft hyphen or a hyphenation point; null when the text has none (or is right to left).</summary>
        internal BreakHyphenGlyph? BreakHyphen { get; init; }

        /// <summary>The first character of the cluster of the glyph at the logical <paramref name="index"/>.</summary>
        internal char CharacterAt(int index) => Text[(int)this[index].Cluster];

        /// <summary>Whether the glyphs at two logical indexes belong to the same cluster (and may not be broken apart).</summary>
        internal bool IsSameCluster(int index, int otherIndex) => this[index].Cluster == this[otherIndex].Cluster;

        /// <summary>Whether the glyph at the logical <paramref name="index"/> is a space U+0020 (not a no-break space).</summary>
        internal bool IsSpace(int index) => CharacterAt(index) == ' ';

        /// <summary>
        /// Whether a line may break in front of the glyph at the logical <paramref name="index"/> (UAX #14,
        /// <see cref="LineBreaking"/>, or a hyphenation point); never inside a cluster.
        /// </summary>
        internal bool IsBreakBefore(int index)
        {
            if (index <= 0 || index >= Length || IsSameCluster(index - 1, index))
                return false;

            return Breaks()[(int)this[index].Cluster] != LineBreaking.NoBreak;
        }

        /// <summary>
        /// Whether a break in front of the glyph at the logical <paramref name="index"/> shows a hyphen: after a soft
        /// hyphen or at a hyphenation point.
        /// </summary>
        internal bool IsHyphenatedBreakBefore(int index)
        {
            if (index <= 0 || index >= Length)
                return false;

            return CharacterAt(index - 1) == LineBreaking.SoftHyphenCharacter ||
                   (BreakHyphen?.Hyphenation != null && Breaks()[(int)this[index].Cluster] == HyphenationPoint);
        }

        // a break opportunity of automatic hyphenation (with a hyphen), next to the values of LineBreaking
        private const byte HyphenationPoint = 3;

        // per UTF-16 index of the text: the break before it; computed when a line of this text is broken first (a text
        // that fits its line never needs it), from the document's pool and given back by Release
        private byte[]? _breaks;

        private byte[] Breaks()
        {
            if (_breaks != null)
                return _breaks;

            var breaks = _pooled ? FontManager.BreakArrays.Rent(Text.Length) : new byte[Text.Length];
            LineBreaking.FindBreaks(Text, breaks);

            if (BreakHyphen?.Hyphenation is { } hyphenation)
                AddHyphenationPoints(hyphenation, Text, breaks);

            return _breaks = breaks;
        }

        /// <summary>
        /// Marks the hyphenation points of every word: a run of letters (and combining marks) not touching a digit, without
        /// a soft hyphen (a word with soft hyphens breaks only there), where UAX #14 gives no opportunity.
        /// </summary>
        private static void AddHyphenationPoints(HyphenationPatternSet patterns, string text, byte[] breaks)
        {
            var index = 0;

            while (index < text.Length)
            {
                if (!IsWordCharacter(text[index]))
                {
                    index++;
                    continue;
                }

                var start = index;
                var hasSoftHyphen = false;

                while (index < text.Length && (IsWordCharacter(text[index]) || text[index] == LineBreaking.SoftHyphenCharacter))
                {
                    hasSoftHyphen |= text[index] == LineBreaking.SoftHyphenCharacter;
                    index++;
                }

                var touchesDigit = (start > 0 && char.IsDigit(text[start - 1])) || (index < text.Length && char.IsDigit(text[index]));

                if (hasSoftHyphen || touchesDigit || index - start < patterns.LeftMin + patterns.RightMin)
                    continue;

                HyphenateWord(patterns, text.AsSpan(start, index - start), breaks.AsSpan(start));
            }

            static bool IsWordCharacter(char c) => char.IsLetter(c) || CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark;
        }

        private static void HyphenateWord(HyphenationPatternSet patterns, ReadOnlySpan<char> word, Span<byte> breaks)
        {
            Span<char> lower = word.Length <= 64 ? stackalloc char[word.Length] : new char[word.Length];
            Span<bool> points = word.Length <= 64 ? stackalloc bool[word.Length] : new bool[word.Length];
            word.ToLowerInvariant(lower);
            patterns.Hyphenate(lower, points);

            for (var p = 1; p < word.Length; p++)
            {
                // never between a letter and its combining mark
                if (points[p] && breaks[p] == LineBreaking.NoBreak && char.IsLetter(word[p]))
                    breaks[p] = HyphenationPoint;
            }
        }

        // per glyph (buffer order): UTF-16 end of its cluster; computed on the first PositionText call
        private int[]? _clusterEnds;

        public TextShapingResult(Direction direction, ShapedGlyph[] glyphs, float scaleX, float scaleY, DocumentSpecificFontManager fontManager, string text)
            : this(direction, glyphs, glyphs.Length, scaleX, scaleY, fontManager, text, pooled: false)
        {
        }

        internal TextShapingResult(Direction direction, ShapedGlyph[] glyphs, int length, float scaleX, float scaleY, DocumentSpecificFontManager fontManager, string text, bool pooled)
        {
            Direction = direction;
            Glyphs = glyphs;
            Length = length;
            ScaleX = scaleX;
            ScaleY = scaleY;
            FontManager = fontManager;
            Text = text;
            _pooled = pooled;
        }

        private bool _released;

        /// <summary>
        /// Gives the pooled arrays back. Called by the span that owns the result when its text is drawn for good;
        /// the result must not be used afterwards.
        /// </summary>
        internal void Release()
        {
            if (!_pooled || _released)
                return;

            _released = true;
            FontManager.GlyphArrays.Return(Glyphs);

            if (_breaks != null)
            {
                FontManager.BreakArrays.Return(_breaks);
                _breaks = null;
            }

            if (_clusterEnds != null)
            {
                FontManager.ClusterArrays.Return(_clusterEnds);
                _clusterEnds = null;
            }
        }

        /// <summary>
        /// A cluster ends where the next higher cluster starts (or at the end of the text),
        /// whatever the visual order of the glyphs is.
        /// </summary>
        private int[] ClusterEnds()
        {
            if (_clusterEnds != null)
                return _clusterEnds;

            var length = Length;
            var startsArray = ArrayPool<uint>.Shared.Rent(length);
            var starts = startsArray.AsSpan(0, length);
            for (var i = 0; i < length; i++)
                starts[i] = Glyphs[i].Cluster;

            starts.Sort();

            var ends = _pooled ? FontManager.ClusterArrays.Rent(length) : new int[length];
            for (var i = 0; i < length; i++)
            {
                var cluster = Glyphs[i].Cluster;

                // first start greater than this cluster
                var index = starts.BinarySearch(cluster + 1);
                if (index < 0)
                    index = ~index;

                ends[i] = index < length ? (int)starts[index] : Text.Length;
            }

            ArrayPool<uint>.Shared.Return(startsArray);
            return _clusterEnds = ends;
        }

        public int BreakText(int startIndex, float maxWidth, bool removeExtents)
        {
            return Direction switch
            {
                Direction.LeftToRight => BreakTextLeftToRight(),
                Direction.RightToLeft => BreakTextRightToLeft(),
                _ => throw new ArgumentOutOfRangeException()
            };

            int BreakTextLeftToRight()
            {
                var index = startIndex;
                maxWidth += Glyphs[startIndex].Position.X;
                var leftAdjust = Glyphs[startIndex].LBearing ?? 0f;

                while (index < Length)
                {
                    var glyph = Glyphs[index];
                    var rightAdjust = glyph.RBearing ?? 0f;
                    var totalAdjust = 0f;
                    if (removeExtents)
                    {
                        totalAdjust += leftAdjust + rightAdjust;
                    }
                    if (glyph.Position.X + glyph.Width >
                        maxWidth + Size.Epsilon + totalAdjust)
                    {
                        break;
                    }

                    index++;
                }

                return index - 1;
            }

            int BreakTextRightToLeft()
            {
                var index = startIndex;

                var startOffset = this[startIndex].Position.X + this[startIndex].Width;

                while (index < Length)
                {
                    if (startOffset - this[index].Position.X > maxWidth + Size.Epsilon)
                        break;

                    index++;
                }

                return index - 1;
            }
        }

        public record struct WidthResult
        {
            public float Width { get; set; }
            public float FirstGlyphBearing { get; set; }
            public float LastGlyphBearing { get; set; }
        }

        public WidthResult MeasureWidth(int startIndex, int endIndex)
        {
            if (Length == 0)
                return new WidthResult
                {
                    Width = 0,
                    FirstGlyphBearing = 0,
                    LastGlyphBearing = 0
                };

            var start = this[startIndex];
            var end = this[endIndex];



            var sum = this[startIndex].Width;

            for (var i = startIndex + 1; i <= endIndex; i++)
                sum += this[i].Width + SpacingBetween(i - 1, i);

            return new WidthResult
            {
                Width = sum,
                FirstGlyphBearing = start.LBearing ?? 0,
                LastGlyphBearing = end.RBearing ?? 0
            };
        }

        /// <summary>
        /// Letter spacing between two neighbouring glyphs, given by their logical indexes.
        /// </summary>
        private float SpacingBetween(int previousIndex, int index)
        {
            // spacing is stored on the later glyph in buffer order,
            // which for right-to-left text is the logically earlier one
            return Direction == Direction.LeftToRight
                ? this[index].SpacingBefore
                : this[previousIndex].SpacingBefore;
        }

        internal GlyphRun? PositionText(int startIndex, int endIndex, TextStyle textStyle, bool withBreakHyphen = false)
        {
            if (Length == 0)
                return null;

            if (startIndex > endIndex)
                return null;

            // make the run start at X=0; use the indexer, so right-to-left text picks the same glyphs as drawn below
            var minX = float.MaxValue;

            for (var i = startIndex; i <= endIndex; i++)
                minX = Math.Min(minX, this[i].Position.X);

            var hyphen = withBreakHyphen ? BreakHyphen : null;
            var skipInvisible = HasInvisibleBreaks;
            var count = (hyphen != null ? 1 : 0);

            for (var i = startIndex; i <= endIndex; i++)
            {
                if (!skipInvisible || !IsInvisibleBreak((int)this[i].Cluster))
                    count++;
            }

            if (count == 0)
                return null;

            // pooled: TextBlockSpan.Draw gives the arrays back once the canvas has drawn the run
            var run = GlyphRun.Rent(FontManager.ToFont(textStyle), Text, count);
            var glyphIds = run.Glyphs;
            var positions = run.Positions;
            var characterStarts = run.CharacterStarts;
            var characterLengths = run.CharacterLengths;
            var clusterEnds = ClusterEnds();
            uint? previousCluster = null;

            var runIndex = -1;

            for (var sourceIndex = startIndex; sourceIndex <= endIndex; sourceIndex++)
            {
                var bufferIndex = Direction == Direction.LeftToRight ? sourceIndex : Length - 1 - sourceIndex;
                var glyph = Glyphs[bufferIndex];

                // a soft hyphen and a zero width space are not drawn: HarfBuzz gives them the space glyph with no advance,
                // which would only add a glyph that text extraction reads as a space
                if (skipInvisible && IsInvisibleBreak((int)glyph.Cluster))
                    continue;

                runIndex++;
                glyphIds[runIndex] = glyph.Codepoint;
                positions[runIndex] = new SKPoint(glyph.Position.X - minX, glyph.Position.Y);

                // the characters of a cluster go to its first glyph in this run, the further glyphs get none
                var clusterStart = (int)glyph.Cluster;
                characterStarts[runIndex] = clusterStart;
                characterLengths[runIndex] = previousCluster == glyph.Cluster ? 0 : clusterEnds[bufferIndex] - clusterStart;
                previousCluster = glyph.Cluster;
            }

            if (hyphen != null)
            {
                // after the last glyph (left to right only); it stands for no character of its own: the soft hyphen
                // it shows is not text (copied text reads the word whole)
                var last = Glyphs[endIndex];
                var hyphenIndex = count - 1;
                glyphIds[hyphenIndex] = hyphen.Glyph;
                positions[hyphenIndex] = new SKPoint(last.Position.X + last.Width + hyphen.SpacingBefore - minX, last.Position.Y);
                characterStarts[hyphenIndex] = (int)last.Cluster;
                characterLengths[hyphenIndex] = 0;
            }

            return run;
        }

        private bool? _hasInvisibleBreaks;

        private bool HasInvisibleBreaks => _hasInvisibleBreaks ??= Text.AsSpan().IndexOfAny(LineBreaking.SoftHyphenCharacter, '\u200B') >= 0;

        private bool IsInvisibleBreak(int characterIndex) => Text[characterIndex] is LineBreaking.SoftHyphenCharacter or '\u200B';

        IEnumerator<ShapedGlyph> IEnumerable<ShapedGlyph>.GetEnumerator()
        {
            for (var i = 0; i < Length; i++)
                yield return this[i];
        }

        public IEnumerator GetEnumerator()
        {
            // use the generic version
            return ((IEnumerable<ShapedGlyph>)this).GetEnumerator();
        }
    }
}
