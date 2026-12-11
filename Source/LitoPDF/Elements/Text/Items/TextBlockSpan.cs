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
        private ushort? SpaceCodepoint { get; set; }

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
            SpaceCodepoint = null;
            HasCachedMeasurement = false;
            CachedMeasurement = null;
            MeasureCache = null;
            UsedGlyphs = null;
        }

        private TextShapingResult Shape(TextShaper textShaper, DocumentSpecificFontManager fontManager)
        {
            var result = textShaper.Shape(Text);

            if (fontManager.HasSubsetCallback)
            {
                UsedGlyphs ??= new HashSet<uint>();

                for (var i = 0; i < result.Length; i++)
                    UsedGlyphs.Add(result[i].Codepoint);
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
            SpaceCodepoint = textShaper.SpaceGlyph;

            var startIndex = request.StartIndex;

            // if the element is the first one within the line,
            // ignore leading spaces
            if (request is { IsFirstElementInBlock: false, IsFirstElementInLine: true })
            {
                while (startIndex < TextShapingResult.Length && TextShapingResult[startIndex].Codepoint == SpaceCodepoint)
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

            // break text only on spaces
            var wrappedText = WrapText(startIndex, endIndex, request.IsFirstElementInLine);

            if (wrappedText == null)
                return null;

            // measure final text
            var width = TextShapingResult.MeasureWidth(startIndex, wrappedText.Value.endIndex);

            var result = new TextMeasurementResult
            {
                Width = width.Width,
                FirstGlyphBearing = width.FirstGlyphBearing,
                LastGlyphBearing = width.LastGlyphBearing,
                Ascent = fontMetrics.Ascent,
                Descent = fontMetrics.Descent,

                LineHeight = Style.LineHeight ?? 1,

                StartIndex = startIndex,
                EndIndex = wrappedText.Value.endIndex,
                NextIndex = wrappedText.Value.nextIndex,
                TotalIndex = TextShapingResult.Length - 1
            };

            if (Style.RemoveExtents == true)
            {
                result.Width = width.Width - width.FirstGlyphBearing - width.LastGlyphBearing;
            }

            return result;
        }

        // TODO: consider introducing text wrapping abstraction (basic, english-like, asian-like)
        private (int endIndex, int nextIndex)? WrapText(int startIndex, int endIndex, bool isFirstElementInLine)
        {
            // textLength - length of the part of the text that fits in available width (creating a line)

            // called only after MeasureWithoutCache has shaped the text
            if (TextShapingResult == null)
                throw new InvalidOperationException("The text has not been shaped.");

            // entire text fits, no need to wrap
            if (endIndex == TextShapingResult.Length - 1)
                return (endIndex, endIndex);

            // breaking anywhere
            if (Style.WrapAnywhere ?? false)
                return (endIndex, endIndex + 1);

            // current line ends at word, next character is space, perfect place to wrap
            if (TextShapingResult[endIndex].Codepoint != SpaceCodepoint && TextShapingResult[endIndex + 1].Codepoint == SpaceCodepoint)
                return (endIndex, endIndex + 2);

            // find last space within the available text to wrap
            var lastSpaceIndex = endIndex;

            while (lastSpaceIndex >= startIndex)
            {
                if (TextShapingResult[lastSpaceIndex].Codepoint == SpaceCodepoint)
                    break;

                lastSpaceIndex--;
            }

            // text contains space that can be used to wrap
            if (lastSpaceIndex > 1 && lastSpaceIndex >= startIndex)
                return (lastSpaceIndex - 1, lastSpaceIndex + 1);

            // there is no available space to wrap text
            // if the item is first within the line, perform safe mode and chop the word
            // otherwise, move the item into the next line
            return isFirstElementInLine ? (endIndex, endIndex + 1) : null;
        }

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

            var glyphRun = TextShapingResult.PositionText(request.StartIndex, request.EndIndex, Style);

            if (Style.BackgroundColor is { } backgroundColor && backgroundColor != Colors.Transparent)
                request.Canvas.DrawRectangle(new Position(0, request.TotalAscent), new Size(request.TextSize.Width, request.TextSize.Height), backgroundColor);

            if (glyphRun != null)
            {
                // every canvas uses the run only while it draws it
                request.Canvas.DrawText(glyphRun, new Position(0, glyphOffsetY), Style, request.PageContext.FontManager);
                glyphRun.Return();
            }

            // draw underline
            if (Style.HasUnderline ?? false)
            {
                var underlineOffset = Style.FontPosition == FontPosition.Superscript ? 0 : glyphOffsetY;
                DrawLine(fontMetrics.UnderlinePosition + underlineOffset, fontMetrics.UnderlineThickness);
            }

            // draw stroke
            if (Style.HasStrikethrough ?? false)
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
