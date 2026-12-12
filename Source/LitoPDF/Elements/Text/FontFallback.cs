using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using LitoPDF.Drawing;
using LitoPDF.Drawing.Exceptions;
using LitoPDF.Elements.Text.Items;
using LitoPDF.Fluent;
using LitoPDF.Infrastructure;
using SkiaSharp;

namespace LitoPDF.Elements.Text
{
    internal static class FontFallback
    {
        public struct TextRun
        {
            public string Content { get; set; }
            public TextStyle Style { get; set; }
        }

        public class FallbackOption
        {
            public required TextStyle Style { get; set; }
            public required SKFont Font { get; set; }
            public required SKTypeface Typeface { get; set; }
        }

        private static readonly HarfBuzzSharp.UnicodeFunctions Unicode = HarfBuzzSharp.UnicodeFunctions.Default;

        /// <summary>
        /// The fonts a text may use, in order: the font of its style, its <c>TextStyle.Fallback</c> chain and, with the
        /// automatic fallback, every other registered family (<see cref="DocumentSpecificFontManager.FallbackFamilies"/>),
        /// added only when a character is missing in the ones before.
        /// </summary>
        private sealed class FallbackOptions
        {
            private readonly List<FallbackOption> _options = new();
            private readonly DocumentSpecificFontManager _fontManager;
            private readonly TextStyle _style;
            private readonly List<string>? _automatic;
            private int _nextAutomatic;

            public FallbackOptions(TextStyle style, DocumentSpecificFontManager fontManager, bool automatic)
            {
                _fontManager = fontManager;
                _style = style;

                for (var chain = style; chain != null; chain = chain.Fallback)
                    Add(chain);

                if (automatic)
                    _automatic = fontManager.FallbackFamilies().ToList();
            }

            public FallbackOption Primary => _options[0];

            private void Add(TextStyle style)
            {
                var font = _fontManager.ToFont(style);
                _options.Add(new FallbackOption { Style = style, Font = font, Typeface = font.Typeface });
            }

            /// <summary>The option at <paramref name="index"/>, taking the next automatic family when needed; null after the last.</summary>
            public FallbackOption? At(int index)
            {
                while (index >= _options.Count)
                {
                    if (_automatic == null || _nextAutomatic >= _automatic.Count)
                        return null;

                    var family = _automatic[_nextAutomatic++];

                    // a family of the style chain is tried there already
                    if (_options.Any(x => x.Style.FontFamily == family))
                        continue;

                    // the same size, weight and decoration, in the registered family; no further fallback of its own
                    Add(_style with { FontFamily = family, Fallback = null });
                }

                return _options[index];
            }

            public bool Covers(FallbackOption option, string text, int start, int length)
            {
                for (var i = start; i < start + length; i += char.IsSurrogatePair(text, i) ? 2 : 1)
                {
                    var codepoint = char.ConvertToUtf32(text, i);

                    if (!IsInvisible(codepoint) && !_fontManager.ContainsGlyph(option.Font, codepoint))
                        return false;
                }

                return true;
            }

            /// <summary>The first option that has every visible character of the cluster, or null.</summary>
            public FallbackOption? Match(string text, int start, int length)
            {
                for (var index = 0; At(index) is { } option; index++)
                {
                    if (Covers(option, text, start, length))
                        return option;
                }

                return null;
            }

            /// <summary>The first option that has the code point, or null.</summary>
            public FallbackOption? Match(int codepoint)
            {
                for (var index = 0; At(index) is { } option; index++)
                {
                    if (_fontManager.ContainsGlyph(option.Font, codepoint))
                        return option;
                }

                return null;
            }
        }

        /// <summary>
        /// The style of the first font that has <paramref name="codepoint"/>: the font of <paramref name="textStyle"/>, its
        /// fallback chain and, with <paramref name="automatic"/>, the registered families; null when none has it.
        /// </summary>
        public static TextStyle? StyleWithGlyph(TextStyle textStyle, DocumentSpecificFontManager fontManager, bool automatic, int codepoint) =>
            new FallbackOptions(textStyle, fontManager, automatic).Match(codepoint)?.Style;

