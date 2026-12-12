#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using LitoPDF.Drawing;
using LitoPDF.Drawing.Exceptions;
using LitoPDF.Fluent;
using LitoPDF.Infrastructure;
using NUnit.Framework;

namespace LitoPDF.UnitTests.Bidi
{
    /// <summary>
    /// The automatic font fallback over registered fonts: a character the font of the text lacks is drawn with the
    /// first registered font that has it (document fonts, then global registrations), per grapheme cluster, keeping a
    /// phrase of one script in one font; the missing-glyph error stays when no registered font has the character.
    /// The test fonts are registered per document only, so other tests do not see them.
    /// </summary>
    [TestFixture]
    public class AutomaticFontFallbackTests
    {
        private static string FontOf(byte[] pdf, string character) =>
            BidiPdf.Letters(pdf).First(x => x.Value == character).FontName ?? string.Empty;

        [Test]
        public void HebrewAndArabic_AreDrawnWithTheRegisteredFonts()
        {
            var pdf = BidiPdf.Text("Lato: abc, hebrejsky שלום, arabsky مرحبا.");

            FontOf(pdf, "a").Should().Contain("Lato");
            FontOf(pdf, "ש").Should().Contain("NotoSansHebrew");
            FontOf(pdf, "م").Should().Contain("NotoSansArabic");
        }

        [Test]
        public void TheSpaceInsideAPhrase_StaysInTheFallbackFont_TheSpacesAroundItInTheTextFont()
        {
            var pdf = BidiPdf.Text("Text שלום עולם text");
            var letters = BidiPdf.Letters(pdf);

            // content order: "Text ", the Hebrew run, " text"
            var spaces = letters.Where(x => x.Value == " ").ToList();
            spaces.Should().HaveCount(3);
            spaces[0].FontName.Should().Contain("Lato");
            spaces[1].FontName.Should().Contain("NotoSansHebrew");
            spaces[2].FontName.Should().Contain("Lato");
        }

        [Test]
        public void ArabicLetters_AreJoined()
        {
            // beh beh beh joined (initial, medial, final forms) is narrower than three isolated behs
            var joined = BidiPdf.Letters(BidiPdf.Text("ببب")).Where(x => x.Value == "ب").Sum(x => x.Width);
            var isolated = BidiPdf.Letters(BidiPdf.Text("ب ب ب")).Where(x => x.Value == "ب").Sum(x => x.Width);

            joined.Should().BeLessThan(isolated * 0.9);
        }

        [Test]
        public void CombiningMarks_StayWithTheirBaseLetter()
        {
            // shin with a qamats (U+05B8): one cluster, both in the Hebrew font
            var pdf = BidiPdf.Text("Text שָלוֹם");
            BidiPdf.Letters(pdf).Where(x => x.Value is "ש" or "ל").Select(x => x.FontName).Should().AllSatisfy(x => x.Should().Contain("NotoSansHebrew"));
            BidiPdf.LogicalText(pdf).Should().Be("Text שָלוֹם");
        }

        [Test]
        public void OptOut_KeepsTheMissingGlyphError_NamingTheCharacter()
        {
            var action = () => BidiPdf.Text("Text שלום", settings: BidiPdf.Settings(automaticFallback: false));

            action.Should().Throw<DocumentDrawingException>().WithMessage("*U-05E9 'ש'*");
        }

        [Test]
        public void WithoutARegisteredFontForTheCharacter_TheErrorStays()
        {
            var action = () => BidiPdf.Text("Kanji 漢");

            action.Should().Throw<DocumentDrawingException>().WithMessage("*U-6F22*registered font*");
        }

        [Test]
        public void WithoutTheGlyphCheck_AMissingCharacterIsAPlaceholder()
        {
            var action = () => BidiPdf.Text("Kanji 漢", settings: BidiPdf.Settings(checkGlyphs: false));

            action.Should().NotThrow();
        }

