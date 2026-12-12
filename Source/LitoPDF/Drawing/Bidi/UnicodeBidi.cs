using System;
using System.Collections.Generic;

namespace LitoPDF.Drawing.Bidi
{
    /// <summary>
    /// The Unicode Bidirectional Algorithm, Unicode Standard Annex #9 (revision 52, Unicode 18.0.0): the paragraph level
    /// (P2, P3), explicit embeddings, overrides and isolates (X1–X10), weak and neutral types with paired brackets
    /// (W1–W7, BD16, N0–N2), implicit levels (I1, I2), and per line the reset of trailing whitespace (L1) and the
    /// reordering (L2). Rule references are to that annex. Mirroring (L4) is done by HarfBuzz, which mirrors the
    /// characters of a run shaped right to left (Bidi_Mirroring_Glyph, else the font's <c>rtlm</c> feature); combining
    /// marks (L3) are positioned by the shaper.
    /// </summary>
    /// <remarks>
    /// The characters removed by rule X9 (embedding and override controls, PDF and BN) are kept in the arrays, as
    /// section 5.2 "Retaining BNs and Explicit Formatting Characters" allows: the rules skip them, and they get the level
    /// of the character before them (the paragraph level at the start) so that they never split a level run.
    /// Checked with the conformance files BidiTest.txt and BidiCharacterTest.txt of the same Unicode version.
    /// </remarks>
    internal static class UnicodeBidi
    {
        /// <summary>The deepest explicit embedding level (BD2).</summary>
        public const int MaxDepth = 125;

        /// <summary>Whether rule X9 removes a character of this type (the rules after X9 treat it as absent).</summary>
        public static bool IsRemovedByX9(BidiClass type) =>
            type is BidiClass.RLE or BidiClass.LRE or BidiClass.RLO or BidiClass.LRO or BidiClass.PDF or BidiClass.BN;

        private static bool IsIsolateInitiator(BidiClass type) => type is BidiClass.LRI or BidiClass.RLI or BidiClass.FSI;

        /// <summary>
        /// Rules P2 and P3: the direction of the first strong character of <paramref name="types"/>[start, end), skipping
        /// isolates (from an isolate initiator to its matching PDI); 0 for L, 1 for R or AL, -1 when there is none.
        /// Stops at a paragraph separator.
        /// </summary>
        public static int FirstStrongDirection(ReadOnlySpan<BidiClass> types, int start, int end)
        {
            var isolates = 0;

            for (var i = start; i < end; i++)
            {
                switch (types[i])
                {
                    case BidiClass.L when isolates == 0:
                        return 0;
                    case BidiClass.R or BidiClass.AL when isolates == 0:
                        return 1;
                    case BidiClass.LRI or BidiClass.RLI or BidiClass.FSI:
                        isolates++;
                        break;
                    case BidiClass.PDI when isolates > 0:
                        isolates--;
                        break;
                    case BidiClass.B:
                        return -1;
                }
            }

            return -1;
        }

