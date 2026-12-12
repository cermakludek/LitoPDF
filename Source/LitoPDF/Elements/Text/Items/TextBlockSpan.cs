using System;
using System.Collections.Generic;
using System.Diagnostics;
using LitoPDF.Drawing;
using LitoPDF.Elements.Text.Calculation;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;
using SkiaSharp;
using SkiaSharp.HarfBuzz;
using Size = LitoPDF.Infrastructure.Size;

namespace LitoPDF.Elements.Text.Items
{
    internal class TextBlockSpan : ITextBlockItem
    {
        // Set by the fluent API when the span is created (page numbers: before each measure and draw).
        /// <summary>
        /// The span's text. A tab is stored as a space: fonts have no glyph for it (it would draw a placeholder box,
        /// or fail the glyph check) and LitoPDF has no tab stops; text pasted from other applications often contains tabs.
        /// </summary>
        public string Text
        {
            get => text;
            set => text = value.Replace('\t', ' ');
        }

        private string text = null!;
        public TextStyle Style { get; set; } = TextStyle.Default;
        private TextShapingResult? TextShapingResult { get; set; }

        // every glyph shaped by this span since the last reset, for a font subset callback (only then: LitoPDF's own
        // writer records the glyphs it draws); the text of some spans (e.g. page numbers) changes between pages, so the
        // last shaping result is not enough
        private HashSet<uint>? UsedGlyphs { get; set; }

        // measurements by request: nearly every span is measured with one request only (its width in one line), so the
        // first one is kept in fields and a dictionary is made only for a second one
        private bool HasCachedMeasurement { get; set; }
        private MeasurementCacheKey CachedMeasurementKey { get; set; }
        private TextMeasurementResult? CachedMeasurement { get; set; }
        private Dictionary<MeasurementCacheKey, TextMeasurementResult?>? MeasureCache { get; set; }
        protected virtual bool EnableTextCache => true;

        /// <summary>
        /// Drops everything derived from the current font. Must be called after font subsetting,
        /// because the subset font has different glyph IDs.
        /// </summary>
        public void ClearTextShapingResult()
        {
            TextShapingResult?.Release();
            TextShapingResult = null;
            HasCachedMeasurement = false;
            CachedMeasurement = null;
            MeasureCache = null;
            UsedGlyphs = null;
        }

        /// <summary>
        /// The direction the span is shaped in when its text block is laid out by the Unicode bidirectional algorithm
        /// (the parity of its embedding level, see <see cref="BidiLayout"/>); null otherwise (the text style decides).
        /// </summary>
        internal TextDirection? BidiDirection
        {
            get => _bidiDirection == 0 ? null : (TextDirection)(_bidiDirection - 1);
            set => _bidiDirection = value is { } direction ? (byte)(1 + (int)direction) : (byte)0;
        }

        // one byte (0 none, else 1 + TextDirection), not a nullable enum: there is a span per table cell
        private byte _bidiDirection;

        /// <summary>
        /// The span is a piece of a span split by font (fallback) or direction (bidi), and its text continues in the next
        /// item: a line breaks between the two only where the text has a break opportunity (see <c>TextBlock.BreakLine</c>).
        /// </summary>
        internal bool ContinuesInNextItem { get; set; }

        /// <summary>
        /// For a piece of a split span (see <see cref="ContinuesInNextItem"/>): the UAX #14 opportunities before every
        /// UTF-16 index of <see cref="Text"/>, computed over the text of all pieces of the span together, so the rules that
        /// look across a piece boundary see both sides ("15" in one font, "/12/2026" in another stay one number). Index 0 is
        /// the opportunity at the boundary with the piece before. Null for a whole span (its own text decides).
        /// </summary>
        internal byte[]? ContextBreaks { get; set; }

        /// <summary>
        /// Whether the glyphs at the logical indexes <paramref name="startIndex"/> to <paramref name="endIndex"/> are all
        /// spaces U+0020, with their <paramref name="width"/>; false for an empty range or a span not shaped yet.
        /// </summary>
        internal bool AreSpaces(int startIndex, int endIndex, out float width)
        {
            width = 0;

            if (TextShapingResult is not { } text || startIndex < 0 || startIndex > endIndex || endIndex >= text.Length)
                return false;

            for (var i = startIndex; i <= endIndex; i++)
            {
                if (!text.IsSpace(i))
                    return false;
            }

            width = text.MeasureWidth(startIndex, endIndex).Width;
            return true;
        }
        /// <summary>A span of the same kind (link, section link) and style with another text, for splitting a span.</summary>
        internal TextBlockSpan CopyWithText(string text)
        {
            TextBlockSpan copy = this switch
            {
                TextBlockHyperlink hyperlink => new TextBlockHyperlink { Url = hyperlink.Url },
                TextBlockSectionLink sectionLink => new TextBlockSectionLink { SectionName = sectionLink.SectionName },
                _ => new TextBlockSpan()
            };

            copy.Text = text;
            copy.Style = Style;
            copy.BidiDirection = BidiDirection;
            return copy;
        }

