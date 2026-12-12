using System;
using System.Collections.Generic;
using System.Text;
using LitoPDF.Drawing;
using LitoPDF.Drawing.Bidi;
using LitoPDF.Elements.Text.Calculation;
using LitoPDF.Elements.Text.Items;
using LitoPDF.Infrastructure;

namespace LitoPDF.Elements.Text
{
    /// <summary>
    /// A text block laid out by the Unicode bidirectional algorithm (UAX #9, <see cref="UnicodeBidi"/>). The block is one
    /// paragraph: its items (spans, page numbers, embedded elements) form the paragraph text, which is resolved once,
    /// before the first layout. Every span is split where the embedding level or the script changes, so each item has one
    /// level and is shaped by HarfBuzz in the direction of that level (mirroring included). Lines are broken over the
    /// items in logical order as before; then each line is reordered (rules L1 and L2) when it is drawn, and its items are
    /// still drawn in logical order (the content stream keeps the reading order for text extraction).
    /// </summary>
    /// <remarks>
    /// A block whose text has no right-to-left character (bidi classes R, AL, AN) and no explicit bidi control takes the
    /// fast path: nothing here runs and the layout is the one of left-to-right text (or, in a right-to-left block, the
    /// run-level layout of <see cref="Calculation.RightToLeftLineLayout"/>), byte for byte as before.
    /// </remarks>
    internal sealed class BidiLayout
    {
        /// <summary>The embedding level of every item of the block.</summary>
        private readonly Dictionary<ITextBlockItem, byte> _levels;

        /// <summary>The paragraph embedding level: 0 left to right, 1 right to left.</summary>
        public byte ParagraphLevel { get; }

        private BidiLayout(Dictionary<ITextBlockItem, byte> levels, byte paragraphLevel)
        {
            _levels = levels;
            ParagraphLevel = paragraphLevel;
        }

        // the object replacement character stands for an embedded element (bidi class ON), '0' for a page number (EN)
        private const char ElementPlaceholder = '\uFFFC';
        private const char PageNumberPlaceholder = '0';

        /// <summary>
        /// Whether the text of the items needs the bidi algorithm: a character of the classes R, AL or AN, or an explicit
        /// directional formatting character. Text below U+0590 (Latin, Greek, Cyrillic, Armenian) is skipped with one
        /// vectorised search, so ordinary text costs next to nothing.
        /// </summary>
        public static bool IsNeeded(List<ITextBlockItem> items)
        {
            foreach (var item in items)
            {
                if (item is TextBlockSpan span and not TextBlockPageNumber && HasBidiCharacters(span.Text))
                    return true;
            }

            return false;
        }