        /// <summary>
        /// Resolves the embedding levels of one paragraph (rules X1–X10, W1–W7, N0–N2, I1–I2).
        /// </summary>
        /// <param name="types">The Bidi_Class of each character; a paragraph separator may only be the last one.</param>
        /// <param name="codePoints">The code point of each character, for the paired brackets of rule N0; empty to
        /// resolve bidi classes alone (no character is a bracket then).</param>
        /// <param name="paragraphLevel">The paragraph embedding level, 0 or 1 (P3 or a higher-level protocol, HL1).</param>
        /// <param name="levels">Receives the level of each character.</param>
        public static void ResolveParagraph(ReadOnlySpan<BidiClass> types, ReadOnlySpan<int> codePoints, byte paragraphLevel, Span<byte> levels)
        {
            var length = types.Length;

            if (length == 0)
                return;

            if (levels.Length < length || (codePoints.Length != 0 && codePoints.Length < length))
                throw new ArgumentException("Every character needs a level and, when given, a code point.");

            var resolved = types.ToArray();
            var matchingPdi = new int[length];
            var matchingInitiator = new int[length];
            MatchIsolates(types, matchingPdi, matchingInitiator);

            ResolveExplicitLevels(types, resolved, matchingPdi, paragraphLevel, levels);

            // X9: the characters the rules from here on see, in logical order
            var kept = new List<int>(length);
            var keptIndex = new int[length];

            for (var i = 0; i < length; i++)
            {
                keptIndex[i] = -1;

                if (IsRemovedByX9(types[i]))
                    continue;

                keptIndex[i] = kept.Count;
                kept.Add(i);
            }

            if (kept.Count > 0)
            {
                var sequences = IsolatingRunSequences(types, levels, kept, keptIndex, matchingPdi);

                // sos and eos from the explicit levels, before rules I1 and I2 change any of them (X10)
                var boundaries = new (BidiClass Sos, BidiClass Eos)[sequences.Count];

                for (var s = 0; s < sequences.Count; s++)
                {
                    var sequence = sequences[s];
                    var level = levels[sequence[0]];

                    var before = keptIndex[sequence[0]] - 1;
                    var levelBefore = before >= 0 ? levels[kept[before]] : paragraphLevel;

                    var last = sequence[sequence.Length - 1];
                    var after = keptIndex[last] + 1;
                    var levelAfter = IsIsolateInitiator(types[last]) || after >= kept.Count ? paragraphLevel : levels[kept[after]];

                    boundaries[s] = (DirectionOf(Math.Max(level, levelBefore)), DirectionOf(Math.Max(level, levelAfter)));
                }

                for (var s = 0; s < sequences.Count; s++)
                    ResolveSequence(sequences[s], resolved, codePoints, boundaries[s].Sos, boundaries[s].Eos, levels);
            }

            // the removed characters take the level of the character before them
            for (var i = 0; i < length; i++)
            {
                if (keptIndex[i] < 0)
                    levels[i] = i > 0 ? levels[i - 1] : paragraphLevel;
            }
        }

        private static BidiClass DirectionOf(int level) => (level & 1) == 0 ? BidiClass.L : BidiClass.R;

        /// <summary>BD9: the matching PDI of every isolate initiator and the matching initiator of every PDI (-1: none).</summary>
        private static void MatchIsolates(ReadOnlySpan<BidiClass> types, int[] matchingPdi, int[] matchingInitiator)
        {
            var open = new Stack<int>();

            for (var i = 0; i < types.Length; i++)
            {
                matchingPdi[i] = -1;
                matchingInitiator[i] = -1;

                if (IsIsolateInitiator(types[i]))
                {
                    open.Push(i);
                }
                else if (types[i] == BidiClass.PDI && open.Count > 0)
                {
                    var initiator = open.Pop();
                    matchingPdi[initiator] = i;
                    matchingInitiator[i] = initiator;
                }
                else if (types[i] == BidiClass.B)
                {
                    open.Clear();
                }
            }
        }

        private enum Override : byte { Neutral, LeftToRight, RightToLeft }

