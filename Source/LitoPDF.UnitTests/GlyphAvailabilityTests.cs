using System;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using LitoPDF.Drawing;
using LitoPDF.Drawing.Exceptions;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;
using NUnit.Framework;

namespace LitoPDF.UnitTests
{
    /// <summary>
    /// A character that no font of the text style contains used to be drawn silently as a placeholder box ("tofu")
    /// unless a debugger was attached. It is an error now, unless a fallback font covers the character.
    /// </summary>
    [NonParallelizable]
    public class GlyphAvailabilityTests
    {
        // the test font contains digits and capital letters, but no accented letters
        private const string BarcodeFont = "Libre Barcode 39";

        [OneTimeSetUp]
        public void RegisterBarcodeFont()
        {
            using var stream = File.OpenRead("Resources/FontContent.ttf");
            FontManager.RegisterFont(stream);
        }

        private static Action Generate(Action<TextDescriptor> content)
        {
            return () => Document
                .Create(document => document.Page(page =>
                {
                    page.Size(PageSizes.A6);
                    page.Content().Text(content);
                }))
                .GeneratePdf();
        }

        [Test]
        public void CheckIsEnabledByDefault()
        {
            Settings.CheckIfAllTextGlyphsAreAvailable.Should().BeTrue();
        }

        [Test]
        public void MissingGlyphThrowsClearError()
        {
            // the default font (Lato) has no Greek letters
            Generate(text => text.Span("Kanji: \u6F22"))
                .Should().Throw<DocumentDrawingException>()
                .WithMessage("*U-6F22 '\u6F22'*");
        }

        [Test]
        public void MissingGlyphCoveredByFallbackDoesNotThrow()
        {
            Generate(text => text.Span("\u00C9TAT 42").FontFamily(BarcodeFont).Fallback(x => x.FontFamily(Fonts.Lato)))
                .Should().NotThrow();
        }

        [Test]
        public void MissingGlyphNotCoveredByFallbackThrows()
        {
            Generate(text => text.Span("\u00C9TAT \u6F22").FontFamily(BarcodeFont).Fallback(x => x.FontFamily(Fonts.Lato)))
                .Should().Throw<DocumentDrawingException>()
                .WithMessage("*U-6F22*");
        }

        [Test]
        public void CharactersWithoutGlyphAreNotChecked()
        {
            // a zero width space, a word joiner and a soft hyphen draw nothing, so no font has to contain them
            Generate(text => text.Span("zero\u200Bwidth word\u2060joiner soft\u00ADhyphen"))
                .Should().NotThrow();
        }

        [Test]
        public void ControlCharacterWithoutGlyphThrows()
        {
            // the default font has no glyph for the bell character, so it would be drawn as a placeholder box
            Generate(text => text.Span("bell\u0007here"))
                .Should().Throw<DocumentDrawingException>()
                .WithMessage("*U-0007*");
        }

        [Test]
        public void TabIsDrawnAsSpace()
        {
            // text pasted from other applications often contains tabs; LitoPDF has no tab stops and draws a space
            Generate(text => text.Span("tab\there"))
                .Should().NotThrow();

            var pdf = TestEngine.RenderedPdf.Render(document => document.Page(page => page.Content().Text("tab\there")));
            var words = pdf.Pages[0].Words.Select(x => x.Text).ToList();
            words.Should().Equal("tab", "here");
        }
    }
}
