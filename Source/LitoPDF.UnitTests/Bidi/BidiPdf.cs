#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.Infrastructure;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace LitoPDF.UnitTests.Bidi
{
    /// <summary>Documents with Hebrew and Arabic text (fonts of the document only, never registered globally) read back with PdfPig.</summary>
    internal static class BidiPdf
    {
        public const string ArabicFamily = "Noto Sans Arabic";
        public const string HebrewFamily = "Noto Sans Hebrew";

        private static byte[] Font(string fileName) =>
            File.ReadAllBytes(Path.Combine(NUnit.Framework.TestContext.CurrentContext.TestDirectory, "Resources", "Fonts", fileName));

        public static byte[] Arabic { get; } = Font("NotoSansArabic-Regular.ttf");
        public static byte[] Hebrew { get; } = Font("NotoSansHebrew-Regular.ttf");

        /// <summary>The settings of a document with both test fonts, the automatic fallback as given.</summary>
        public static DocumentSettings Settings(bool? automaticFallback = null, bool? checkGlyphs = null) => new()
        {
            Fonts = [Arabic, Hebrew],
            AutomaticFontFallback = automaticFallback,
            CheckIfAllTextGlyphsAreAvailable = checkGlyphs,
        };

        public static byte[] Generate(Action<PageDescriptor> page, DocumentSettings? settings = null, Action<DocumentMetadata>? metadata = null)
        {
            var document = Document.Create(container => container.Page(x =>
            {
                x.Size(500, 300);
                x.Margin(20);
                x.DefaultTextStyle(style => style.FontSize(12));
                page(x);
            }));

            var meta = new DocumentMetadata { Settings = settings ?? Settings(), Title = "bidi", Language = "cs-CZ" };
            metadata?.Invoke(meta);
            return document.WithMetadata(meta).GeneratePdf();
        }

        public static byte[] Text(string text, bool rightToLeft = false, float width = 460, DocumentSettings? settings = null) => Generate(page =>
        {
            if (rightToLeft)
                page.ContentFromRightToLeft();

            page.Content().Width(width).Text(text);
        }, settings);

        /// <summary>
        /// The text of the first page in content-stream order, with the glyphs of every marked-content sequence that has
        /// an <c>/ActualText</c> replaced by that text: what an extractor that honours ActualText reads.
        /// </summary>
        public static string LogicalText(byte[] pdf, int pageNumber = 1)
        {
            using var document = PdfDocument.Open(pdf);
            var page = document.GetPage(pageNumber);

            var replaced = new Dictionary<(string, double, double), int>();
            var actualTexts = new List<string>();

            foreach (var element in page.GetMarkedContents())
                Collect(element);

            var builder = new StringBuilder();
            var emitted = new HashSet<int>();

            foreach (var letter in page.Letters)
            {
                if (replaced.TryGetValue(Key(letter), out var index))
                {
                    if (emitted.Add(index))
                        builder.Append(actualTexts[index]);

                    continue;
                }

                builder.Append(letter.Value);
            }

            return builder.ToString();

            void Collect(MarkedContentElement element)
            {
                if (element.ActualText != null)
                {
                    actualTexts.Add(element.ActualText);

                    foreach (var letter in AllLetters(element))
                        replaced[Key(letter)] = actualTexts.Count - 1;

                    return;
                }

                foreach (var child in element.Children)
                    Collect(child);
            }

            static IEnumerable<Letter> AllLetters(MarkedContentElement element) =>
                element.Letters.Concat(element.Children.SelectMany(AllLetters));

            static (string, double, double) Key(Letter letter) =>
                (letter.Value, Math.Round(letter.StartBaseLine.X, 3), Math.Round(letter.StartBaseLine.Y, 3));
        }

        /// <summary>The letters of the first page in content-stream order.</summary>
        public static IReadOnlyList<Letter> Letters(byte[] pdf)
        {
            using var document = PdfDocument.Open(pdf);
            return document.GetPage(1).Letters.ToList();
        }
    }
}