        /// <summary>
        /// The last glyph of [<paramref name="startIndex"/>, <paramref name="endIndex"/>] that is not a space U+0020, with the
        /// width up to it; -1 when there are only spaces. Spaces at the end of a line are not drawn (UAX #9 rule L1 gives
        /// them the paragraph level, at the visual end of the line).
        /// </summary>
        internal int LastNonSpace(int startIndex, int endIndex, DocumentSpecificFontManager fontManager, out float width)
        {
            TextShapingResult ??= Shape(fontManager.ToTextShaper(Style), fontManager);

            var last = Math.Min(endIndex, TextShapingResult.Length - 1);

            while (last >= startIndex && TextShapingResult.IsSpace(last))
                last--;

            width = last >= startIndex ? TextShapingResult.MeasureWidth(startIndex, last).Width : 0;
            return last >= startIndex ? last : -1;
        }

        private TextShapingResult Shape(TextShaper textShaper, DocumentSpecificFontManager fontManager)
        {
            var result = textShaper.Shape(Text, BidiDirection);

            if (fontManager.HasSubsetCallback)
            {
                UsedGlyphs ??= new HashSet<uint>();

                for (var i = 0; i < result.Length; i++)
                    UsedGlyphs.Add(result[i].Codepoint);

                // the hyphen shown at a line broken at a soft hyphen
                if (result.BreakHyphen is { } hyphen)
                    UsedGlyphs.Add(hyphen.Glyph);
            }

            return result;
        }

        private record struct MeasurementCacheKey
        {
            public int StartIndex { get; set; }
            public float AvailableWidth { get; set; }

            public bool IsFirstElementInBlock { get; set; }
            public bool IsFirstElementInLine { get; set; }
        }

        public virtual TextMeasurementResult? Measure(TextMeasurementRequest request)
        {
            var cacheKey = new MeasurementCacheKey
            {
                StartIndex = request.StartIndex,
                AvailableWidth = request.AvailableWidth,
                IsFirstElementInBlock = request.IsFirstElementInBlock,
                IsFirstElementInLine = request.IsFirstElementInLine
            };

            if (HasCachedMeasurement && CachedMeasurementKey == cacheKey)
                return CachedMeasurement;

            if (MeasureCache != null && MeasureCache.TryGetValue(cacheKey, out var cached))
                return cached;

            var result = MeasureWithoutCache(request);

            if (!HasCachedMeasurement)
            {
                HasCachedMeasurement = true;
                CachedMeasurementKey = cacheKey;
                CachedMeasurement = result;
            }
            else
            {
                MeasureCache ??= new Dictionary<MeasurementCacheKey, TextMeasurementResult?>();
                MeasureCache[cacheKey] = result;
            }

            return result;
        }

        internal TextMeasurementResult? MeasureWithoutCache(TextMeasurementRequest request)
        {
            if (!EnableTextCache)
                TextShapingResult = null;

            var textShaper = request.PageContext.FontManager.ToTextShaper(Style);
            TextShapingResult ??= Shape(textShaper, request.PageContext.FontManager);

            var fontMetrics = request.PageContext.FontManager.ToFontMetrics(Style);

            var startIndex = request.StartIndex;

            // if the element is the first one within the line,
            // ignore leading spaces (U+0020 only: a no-break space is content)
            if (request is { IsFirstElementInBlock: false, IsFirstElementInLine: true })
            {
                while (startIndex < TextShapingResult.Length && TextShapingResult.IsSpace(startIndex))
                    startIndex++;
            }

            if (TextShapingResult.Length == 0 || startIndex == TextShapingResult.Length)
            {
                return new TextMeasurementResult
                {
                    Width = 0,

                    LineHeight = Style.LineHeight ?? 1,
                    Ascent = fontMetrics.Ascent,
                    Descent = fontMetrics.Descent
                };
            }

            // start breaking text from requested position
            var endIndex = TextShapingResult.BreakText(startIndex, request.AvailableWidth, Style.RemoveExtents == true);

            if (endIndex < startIndex)
                return null;

            // break text at the line break opportunities of UAX #14 (LineBreaking)
            var wrappedText = WrapText(startIndex, endIndex, request.AvailableWidth, request.IsFirstElementInLine);

            if (wrappedText is not { } wrap)
                return null;

            // measure final text: trailing spaces at a break hang beyond the line and are not measured
            var width = TextShapingResult.MeasureWidth(startIndex, wrap.WidthEndIndex);
            var hyphenWidth = wrap.Hyphenated ? TextShapingResult.BreakHyphen!.Width : 0;

            var result = new TextMeasurementResult
            {
                Width = width.Width + hyphenWidth,
                FirstGlyphBearing = width.FirstGlyphBearing,
                LastGlyphBearing = width.LastGlyphBearing,
                Ascent = fontMetrics.Ascent,
                Descent = fontMetrics.Descent,

                LineHeight = Style.LineHeight ?? 1,

                StartIndex = startIndex,
                EndIndex = wrap.EndIndex,
                NextIndex = wrap.NextIndex,
                TotalIndex = TextShapingResult.Length - 1,
                Hyphenated = wrap.Hyphenated
            };

            if (Style.RemoveExtents == true)
            {
                result.Width = width.Width - width.FirstGlyphBearing - width.LastGlyphBearing + hyphenWidth;
            }

            return result;
        }

