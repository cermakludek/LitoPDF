using System;
using System.Collections.Generic;
using System.Linq;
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

        // The lines of the last layout request. Measure and Draw ask for the same lines several times per page;
        // items with content that depends on the page (page numbers, embedded elements) are never cached.
        private bool CanCacheLines { get; set; }
        private List<TextLine>? CachedLines { get; set; }
        private float CachedWidth { get; set; }
        private float CachedHeight { get; set; }
        private int CachedElementIndex { get; set; }
        private int CachedQueueCount { get; set; }

        private List<TextLine> GetLines(float availableWidth, float availableHeight)
        {
            if (CachedLines != null &&
                CachedWidth == availableWidth &&
                CachedHeight == availableHeight &&
                CachedElementIndex == CurrentElementIndex &&
                CachedQueueCount == RenderingQueue.Count)
            {
                return CachedLines;
            }

            var lines = DivideTextItemsIntoLines(availableWidth, availableHeight);

            if (CanCacheLines)
            {
                CachedLines = lines;
                CachedWidth = availableWidth;
                CachedHeight = availableHeight;
                CachedElementIndex = CurrentElementIndex;
                CachedQueueCount = RenderingQueue.Count;
            }

            return lines;
        }

        public void ResetState()
        {
            ApplyFontFallback();
            InitializeQueue();
            CurrentElementIndex = 0;
            CachedLines = null;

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

                Items = Items.ApplyFontFallback(PageContext).ToList();
                FontFallbackApplied = true;
            }
        }

        void SetDefaultAlignment()
        {
            if (Alignment.HasValue)
                return;

            Alignment = ContentDirection == ContentDirection.LeftToRight
                ? HorizontalAlignment.Left
                : HorizontalAlignment.Right;
        }

        internal override SpacePlan Measure(Size availableSpace)
        {
            SetDefaultAlignment();

            if (RenderingQueue.Count == 0)
                return SpacePlan.FullRender(Size.Zero);

            var lines = GetLines(availableSpace.Width, availableSpace.Height);

            if (lines.Count == 0)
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
            CachedLines = null;

            if (lines.Count == 0)
                return;

            // tagged PDF: a text block is a paragraph, continued on the next page by the same element
            var structure = Pdf.PdfDocumentCanvas.StructureOf(Canvas);
            var opened = structure != null && structure.Begin(this, Pdf.Tagging.StructureType.P);

            var topOffset = 0f;
            foreach (var line in lines)
            {
                var leftOffset = 0f;
                var lineItems = line.Elements.Where(x => x.Measurement.Width > 0.0).ToList();

                // alignment applies to the whole line, not to each span separately
                var lineOffset = GetLineAlignmentOffset(lineItems);

                // right to left: the items of a left-to-right run keep their reading order inside the run
                var distancesFromRight = ContentDirection == ContentDirection.RightToLeft
                    ? RightToLeftLineLayout.GetDistancesFromRightEdge(lineItems)
                    : null;
                var itemIndex = 0;

                foreach (var item in lineItems)
                {
                    var itemOffset = lineOffset;
                    var textDrawingRequest = new TextDrawingRequest
                    {
                        Canvas = Canvas,
                        PageContext = PageContext,

                        StartIndex = item.Measurement.StartIndex,
                        EndIndex = item.Measurement.EndIndex,

                        TextSize = new Size(item.Measurement.Width, line.LineHeight),
                        TotalAscent = line.Ascent
                    };

                    var canvasOffset = ContentDirection == ContentDirection.LeftToRight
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

            var lastLineElements = lines[lines.Count - 1].Elements;
            var lastElementMeasurement = lastLineElements[lastLineElements.Count - 1].Measurement;
            CurrentElementIndex = lastElementMeasurement.IsLast ? 0 : lastElementMeasurement.NextIndex;

            if (RenderingQueue.Count == 0)
                ResetState();

            float GetLineAlignmentOffset(List<TextLineElement> lineItems)
            {
                if (lineItems.Count == 0)
                    return 0;

                // the free space is a property of the whole line: the bearing of its first and last glyph
                // and the width of all its items, so every item of the line moves by the same offset
                var firstGlyphBearing = lineItems[0].Measurement.FirstGlyphBearing;
                var lastGlyphBearing = lineItems[lineItems.Count - 1].Measurement.LastGlyphBearing;

                var lineWidth = 0f;
                foreach (var lineItem in lineItems)
                    lineWidth += lineItem.Measurement.Width;

                var visualWidth = lineWidth
                                  - firstGlyphBearing
                                  + lastGlyphBearing;

                var emptySpace = availableSpace.Width - visualWidth;

                return Alignment switch
                {
                    HorizontalAlignment.Left => ContentDirection == ContentDirection.LeftToRight
                        ? -firstGlyphBearing
                        : emptySpace + firstGlyphBearing,

                    HorizontalAlignment.Right => ContentDirection == ContentDirection.LeftToRight
                        ? emptySpace - firstGlyphBearing
                        : -firstGlyphBearing,

                    HorizontalAlignment.Center => (emptySpace / 2) - firstGlyphBearing,

                    _ => 0
                };
            }
        }

        public List<TextLine> DivideTextItemsIntoLines(float availableWidth, float availableHeight)
        {
            // the rendering queue holds the tail of Items, in order: walk it by index instead of copying it
            var nextItem = Items.Count - RenderingQueue.Count;
            var firstItem = Items.Count > 0 ? Items[0] : null;
            var currentItemIndex = CurrentElementIndex;
            var currentHeight = 0f;
            var lines = new List<TextLine>();

            while (nextItem < Items.Count)
            {
                var line = GetNextLine();

                if (line.Elements.Count == 0)
                    break;

                if (currentHeight + line.LineHeight > availableHeight + Size.Epsilon)
                    break;

                currentHeight += line.LineHeight;
                lines.Add(line);
            }

            return lines;

            TextLine GetNextLine()
            {
                var currentWidth = 0f;

                var currentLineElements = new List<TextLineElement>();

                while (true)
                {
                    if (nextItem >= Items.Count)
                        break;

                    var currentElement = Items[nextItem];

                    var measurementRequest = new TextMeasurementRequest
                    {
                        Canvas = Canvas,
                        PageContext = PageContext,

                        StartIndex = currentItemIndex,
                        AvailableWidth = availableWidth - currentWidth,

                        IsFirstElementInBlock = currentElement == firstItem,
                        IsFirstElementInLine = currentLineElements.Count == 0
                    };

                    var measurementResponse = currentElement.Measure(measurementRequest);

                    if (measurementResponse == null)
                        break;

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

                return TextLine.From(currentLineElements);
            }
        }
    }
}
