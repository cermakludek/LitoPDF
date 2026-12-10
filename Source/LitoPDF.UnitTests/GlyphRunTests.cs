using System.Linq;
using System.Text;
using AwesomeAssertions;
using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.Infrastructure;
using NUnit.Framework;

namespace LitoPDF.UnitTests
{
    /// <summary>
    /// The glyph run keeps the characters of every glyph, which the PDF writer turns into the ToUnicode map (WI-07352).
    /// </summary>
    [TestFixture]
    public class GlyphRunTests
    {
        private static GlyphRun Run(string text, int start = 0, int? end = null)
        {
            var style = TextStyle.Default.ApplyGlobalStyle();
            var result = FontManager.MakeDocumentSpecific().ToTextShaper(style).Shape(text);
            return result.PositionText(start, end ?? result.Length - 1, style)!;
        }

        private static string Characters(GlyphRun run)
        {
            var builder = new StringBuilder();
            for (var i = 0; i < run.Count; i++)
                builder.Append(run.CharactersOf(i));
            return builder.ToString();
        }

        [TestCase("Žluťoučký kůň úpěl ďábelské ódy")]
        [TestCase("Zażółć gęślą jaźń")]
        [TestCase("Ľahký kôň ďatľa")]
        [TestCase("12 345,50 Kč")]
        public void CharactersOfAllGlyphs_GiveBackTheText(string text)
        {
            Characters(Run(text)).Should().Be(text);
        }

        [Test]
        public void DecomposedAccent_StaysWithItsCluster()
        {
            // "e" + combining acute: one or two glyphs, but the characters of the cluster come out once
            const string text = "Café ok";

            Characters(Run(text)).Should().Be(text);
        }

        [Test]
        public void PartOfTheText_GivesItsCharacters()
        {
            var full = Run("Strana 12 z 34");

            // glyphs 7 and 8 of a Latin text without ligatures are "12"
            var part = Run("Strana 12 z 34", 7, 8);

            Characters(part).Should().Be("12");
            part.Positions[0].X.Should().Be(0);
            full.Count.Should().Be("Strana 12 z 34".Length);
        }

        [Test]
        public void RightToLeftText_KeepsCharactersInVisualOrder()
        {
            var style = TextStyle.Default.DirectionFromRightToLeft().ApplyGlobalStyle();
            var result = FontManager.MakeDocumentSpecific().ToTextShaper(style).Shape("abc");
            var run = result.PositionText(0, result.Length - 1, style)!;

            Characters(run).Should().HaveLength(3);
            new string(Characters(run).OrderBy(c => c).ToArray()).Should().Be("abc");
        }

        [Test]
        public void SkTextBlob_IsBuiltFromTheRun()
        {
            using var blob = Run("Hello").ToSkTextBlob();

            blob.Bounds.Width.Should().BeGreaterThan(0);
        }
    }
}