        /// <summary>
        /// Where a line of this span ends: <see cref="EndIndex"/> is the last glyph drawn, <see cref="WidthEndIndex"/> the
        /// last glyph measured (without spaces that hang at the end of the line), <see cref="NextIndex"/> where the next
        /// line starts.
        /// </summary>
        private readonly record struct LineWrap(int EndIndex, int WidthEndIndex, int NextIndex, bool Hyphenated);

        private LineWrap? WrapText(int startIndex, int endIndex, float availableWidth, bool isFirstElementInLine)
        {
            // endIndex: the last glyph that fits into the available width (advance widths, TextShapingResult.BreakText)

            // called only after MeasureWithoutCache has shaped the text
            var text = TextShapingResult ?? throw new InvalidOperationException("The text has not been shaped.");
            var length = text.Length;

            // entire text fits, no need to wrap
            if (endIndex == length - 1)
                return new LineWrap(endIndex, endIndex, endIndex, false);

            // breaking anywhere
            if (Style.WrapAnywhere ?? false)
                return new LineWrap(endIndex, endIndex, endIndex + 1, false);

            // the next glyph is a space: the line ends after the spaces, which hang beyond its end, when UAX #14 allows a
            // break after them (not after an opening bracket, LB14, or before a closing one, LB13 …); the end of the span
            // is always an opportunity
            if (text.IsSpace(endIndex + 1))
            {
                var afterSpaces = endIndex + 1;

                while (afterSpaces < length && text.IsSpace(afterSpaces))
                    afterSpaces++;

                if (afterSpaces == length || text.IsBreakBefore(afterSpaces, ContextBreaks))
                    return AfterSpaces(endIndex + 1);
            }

            // the last break opportunity within the part that fits (UAX #14, for a piece of a split span over all its pieces),
            // the latest first
            for (var next = endIndex + 1; next > startIndex; next--)
            {
                if (!text.IsBreakBefore(next, ContextBreaks))
                    continue;

                if (text.IsSpace(next - 1))
                    return AfterSpaces(next - 1);

                // a soft hyphen or a hyphenation point shows a hyphen at the end of the line, which must fit too
                if (text.IsHyphenatedBreakBefore(next) && text.BreakHyphen is { } hyphen)
                {
                    if (text.MeasureWidth(startIndex, next - 1).Width + hyphen.Width > availableWidth + Size.Epsilon)
                        continue;

                    return new LineWrap(next - 1, next - 1, next, true);
                }

                return new LineWrap(next - 1, next - 1, next, false);
            }

            // there is no break opportunity in the part that fits:
            // if the item is first within the line, break the word between two clusters (emergency break, UAX #14 6.1),
            // otherwise move the item into the next line
            if (!isFirstElementInLine)
                return null;

            var end = endIndex;

            while (end > startIndex && text.IsSameCluster(end, end + 1))
                end--;

            return new LineWrap(end, end, end + 1, false);

            // a break after the spaces from (and including) the glyph at spaceIndex
            LineWrap? AfterSpaces(int spaceIndex)
            {
                var lastVisible = spaceIndex - 1;

                while (lastVisible >= startIndex && text.IsSpace(lastVisible))
                    lastVisible--;

                var next = spaceIndex;

                while (next < length && text.IsSpace(next))
                    next++;

                // nothing of this span before the spaces: it starts on the next line; a first item of a line keeps the
                // spaces that fit (its leading spaces are content)
                if (lastVisible < startIndex)
                    return isFirstElementInLine ? new LineWrap(next - 1, Math.Min(next - 1, endIndex), next == length ? length - 1 : next, false) : null;

                // only spaces are left: the span ends in this line, its trailing spaces are not measured
                if (next == length)
                    return new LineWrap(length - 1, lastVisible, length - 1, false);

                return new LineWrap(lastVisible, lastVisible, next, false);
            }
        }

