using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using LitoPDF.Drawing;
using LitoPDF.Elements.Text.Calculation;
using LitoPDF.Elements.Text.Items;
using LitoPDF.Infrastructure;
using HarfBuzzSharp;

namespace LitoPDF.Elements.Text
{
    internal class TextBlock : Element, IStateResettable, IContentDirectionAware
    {
        public ContentDirection ContentDirection { get; set; }

        public HorizontalAlignment? Alignment { get; set; }
        public List<ITextBlockItem> Items { get; set; } = new List<ITextBlockItem>();

        /// <summary>The paragraph settings of the text this block belongs to (shared by its blocks), or null.</summary>
        public TextParagraphSettings? Paragraph { get; set; }

        private bool Justify => Paragraph?.Justify ?? false;
        private bool JustifyWithLetterSpacing => Paragraph?.JustifyWithLetterSpacing ?? false;
        private float FirstLineIndent => Paragraph?.FirstLineIndent ?? 0;
        private TextClamp? Clamp => Paragraph?.Clamp;

        public string Text => string.Join(" ", Items.OfType<TextBlockSpan>().Select(x => x.Text));

        // Created by ResetState, which the document generator calls before the first measure.
        private Queue<ITextBlockItem> RenderingQueue { get; set; } = null!;
        private int CurrentElementIndex { get; set; }

        // lines drawn since the start of the text, for the line limit of a clamped text
        private int LinesDrawn { get; set; }

        private bool FontFallbackApplied { get; set; } = false;

        /// <summary>
        /// The paragraph direction comes from the first strong character of the text (UAX #9 rules P2, P3); a text without
        /// one takes <see cref="ContentDirection"/>. Otherwise the content direction is the paragraph direction.
        /// </summary>
        internal bool AutoParagraphDirection { get; set; }

        // the text resolved by the Unicode bidirectional algorithm; null on the fast path (no right-to-left text)
        // (a bool and a byte instead of a nullable enum: a document has a text block per table cell, so every field counts)
        private bool BidiApplied { get; set; }
        private BidiLayout? Bidi { get; set; }
        private byte _resolvedDirection; // 0 none, else 1 + ContentDirection

        private ContentDirection? ResolvedDirection
        {
            get => _resolvedDirection == 0 ? null : (ContentDirection)(_resolvedDirection - 1);
            set => _resolvedDirection = value is { } direction ? (byte)(1 + (int)direction) : (byte)0;
        }

        /// <summary>The direction of the paragraph: the content direction, or the one resolved from the text.</summary>
        private ContentDirection Direction => ResolvedDirection ?? ContentDirection;

        // Line breaking per width and position in the text. Measure and Draw ask for the lines several times per
        // page, with different heights (a table measures a cell against the space left below the rows above it), and every
        // layout pass asks again. The lines do not depend on the height, which only decides how many of them fit, so a
        // cache entry keeps the lines broken so far from one start position at one width and breaks more only when a larger
        // height needs them. Two entries: the start of the text and the latest continuation on a
        // later page. Items with content that depends on the page (page numbers, embedded elements) are never cached.
        private bool CanCacheLines { get; set; }
        private LineCache? StartLines { get; set; }
        private LineCache? ContinuedLines { get; set; }

        /// <summary>
        /// The working objects of one Draw: the items of a line, the drawing request and the widths and spacing of a
        /// justified line. One set per thread, taken by a Draw and given back when it ends (an element embedded in the text
        /// draws its own text blocks meanwhile and takes a new set), holding no reference between draws: per block they would
        /// stay alive with the element tree of the whole document.
        /// </summary>
        private sealed class DrawScratch
        {
            public readonly List<TextLineElement> LineItems = new();
            public readonly List<BidiLayout.HangingSpaces> Hanging = new();
            public TextDrawingRequest? Request;
            public float[] ItemWidths = new float[4];
            public GlyphSpacing[] ItemSpacing = new GlyphSpacing[4];

            /// <summary>The last item with visible content of the justified line (letter spacing goes between items up to it).</summary>
            public int LastContentItem;

            public void EnsureCapacity(int count)
            {
                if (ItemWidths.Length >= count)
                    return;

                ItemWidths = new float[Math.Max(count, ItemWidths.Length * 2)];
                ItemSpacing = new GlyphSpacing[ItemWidths.Length];
            }
        }

        [ThreadStatic]
        private static DrawScratch? _drawScratch;