        /// <summary>
        /// Splits a text into runs of one font each. The font is chosen per grapheme cluster (UAX #29, so a letter keeps
        /// its combining marks): the first font of the style, its fallback chain and (automatic fallback) the registered
        /// families that has every visible character of the cluster. A cluster of the scripts Common or Inherited (spaces,
        /// digits, punctuation) stays in the current fallback font when that font has it and the next cluster of a real
        /// script uses the same font, so a phrase of, say, Arabic words is shaped as one run.
        /// </summary>
        /// <exception cref="DocumentDrawingException">A character no font has, when <paramref name="checkGlyphs"/> is set.</exception>
        public static List<TextRun> SplitWithFontFallback(this string text, TextStyle textStyle,
            DocumentSpecificFontManager fontManager, bool checkGlyphs, bool automatic)
        {
            var options = new FallbackOptions(textStyle, fontManager, automatic);
            var runs = new List<TextRun>();

            FallbackOption? current = null;
            var runStart = 0;
            var index = 0;

            while (index < text.Length)
            {
                var length = StringInfo.GetNextTextElementLength(text.AsSpan(index));

                // a cluster that never draws a glyph stays in the current run, whatever font it is in
                if (IsInvisibleCluster(text, index, length))
                {
                    index += length;
                    continue;
                }

                var option = current != null && current != options.Primary && IsCommonOrInherited(text, index)
                             && options.Covers(current, text, index, length) && NextScriptOption(options, text, index + length) == current
                    ? current
                    : options.Match(text, index, length) ?? Missing(options, text, index, length, checkGlyphs);

                if (current == null)
                {
                    current = option;
                }
                else if (option != current)
                {
                    runs.Add(new TextRun { Content = text.Substring(runStart, index - runStart), Style = current.Style });
                    runStart = index;
                    current = option;
                }

                index += length;
            }

            runs.Add(new TextRun { Content = text.Substring(runStart), Style = (current ?? options.Primary).Style });
            return runs;
        }

        /// <summary>The font of the next cluster of a script other than Common and Inherited, or null at the end of the text.</summary>
        private static FallbackOption? NextScriptOption(FallbackOptions options, string text, int index)
        {
            while (index < text.Length)
            {
                var length = StringInfo.GetNextTextElementLength(text.AsSpan(index));

                if (!IsInvisibleCluster(text, index, length) && !IsCommonOrInherited(text, index))
                    return options.Match(text, index, length);

                index += length;
            }

            return null;
        }

        private static bool IsCommonOrInherited(string text, int index)
        {
            var script = Unicode.GetScript(char.ConvertToUtf32(text, index));
            return script == HarfBuzzSharp.Script.Common || script == HarfBuzzSharp.Script.Inherited || script == HarfBuzzSharp.Script.Unknown;
        }

        private static bool IsInvisibleCluster(string text, int start, int length)
        {
            for (var i = start; i < start + length; i += char.IsSurrogatePair(text, i) ? 2 : 1)
            {
                if (!IsInvisible(char.ConvertToUtf32(text, i)))
                    return false;
            }

            return true;
        }

        /// <summary>
        /// A cluster no font has completely: an error with <paramref name="checkGlyphs"/> (naming the first character no
        /// font has), else the first font that has its first character, else the primary font (a placeholder box).
        /// </summary>
        private static FallbackOption Missing(FallbackOptions options, string text, int start, int length, bool checkGlyphs)
        {
            if (checkGlyphs)
            {
                for (var i = start; i < start + length; i += char.IsSurrogatePair(text, i) ? 2 : 1)
                {
                    var codepoint = char.ConvertToUtf32(text, i);

                    if (!IsInvisible(codepoint) && options.Match(codepoint) == null)
                        throw CreateNotMatchingFontException(codepoint);
                }

                // every character is in some font, but no font has them all: the font of the first character
            }

            return options.Match(char.ConvertToUtf32(text, start)) ?? options.Primary;
        }

        private static Exception CreateNotMatchingFontException(int codepoint)
        {
            var character = char.ConvertFromUtf32(codepoint);
            var unicode = $"U-{codepoint:X4}";

            var proposedFonts = FindFontsContainingGlyph(codepoint).ToArray();
            var proposedFontsFormatted = proposedFonts.Any() ? string.Join(", ", proposedFonts) : "no fonts available";

            return new DocumentDrawingException(
                $"Could not find an appropriate font fallback for glyph: {unicode} '{character}'. " +
                $"Neither the font of the text, its fallback fonts nor any registered font contains it. " +
                $"Font families available on current environment that contain this glyph: {proposedFontsFormatted}. " +
                $"Possible solutions: " +
                $"1) Register a font that contains it (DocumentSettings.Fonts or FontManager.RegisterFont): with the automatic font fallback (Settings.AutomaticFontFallback, on by default) it is then used for this character. " +
                $"2) Use one of the listed fonts as the primary font in your document. " +
                $"3) Configure the fallback TextStyle using the 'TextStyle.Fallback' method with one of the listed fonts. " +
                $"You can disable this check for a document with 'DocumentSettings.CheckIfAllTextGlyphsAreAvailable' or for all documents with the 'Settings.CheckIfAllTextGlyphsAreAvailable' option set to 'false'. " +
                $"However, the character is then drawn as a placeholder box without any warning.");

            static IEnumerable<string> FindFontsContainingGlyph(int codepoint)
            {
                var fontManager = SKFontManager.Default;

                foreach (var family in fontManager.GetFontFamilies())
                {
                    using var typeface = fontManager.MatchFamily(family);

                    if (typeface == null)
                        continue;

                    using var font = new SKFont(typeface);

                    if (font.ContainsGlyph(codepoint))
                        yield return typeface.FamilyName;
                }
            }
        }