        /// <summary>
        /// The spaces U+0020 of the part of this span a line shows (see <see cref="TextShapingResult.CountSpaces"/>), for
        /// justification; zero when the span has not been shaped.
        /// </summary>
        internal int CountSpaces(TextMeasurementResult measurement, out int leading, out int trailing, out float trailingWidth)
        {
            if (TextShapingResult == null)
            {
                leading = trailing = 0;
                trailingWidth = 0;
                return 0;
            }

            return TextShapingResult.CountSpaces(measurement.StartIndex, measurement.EndIndex, out leading, out trailing, out trailingWidth);
        }

        /// <summary>The places between two glyph clusters among the logical indexes given (letter-spacing justification).</summary>
        internal int CountClusterGaps(int startIndex, int endIndex) => TextShapingResult?.CountClusterGaps(startIndex, endIndex) ?? 0;

        /// <summary>
        /// Returns the IDs of all glyphs this span used, for font subsetting.
        /// Note: these are glyph IDs, not Unicode code points.
        /// </summary>
        public virtual IReadOnlyCollection<uint>? GetGlyphCodepoints(DocumentSpecificFontManager fontManager)
        {
            if (UsedGlyphs == null || UsedGlyphs.Count == 0)
                return null;

            return UsedGlyphs;
        }

        protected void AddGlyphsUsedBy(string text, DocumentSpecificFontManager fontManager)
        {
            var result = fontManager.ToTextShaper(Style).Shape(text);
            UsedGlyphs ??= new HashSet<uint>();

            for (var i = 0; i < result.Length; i++)
                UsedGlyphs.Add(result[i].Codepoint);
        }

        public virtual void Draw(TextDrawingRequest request)
        {
            var fontMetrics = request.PageContext.FontManager.ToFontMetrics(Style);

            var glyphOffsetY = GetGlyphOffset();

            // if we're here post-subset, we need to re-shape the text because the glyph IDs will have changed
            var textShaper = request.PageContext.FontManager.ToTextShaper(Style);
            TextShapingResult ??= Shape(textShaper, request.PageContext.FontManager);

            // the layout passes draw nothing: shaping above is all they need (it records the used glyphs)
            if (request.Canvas is FreeCanvas)
                return;

            var glyphRun = TextShapingResult.PositionText(request.StartIndex, request.EndIndex, Style, request.Hyphenated, request.Spacing);

            // a part drawn without width (the hanging spaces of a bidi line) has no background and no lines
            var hasWidth = request.TextSize.Width > 0;

            if (hasWidth && Style.BackgroundColor is { } backgroundColor && backgroundColor != Colors.Transparent)
                request.Canvas.DrawRectangle(new Position(0, request.TotalAscent), new Size(request.TextSize.Width, request.TextSize.Height), backgroundColor);

            if (glyphRun != null)
            {
                // every canvas uses the run only while it draws it
                request.Canvas.DrawText(glyphRun, new Position(0, glyphOffsetY), Style, request.PageContext.FontManager);
                glyphRun.Return();
            }

            // draw underline
            if (hasWidth && (Style.HasUnderline ?? false))
            {
                var underlineOffset = Style.FontPosition == FontPosition.Superscript ? 0 : glyphOffsetY;
                DrawLine(fontMetrics.UnderlinePosition + underlineOffset, fontMetrics.UnderlineThickness);
            }

            // draw stroke
            if (hasWidth && (Style.HasStrikethrough ?? false))
            {
                var strikeoutThickness = fontMetrics.StrikeoutThickness;
                strikeoutThickness *= Style.FontPosition == FontPosition.Normal ? 1f : 0.625f;

                DrawLine(fontMetrics.StrikeoutPosition + glyphOffsetY, strikeoutThickness);
            }

            void DrawLine(float offset, float thickness)
            {
                // the global text style, applied before rendering, always sets the color
                var color = Style.Color ?? throw new InvalidOperationException("The text style has no color.");
                request.Canvas.DrawRectangle(new Position(0, offset), new Size(request.TextSize.Width, thickness), color);
            }

            float GetGlyphOffset()
            {
                var fontSize = Style.Size ?? 12f;

                var offsetFactor = Style.FontPosition switch
                {
                    FontPosition.Normal => 0,
                    FontPosition.Subscript => 0.1f,
                    FontPosition.Superscript => -0.35f,
                    _ => throw new ArgumentOutOfRangeException()
                };

                return fontSize * offsetFactor;
            }
        }
    }
}