        /// <summary>The lines that fit into the space, from the current position in the text.</summary>
        private ReadOnlySpan<TextLine> GetLines(float availableWidth, float availableHeight)
        {
            var limit = LineLimit(availableWidth);

            if (limit <= 0)
                return ReadOnlySpan<TextLine>.Empty;

            if (!CanCacheLines)
                return CollectionsMarshal.AsSpan(DivideTextItemsIntoLines(availableWidth, availableHeight, limit));

            var atStart = CurrentElementIndex == 0 && RenderingQueue.Count == Items.Count;
            var cache = atStart ? StartLines : ContinuedLines;

            if (cache == null || cache.Width != availableWidth || cache.ElementIndex != CurrentElementIndex || cache.QueueCount != RenderingQueue.Count || cache.Limit != limit)
            {
                cache = new LineCache(availableWidth, CurrentElementIndex, RenderingQueue.Count, Items.Count - RenderingQueue.Count, limit);

                if (atStart)
                    StartLines = cache;
                else
                    ContinuedLines = cache;
            }

            return cache.Fit(this, availableHeight);
        }

        /// <summary>How many more lines this block may show at a width: unlimited unless the text is clamped.</summary>
        private int LineLimit(float width) => Clamp == null ? int.MaxValue : Clamp.AllowanceAt(this, width) - LinesDrawn;

        /// <summary>Drops the cached lines: after font subsetting the glyphs and their widths have changed.</summary>
        internal void ClearLineCache()
        {
            StartLines = null;
            ContinuedLines = null;
            Clamp?.Clear();
        }

        /// <summary>Drops the lines and the shaping results of the spans; they are computed again when needed.</summary>
        private void ReleaseLayout()
        {
            ClearLineCache();

            foreach (var item in Items)
            {
                if (item is TextBlockSpan span)
                    span.ClearTextShapingResult();
            }

            // the ellipsis spans are shared by the blocks of the text: one drawn again later shapes its ellipsis again
            if (Clamp is { EllipsisSpans: { } ellipsisSpans })
            {
                foreach (var span in ellipsisSpans)
                    span.ClearTextShapingResult();
            }
        }

        public void ResetState()
        {
            ApplyFontFallback();
            ApplyBidi();
            InitializeQueue();
            CurrentElementIndex = 0;
            LinesDrawn = 0;

            CanCacheLines = true;
            foreach (var item in Items)
            {
                if (item is TextBlockPageNumber || item is not TextBlockSpan)
                    CanCacheLines = false;
            }

            void InitializeQueue()
            {
                // sized and filled by index: the queue's IEnumerable constructor copies the list through an enumerator
                // into a temporary array, which cost several percent of a long table export
                // ReSharper disable once ConditionIsAlwaysTrueOrFalseAccordingToNullableAPIContract
                if (RenderingQueue == null)
                    RenderingQueue = new Queue<ITextBlockItem>(Items.Count);
                else
                    RenderingQueue.Clear();

                foreach (var item in Items)
                    RenderingQueue.Enqueue(item);
            }

            void ApplyFontFallback()
            {
                if (FontFallbackApplied)
                    return;

                // a new list only when a span is split: nearly every text has all its characters in its font
                if (Items.NeedsFontFallback(PageContext))
                    Items = Items.ApplyFontFallback(PageContext).ToList();
                FontFallbackApplied = true;
            }

            void ApplyBidi()
            {
                if (BidiApplied)
                    return;

                BidiApplied = true;

                // the fast path: text without right-to-left characters and bidi controls is laid out as before
                if (BidiLayout.IsNeeded(Items))
                {
                    Bidi = BidiLayout.Resolve(Items, ContentDirection, AutoParagraphDirection, out var items);
                    Items = items;
                    ResolvedDirection = Bidi.ParagraphLevel == 1 ? ContentDirection.RightToLeft : ContentDirection.LeftToRight;
                }
                else if (AutoParagraphDirection)
                {
                    ResolvedDirection = BidiLayout.FirstStrongDirectionWithoutBidi(Items);
                }

                // after both splits (by font, then by direction): the pieces of a span break as its whole text would
                SetContextBreaks();
            }
        }

        /// <summary>
        /// Gives every piece of a span split by font or direction (consecutive spans linked by
        /// <see cref="TextBlockSpan.ContinuesInNextItem"/>) the UAX #14 opportunities of the whole span text
        /// (<see cref="TextBlockSpan.ContextBreaks"/>). Text that was not split costs one pass over its items.
        /// </summary>
        private void SetContextBreaks()
        {
            for (var start = 0; start < Items.Count; start++)
            {
                if (Items[start] is not TextBlockSpan { ContinuesInNextItem: true } || start + 1 >= Items.Count || Items[start + 1] is not TextBlockSpan)
                    continue;

                // the pieces start .. end form one span text
                var end = start + 1;

                while (end + 1 < Items.Count && Items[end] is TextBlockSpan { ContinuesInNextItem: true } && Items[end + 1] is TextBlockSpan)
                    end++;

                var text = new StringBuilder();

                for (var i = start; i <= end; i++)
                    text.Append(((TextBlockSpan)Items[i]).Text);

                var breaks = new byte[text.Length];
                LineBreaking.FindBreaks(text.ToString(), breaks);

                var offset = 0;

                for (var i = start; i <= end; i++)
                {
                    var piece = (TextBlockSpan)Items[i];
                    piece.ContextBreaks = breaks.AsSpan(offset, piece.Text.Length).ToArray();
                    offset += piece.Text.Length;
                }

                start = end;
            }
        }

