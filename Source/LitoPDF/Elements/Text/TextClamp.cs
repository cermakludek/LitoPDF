using System;
using System.Collections.Generic;
using LitoPDF.Elements.Text.Items;

namespace LitoPDF.Elements.Text
{
    /// <summary>
    /// The line limit of one text (<c>ClampLines</c>), shared by its paragraphs: a text with line breaks is a column of
    /// text blocks, and the limit counts the lines of all of them. A block's allowance is the limit minus the lines of the
    /// blocks before it (all their lines at the width the block is laid out with); the block that reaches the limit while
    /// text follows ends its last line with the ellipsis, the blocks after it show nothing.
    /// </summary>
    internal sealed class TextClamp
    {
        public TextClamp(int maxLines, string ellipsis)
        {
            if (maxLines < 1)
                throw new ArgumentOutOfRangeException(nameof(maxLines), maxLines, "A text shows at least one line.");

            MaxLines = maxLines;
            Ellipsis = ellipsis ?? throw new ArgumentNullException(nameof(ellipsis));
        }

        public int MaxLines { get; }

        /// <summary>The text that ends the last line shown; "…" falls back to "..." in a font without U+2026.</summary>
        public string Ellipsis { get; }

        /// <summary>The blocks of the text, in reading order.</summary>
        public List<TextBlock> Blocks { get; } = [];

        /// <summary>The ellipsis spans of the text, one per style a last line ended with; also for the glyphs of a font subset.</summary>
        public List<TextBlockSpan> EllipsisSpans { get; } = [];

        // lines of a block from its start at a width (a block is laid out at one width per pass, the column's)
        private readonly Dictionary<(TextBlock Block, float Width), int> _lineCounts = new();

        /// <summary>How many lines the text still allows from the start of <paramref name="block"/> at a width.</summary>
        public int AllowanceAt(TextBlock block, float width)
        {
            var remaining = MaxLines;

            foreach (var before in Blocks)
            {
                if (ReferenceEquals(before, block) || remaining <= 0)
                    break;

                if (!_lineCounts.TryGetValue((before, width), out var count))
                {
                    count = before.CountLinesFromStart(width, MaxLines);
                    _lineCounts[(before, width)] = count;
                }

                remaining -= count;
            }

            return Math.Max(remaining, 0);
        }

        /// <summary>Whether another paragraph of the text follows <paramref name="block"/>.</summary>
        public bool HasContentAfter(TextBlock block)
        {
            var index = Blocks.IndexOf(block);
            return index >= 0 && index < Blocks.Count - 1;
        }

        /// <summary>Drops the line counts: after font subsetting the glyph widths have changed.</summary>
        public void Clear() => _lineCounts.Clear();
    }
}
