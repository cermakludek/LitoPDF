using System.Linq;
using AwesomeAssertions;
using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.FontSubset.Glue;
using LitoPDF.UnitTests.TestEngine;
using NUnit.Framework;

namespace LitoPDF.UnitTests
{
    /// <summary>
    /// Font subsetting through the native HarfBuzz subsetter. A subset must replace exactly the font it was made from:
    /// on Linux a Semibold subset was read back as Bold, so the text drawn in Semibold came out as wrong letters.
    /// </summary>
    [NonParallelizable]
    public class BuiltInFontSubsettingTests
    {
        [TearDown]
        public void TearDown()
        {
            FontManager.RegisterSubsetCallback(null!);
        }

        private static RenderedPdf Render() => RenderedPdf.Render(document => document.Page(page =>
        {
            page.Size(500, 300);
            page.Content().Column(column =>
            {
                column.Item().Text("Regular: Příliš žluťoučký kůň");
                column.Item().Text("Semibold: úpěl ďábelské ódy").SemiBold();
                column.Item().Text("Bold: Předávací protokol").Bold();
                column.Item().Text("Light italic: řeřicha").Light().Italic();
            });
        }));

        [Test]
        public void SubsetDocumentHasTheSameTextAndFontsAsTheFullOne()
        {
            var full = Render();

            FontManager.RegisterSubsetCallback(BuiltInFontSubsetting.Callback);
            var subset = Render();

            subset.Pages[0].Lines.Should().Equal(full.Pages[0].Lines);

            string FontOf(RenderedPdf pdf, string word) => pdf.Pages[0].Find(word).Single().FontName;

            foreach (var word in new[] { "Regular:", "Semibold:", "Bold:", "italic:" })
                FontOf(subset, word).Should().EndWith(FontOf(full, word).Split('+').Last(), $"the word '{word}' keeps its font");

            FontOf(subset, "Semibold:").Should().EndWith("Lato-Semibold");
        }
    }
}