        void SetDefaultAlignment()
        {
            if (Alignment.HasValue)
                return;

            Alignment = Direction == ContentDirection.LeftToRight
                ? HorizontalAlignment.Left
                : HorizontalAlignment.Right;
        }

        internal override SpacePlan Measure(Size availableSpace)
        {
            SetDefaultAlignment();

            if (RenderingQueue.Count == 0)
                return SpacePlan.FullRender(Size.Zero);

            // a clamped text whose earlier paragraphs used up the line limit shows nothing
            if (Clamp != null && LineLimit(availableSpace.Width) <= 0)
                return SpacePlan.FullRender(Size.Zero);

            var lines = GetLines(availableSpace.Width, availableSpace.Height);

            if (lines.Length == 0)
                return SpacePlan.Wrap();

            var width = 0f;
            var height = 0f;
            var fullyRenderedItemsCount = 0;

            foreach (var line in lines)
            {
                width = Math.Max(width, line.Width + line.Indent);
                height += line.LineHeight;
                fullyRenderedItemsCount += CountFinishedItems(line);
            }

            if (width > availableSpace.Width + Size.Epsilon || height > availableSpace.Height + Size.Epsilon)
                return SpacePlan.Wrap();

            if (fullyRenderedItemsCount == RenderingQueue.Count || lines[lines.Length - 1].Clamped)
                return SpacePlan.FullRender(width, height);

            return SpacePlan.PartialRender(width, height);
        }

        // An item ends in exactly one line element, the one with the last measurement.
        private static int CountFinishedItems(TextLine line)
        {
            var count = 0;

            foreach (var element in line.Elements)
            {
                if (element.Measurement.IsLast)
                    count++;
            }

            return count;
        }