        /// <summary>
        /// Characters that never draw a glyph: the Unicode default ignorable code points (format controls such as
        /// the zero width space and joiners, the soft hyphen, variation selectors). HarfBuzz draws them as nothing,
        /// so a font does not need to contain them. Control characters (e.g. a tab) are not among them:
        /// a font without them draws a placeholder box.
        /// </summary>
        internal static bool IsInvisible(int codepoint)
        {
            return codepoint is 0x00AD or 0x034F or 0x061C or 0x115F or 0x1160 or 0x3164 or 0xFFA0
                or (>= 0x17B4 and <= 0x17B5)
                or (>= 0x180B and <= 0x180F)
                or (>= 0x200B and <= 0x200F)
                or (>= 0x202A and <= 0x202E)
                or (>= 0x2060 and <= 0x206F)
                or (>= 0xFE00 and <= 0xFE0F)
                or 0xFEFF
                or (>= 0xFFF0 and <= 0xFFF8)
                or (>= 0x1BCA0 and <= 0x1BCA3)
                or (>= 0x1D173 and <= 0x1D17A)
                or (>= 0xE0000 and <= 0xE0FFF);
        }

        /// <summary>Whether <see cref="ApplyFontFallback"/> would split any span (the same tests, without making new items).</summary>
        public static bool NeedsFontFallback(this List<ITextBlockItem> textBlockItems, IPageContext pageContext)
        {
            var checkGlyphs = pageContext.Settings.CheckIfAllTextGlyphsAreAvailable;
            var automatic = pageContext.Settings.AutomaticFontFallback;

            foreach (var textBlockItem in textBlockItems)
            {
                if (textBlockItem is TextBlockPageNumber or TextBlockElement)
                    continue;

                if (textBlockItem is not TextBlockSpan textBlockSpan)
                    return true; // ApplyFontFallback reports the unsupported item

                if (!checkGlyphs && !automatic && textBlockSpan.Style.Fallback == null)
                    continue;

                if (!pageContext.FontManager.ContainsAllGlyphs(pageContext.FontManager.ToFont(textBlockSpan.Style), textBlockSpan.Text))
                    return true;
            }

            return false;
        }

        public static IEnumerable<ITextBlockItem> ApplyFontFallback(this ICollection<ITextBlockItem> textBlockItems,
            IPageContext pageContext)
        {
            var checkGlyphs = pageContext.Settings.CheckIfAllTextGlyphsAreAvailable;
            var automatic = pageContext.Settings.AutomaticFontFallback;

            foreach (var textBlockItem in textBlockItems)
            {
                if (textBlockItem is TextBlockPageNumber or TextBlockElement)
                {
                    yield return textBlockItem;
                }
                else if (textBlockItem is TextBlockSpan textBlockSpan)
                {
                    if (!checkGlyphs && !automatic && textBlockSpan.Style.Fallback == null)
                    {
                        yield return textBlockSpan;
                        continue;
                    }

                    // the common case: the span's own font has every character, so the split would return the span unchanged
                    if (pageContext.FontManager.ContainsAllGlyphs(pageContext.FontManager.ToFont(textBlockSpan.Style), textBlockSpan.Text))
                    {
                        yield return textBlockSpan;
                        continue;
                    }

                    var textRuns = textBlockSpan.Text.SplitWithFontFallback(textBlockSpan.Style, pageContext.FontManager, checkGlyphs, automatic);

                    for (var i = 0; i < textRuns.Count; i++)
                    {
                        var newElement = textBlockSpan.CopyWithText(textRuns[i].Content);
                        newElement.Style = textRuns[i].Style;
                        newElement.ContinuesInNextItem = i < textRuns.Count - 1 || textBlockSpan.ContinuesInNextItem;

                        yield return newElement;
                    }
                }
                else
                {
                    throw new NotSupportedException();
                }
            }
        }
    }
}