        /// <summary>Rules X1–X8: the explicit levels, and the types changed by overrides.</summary>
        private static void ResolveExplicitLevels(ReadOnlySpan<BidiClass> types, BidiClass[] resolved, int[] matchingPdi, byte paragraphLevel, Span<byte> levels)
        {
            // the directional status stack (X1): max_depth + 2 entries
            Span<byte> stackLevel = stackalloc byte[MaxDepth + 2];
            Span<Override> stackOverride = stackalloc Override[MaxDepth + 2];
            Span<bool> stackIsolate = stackalloc bool[MaxDepth + 2];

            var top = 0;
            stackLevel[0] = paragraphLevel;
            stackOverride[0] = Override.Neutral;
            stackIsolate[0] = false;

            var overflowIsolates = 0;
            var overflowEmbeddings = 0;
            var validIsolates = 0;

            for (var i = 0; i < types.Length; i++)
            {
                var type = types[i];

                switch (type)
                {
                    // X2–X5: embeddings and overrides
                    case BidiClass.RLE or BidiClass.LRE or BidiClass.RLO or BidiClass.LRO:
                    {
                        levels[i] = stackLevel[top];
                        var level = NextLevel(stackLevel[top], type is BidiClass.RLE or BidiClass.RLO);

                        if (level <= MaxDepth && overflowIsolates == 0 && overflowEmbeddings == 0)
                        {
                            top++;
                            stackLevel[top] = (byte)level;
                            stackOverride[top] = type switch
                            {
                                BidiClass.RLO => Override.RightToLeft,
                                BidiClass.LRO => Override.LeftToRight,
                                _ => Override.Neutral
                            };
                            stackIsolate[top] = false;
                        }
                        else if (overflowIsolates == 0)
                        {
                            overflowEmbeddings++;
                        }

                        break;
                    }

                    // X5a–X5c: isolates
                    case BidiClass.RLI or BidiClass.LRI or BidiClass.FSI:
                    {
                        levels[i] = stackLevel[top];
                        ApplyOverride(i, stackOverride[top]);

                        var rightToLeft = type == BidiClass.RLI
                            || (type == BidiClass.FSI && FirstStrongDirection(types, i + 1, matchingPdi[i] >= 0 ? matchingPdi[i] : types.Length) == 1);
                        var level = NextLevel(stackLevel[top], rightToLeft);

                        if (level <= MaxDepth && overflowIsolates == 0 && overflowEmbeddings == 0)
                        {
                            validIsolates++;
                            top++;
                            stackLevel[top] = (byte)level;
                            stackOverride[top] = Override.Neutral;
                            stackIsolate[top] = true;
                        }
                        else
                        {
                            overflowIsolates++;
                        }

                        break;
                    }

                    // X6a
                    case BidiClass.PDI:
                    {
                        if (overflowIsolates > 0)
                        {
                            overflowIsolates--;
                        }
                        else if (validIsolates > 0)
                        {
                            overflowEmbeddings = 0;

                            while (!stackIsolate[top])
                                top--;

                            top--;
                            validIsolates--;
                        }

                        levels[i] = stackLevel[top];
                        ApplyOverride(i, stackOverride[top]);
                        break;
                    }

                    // X7
                    case BidiClass.PDF:
                    {
                        if (overflowIsolates > 0)
                        {
                        }
                        else if (overflowEmbeddings > 0)
                        {
                            overflowEmbeddings--;
                        }
                        else if (!stackIsolate[top] && top >= 1)
                        {
                            top--;
                        }

                        levels[i] = stackLevel[top];
                        break;
                    }

                    // X8: a paragraph separator ends every embedding, override and isolate
                    case BidiClass.B:
                        levels[i] = paragraphLevel;
                        top = 0;
                        overflowIsolates = 0;
                        overflowEmbeddings = 0;
                        validIsolates = 0;
                        break;

                    case BidiClass.BN:
                        levels[i] = stackLevel[top];
                        break;

                    // X6
                    default:
                        levels[i] = stackLevel[top];
                        ApplyOverride(i, stackOverride[top]);
                        break;
                }
            }

            void ApplyOverride(int index, Override status)
            {
                if (status == Override.LeftToRight)
                    resolved[index] = BidiClass.L;
                else if (status == Override.RightToLeft)
                    resolved[index] = BidiClass.R;
            }

            // the least odd (right to left) or even level greater than the given one
            static int NextLevel(int level, bool rightToLeft) => rightToLeft ? (level + 1) | 1 : (level + 2) & ~1;
        }