        internal static bool HasBidiCharacters(string text)
        {
            var index = text.AsSpan().IndexOfAnyInRange('֐', '￿');

            if (index < 0)
                return false;

            for (var i = index; i < text.Length; i++)
            {
                int codePoint = text[i];

                if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                {
                    codePoint = char.ConvertToUtf32(text[i], text[i + 1]);
                    i++;
                }

                if (codePoint < 0x0590)
                    continue;

                if (BidiData.GetClass(codePoint) is BidiClass.R or BidiClass.AL or BidiClass.AN
                    or BidiClass.LRE or BidiClass.RLE or BidiClass.LRO or BidiClass.RLO or BidiClass.PDF
                    or BidiClass.LRI or BidiClass.RLI or BidiClass.FSI or BidiClass.PDI)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// The direction of the first strong character of text without right-to-left characters (rules P2, P3 on the
        /// fast path): left to right when any character is of class L, else null (no strong character).
        /// </summary>
        public static ContentDirection? FirstStrongDirectionWithoutBidi(List<ITextBlockItem> items)
        {
            foreach (var item in items)
            {
                if (item is not TextBlockSpan span || item is TextBlockPageNumber)
                    continue;

                var text = span.Text;

                for (var i = 0; i < text.Length; i++)
                {
                    if (BidiData.GetClass(text.ConvertToUtf32IfValid(ref i)) == BidiClass.L)
                        return ContentDirection.LeftToRight;
                }
            }

            return null;
        }

        /// <summary>
        /// Resolves the levels of the block's text and splits its spans into runs of one level and one script.
        /// </summary>
        /// <param name="items">The items of the block (after the font fallback split them by font).</param>
        /// <param name="direction">The paragraph direction: left to right (level 0), right to left (level 1) or, when
        /// <paramref name="auto"/> is set, the default for a paragraph without a strong character.</param>
        /// <param name="auto">The paragraph level comes from the first strong character (rules P2, P3).</param>
        /// <param name="splitItems">The items of the block for the layout.</param>
        public static BidiLayout Resolve(List<ITextBlockItem> items, ContentDirection direction, bool auto, out List<ITextBlockItem> splitItems)
        {
            // the paragraph text: spans as they are (a span with an explicit direction as an override inside an isolate),
            // a page number as a digit, an embedded element as the object replacement character
            var text = new StringBuilder();
            var starts = new int[items.Count];

            for (var i = 0; i < items.Count; i++)
            {
                switch (items[i])
                {
                    case TextBlockPageNumber:
                        starts[i] = text.Length;
                        text.Append(PageNumberPlaceholder);
                        break;

                    case TextBlockSpan span:
                        var forced = span.Style.Direction;

                        if (forced == TextDirection.LeftToRight)
                            text.Append("\u2066\u202D"); // LRI LRO
                        else if (forced == TextDirection.RightToLeft)
                            text.Append("\u2067\u202E"); // RLI RLO

                        starts[i] = text.Length;
                        text.Append(span.Text);

                        if (forced is TextDirection.LeftToRight or TextDirection.RightToLeft)
                            text.Append("\u202C\u2069"); // PDF PDI
                        break;

                    default:
                        starts[i] = text.Length;
                        text.Append(ElementPlaceholder);
                        break;
                }
            }

            var paragraphText = text.ToString();
            var defaultLevel = direction == ContentDirection.RightToLeft ? (byte)1 : (byte)0;
            var unitLevels = ResolveText(paragraphText, defaultLevel, auto, out var paragraphLevel);

            var levels = new Dictionary<ITextBlockItem, byte>(ReferenceEqualityComparer.Instance);
            splitItems = new List<ITextBlockItem>(items.Count);

            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i];

                if (item is not TextBlockSpan span || item is TextBlockPageNumber)
                {
                    levels[item] = unitLevels[starts[i]];

                    if (item is TextBlockPageNumber pageNumber)
                        pageNumber.BidiDirection = DirectionOf(unitLevels[starts[i]]);

                    splitItems.Add(item);
                    continue;
                }

                var spanText = span.Text;

                if (spanText.Length == 0)
                {
                    span.BidiDirection = DirectionOf(paragraphLevel);
                    levels[span] = paragraphLevel;
                    splitItems.Add(span);
                    continue;
                }

                var runStart = 0;
                var runScript = HarfBuzzSharp.Script.Common;

                for (var position = 0; position <= spanText.Length; position++)
                {
                    var end = position == spanText.Length;
                    var script = end ? HarfBuzzSharp.Script.Common : ScriptAt(spanText, position);
                    var isRealScript = !IsCommonOrInherited(script);

                    var split = end
                                || (position > runStart && unitLevels[starts[i] + position] != unitLevels[starts[i] + runStart])
                                || (isRealScript && !IsCommonOrInherited(runScript) && script != runScript);

                    if (split && position > runStart)
                    {
                        var level = unitLevels[starts[i] + runStart];
                        var piece = runStart == 0 && end ? span : span.CopyWithText(spanText.Substring(runStart, position - runStart));
                        piece.BidiDirection = DirectionOf(level);
                        piece.ContinuesInNextItem = !end || span.ContinuesInNextItem;
                        levels[piece] = level;
                        splitItems.Add(piece);

                        runStart = position;
                        runScript = HarfBuzzSharp.Script.Common;
                    }

                    if (!end && isRealScript && IsCommonOrInherited(runScript))
                        runScript = script;

                    // the low surrogate of a pair belongs to the same character
                    if (!end && char.IsHighSurrogate(spanText[position]) && position + 1 < spanText.Length)
                        position++;
                }
            }

            return new BidiLayout(levels, paragraphLevel);
        }

