using System;
using System.Collections.Generic;
using System.Text;
using LitoPDF.Elements.Text.Items;
using LitoPDF.Infrastructure;

namespace LitoPDF.Elements.Text.Calculation
{
    /// <summary>
    /// Places the items of one line of a right-to-left block. The block's direction puts the first item at the right
    /// edge, but an item whose text is left-to-right (Latin text with differently styled parts, say) must keep its
    /// logical order inside its run: the spans of "Hello <b>big</b> world" read left to right even on a right-to-left page.
    /// This is a run-level approximation, not the Unicode bidirectional algorithm (UAX #9): an item is strong
    /// left-to-right, strong right-to-left, a number (digits only, page numbers: they follow a left-to-right item
    /// before them, as rule W7 does) or neutral (spaces, punctuation, embedded elements); neutral items between two
    /// items of the same direction join them, other neutral items take the block direction.
    /// </summary>
    internal static class RightToLeftLineLayout
    {
        private enum Kind { Neutral, Number, LeftToRight, RightToLeft }

        /// <summary>
        /// For each element, the distance from the right edge of the line (before the alignment offset)
        /// to the right edge of that element.
        /// </summary>
        public static float[] GetDistancesFromRightEdge(IReadOnlyList<TextLineElement> elements)
        {
            return GetDistancesFromRightEdge(elements, ReadOnlySpan<float>.Empty);
        }

        /// <summary>
        /// As <see cref="GetDistancesFromRightEdge(IReadOnlyList{TextLineElement})"/>, with the width each element takes in
        /// the line given (a justified line widens its elements); empty: the measured widths.
        /// </summary>
        public static float[] GetDistancesFromRightEdge(IReadOnlyList<TextLineElement> elements, ReadOnlySpan<float> widths)
        {
            var count = elements.Count;
            var kinds = new Kind[count];

            for (var i = 0; i < count; i++)
                kinds[i] = Classify(elements[i].Item);

            ResolveNumbers(kinds);
            ResolveNeutrals(kinds);

            var distances = new float[count];
            var runStart = 0;
            var distanceToRunStart = 0f;

            while (runStart < count)
            {
                var runEnd = runStart;
                var runWidth = 0f;

                while (runEnd < count && kinds[runEnd] == kinds[runStart])
                    runWidth += WidthOf(runEnd++, elements, widths);

                var before = 0f;

                for (var i = runStart; i < runEnd; i++)
                {
                    var width = WidthOf(i, elements, widths);

                    // a right-to-left run runs from its right edge, a left-to-right run keeps its items in reading order
                    distances[i] = kinds[i] == Kind.LeftToRight
                        ? distanceToRunStart + runWidth - before - width
                        : distanceToRunStart + before;

                    before += width;
                }

                distanceToRunStart += runWidth;
                runStart = runEnd;
            }

            return distances;
        }

        private static float WidthOf(int index, IReadOnlyList<TextLineElement> elements, ReadOnlySpan<float> widths) =>
            widths.IsEmpty ? elements[index].Measurement.Width : widths[index];

        private static void ResolveNumbers(Kind[] kinds)
        {
            var previousStrong = Kind.Neutral;

            for (var i = 0; i < kinds.Length; i++)
            {
                if (kinds[i] == Kind.Number)
                    kinds[i] = previousStrong == Kind.LeftToRight ? Kind.LeftToRight : Kind.Neutral;
                else if (kinds[i] != Kind.Neutral)
                    previousStrong = kinds[i];
            }
        }

        private static void ResolveNeutrals(Kind[] kinds)
        {
            var count = kinds.Length;
            var previous = Kind.Neutral;

            for (var i = 0; i < count; i++)
            {
                if (kinds[i] != Kind.Neutral)
                {
                    previous = kinds[i];
                    continue;
                }

                var end = i;

                while (end < count && kinds[end] == Kind.Neutral)
                    end++;

                var next = end < count ? kinds[end] : Kind.Neutral;
                var resolved = previous == next && previous != Kind.Neutral ? previous : Kind.RightToLeft;

                for (var j = i; j < end; j++)
                    kinds[j] = resolved;

                i = end - 1;
            }
        }

        private static Kind Classify(ITextBlockItem item)
        {
            if (item is not TextBlockSpan span)
                return Kind.Neutral;

            // the number is not known when the line is laid out
            if (item is TextBlockPageNumber)
                return Kind.Number;

            switch (span.Style.Direction)
            {
                case TextDirection.LeftToRight:
                    return Kind.LeftToRight;
                case TextDirection.RightToLeft:
                    return Kind.RightToLeft;
            }

            var kind = Kind.Neutral;
            var hasDigit = false;

            var text = span.Text ?? string.Empty;

            for (var i = 0; i < text.Length; i++)
            {
                if (!Rune.TryGetRuneAt(text, i, out var rune))
                    continue;

                if (rune.IsBmp == false)
                    i++;

                if (IsRightToLeft(rune))
                    return Kind.RightToLeft;

                if (Rune.IsLetter(rune))
                    kind = Kind.LeftToRight;
                else if (Rune.IsDigit(rune))
                    hasDigit = true;
            }

            return kind == Kind.Neutral && hasDigit ? Kind.Number : kind;
        }

        // the scripts written right to left (Hebrew, Arabic, Syriac, Thaana, N'Ko, Samaritan, Mandaic and the
        // presentation forms), plus the right-to-left marks
        private static bool IsRightToLeft(Rune rune)
        {
            var value = rune.Value;

            return value == 0x200F || value == 0x061C
                   || value is >= 0x0590 and <= 0x08FF
                   || value is >= 0xFB1D and <= 0xFDFF
                   || value is >= 0xFE70 and <= 0xFEFF
                   || value is >= 0x10800 and <= 0x10FFF
                   || value is >= 0x1E800 and <= 0x1EFFF;
        }
    }
}