        internal override void Draw(Size availableSpace)
        {
            SetDefaultAlignment();

            if (Clamp != null && RenderingQueue.Count > 0 && LineLimit(availableSpace.Width) <= 0)
            {
                // the line limit was reached by the paragraphs before: this one is done without a line
                RenderingQueue.Clear();
                FinishDrawing();
                return;
            }

            var lines = GetLines(availableSpace.Width, availableSpace.Height);

            if (lines.Length == 0)
                return;

            // tagged PDF: a text block is a paragraph, continued on the next page by the same element
            var structure = Pdf.PdfDocumentCanvas.StructureOf(Canvas);
            var opened = structure != null && structure.Begin(this, Pdf.Tagging.StructureType.P);

            // the working objects of this draw (see DrawScratch); one request for every item: the items read it while
            // they draw and keep nothing of it
            var scratch = _drawScratch ?? new DrawScratch();
            _drawScratch = null;

            var textDrawingRequest = scratch.Request ??= new TextDrawingRequest
            {
                Canvas = Canvas,
                PageContext = PageContext
            };

            textDrawingRequest.Canvas = Canvas;
            textDrawingRequest.PageContext = PageContext;

            var lineItems = scratch.LineItems;
            var topOffset = 0f;
            foreach (var line in lines)
            {
                lineItems.Clear();
                foreach (var element in line.Elements)
                {
                    if (element.Measurement.Width > 0.0)
                        lineItems.Add(element);
                }

                var indent = line.Indent;
                var lineSpace = availableSpace.Width - indent;

                // bidi text (UAX #9): trailing spaces hang (L1) and are not drawn, before the free space is measured
                Bidi?.TrimLineEnd(lineItems, PageContext.FontManager);

                // per item: the width it is drawn with and the extra space a justified line puts into it (counted per item,
                // so it does not depend on the order in which the items are placed)
                var justified = Justify && lineItems.Count > 0 && !line.Clamped && !EndsText(line) && Distribute(lineItems, lineSpace, scratch);
                var itemWidths = justified ? scratch.ItemWidths.AsSpan(0, lineItems.Count) : ReadOnlySpan<float>.Empty;

                // bidi text: the items take their visual places (L2) with their widths in the line, justified ones widened;
                // they are still drawn in logical order, so the content stream keeps the reading order
                var bidiLineWidth = 0f;
                var bidiPositions = Bidi?.ArrangeLine(lineItems, itemWidths, out bidiLineWidth);
                var leftOffset = Direction == ContentDirection.LeftToRight ? indent : 0f;

                // alignment applies to the whole line, not to each span separately; a justified line starts at the start
                var lineOffset = justified ? StartOffset(lineItems) : GetLineAlignmentOffset(lineItems, lineSpace);

                // right to left: the items of a left-to-right run keep their reading order inside the run
                var distancesFromRight = bidiPositions == null && Direction == ContentDirection.RightToLeft
                    ? RightToLeftLineLayout.GetDistancesFromRightEdge(lineItems, itemWidths)
                    : null;
                var itemIndex = 0;

                foreach (var item in lineItems)
                {
                    var itemOffset = lineOffset;
                    var drawnWidth = justified ? DrawnWidth(scratch, itemIndex) : item.Measurement.Width;
                    var advance = justified ? scratch.ItemWidths[itemIndex] : item.Measurement.Width;

                    textDrawingRequest.StartIndex = item.Measurement.StartIndex;
                    textDrawingRequest.EndIndex = item.Measurement.EndIndex;
                    textDrawingRequest.Hyphenated = item.Measurement.Hyphenated;
                    textDrawingRequest.TextSize = new Size(drawnWidth, line.LineHeight);
                    textDrawingRequest.TotalAscent = line.Ascent;
                    textDrawingRequest.Spacing = justified ? scratch.ItemSpacing[itemIndex] : default;

                    // a bidi line is placed from its left end: after the indent, or for a right-to-left paragraph where a
                    // line placed from the right edge (before the indent) begins
                    var canvasOffset = bidiPositions != null
                        ? new Position((Direction == ContentDirection.RightToLeft ? availableSpace.Width - indent - bidiLineWidth : indent) + bidiPositions[itemIndex] + itemOffset, topOffset - line.Ascent)
                        : Direction == ContentDirection.LeftToRight
                        ? new Position(leftOffset + itemOffset, topOffset - line.Ascent)
                        : new Position(availableSpace.Width - indent - distancesFromRight![itemIndex] - drawnWidth + itemOffset, topOffset - line.Ascent);
                    itemIndex++;

                    Canvas.Translate(canvasOffset);
                    item.Item.Draw(textDrawingRequest);
                    Canvas.Translate(canvasOffset.Reverse());

                    leftOffset += advance;
                }

                // bidi text: the spaces where the line breaks hang at its visual end (L1) and take no room, but they are
                // drawn (invisible glyphs, after the line's other items in the content stream), so text extraction and copy
                // separate the last word of the line from the first word of the next one, as in left-to-right text
                if (bidiPositions != null)
                {
                    var lineLeft = (Direction == ContentDirection.RightToLeft ? availableSpace.Width - indent - bidiLineWidth : indent) + lineOffset;
                    DrawHangingSpaces(line, lineLeft, lineLeft + bidiLineWidth, topOffset, textDrawingRequest, scratch.Hanging);
                }

                topOffset += line.LineHeight;
            }

            // give the working objects back without references to this document
            textDrawingRequest.Spacing = default;
            textDrawingRequest.Canvas = null!;
            textDrawingRequest.PageContext = null!;
            lineItems.Clear();
            _drawScratch = scratch;

            if (opened)
                structure!.End();

            LinesDrawn += lines.Length;

            if (lines[lines.Length - 1].Clamped)
            {
                // the ellipsis ends the text: nothing of it is drawn after this line
                RenderingQueue.Clear();
            }
            else
            {
                var finishedItems = 0;
                foreach (var line in lines)
                    finishedItems += CountFinishedItems(line);

                for (var i = 0; i < finishedItems; i++)
                    RenderingQueue.Dequeue();

                var lastLineElements = lines[lines.Length - 1].Elements;
                var lastElementMeasurement = lastLineElements[lastLineElements.Count - 1].Measurement;
                CurrentElementIndex = lastElementMeasurement.IsLast ? 0 : lastElementMeasurement.NextIndex;
            }

            if (RenderingQueue.Count == 0)
                FinishDrawing();

            float GetLineAlignmentOffset(List<TextLineElement> lineItems, float lineSpace)
            {
                if (lineItems.Count == 0)
                    return 0;

                // the free space is a property of the whole line (the width of all its items), so every item of the
                // line moves by the same offset. Widths are advance widths (pen positions), as in typesetting: a line
                // starts where its first glyph's origin is and ends after the last glyph's advance, whatever the side
                // bearings of these glyphs are, so text aligned left, centred or right lines up with other text and
                // boxes by the font's design, not by its ink. Only a span with RemoveExtents measures its ink, and is
                // moved by its first glyph's left side bearing to place the ink where its measured width begins.
                var firstGlyphBearing = InkBearing(lineItems[0]);

                var lineWidth = 0f;
                foreach (var lineItem in lineItems)
                    lineWidth += lineItem.Measurement.Width;

                var emptySpace = lineSpace - lineWidth;

                // left to right the items are placed from the left edge, right to left from the right edge: the offset
                // moves the line from there
                var offset = Alignment switch
                {
                    HorizontalAlignment.Left => Direction == ContentDirection.LeftToRight ? 0 : -emptySpace,
                    HorizontalAlignment.Right => Direction == ContentDirection.LeftToRight ? emptySpace : 0,
                    HorizontalAlignment.Center => Direction == ContentDirection.LeftToRight ? emptySpace / 2 : -emptySpace / 2,
                    _ => 0
                };

                return offset - firstGlyphBearing;
            }

            static float StartOffset(List<TextLineElement> lineItems) => -InkBearing(lineItems[0]);

            static float InkBearing(TextLineElement element) =>
                element.Item is TextBlockSpan { Style.RemoveExtents: true } ? element.Measurement.FirstGlyphBearing : 0;
        }