        private static readonly HarfBuzzSharp.UnicodeFunctions Unicode = HarfBuzzSharp.UnicodeFunctions.Default;

        private static HarfBuzzSharp.Script ScriptAt(string text, int index) =>
            Unicode.GetScript(char.IsSurrogatePair(text, index) ? char.ConvertToUtf32(text, index) : text[index]);

        private static bool IsCommonOrInherited(HarfBuzzSharp.Script script) =>
            script == HarfBuzzSharp.Script.Common || script == HarfBuzzSharp.Script.Inherited || script == HarfBuzzSharp.Script.Unknown;

        private static TextDirection DirectionOf(byte level) => (level & 1) == 0 ? TextDirection.LeftToRight : TextDirection.RightToLeft;

        /// <summary>
        /// The level of every UTF-16 unit of a text: paragraphs split at paragraph separators (P1), each resolved with
        /// the given level or, when <paramref name="auto"/> is set, its first strong character (P2, P3; the default level
        /// without one). <paramref name="firstParagraphLevel"/> is the level of the first paragraph.
        /// </summary>
        internal static byte[] ResolveText(string text, byte defaultLevel, bool auto, out byte firstParagraphLevel)
        {
            // code points and their bidi classes
            var codePoints = new List<int>(text.Length);
            var units = new int[text.Length]; // code point index of each UTF-16 unit

            for (var i = 0; i < text.Length; i++)
            {
                units[i] = codePoints.Count;

                if (char.IsSurrogatePair(text, i))
                {
                    units[i + 1] = codePoints.Count;
                    codePoints.Add(char.ConvertToUtf32(text, i));
                    i++;
                }
                else
                {
                    codePoints.Add(text[i]);
                }
            }

            var count = codePoints.Count;
            var points = codePoints.ToArray();
            var types = new BidiClass[count];

            for (var i = 0; i < count; i++)
                types[i] = BidiData.GetClass(points[i]);

            var levels = new byte[count];
            firstParagraphLevel = defaultLevel;
            var start = 0;

            while (start < count)
            {
                // P1: a paragraph ends after a paragraph separator
                var end = start;

                while (end < count && types[end] != BidiClass.B)
                    end++;

                end = Math.Min(end + 1, count);

                var level = defaultLevel;

                if (auto)
                {
                    var strong = UnicodeBidi.FirstStrongDirection(types, start, end);

                    if (strong >= 0)
                        level = (byte)strong;
                }

                if (start == 0)
                    firstParagraphLevel = level;

                UnicodeBidi.ResolveParagraph(types.AsSpan(start, end - start), points.AsSpan(start, end - start), level, levels.AsSpan(start, end - start));
                start = end;
            }

            var unitLevels = new byte[text.Length];

            for (var i = 0; i < text.Length; i++)
                unitLevels[i] = levels[units[i]];

            return unitLevels;
        }

        /// <summary>
        /// Rule L1 for one line: spaces at the end of the line are not drawn (they take the paragraph level, at the visual
        /// end of the line, and hang there; a hyphen or anything else visible stays). <paramref name="lineItems"/> keep
        /// their logical order (the drawing order); a trimmed item is replaced by a copy with the shorter range, an item of
        /// spaces only is removed.
        /// </summary>
        public void TrimLineEnd(List<TextLineElement> lineItems, DocumentSpecificFontManager fontManager)
        {
            while (lineItems.Count > 0)
            {
                var last = lineItems[lineItems.Count - 1];

                if (last.Item is not TextBlockSpan span || last.Item is TextBlockPageNumber || last.Measurement.Hyphenated)
                    break;

                var lastVisible = span.LastNonSpace(last.Measurement.StartIndex, last.Measurement.EndIndex, fontManager, out var width);

                if (lastVisible < 0)
                {
                    lineItems.RemoveAt(lineItems.Count - 1);
                    continue;
                }

                if (lastVisible != last.Measurement.EndIndex)
                {
                    lineItems[lineItems.Count - 1] = new TextLineElement
                    {
                        Item = last.Item,
                        Measurement = last.Measurement.WithEnd(lastVisible, width)
                    };
                }

                break;
            }
        }

