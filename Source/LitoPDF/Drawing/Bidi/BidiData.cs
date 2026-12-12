using System;

namespace LitoPDF.Drawing.Bidi
{
    /// <summary>The bidirectional character types of Unicode UAX #9, table 4 (property Bidi_Class).</summary>
    internal enum BidiClass : byte
    {
        /// <summary>Left-to-right (strong).</summary>
        L,
        /// <summary>Right-to-left (strong).</summary>
        R,
        /// <summary>Right-to-left Arabic (strong).</summary>
        AL,
        /// <summary>European number (weak).</summary>
        EN,
        /// <summary>European number separator (weak).</summary>
        ES,
        /// <summary>European number terminator (weak).</summary>
        ET,
        /// <summary>Arabic number (weak).</summary>
        AN,
        /// <summary>Common number separator (weak).</summary>
        CS,
        /// <summary>Nonspacing mark (weak).</summary>
        NSM,
        /// <summary>Boundary neutral (weak).</summary>
        BN,
        /// <summary>Paragraph separator (neutral).</summary>
        B,
        /// <summary>Segment separator (neutral).</summary>
        S,
        /// <summary>Whitespace (neutral).</summary>
        WS,
        /// <summary>Other neutrals.</summary>
        ON,
        /// <summary>Left-to-right embedding (explicit).</summary>
        LRE,
        /// <summary>Left-to-right override (explicit).</summary>
        LRO,
        /// <summary>Right-to-left embedding (explicit).</summary>
        RLE,
        /// <summary>Right-to-left override (explicit).</summary>
        RLO,
        /// <summary>Pop directional format (explicit).</summary>
        PDF,
        /// <summary>Left-to-right isolate (explicit).</summary>
        LRI,
        /// <summary>Right-to-left isolate (explicit).</summary>
        RLI,
        /// <summary>First strong isolate (explicit).</summary>
        FSI,
        /// <summary>Pop directional isolate (explicit).</summary>
        PDI,
    }

    /// <summary>The Bidi_Paired_Bracket_Type of a character (UCD BidiBrackets.txt).</summary>
    internal enum BracketType : byte
    {
        None,
        Open,
        Close,
    }

    /// <summary>
    /// Lookups in the bidi data of the Unicode Character Database (<see cref="UnicodeVersion"/>), generated into
    /// BidiData.Generated.cs by <c>scripts/unicode/generate-bidi-data.ps1</c>.
    /// </summary>
    internal static partial class BidiData
    {
        /// <summary>The Bidi_Class of a code point (unassigned code points get the default of their block).</summary>
        public static BidiClass GetClass(int codePoint)
        {
            if ((uint)codePoint > 0x10FFFF)
                return BidiClass.L;

            return (BidiClass)BlockClasses[(BlockIndex[codePoint >> BlockShift] << BlockShift) | (codePoint & BlockMask)];
        }

        /// <summary>
        /// The bracket type of a code point and, for a bracket, the canonical form of its paired bracket (BD16 compares
        /// brackets under canonical equivalence: U+2329/U+232A match U+3008/U+3009).
        /// </summary>
        public static BracketType GetBracket(int codePoint, out int canonicalPaired)
        {
            canonicalPaired = 0;

            // every bracket is in the BMP: ( [ { and the brackets of the punctuation and CJK blocks
            if (codePoint is < 0x28 or > 0xFFFF)
                return BracketType.None;

            var index = BracketCodePoints.BinarySearch(codePoint);

            if (index < 0)
                return BracketType.None;

            canonicalPaired = Canonical(PairedBrackets[index]);
            return (BracketType)BracketTypes[index];
        }

        /// <summary>The Bidi_Mirroring_Glyph of a code point (rule L4), or -1 when it has none.</summary>
        public static int GetMirror(int codePoint)
        {
            var index = MirroredCodePoints.BinarySearch(codePoint);
            return index < 0 ? -1 : MirrorGlyphs[index];
        }

        /// <summary>The canonical form of a bracket (its singleton canonical decomposition), else the code point itself.</summary>
        public static int Canonical(int codePoint)
        {
            var index = BracketCodePoints.BinarySearch(codePoint);
            return index < 0 ? codePoint : CanonicalBrackets[index];
        }
    }
}