        /// <summary>
        /// Draws the hanging spaces of a bidi line (<see cref="BidiLayout.CollectHangingSpaces"/>) beyond its visual end: left
        /// of <paramref name="lineLeft"/> in a right-to-left paragraph, right of <paramref name="lineRight"/> otherwise.
        /// </summary>
        private void DrawHangingSpaces(TextLine line, float lineLeft, float lineRight, float topOffset, TextDrawingRequest request, List<BidiLayout.HangingSpaces> hanging)
        {
            hanging.Clear();
            BidiLayout.CollectHangingSpaces(line, hanging);

            var x = Direction == ContentDirection.RightToLeft ? lineLeft : lineRight;

            foreach (var spaces in hanging)
            {
                if (Direction == ContentDirection.RightToLeft)
                    x -= spaces.Width;

                request.StartIndex = spaces.StartIndex;
                request.EndIndex = spaces.EndIndex;
                request.Hyphenated = false;
                request.TextSize = new Size(0, line.LineHeight);
                request.TotalAscent = line.Ascent;
                request.Spacing = default;

                var offset = new Position(x, topOffset - line.Ascent);
                Canvas.Translate(offset);
                spaces.Span.Draw(request);
                Canvas.Translate(offset.Reverse());

                if (Direction != ContentDirection.RightToLeft)
                    x += spaces.Width;
            }

            hanging.Clear();
        }

        /// <summary>
        /// Drawn completely: the shaped glyphs and the lines are not needed until the text is drawn again (the next pass, a
        /// repeated page header or table header), which shapes it again with the same result. So a pass holds the layout
        /// only of the text still to be drawn, not of every page done; memory stays flat however long the document is. A font
        /// subset callback needs the glyphs of the whole first pass.
        /// </summary>
        private void FinishDrawing()
        {
            ResetState();

            if (!PageContext.FontManager.HasSubsetCallback)
                ReleaseLayout();
        }

        /// <summary>Whether the line ends the paragraph (its last item ends in it): such a line is not justified.</summary>
        private bool EndsText(TextLine line)
        {
            var last = line.Elements[line.Elements.Count - 1];
            return last.Measurement.IsLast && ReferenceEquals(last.Item, Items[Items.Count - 1]);
        }

        // the width an item is drawn with: its advance in the line without the letter spacing after it
        private static float DrawnWidth(DrawScratch scratch, int index) =>
            scratch.ItemWidths[index] - scratch.ItemSpacing[index].LetterSpacing * (index < scratch.LastContentItem ? 1 : 0);