        /// <summary>BD13: the isolating run sequences, as lists of character indexes in logical order.</summary>
        private static List<int[]> IsolatingRunSequences(ReadOnlySpan<BidiClass> types, Span<byte> levels, List<int> kept, int[] keptIndex, int[] matchingPdi)
        {
            // level runs over the characters kept by X9: [start, end) in kept positions
            var runStarts = new List<int>();
            var runOf = new int[kept.Count];

            for (var k = 0; k < kept.Count; k++)
            {
                if (k == 0 || levels[kept[k]] != levels[kept[k - 1]])
                    runStarts.Add(k);

                runOf[k] = runStarts.Count - 1;
            }

            var runCount = runStarts.Count;
            var consumed = new bool[runCount];
            var sequences = new List<int[]>(runCount);
            var sequence = new List<int>();

            for (var run = 0; run < runCount; run++)
            {
                if (consumed[run])
                    continue;

                sequence.Clear();
                var current = run;

                while (true)
                {
                    var start = runStarts[current];
                    var end = current + 1 < runCount ? runStarts[current + 1] : kept.Count;

                    for (var k = start; k < end; k++)
                        sequence.Add(kept[k]);

                    // a level run that ends with an isolate initiator continues at the run its matching PDI starts
                    var last = kept[end - 1];

                    if (!IsIsolateInitiator(types[last]) || matchingPdi[last] < 0)
                        break;

                    var pdi = keptIndex[matchingPdi[last]];
                    var next = runOf[pdi];

                    if (runStarts[next] != pdi || next == current)
                        break;

                    consumed[next] = true;
                    current = next;
                }

                sequences.Add(sequence.ToArray());
            }

            return sequences;
        }

        private static bool IsNeutralOrIsolate(BidiClass type) =>
            type is BidiClass.B or BidiClass.S or BidiClass.WS or BidiClass.ON
                or BidiClass.LRI or BidiClass.RLI or BidiClass.FSI or BidiClass.PDI;

        /// <summary>The direction a resolved type gives to neutrals and brackets (N0, N1): L, R (also EN and AN) or none (ON).</summary>
        private static BidiClass StrongDirection(BidiClass type) => type switch
        {
            BidiClass.L => BidiClass.L,
            BidiClass.R or BidiClass.AL or BidiClass.EN or BidiClass.AN => BidiClass.R,
            _ => BidiClass.ON
        };