        [Test]
        public void TheExplicitFallbackChain_WorksWithoutTheAutomaticFallback()
        {
            var pdf = BidiPdf.Generate(page => page.Content().Text(t =>
                t.Span("abc שלום").Style(TextStyle.Default.Fallback(x => x.FontFamily(BidiPdf.HebrewFamily)))),
                BidiPdf.Settings(automaticFallback: false));

            FontOf(pdf, "ש").Should().Contain("NotoSansHebrew");
        }

        [Test]
        public void FallbackFamilies_AreTheDocumentFontsFirst_ThenTheGlobalRegistrations()
        {
            var fontManager = FontManager.MakeDocumentSpecific();

            using (var arabic = new MemoryStream(BidiPdf.Arabic))
                fontManager.RegisterFont(arabic);
            using (var hebrew = new MemoryStream(BidiPdf.Hebrew))
                fontManager.RegisterFont(hebrew);

            var families = fontManager.FallbackFamilies().ToList();

            families.Take(3).Should().Equal(BidiPdf.ArabicFamily, BidiPdf.HebrewFamily, "Lato");
            families.Should().OnlyHaveUniqueItems();
            fontManager.DisposeDocumentSpecificObjects();
        }

        [Test]
        public void AutomaticFallbackIsOnByDefault()
        {
            Settings.AutomaticFontFallback.Should().BeTrue();
        }
    }

    /// <summary>
    /// Rule L4 (mirroring) is done by HarfBuzz when it shapes a run right to left. Checked against the UCD file
    /// BidiMirroring.txt: every mirrored character whose mirror the default font has is drawn with the mirror's glyph.
    /// </summary>
    [TestFixture]
    public class BidiMirroringTests
    {
        [Test]
        public void RightToLeftRuns_DrawTheMirroredGlyph_OfEveryPairOfBidiMirroringTxt()
        {
            var pairs = new List<(int Character, int Mirror)>();

            foreach (var line in File.ReadLines(Path.Combine(TestContext.CurrentContext.TestDirectory, "Resources", "Unicode", "BidiMirroring.txt")))
            {
                var data = line.Split('#')[0].Trim();

                if (data.Length == 0)
                    continue;

                var fields = data.Split(';');
                pairs.Add((int.Parse(fields[0].Trim(), NumberStyles.HexNumber), int.Parse(fields[1].Trim(), NumberStyles.HexNumber)));
            }

            pairs.Should().HaveCountGreaterThan(400);

            // the generated table of the library (the ToUnicode text of a mirrored glyph) is the same file
            pairs.Should().AllSatisfy(x => LitoPDF.Drawing.Bidi.BidiData.GetMirror(x.Character).Should().Be(x.Mirror));
            LitoPDF.Drawing.Bidi.BidiData.GetMirror('a').Should().Be(-1);

            var fontManager = FontManager.MakeDocumentSpecific();
            var style = TextStyle.LibraryDefault;
            var font = fontManager.ToFont(style);
            var shaper = fontManager.ToTextShaper(style);
            var checkedPairs = 0;

            foreach (var (character, mirror) in pairs)
            {
                if (!font.ContainsGlyph(character) || !font.ContainsGlyph(mirror))
                    continue;

                var text = char.ConvertFromUtf32(character);
                var rightToLeft = shaper.Shape(text, TextDirection.RightToLeft);
                var leftToRight = shaper.Shape(text, TextDirection.LeftToRight);

                rightToLeft[0].Codepoint.Should().Be(font.GetGlyph(mirror), $"U+{character:X4} drawn right to left is its mirror U+{mirror:X4}");
                leftToRight[0].Codepoint.Should().Be(font.GetGlyph(character));
                checkedPairs++;
            }

            TestContext.Out.WriteLine($"{checkedPairs} mirrored pairs checked in Lato");
            checkedPairs.Should().BeGreaterThan(10);
            fontManager.DisposeDocumentSpecificObjects();
        }
    }
}