        /// <summary>The spaces of one span at the end of a line (logical indexes of its glyphs) and their width.</summary>
        public readonly record struct HangingSpaces(TextBlockSpan Span, int StartIndex, int EndIndex, float Width);

        /// <summary>
        /// The spaces where a line ends, in logical order: those inside the last items' drawn ranges (removed by
        /// <see cref="TrimLineEnd"/>) and those skipped where the line breaks inside a span. Rule L1 puts them at the visual
        /// end of the line, where they take no room; they are drawn there so that text extraction reads a space between the
        /// last word of the line and the first word of the next one. None after a hyphen, a page number or the ellipsis of
        /// a clamped text.
        /// </summary>
        public static void CollectHangingSpaces(TextLine line, List<HangingSpaces> hanging)
        {
            if (line.Clamped)
                return;

            var elements = line.Elements;

            for (var i = elements.Count - 1; i >= 0; i--)
            {
                var element = elements[i];
                var measurement = element.Measurement;

                if (element.Item is not TextBlockSpan span || element.Item is TextBlockPageNumber || measurement.Hyphenated)
                    break;

                // the spaces skipped where the line breaks inside the span (the next line starts after them)
                if (i == elements.Count - 1 && !measurement.IsLast &&
                    span.AreSpaces(measurement.EndIndex + 1, measurement.NextIndex - 1, out var skippedWidth))
                {
                    hanging.Insert(0, new HangingSpaces(span, measurement.EndIndex + 1, measurement.NextIndex - 1, skippedWidth));
                }

                // the spaces at the end of the drawn range
                var last = measurement.EndIndex;

                while (last >= measurement.StartIndex && span.AreSpaces(last, last, out _))
                    last--;

                if (last < measurement.EndIndex && span.AreSpaces(last + 1, measurement.EndIndex, out var width))
                    hanging.Insert(0, new HangingSpaces(span, last + 1, measurement.EndIndex, width));

                if (last >= measurement.StartIndex)
                    break;
            }
        }
        /// <summary>
        /// Rule L2 for one line (after <see cref="TrimLineEnd"/>): the items in visual order by their levels, each as wide as
        /// <paramref name="widths"/> gives (a justified line widens its items; empty: the measured widths). Returns the
        /// distance of each item's left edge from the left end of the line; <paramref name="lineItems"/> keep their
        /// logical order.
        /// </summary>
        public float[] ArrangeLine(List<TextLineElement> lineItems, ReadOnlySpan<float> widths, out float lineWidth)
        {
            var count = lineItems.Count;
            var levels = new byte[count];

            for (var i = 0; i < count; i++)
                levels[i] = _levels.TryGetValue(lineItems[i].Item, out var level) ? level : ParagraphLevel;

            // L2 over the items: every item has one level
            var order = new int[count];
            UnicodeBidi.Reorder(levels, order);

            var positions = new float[count];
            var x = 0f;

            foreach (var index in order)
            {
                positions[index] = x;
                x += widths.IsEmpty ? lineItems[index].Measurement.Width : widths[index];
            }

            lineWidth = x;
            return positions;
        }
    }
    internal static class BidiTextExtensions
    {
        /// <summary>The code point at <paramref name="index"/>, moving the index past the low surrogate of a pair.</summary>
        public static int ConvertToUtf32IfValid(this string text, ref int index)
        {
            if (char.IsSurrogatePair(text, index))
                return char.ConvertToUtf32(text[index], text[++index]);

            return text[index];
        }
    }
}
