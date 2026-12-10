using System;
using System.Collections;
using System.Collections.Generic;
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

            var scaleY = skFont.Size / FontShapingScale;
            var scaleX = scaleY * skFont.ScaleX;

            var xOffset = 0f;
            var yOffset = 0f;

            // used for letter spacing calculation
            var lastCluster = length > 0 ? glyphInfos[length - 1].Cluster : 0;
            var letterSpacing = (TextStyle.LetterSpacing ?? 0) * (TextStyle.Size ?? 16);

            var glyphs = new ShapedGlyph[length];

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

            if (glyphs.Length > 0)
            {
                // normalise all the glyphs so they start at no further to the left than X=0
                var minX = glyphs[0].Position.X;
                for (var i = 1; i < glyphs.Length; i++)
                    minX = Math.Min(minX, glyphs[i].Position.X);

                for (var i = 0; i < glyphs.Length; i++)
                {
                    glyphs[i].Position.X -= minX;
                }
            }

            return new TextShapingResult(buffer.Direction, glyphs, scaleX, scaleY, _fontManager);
        }

        void PopulateBufferWithText(Buffer buffer, string text)
        {
            // the former text paint never changed its default UTF-8 encoding
            buffer.AddUtf8(text);
        }
    }

    public struct ShapedGlyph
    {
        public ushort Codepoint;
        public SKPoint Position;
        public float Width;

        /// <summary>
        /// Letter spacing inserted between the previous glyph (in buffer order) and this one.
        /// </summary>
        public float SpacingBefore;
        public float? RBearing { get; set; }
        public float? LBearing { get; set; }
    }

    public struct DrawTextCommand
    {
        public SKTextBlob SkTextBlob;
    }

    public class TextShapingResult : IEnumerable<ShapedGlyph>
    {
        private Direction Direction { get; }
        private ShapedGlyph[] Glyphs { get; }
        public float ScaleX { get; }
        public float ScaleY { get; }

        public int Length => Glyphs.Length;

        private DocumentSpecificFontManager FontManager { get; }

        public ShapedGlyph this[int index] =>
            Direction == Direction.LeftToRight
                ? Glyphs[index]
                : Glyphs[Glyphs.Length - 1 - index];

        public TextShapingResult(Direction direction, ShapedGlyph[] glyphs, float scaleX, float scaleY, DocumentSpecificFontManager fontManager)
        {
            Direction = direction;
            Glyphs = glyphs;
            ScaleX = scaleX;
            ScaleY = scaleY;
            FontManager = fontManager;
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

                while (index < Glyphs.Length)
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

                while (index < Glyphs.Length)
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
            if (Glyphs.Length == 0)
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

        public DrawTextCommand? PositionText(int startIndex, int endIndex, TextStyle textStyle)
        {
            if (Glyphs.Length == 0)
                return null;

            if (startIndex > endIndex)
                return null;

            // make the run start at X=0; use the indexer, so right-to-left text picks the same glyphs as drawn below
            var minX = float.MaxValue;

            for (var i = startIndex; i <= endIndex; i++)
                minX = Math.Min(minX, this[i].Position.X);


            using var skTextBlobBuilder = new SKTextBlobBuilder();

            var positionedRunBuffer =
                skTextBlobBuilder.AllocatePositionedRun(FontManager.ToFont(textStyle), endIndex - startIndex + 1);
            var glyphSpan = positionedRunBuffer.Glyphs;
            var positionSpan = positionedRunBuffer.Positions;

            for (var sourceIndex = startIndex; sourceIndex <= endIndex; sourceIndex++)
            {
                var runIndex = sourceIndex - startIndex;

                var glyph = this[sourceIndex];
                glyphSpan[runIndex] = glyph.Codepoint;
                positionSpan[runIndex] = new SKPoint(glyph.Position.X - minX, glyph.Position.Y);
            }

            var firstVisualCharacterIndex = Direction == Direction.LeftToRight
                ? startIndex
                : endIndex;

            var lastVisualCharacterIndex = Direction == Direction.LeftToRight
                ? endIndex
                : startIndex;

            var cmd = new DrawTextCommand
            {
                // the builder holds one non-empty run, so it always builds a blob
                SkTextBlob = skTextBlobBuilder.Build() ?? throw new InvalidOperationException("Cannot build the text blob."),
            };


            return cmd;
        }

        IEnumerator<ShapedGlyph> IEnumerable<ShapedGlyph>.GetEnumerator()
        {
            for (var i = 0; i < Glyphs.Length; i++)
                yield return this[i];
        }

        public IEnumerator GetEnumerator()
        {
            // use the generic version
            return ((IEnumerable<ShapedGlyph>)this).GetEnumerator();
        }
    }
}