        /// <summary>Rules W1–W7, N0–N2 and I1–I2 over one isolating run sequence.</summary>
        private static void ResolveSequence(int[] sequence, BidiClass[] resolved, ReadOnlySpan<int> codePoints, BidiClass sos, BidiClass eos, Span<byte> levels)
        {
            var length = sequence.Length;
            var types = new BidiClass[length];

            for (var k = 0; k < length; k++)
                types[k] = resolved[sequence[k]];

            var level = levels[sequence[0]];
            var embedding = DirectionOf(level);

            // W1: a nonspacing mark takes the type of the character before it (ON after an isolate initiator or PDI)
            for (var k = 0; k < length; k++)
            {
                if (types[k] != BidiClass.NSM)
                    continue;

                types[k] = k == 0 ? sos
                    : types[k - 1] is BidiClass.LRI or BidiClass.RLI or BidiClass.FSI or BidiClass.PDI ? BidiClass.ON
                    : types[k - 1];
            }

            // W2: a European number after Arabic letters is an Arabic number
            var lastStrong = sos;

            for (var k = 0; k < length; k++)
            {
                switch (types[k])
                {
                    case BidiClass.L or BidiClass.R or BidiClass.AL:
                        lastStrong = types[k];
                        break;
                    case BidiClass.EN when lastStrong == BidiClass.AL:
                        types[k] = BidiClass.AN;
                        break;
                }
            }

            // W3
            for (var k = 0; k < length; k++)
            {
                if (types[k] == BidiClass.AL)
                    types[k] = BidiClass.R;
            }

            // W4: a single separator between two numbers of the same type
            for (var k = 1; k < length - 1; k++)
            {
                if (types[k] == BidiClass.ES && types[k - 1] == BidiClass.EN && types[k + 1] == BidiClass.EN)
                    types[k] = BidiClass.EN;
                else if (types[k] == BidiClass.CS && types[k - 1] == types[k + 1] && types[k - 1] is BidiClass.EN or BidiClass.AN)
                    types[k] = types[k - 1];
            }

            // W5: terminators next to a European number
            for (var k = 0; k < length; k++)
            {
                if (types[k] != BidiClass.ET)
                    continue;

                var end = k;

                while (end < length && types[end] == BidiClass.ET)
                    end++;

                if ((k > 0 && types[k - 1] == BidiClass.EN) || (end < length && types[end] == BidiClass.EN))
                {
                    for (var j = k; j < end; j++)
                        types[j] = BidiClass.EN;
                }

                k = end - 1;
            }

            // W6
            for (var k = 0; k < length; k++)
            {
                if (types[k] is BidiClass.ES or BidiClass.ET or BidiClass.CS)
                    types[k] = BidiClass.ON;
            }

            // W7: a European number after left-to-right text is left to right
            lastStrong = sos;

            for (var k = 0; k < length; k++)
            {
                switch (types[k])
                {
                    case BidiClass.L or BidiClass.R:
                        lastStrong = types[k];
                        break;
                    case BidiClass.EN when lastStrong == BidiClass.L:
                        types[k] = BidiClass.L;
                        break;
                }
            }

            // N0: paired brackets
            if (codePoints.Length != 0)
                ResolveBrackets(sequence, resolved, codePoints, types, sos, embedding);

            // N1, N2: neutrals between two runs of the same direction take it, other neutrals the embedding direction
            for (var k = 0; k < length; k++)
            {
                if (!IsNeutralOrIsolate(types[k]))
                    continue;

                var end = k;

                while (end < length && IsNeutralOrIsolate(types[end]))
                    end++;

                var leading = k == 0 ? sos : StrongDirection(types[k - 1]);
                var trailing = end == length ? eos : StrongDirection(types[end]);
                var direction = leading == trailing ? leading : embedding;

                for (var j = k; j < end; j++)
                    types[j] = direction;

                k = end - 1;
            }

            // I1, I2
            for (var k = 0; k < length; k++)
            {
                var type = types[k];

                if ((level & 1) == 0)
                {
                    if (type == BidiClass.R)
                        levels[sequence[k]] = (byte)(level + 1);
                    else if (type is BidiClass.AN or BidiClass.EN)
                        levels[sequence[k]] = (byte)(level + 2);
                }
                else if (type is BidiClass.L or BidiClass.EN or BidiClass.AN)
                {
                    levels[sequence[k]] = (byte)(level + 1);
                }
            }
        }

        /// <summary>BD16 and rule N0: bracket pairs resolved in the order of their opening brackets.</summary>
        private static void ResolveBrackets(int[] sequence, BidiClass[] resolved, ReadOnlySpan<int> codePoints, BidiClass[] types, BidiClass sos, BidiClass embedding)
        {
            const int stackSize = 63;
            Span<int> openerBracket = stackalloc int[stackSize];
            Span<int> openerPosition = stackalloc int[stackSize];
            var depth = 0;
            List<(int Open, int Close)>? pairs = null;

            for (var k = 0; k < sequence.Length; k++)
            {
                // BD14, BD15: only a bracket whose current type is ON
                if (types[k] != BidiClass.ON)
                    continue;

                var codePoint = codePoints[sequence[k]];
                var bracket = BidiData.GetBracket(codePoint, out var paired);

                if (bracket == BracketType.Open)
                {
                    if (depth == stackSize)
                        return; // the stack overflowed: no pairs in this sequence at all

                    openerBracket[depth] = paired;
                    openerPosition[depth] = k;
                    depth++;
                }
                else if (bracket == BracketType.Close)
                {
                    var canonical = BidiData.Canonical(codePoint);

                    for (var s = depth - 1; s >= 0; s--)
                    {
                        if (openerBracket[s] != canonical)
                            continue;

                        (pairs ??= []).Add((openerPosition[s], k));
                        depth = s;
                        break;
                    }
                }
            }

            if (pairs == null)
                return;

            pairs.Sort((a, b) => a.Open.CompareTo(b.Open));
            var opposite = embedding == BidiClass.L ? BidiClass.R : BidiClass.L;

            foreach (var (open, close) in pairs)
            {
                var hasEmbedding = false;
                var hasOpposite = false;

                for (var k = open + 1; k < close; k++)
                {
                    var direction = StrongDirection(types[k]);

                    if (direction == embedding)
                    {
                        hasEmbedding = true;
                        break;
                    }

                    if (direction == opposite)
                        hasOpposite = true;
                }

                BidiClass resolvedDirection;

                if (hasEmbedding)
                {
                    resolvedDirection = embedding;
                }
                else if (hasOpposite)
                {
                    // the context before the opening bracket decides (sos when there is no strong type)
                    var context = sos;

                    for (var k = open - 1; k >= 0; k--)
                    {
                        var direction = StrongDirection(types[k]);

                        if (direction != BidiClass.ON)
                        {
                            context = direction;
                            break;
                        }
                    }

                    resolvedDirection = context == opposite ? opposite : embedding;
                }
                else
                {
                    continue;
                }

                Set(open, resolvedDirection);
                Set(close, resolvedDirection);
            }

            void Set(int position, BidiClass direction)
            {
                types[position] = direction;

                // nonspacing marks after the bracket (their type before W1) follow it
                for (var k = position + 1; k < sequence.Length && resolved[sequence[k]] == BidiClass.NSM; k++)
                    types[k] = direction;
            }
        }

