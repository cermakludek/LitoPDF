namespace LitoPDF.Elements.Text
{
    /// <summary>
    /// The paragraph settings of one text (<c>AlignJustify</c>, <c>FirstLineIndent</c>, <c>ClampLines</c>), shared by its
    /// blocks. A text without them has none (null), so the text blocks of a long table carry one null reference, not the
    /// settings each.
    /// </summary>
    internal sealed class TextParagraphSettings
    {
        /// <summary>
        /// Justified text: every line but the last one of the paragraph spreads its words over the full width (extra space
        /// after each space U+0020 between words, in the line's visual order). The last line and a line that ends the text
        /// (a forced line break starts the next paragraph) keep the start alignment.
        /// </summary>
        public bool Justify { get; set; }

        /// <summary>
        /// With <see cref="Justify"/>: a line without a space between words (one long word) is justified by letter spacing
        /// between its glyph clusters instead of staying at the start.
        /// </summary>
        public bool JustifyWithLetterSpacing { get; set; }

        /// <summary>The first line of every paragraph starts this far in (points; at the right edge for right-to-left content).</summary>
        public float FirstLineIndent { get; set; }

        /// <summary>The line limit of the text (<c>ClampLines</c>), or null.</summary>
        public TextClamp? Clamp { get; set; }

        public bool IsDefault => !Justify && FirstLineIndent == 0 && Clamp == null;
    }
}