        /// <summary>
        /// Spreads the free space of a line over its spaces between words (or, with <see cref="JustifyWithLetterSpacing"/>
        /// and no such space, over the gaps between its glyph clusters) and fills the scratch's item widths (each item's
        /// advance in the line) and item spacing. False when there is nothing to spread (no free space, no
        /// opportunity): the line is then aligned as usual. Spaces that lead or trail the line are not widened, and
        /// trailing ones do not count against the width.
        /// </summary>
        private bool Distribute(List<TextLineElement> lineItems, float lineSpace, DrawScratch scratch)
        {
            var count = lineItems.Count;
            scratch.EnsureCapacity(count);

            var widths = scratch.ItemWidths;
            var spacing = scratch.ItemSpacing;

            // spaces of each item: how many, how many lead and trail it; the first and the last item with other content
            var firstContent = -1;
            var lastContent = -1;
            var lineWidth = 0f;

            for (var i = 0; i < count; i++)
            {
                var measurement = lineItems[i].Measurement;
                lineWidth += measurement.Width;

                var allSpaces = false;

                if (lineItems[i].Item is TextBlockSpan span)
                {
                    var spaces = span.CountSpaces(measurement, out _, out _, out _);
                    allSpaces = spaces > 0 && spaces == measurement.EndIndex - measurement.StartIndex + 1;
                }

                if (!allSpaces)
                {
                    if (firstContent < 0)
                        firstContent = i;

                    lastContent = i;
                }
            }

            if (lastContent < 0)
                return false;

            // the spaces that may widen: between the first and the last visible content of the line
            var opportunities = 0;
            var trailingWidth = 0f;

            for (var i = 0; i < count; i++)
            {
                var measurement = lineItems[i].Measurement;
                var expandFrom = measurement.StartIndex;
                var expandTo = measurement.EndIndex;
                var expandable = 0;

                if (i >= firstContent && i <= lastContent && lineItems[i].Item is TextBlockSpan span)
                {
                    var spaces = span.CountSpaces(measurement, out var leading, out var trailing, out var trailingSpaceWidth);
                    expandable = spaces;

                    if (i == firstContent)
                    {
                        expandable -= leading;
                        expandFrom += leading;
                    }

                    if (i == lastContent)
                    {
                        expandable -= trailing;
                        expandTo -= trailing;
                        trailingWidth += trailingSpaceWidth;
                    }
                }
                else if (i > lastContent)
                {
                    trailingWidth += measurement.Width;
                }

                opportunities += Math.Max(expandable, 0);
                spacing[i] = new GlyphSpacing(expandable, expandFrom, expandTo, 0);
            }

            var freeSpace = lineSpace - (lineWidth - trailingWidth);

            if (freeSpace <= Size.Epsilon)
                return false;

            if (opportunities > 0)
            {
                var extra = freeSpace / opportunities;

                for (var i = 0; i < count; i++)
                {
                    var expandable = (int)spacing[i].WordSpacing;
                    widths[i] = lineItems[i].Measurement.Width + expandable * extra;
                    spacing[i] = expandable > 0 ? spacing[i] with { WordSpacing = extra } : default;
                }

                scratch.LastContentItem = lastContent;
                return true;
            }

            if (!JustifyWithLetterSpacing)
                return false;

            // no space between words: letter spacing between the glyph clusters, and between the items of the line
            var gaps = 0;

            for (var i = firstContent; i <= lastContent; i++)
            {
                var measurement = lineItems[i].Measurement;

                if (lineItems[i].Item is TextBlockSpan span)
                {
                    span.CountSpaces(measurement, out _, out var trailing, out _);
                    gaps += span.CountClusterGaps(measurement.StartIndex, measurement.EndIndex - (i == lastContent ? trailing : 0));
                }

                if (i < lastContent)
                    gaps++;
            }

            if (gaps == 0)
                return false;

            var letterExtra = freeSpace / gaps;

            for (var i = 0; i < count; i++)
            {
                var measurement = lineItems[i].Measurement;
                var itemGaps = 0;
                var trailing = 0;

                if (i >= firstContent && i <= lastContent && lineItems[i].Item is TextBlockSpan span)
                {
                    span.CountSpaces(measurement, out _, out trailing, out _);
                    itemGaps = span.CountClusterGaps(measurement.StartIndex, measurement.EndIndex - (i == lastContent ? trailing : 0));
                }

                var inContent = i >= firstContent && i <= lastContent;
                widths[i] = measurement.Width + itemGaps * letterExtra + (inContent && i < lastContent ? letterExtra : 0);
                spacing[i] = inContent ? new GlyphSpacing(0, measurement.StartIndex, measurement.EndIndex, letterExtra) : default;
            }

            scratch.LastContentItem = lastContent;
            return true;
        }

        public List<TextLine> DivideTextItemsIntoLines(float availableWidth, float availableHeight) =>
            DivideTextItemsIntoLines(availableWidth, availableHeight, LineLimit(availableWidth));

        private List<TextLine> DivideTextItemsIntoLines(float availableWidth, float availableHeight, int limit)
        {
            // the rendering queue holds the tail of Items, in order: walk it by index instead of copying it
            var nextItem = Items.Count - RenderingQueue.Count;
            var currentItemIndex = CurrentElementIndex;
            var currentHeight = 0f;
            var lines = new List<TextLine>();

            var request = NewMeasurementRequest();

            while (NextLine(availableWidth, request, ref nextItem, ref currentItemIndex, lines.Count, limit) is { } line)
            {
                if (currentHeight + line.LineHeight > availableHeight + Size.Epsilon)
                    break;

                currentHeight += line.LineHeight;
                lines.Add(line);
            }

            return lines;
        }

        /// <summary>
        /// The next line of a text that may show at most <paramref name="limit"/> lines from the current position, of which
        /// <paramref name="lineNumber"/> are broken already: the last allowed line ends with the ellipsis when text follows.
        /// </summary>
        private TextLine? NextLine(float availableWidth, TextMeasurementRequest request, ref int nextItem, ref int currentItemIndex, int lineNumber, int limit)
        {
            if (lineNumber >= limit)
                return null;

            var lineStartItem = nextItem;
            var lineStartIndex = currentItemIndex;
            var line = BreakLine(availableWidth, request, ref nextItem, ref currentItemIndex);

            if (line == null || Clamp == null || lineNumber != limit - 1)
                return line;

            if (nextItem >= Items.Count && !Clamp.HasContentAfter(this))
                return line;

            // the text goes on after the last line it may show: end that line with the ellipsis
            nextItem = Items.Count;
            currentItemIndex = 0;
            return TruncatedLine(availableWidth, request, lineStartItem, lineStartIndex, line);
        }

