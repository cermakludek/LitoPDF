using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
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

        public string Text => string.Join(" ", Items.OfType<TextBlockSpan>().Select(x => x.Text));

        // Created by ResetState, which the document generator calls before the first measure.
        private Queue<ITextBlockItem> RenderingQueue { get; set; } = null!;
        private int CurrentElementIndex { get; set; }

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

        /// <summary>The lines that fit into the space, from the current position in the text.</summary>
        private ReadOnlySpan<TextLine> GetLines(float availableWidth, float availableHeight)
        {
            if (!CanCacheLines)
                return CollectionsMarshal.AsSpan(DivideTextItemsIntoLines(availableWidth, availableHeight));

            var atStart = CurrentElementIndex == 0 && RenderingQueue.Count == Items.Count;
            var cache = atStart ? StartLines : ContinuedLines;

            if (cache == null || cache.Width != availableWidth || cache.ElementIndex != CurrentElementIndex || cache.QueueCount != RenderingQueue.Count)
            {
                cache = new LineCache(availableWidth, CurrentElementIndex, RenderingQueue.Count, Items.Count - RenderingQueue.Count);

                if (atStart)
                    StartLines = cache;
                else
                    ContinuedLines = cache;
            }

            return cache.Fit(this, availableHeight);
        }

        /// <summary>Drops the cached lines: after font subsetting the glyphs and their widths have changed.</summary>
        internal void ClearLineCache()
        {
            StartLines = null;
            ContinuedLines = null;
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
        }

        public void ResetState()
        {
            ApplyFontFallback();
            ApplyBidi();
            InitializeQueue();
            CurrentElementIndex = 0;

            CanCacheLines = true;
            foreach (var item in Items)
            {
                if (item is TextBlockPageNumber || item is not TextBlockSpan)
                    CanCacheLines = false;
            }

            void InitializeQueue()
            {
                // ReSharper disable once ConditionIsAlwaysTrueOrFalseAccordingToNullableAPIContract
                if (RenderingQueue == null)
                {
                    RenderingQueue = new Queue<ITextBlockItem>(Items);
                    return;
                }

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

            var lines = GetLines(availableSpace.Width, availableSpace.Height);

            if (lines.Length == 0)
                return SpacePlan.Wrap();

            var width = 0f;
            var height = 0f;
            var fullyRenderedItemsCount = 0;

            foreach (var line in lines)
            {
                width = Math.Max(width, line.Width);
                height += line.LineHeight;
                fullyRenderedItemsCount += CountFinishedItems(line);
            }

            if (width > availableSpace.Width + Size.Epsilon || height > availableSpace.Height + Size.Epsilon)
                return SpacePlan.Wrap();

            if (fullyRenderedItemsCount == RenderingQueue.Count)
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

            var lines = GetLines(availableSpace.Width, availableSpace.Height);

            if (lines.Length == 0)
                return;

            // tagged PDF: a text block is a paragraph, continued on the next page by the same element
            var structure = Pdf.PdfDocumentCanvas.StructureOf(Canvas);
            var opened = structure != null && structure.Begin(this, Pdf.Tagging.StructureType.P);

            // one request for every item: the items read it while they draw and keep nothing of it
            var textDrawingRequest = new TextDrawingRequest
            {
                Canvas = Canvas,
                PageContext = PageContext
            };

            var lineItems = new List<TextLineElement>();
            var topOffset = 0f;
            foreach (var line in lines)
            {
                var leftOffset = 0f;

                lineItems.Clear();
                foreach (var element in line.Elements)
                {
                    if (element.Measurement.Width > 0.0)
                        lineItems.Add(element);
                }

                // bidi text (UAX #9): trailing spaces hang (L1) and the items take their visual places (L2); they are still
                // drawn in logical order, so the content stream keeps the reading order
                var bidiLineWidth = 0f;
                var bidiPositions = Bidi?.ArrangeLine(lineItems, PageContext.FontManager, out bidiLineWidth);

                // alignment applies to the whole line, not to each span separately
                var lineOffset = GetLineAlignmentOffset(lineItems);

                // right to left: the items of a left-to-right run keep their reading order inside the run
                var distancesFromRight = bidiPositions == null && Direction == ContentDirection.RightToLeft
                    ? RightToLeftLineLayout.GetDistancesFromRightEdge(lineItems)
                    : null;
                var itemIndex = 0;

                foreach (var item in lineItems)
                {
                    var itemOffset = lineOffset;
                    textDrawingRequest.StartIndex = item.Measurement.StartIndex;
                    textDrawingRequest.EndIndex = item.Measurement.EndIndex;
                    textDrawingRequest.Hyphenated = item.Measurement.Hyphenated;
                    textDrawingRequest.TextSize = new Size(item.Measurement.Width, line.LineHeight);
                    textDrawingRequest.TotalAscent = line.Ascent;

                    // a bidi line is placed from its left end: at the left edge, or for a right-to-left paragraph where a
                    // line placed from the right edge begins
                    var canvasOffset = bidiPositions != null
                        ? new Position((Direction == ContentDirection.RightToLeft ? availableSpace.Width - bidiLineWidth : 0) + bidiPositions[itemIndex] + itemOffset, topOffset - line.Ascent)
                        : Direction == ContentDirection.LeftToRight
                        ? new Position(leftOffset + itemOffset, topOffset - line.Ascent)
                        : new Position(availableSpace.Width - distancesFromRight![itemIndex] - item.Measurement.Width + itemOffset, topOffset - line.Ascent);
                    itemIndex++;

                    Canvas.Translate(canvasOffset);
                    item.Item.Draw(textDrawingRequest);
                    Canvas.Translate(canvasOffset.Reverse());

                    leftOffset += item.Measurement.Width;
                }

                topOffset += line.LineHeight;
            }

            if (opened)
                structure!.End();

            var finishedItems = 0;
            foreach (var line in lines)
                finishedItems += CountFinishedItems(line);

            for (var i = 0; i < finishedItems; i++)
                RenderingQueue.Dequeue();

            var lastLineElements = lines[lines.Length - 1].Elements;
            var lastElementMeasurement = lastLineElements[lastLineElements.Count - 1].Measurement;
            CurrentElementIndex = lastElementMeasurement.IsLast ? 0 : lastElementMeasurement.NextIndex;

            if (RenderingQueue.Count == 0)
            {
                ResetState();

                // drawn completely: the shaped glyphs and the lines are not needed until the text is drawn again
                // (the next pass, a repeated page header or table header), which shapes it again with the same result. So
                // a pass holds the layout only of the text still to be drawn, not of every page done; memory stays flat
                // however long the document is. A font subset callback needs the glyphs of the whole first pass.
                if (!PageContext.FontManager.HasSubsetCallback)
                    ReleaseLayout();
            }

            float GetLineAlignmentOffset(List<TextLineElement> lineItems)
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

                var emptySpace = availableSpace.Width - lineWidth;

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

                static float InkBearing(TextLineElement element) =>
                    element.Item is TextBlockSpan { Style.RemoveExtents: true } ? element.Measurement.FirstGlyphBearing : 0;
            }
        }

        public List<TextLine> DivideTextItemsIntoLines(float availableWidth, float availableHeight)
        {
            // the rendering queue holds the tail of Items, in order: walk it by index instead of copying it
            var nextItem = Items.Count - RenderingQueue.Count;
            var currentItemIndex = CurrentElementIndex;
            var currentHeight = 0f;
            var lines = new List<TextLine>();

            var request = NewMeasurementRequest();

            while (BreakLine(availableWidth, request, ref nextItem, ref currentItemIndex) is { } line)
            {
                if (currentHeight + line.LineHeight > availableHeight + Size.Epsilon)
                    break;

                currentHeight += line.LineHeight;
                lines.Add(line);
            }

            return lines;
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
            var currentWidth = 0f;
            var currentLineElements = new List<TextLineElement>();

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

            return currentLineElements.Count == 0 ? null : TextLine.From(currentLineElements);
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

                if (last.Item is not TextBlockSpan { ContinuesInNextItem: true } piece || Items[nextItem] is not TextBlockSpan next
                    || last.Measurement.StartIndex != 0 || !last.Measurement.IsLast || piece.IsBreakBefore(next))
                {
                    return;
                }

                lineElements.RemoveAt(lineElements.Count - 1);
                nextItem--;
                currentItemIndex = 0;
            }
        }
        private TextMeasurementRequest NewMeasurementRequest() => new() { Canvas = Canvas, PageContext = PageContext };

        /// <summary>
        /// The lines of a text from one start position at one width, broken lazily: as many as the largest height asked for
        /// so far needs (and the first one that did not fit). <see cref="Fit"/> returns the same lines, in the same order and
        /// with the same height sums, as breaking the text anew for that height.
        /// </summary>
        private sealed class LineCache(float width, int elementIndex, int queueCount, int nextItem)
        {
            public float Width { get; } = width;
            public int ElementIndex { get; } = elementIndex;
            public int QueueCount { get; } = queueCount;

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

                        if (block.BreakLine(Width, _request, ref _nextItem, ref _itemIndex) is not { } next)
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
