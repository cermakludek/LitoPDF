using System.Linq;
using AwesomeAssertions;
using LitoPDF.Fluent;
using LitoPDF.UnitTests.TestEngine;
using NUnit.Framework;

namespace LitoPDF.UnitTests
{
    /// <summary>Text written with the default font must come back unchanged when the PDF is read.</summary>
    public class TextExtractionTests
    {
        private static string[] RenderWords(string text) => RenderedPdf
            .Render(document => document.Page(page => page.Content().Text(text)))
            .Pages.SelectMany(x => x.Words)
            .Select(x => x.Text)
            .ToArray();

        [Test]
        public void CzechTextWithDefaultFont()
        {
            // the former default font (Lato 1.104) had no Czech letters such as ř, ů or ď
            RenderWords("Příliš žluťoučký kůň úpěl ďábelské ódy")
                .Should().Equal("Příliš", "žluťoučký", "kůň", "úpěl", "ďábelské", "ódy");
        }

        [Test]
        public void LetterPairsThatFontsJoinIntoLigatures()
        {
            // Lato 2 has ligatures such as "tt"; a ligature glyph is not mapped back to its letters in the PDF
            RenderWords("Bottom office affix fluffy")
                .Should().Equal("Bottom", "office", "affix", "fluffy");
        }
    }
}