        /// <summary>
        /// The line from the given position broken again in the width left beside the ellipsis (at a break opportunity, a
        /// word wider than that is cut between clusters), followed by the ellipsis in the style of the line's last span.
        /// </summary>
        private TextLine TruncatedLine(float availableWidth, TextMeasurementRequest request, int startItem, int startIndex, TextLine fullLine)
        {
            var ellipsis = EllipsisSpan(StyleOfLastSpan(fullLine));

            request.Canvas = Canvas;
            request.PageContext = PageContext;
            request.StartIndex = 0;
            request.AvailableWidth = float.PositiveInfinity;
            request.IsFirstElementInBlock = false;
            request.IsFirstElementInLine = false;

            var ellipsisMeasurement = ellipsis.Measure(request)
                ?? throw new InvalidOperationException("The ellipsis of a clamped text cannot be measured.");

            var nextItem = startItem;
            var index = startIndex;
            var line = BreakLine(availableWidth - ellipsisMeasurement.Width, request, ref nextItem, ref index);

            var elements = line?.Elements ?? new List<TextLineElement>(1);
            elements.Add(new TextLineElement { Item = ellipsis, Measurement = ellipsisMeasurement });

            var result = TextLine.From(elements);
            result.Indent = fullLine.Indent;
            result.Clamped = true;
            return result;
        }

        private TextStyle StyleOfLastSpan(TextLine line)
        {
            for (var i = line.Elements.Count - 1; i >= 0; i--)
            {
                if (line.Elements[i].Item is TextBlockSpan span)
                    return span.Style;
            }

            for (var i = Items.Count - 1; i >= 0; i--)
            {
                if (Items[i] is TextBlockSpan span)
                    return span.Style;
            }

            return TextStyle.LibraryDefault;
        }

        /// <summary>The first character of <paramref name="text"/> the font of <paramref name="style"/> lacks, or null.</summary>
        private int? FirstMissing(TextStyle style, string text)
        {
            var fontManager = PageContext.FontManager;
            var font = fontManager.ToFont(style);

            for (var i = 0; i < text.Length; i++)
            {
                var codepoint = text.ConvertToUtf32IfValid(ref i);

                if (!fontManager.ContainsGlyph(font, codepoint))
                    return codepoint;
            }

            return null;
        }

        private TextBlockSpan EllipsisSpan(TextStyle style)
        {
            var text = Clamp!.Ellipsis;
            var fontManager = PageContext.FontManager;

            if (FirstMissing(style, text) is { } missing)
            {
                // the ellipsis character only when the font has it, three full stops otherwise; a font with neither (a
                // font of one script, as a Hebrew or Arabic font drawing the fallback piece of a span) gives way to the
                // first font that has the ellipsis, as the automatic font fallback would choose it
                if (text == "…" && FirstMissing(style, "...") == null)
                    text = "...";
                else if (FontFallback.StyleWithGlyph(style, fontManager, PageContext.Settings.AutomaticFontFallback, missing) is { } other)
                    style = other;
            }

            var spans = Clamp.EllipsisSpans;

            foreach (var existing in spans)
            {
                if (existing.Text == text && existing.Style == style)
                    return existing;
            }

            var span = new TextBlockSpan { Text = text, Style = style };
            spans.Add(span);
            return span;
        }

        /// <summary>The number of lines of this block from its start at a width, counted up to <paramref name="cap"/>.</summary>
        internal int CountLinesFromStart(float width, int cap)
        {
            var nextItem = 0;
            var index = 0;
            var count = 0;
            var request = NewMeasurementRequest();

            while (count < cap && BreakLine(width, request, ref nextItem, ref index) != null)
                count++;

            return count;
        }