        /// <summary>
        /// Rule L1 on one line: segment and paragraph separators, the whitespace and isolate controls before them, and
        /// those at the end of the line get the paragraph level. Characters removed by X9 count as whitespace here
        /// (section 5.2).
        /// </summary>
        /// <param name="types">The original Bidi_Class of the characters of the line.</param>
        /// <param name="levels">The resolved levels of the line, changed in place.</param>
        /// <param name="paragraphLevel">The paragraph embedding level.</param>
        public static void ResetWhitespaceLevels(ReadOnlySpan<BidiClass> types, Span<byte> levels, byte paragraphLevel)
        {
            var trailing = true;

            for (var i = types.Length - 1; i >= 0; i--)
            {
                var type = types[i];

                if (type is BidiClass.S or BidiClass.B)
                {
                    levels[i] = paragraphLevel;
                    trailing = true;
                }
                else if (trailing && IsWhitespaceForLineRule(type))
                {
                    levels[i] = paragraphLevel;
                }
                else
                {
                    trailing = false;
                }
            }

            static bool IsWhitespaceForLineRule(BidiClass type) =>
                type is BidiClass.WS or BidiClass.LRI or BidiClass.RLI or BidiClass.FSI or BidiClass.PDI || IsRemovedByX9(type);
        }

        /// <summary>
        /// Rule L2: the visual order (left to right) of the characters of one line, as indexes into
        /// <paramref name="levels"/>: from the highest level to the lowest odd level, every run of characters at that
        /// level or higher is reversed.
        /// </summary>
        public static void Reorder(ReadOnlySpan<byte> levels, Span<int> visualOrder)
        {
            var length = levels.Length;
            byte highest = 0;
            byte lowest = byte.MaxValue;

            for (var i = 0; i < length; i++)
            {
                visualOrder[i] = i;
                highest = Math.Max(highest, levels[i]);
                lowest = Math.Min(lowest, levels[i]);
            }

            if (length == 0)
                return;

            var lowestOdd = lowest | 1;

            if (highest < lowestOdd)
                return;

            Span<byte> ordered = length <= 256 ? stackalloc byte[length] : new byte[length];
            levels.CopyTo(ordered);

            for (var level = highest; level >= lowestOdd; level--)
            {
                for (var i = 0; i < length; i++)
                {
                    if (ordered[i] < level)
                        continue;

                    var end = i + 1;

                    while (end < length && ordered[end] >= level)
                        end++;

                    visualOrder[i..end].Reverse();
                    ordered[i..end].Reverse();
                    i = end;
                }
            }
        }
    }
}
