using System;
using System.Collections.Generic;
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

        private static SKFontManager FontManager => SKFontManager.Default;

        public static IEnumerable<TextRun> SplitWithFontFallback(this string text, TextStyle textStyle,
            DocumentSpecificFontManager fontManager, bool checkGlyphs)
        {
            var fallbackOptions = GetFallbackOptions(textStyle, fontManager).ToArray();

            var spanStartIndex = 0;
            var spanFallbackOption = fallbackOptions[0];

            for (var i = 0; i < text.Length; i += char.IsSurrogatePair(text, i) ? 2 : 1)
            {
                var codepoint = char.ConvertToUtf32(text, i);

                // a character that never draws a glyph stays in the current run, whatever font it is in
                if (IsInvisible(codepoint))
                    continue;

                var newFallbackOption = MatchFallbackOption(fallbackOptions, codepoint, fontManager, checkGlyphs);

                if (newFallbackOption == spanFallbackOption)
                    continue;

                yield return new TextRun
                {
                    Content = text.Substring(spanStartIndex, i - spanStartIndex),
                    Style = spanFallbackOption.Style
                };

                spanStartIndex = i;
                spanFallbackOption = newFallbackOption;
            }

            if (spanStartIndex > text.Length)
                yield break;

            yield return new TextRun
            {
                Content = text.Substring(spanStartIndex, text.Length - spanStartIndex),
                Style = spanFallbackOption.Style
            };

            static IEnumerable<FallbackOption> GetFallbackOptions(TextStyle? textStyle,
                DocumentSpecificFontManager fontManager)
            {
                while (textStyle != null)
                {
                    var font = fontManager.ToFont(textStyle);

                    yield return new FallbackOption
                    {
                        Style = textStyle,
                        Font = font,
                        Typeface = font.Typeface
                    };

                    textStyle = textStyle.Fallback;
                }
            }

            static FallbackOption MatchFallbackOption(ICollection<FallbackOption> fallbackOptions, int codepoint, DocumentSpecificFontManager fontManager, bool checkGlyphs)
            {
                foreach (var fallbackOption in fallbackOptions)
                {
                    if (fontManager.ContainsGlyph(fallbackOption.Font, codepoint))
                        return fallbackOption;
                }

                if (checkGlyphs)
                    throw CreateNotMatchingFontException(codepoint);

                return fallbackOptions.First();
            }

            static Exception CreateNotMatchingFontException(int codepoint)
            {
                var character = char.ConvertFromUtf32(codepoint);
                var unicode = $"U-{codepoint:X4}";

                var proposedFonts = FindFontsContainingGlyph(codepoint).ToArray();
                var proposedFontsFormatted = proposedFonts.Any() ? string.Join(", ", proposedFonts) : "no fonts available";

                return new DocumentDrawingException(
                    $"Could not find an appropriate font fallback for glyph: {unicode} '{character}'. " +
                    $"Font families available on current environment that contain this glyph: {proposedFontsFormatted}. " +
                    $"Possible solutions: " +
                    $"1) Use one of the listed fonts as the primary font in your document. " +
                    $"2) Configure the fallback TextStyle using the 'TextStyle.Fallback' method with one of the listed fonts. " +
                    $"You can disable this check for a document with 'DocumentSettings.CheckIfAllTextGlyphsAreAvailable' or for all documents with the 'Settings.CheckIfAllTextGlyphsAreAvailable' option set to 'false'. " +
                    $"However, the character is then drawn as a placeholder box without any warning.");
            }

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

            foreach (var textBlockItem in textBlockItems)
            {
                if (textBlockItem is TextBlockPageNumber or TextBlockElement)
                    continue;

                if (textBlockItem is not TextBlockSpan textBlockSpan)
                    return true; // ApplyFontFallback reports the unsupported item

                if (!checkGlyphs && textBlockSpan.Style.Fallback == null)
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

            foreach (var textBlockItem in textBlockItems)
            {
                if (textBlockItem is TextBlockPageNumber or TextBlockElement)
                {
                    yield return textBlockItem;
                }
                else if (textBlockItem is TextBlockSpan textBlockSpan)
                {
                    if (!checkGlyphs && textBlockSpan.Style.Fallback == null)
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

                    var textRuns = textBlockSpan.Text.SplitWithFontFallback(textBlockSpan.Style, pageContext.FontManager, checkGlyphs);

                    foreach (var textRun in textRuns)
                    {
                        var newElement = textBlockSpan switch
                        {
                            TextBlockHyperlink hyperlink => new TextBlockHyperlink { Url = hyperlink.Url },
                            TextBlockSectionLink sectionLink => new TextBlockSectionLink { SectionName = sectionLink.SectionName },
                            TextBlockSpan => new TextBlockSpan()
                        };

                        newElement.Text = textRun.Content;
                        newElement.Style = textRun.Style;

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