        /// <summary>
        /// The next line from the item <paramref name="nextItem"/> at the glyph <paramref name="currentItemIndex"/>, both moved
        /// past it; null at the end of the text or when the next item does not fit even into an empty line.
        /// </summary>
        private TextLine? BreakLine(float availableWidth, TextMeasurementRequest measurementRequest, ref int nextItem, ref int currentItemIndex)
        {
            if (nextItem >= Items.Count)
                return null;

            var firstItem = Items[0];

            // the first line of the paragraph starts after the indent
            var indent = nextItem == 0 && currentItemIndex == 0 ? FirstLineIndent : 0;
            var currentWidth = indent;

            // most lines hold one item (a table cell, a label): size the list for at most the items left, up to 4
            var currentLineElements = new List<TextLineElement>(Math.Min(Items.Count - nextItem, 4));

            // the request is shared by all measurements: an item reads it while it measures and keeps nothing of it
            measurementRequest.Canvas = Canvas;
            measurementRequest.PageContext = PageContext;

            while (true)
            {
                if (nextItem >= Items.Count)
                    break;

                var currentElement = Items[nextItem];

                measurementRequest.StartIndex = currentItemIndex;
                measurementRequest.AvailableWidth = availableWidth - currentWidth;
                measurementRequest.IsFirstElementInBlock = currentElement == firstItem;
                measurementRequest.IsFirstElementInLine = currentLineElements.Count == 0;

                var measurementResponse = currentElement.Measure(measurementRequest);

                if (measurementResponse == null)
                {
                    KeepSplitSpansTogether(currentLineElements, ref nextItem, ref currentItemIndex);
                    break;
                }

                currentLineElements.Add(new TextLineElement
                {
                    Item = currentElement,
                    Measurement = measurementResponse
                });

                currentWidth += measurementResponse.Width;
                currentItemIndex = measurementResponse.NextIndex;

                if (!measurementResponse.IsLast)
                    break;

                currentItemIndex = 0;
                nextItem++;
            }

            if (currentLineElements.Count == 0)
                return null;

            var line = TextLine.From(currentLineElements);
            line.Indent = indent;
            return line;
        }

        /// <summary>
        /// The next item goes to the next line. When the items before it are pieces of the same span, split by font or
        /// direction where the text has no break opportunity (e.g. "(" in one font before a word in another), they go with
        /// it, so the line does not break inside a word. Only pieces that start in this line move; at least one element stays.
        /// </summary>
        private void KeepSplitSpansTogether(List<TextLineElement> lineElements, ref int nextItem, ref int currentItemIndex)
        {
            while (lineElements.Count > 1 && nextItem > 0)
            {
                var last = lineElements[lineElements.Count - 1];

                if (last.Item is not TextBlockSpan { ContinuesInNextItem: true } || Items[nextItem] is not TextBlockSpan
                    || last.Measurement.StartIndex != 0 || !last.Measurement.IsLast || IsBreakBeforeItem(nextItem))
                {
                    return;
                }

                lineElements.RemoveAt(lineElements.Count - 1);
                nextItem--;
                currentItemIndex = 0;
            }
        }

        /// <summary>
        /// Whether a line may break between the span <paramref name="index"/> - 1 and the span <paramref name="index"/>, pieces
        /// of one span split by font or direction: always next to a space (a break after the leading spaces of the next piece
        /// is the same line end, its spaces are skipped at the start of a line), else by the line breaking algorithm over the
        /// whole span text (<see cref="TextBlockSpan.ContextBreaks"/>: "15" and "/12/2026" in two fonts stay one number).
        /// </summary>
        private bool IsBreakBeforeItem(int index)
        {
            var before = ((TextBlockSpan)Items[index - 1]).Text;
            var next = (TextBlockSpan)Items[index];
            var after = next.Text;

            if (before.Length == 0 || after.Length == 0 || before[^1] == ' ' || after[0] == ' ')
                return true;

            return next.ContextBreaks is not { } breaks || breaks[0] != LineBreaking.NoBreak;
        }
        private TextMeasurementRequest NewMeasurementRequest() => new() { Canvas = Canvas, PageContext = PageContext };

        /// <summary>
        /// The lines of a text from one start position at one width, broken lazily: as many as the largest height asked for
        /// so far needs (and the first one that did not fit), at most <see cref="Limit"/>. <see cref="Fit"/> returns the same
        /// lines, in the same order and with the same height sums, as breaking the text anew for that height.
        /// </summary>
        private sealed class LineCache(float width, int elementIndex, int queueCount, int nextItem, int limit)
        {
            public float Width { get; } = width;
            public int ElementIndex { get; } = elementIndex;
            public int QueueCount { get; } = queueCount;
            public int Limit { get; } = limit;

            private readonly List<TextLine> _lines = [];
            private int _nextItem = nextItem;
            private int _itemIndex = elementIndex;
            private bool _ended;
            private TextMeasurementRequest? _request;

            public ReadOnlySpan<TextLine> Fit(TextBlock block, float availableHeight)
            {
                var height = 0f;
                var count = 0;

                while (true)
                {
                    if (count == _lines.Count)
                    {
                        if (_ended)
                            break;

                        _request ??= block.NewMeasurementRequest();

                        if (block.NextLine(Width, _request, ref _nextItem, ref _itemIndex, _lines.Count, Limit) is not { } next)
                        {
                            _ended = true;
                            break;
                        }

                        _lines.Add(next);
                    }

                    var line = _lines[count];

                    if (height + line.LineHeight > availableHeight + Size.Epsilon)
                        break;

                    height += line.LineHeight;
                    count++;
                }

                return CollectionsMarshal.AsSpan(_lines)[..count];
            }
        }
    }
}
