namespace LitoPDF.Drawing
{
    /// <summary>
    /// Line break opportunities after Unicode UAX #14 (Unicode Line Breaking Algorithm), a documented subset: the classes
    /// that matter for European business text, decided between two neighbouring characters (pair rules). Characters of
    /// other classes give no opportunity of their own, so a word without any of these characters is broken only when it
    /// is wider than the line (an emergency break between two characters, UAX #14 section 6.1 "Emergency breaks").
    /// </summary>
    /// <remarks>
    /// Opportunities (÷) and prohibitions (×), with the rules of UAX #14 they come from:
    /// <list type="bullet">
    /// <item>after a run of spaces U+0020 (LB7 × SP, LB18 SP ÷); the spaces stay at the end of the line;</item>
    /// <item>after U+200B ZERO WIDTH SPACE (LB8 ZW ÷);</item>
    /// <item>after U+002D HYPHEN-MINUS (HY), except before a digit (LB25 HY × NU: a minus sign, "ABC-123", dates) and
    /// after a hyphen that begins a word (LB20a, "-abc");</item>
    /// <item>after U+00AD SOFT HYPHEN, U+2010 HYPHEN, U+2012 FIGURE DASH and U+2013 EN DASH (BA, LB21 × BA, break after);
    /// at a soft hyphen the line gets a visible hyphen;</item>
    /// <item>before and after U+2014 EM DASH (B2, LB17 B2 × B2);</item>
    /// <item>after U+002F SOLIDUS (SY, LB13 × SY), except between digits ("1/2", "11/12/2026": LB25);</item>
    /// <item>never next to no-break space U+00A0, narrow no-break space U+202F, figure space U+2007, non-breaking hyphen
    /// U+2011, word joiner U+2060 and zero width no-break space U+FEFF (GL and WJ, LB11, LB12; LB12a allows a break
    /// before them after a space or hyphen).</item>
    /// </list>
    /// Not covered: ideographic scripts (CJK) and Thai break between characters only by the emergency rule; quotation
    /// marks, brackets and the other punctuation classes give no opportunities.
    /// </remarks>
    internal static class LineBreaking
    {
        internal enum Class : byte
        {
            Other,
            Space,
            ZeroWidthSpace,
            Glue,
            Hyphen,
            BreakAfter,
            SoftHyphen,
            BreakBoth,
            Solidus,
            Numeric
        }

        public const char SoftHyphenCharacter = '\u00AD';

        public static Class Classify(char c) => c switch
        {
            ' ' => Class.Space,
            '\u200B' => Class.ZeroWidthSpace,
            '\u00A0' or '\u202F' or '\u2007' or '\u2011' or '\u2060' or '\uFEFF' => Class.Glue,
            '-' => Class.Hyphen,
            '\u00AD' => Class.SoftHyphen,
            '\u2010' or '\u2012' or '\u2013' => Class.BreakAfter,
            '\u2014' => Class.BreakBoth,
            '/' => Class.Solidus,
            >= '0' and <= '9' => Class.Numeric,
            _ => char.IsDigit(c) ? Class.Numeric : Class.Other
        };

        /// <summary>
        /// Whether a line may break between the characters <paramref name="before"/> and <paramref name="after"/>;
        /// <paramref name="beforeBefore"/> is the character in front of <paramref name="before"/>, null at the start of
        /// the text. A break after a run of spaces is decided by the caller (the run is never broken inside).
        /// </summary>
        public static bool IsBreakBetween(char? beforeBefore, char before, char after)
        {
            var left = Classify(before);
            var right = Classify(after);

            // spaces: × SP; the opportunity after a space run is SP ÷ (LB18)
            if (right is Class.Space or Class.ZeroWidthSpace)
                return false;

            if (left == Class.ZeroWidthSpace)
                return true;

            // × SY (LB13), even after a space
            if (right == Class.Solidus)
                return false;

            if (left == Class.Space)
                return true;

            // × HY, × BA (LB21)
            if (right is Class.Hyphen or Class.BreakAfter or Class.SoftHyphen)
                return false;

            // glue: × GL, GL ×, but a break before glue after a hyphen or a break-after character (LB12a)
            if (left == Class.Glue)
                return false;

            if (right == Class.Glue)
                return left is Class.Hyphen or Class.BreakAfter or Class.SoftHyphen;

            switch (left)
            {
                case Class.Hyphen:
                    if (right == Class.Numeric)
                        return false;

                    // a hyphen that begins a word stays with it
                    return beforeBefore is { } previous && Classify(previous) != Class.Space;

                case Class.BreakAfter:
                case Class.SoftHyphen:
                    return true;

                case Class.BreakBoth:
                    return right != Class.BreakBoth;

                case Class.Solidus:
                    return !(right == Class.Numeric && beforeBefore is { } digit && Classify(digit) == Class.Numeric);
            }

            // before an em dash (B2 ÷), unless the characters before forbid it
            return right == Class.BreakBoth && left != Class.Glue;
        }
    }
}
