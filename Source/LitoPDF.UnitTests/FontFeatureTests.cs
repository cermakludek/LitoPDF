#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text;
using AwesomeAssertions;
using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;
using LitoPDF.UnitTests.Pdf;
using NUnit.Framework;
using UglyToad.PdfPig;

namespace LitoPDF.UnitTests
{
    /// <summary>
    /// OpenType feature control per text style: the defaults (standard ligatures off, kerning on), features turned on and
    /// off, inheritance, and lossless text extraction of ligatures and of glyphs shared by two characters.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class FontFeatureTests
    {
        // Source Sans 3 (Resources/Fonts) has smcp and c2sc, which Lato lacks
        private const string SmallCapsFamily = "LitoPDF Feature Test Sans";
        private static readonly DateTime Date = new(2026, 12, 10, 13, 5, 9, DateTimeKind.Utc);

        [OneTimeSetUp]
        public void RegisterFont()
        {
            using var stream = File.OpenRead(Path.Combine(TestContext.CurrentContext.TestDirectory, "Resources", "Fonts", "SourceSans3-Regular.otf"));
            FontManager.RegisterFontWithCustomName(SmallCapsFamily, stream);
        }

        private static TextShapingResult Shape(string text, Func<TextStyle, TextStyle>? style = null)
        {
            var resolved = (style?.Invoke(TextStyle.Default) ?? TextStyle.Default).ApplyGlobalStyle();
            return FontManager.MakeDocumentSpecific().ToTextShaper(resolved).Shape(text);
        }

        private static float Width(TextShapingResult result) => result.MeasureWidth(0, result.Length - 1).Width;

        private static byte[] Pdf(Action<TextDescriptor> text, bool uncompressed = false) =>
            PdfWriterScope.GenerateWithLitoPdf(Document.Create(d => d.Page(page =>
            {
                page.Size(400, 300);
                page.Margin(10);
                page.Content().Text(text);
            })).WithMetadata(new DocumentMetadata
            {
                CreationDate = Date,
                ModifiedDate = Date,
                Compression = uncompressed ? PdfCompression.None : PdfCompression.Optimal
            }));

        [Test]
        public void Default_HasNoStandardLigatures()
        {
            Shape("office affix fluffy").Length.Should().Be("office affix fluffy".Length);
        }

        [Test]
        public void Ligatures_JoinLettersIntoOneGlyph()
        {
            Shape("office affix fluffy", x => x.Ligatures()).Length.Should().BeLessThan("office affix fluffy".Length);
            Shape("office", x => x.FontFeature(FontFeatures.StandardLigatures)).Length.Should().BeLessThan(6);
        }

        [Test]
        public void Ligatures_AreExtractedAsTheirLetters()
        {
            var pdf = Pdf(t => t.Span("office affix fluffy flow").Ligatures());
            PdfWriterScope.Keep("feature-ligatures", pdf);

            using var document = PdfDocument.Open(pdf);
            var page = document.GetPage(1);

            page.Letters.Should().Contain(x => x.Value.Length > 1, "a ligature glyph stands for several letters");
            page.GetWords().Select(x => x.Text).Should().Equal("office", "affix", "fluffy", "flow");
        }

        [Test]
        public void TabularNumbers_GiveEveryDigitTheSameWidth()
        {
            var ones = Width(Shape("1111111", x => x.TabularNumbers()));
            var zeros = Width(Shape("0000000", x => x.TabularNumbers()));
            ones.Should().BeApproximately(zeros, 0.001f);

            var proportionalOnes = Width(Shape("1111111", x => x.ProportionalNumbers()));
            var proportionalZeros = Width(Shape("0000000", x => x.ProportionalNumbers()));
            proportionalOnes.Should().NotBeApproximately(proportionalZeros, 0.1f);
        }

        [Test]
        public void Kerning_IsOnByDefault_AndCanBeTurnedOff()
        {
            var kerned = Width(Shape("AVAVAV To Ty"));
            var explicitKerning = Width(Shape("AVAVAV To Ty", x => x.Kerning()));
            var unkerned = Width(Shape("AVAVAV To Ty", x => x.Kerning(false)));

            explicitKerning.Should().Be(kerned);
            unkerned.Should().BeGreaterThan(kerned + 1);
        }

        [Test]
        public void OldstyleNumbers_ChangeTheGlyphs()
        {
            var lining = Shape("0123456789");
            var oldstyle = Shape("0123456789", x => x.OldstyleNumbers());

            Enumerable.Range(0, 10).Select(i => oldstyle[i].Codepoint).Should().NotEqual(Enumerable.Range(0, 10).Select(i => lining[i].Codepoint));
        }

        [Test]
        public void SmallCaps_UseTheSmallCapitalGlyphs_AndExtractAsTyped()
        {
            var plain = Shape("Small caps", x => x.FontFamily(SmallCapsFamily));
            var smallCaps = Shape("Small caps", x => x.FontFamily(SmallCapsFamily).SmallCaps());

            smallCaps[1].Codepoint.Should().NotBe(plain[1].Codepoint, "m becomes a small capital");
            smallCaps[0].Codepoint.Should().Be(plain[0].Codepoint, "smcp leaves capitals alone");

            var pdf = Pdf(t => t.Span("Small caps heading").FontFamily(SmallCapsFamily).SmallCaps());
            using var document = PdfDocument.Open(pdf);
            document.GetPage(1).GetWords().Select(x => x.Text).Should().Equal("Small", "caps", "heading");
        }

        [Test]
        public void AGlyphSharedByTwoCharacters_IsWrittenWithActualText()
        {
            // all small caps: "a" (smcp) and "A" (c2sc) become the same small capital glyph
            var shaped = Shape("Aa", x => x.FontFamily(SmallCapsFamily).AllSmallCaps());
            shaped[0].Codepoint.Should().Be(shaped[1].Codepoint);

            var pdf = Pdf(t =>
            {
                t.Line("aaa").FontFamily(SmallCapsFamily).AllSmallCaps();
                t.Span("AAA").FontFamily(SmallCapsFamily).AllSmallCaps();
            }, uncompressed: true);
            PdfWriterScope.Keep("feature-actual-text", pdf);

            var raw = Encoding.Latin1.GetString(pdf);

            // the glyph's ToUnicode entry is "a" (its first use); the run of "AAA" carries its text
            raw.Should().Contain("/Span <</ActualText <FEFF004100410041>>> BDC");
            raw.Split("/ActualText").Length.Should().Be(2, "only the run whose glyphs have another ToUnicode text gets one");
        }

        [Test]
        public void TextWithoutFeatures_GetsNoActualText()
        {
            var pdf = Pdf(t => t.Span("Office 12 345 Kč, Aa"), uncompressed: true);
            Encoding.Latin1.GetString(pdf).Should().NotContain("/ActualText");
        }

        [Test]
        public void Features_AreInheritedAndCombinedPerTag()
        {
            var parent = TextStyle.Default.TabularNumbers().Ligatures();
            var child = TextStyle.Default.Ligatures(false).SmallCaps();

            var combined = child.ApplyInheritedStyle(parent).FontFeatures!;
            combined.ValueOf("tnum").Should().Be(1, "inherited");
            combined.ValueOf("pnum").Should().Be(0, "inherited");
            combined.ValueOf("liga").Should().Be(0, "the child's own value wins");
            combined.ValueOf("smcp").Should().Be(1);

            var overridden = child.OverrideStyle(parent).FontFeatures!;
            overridden.ValueOf("liga").Should().Be(1, "an override takes the given values");
            overridden.ValueOf("smcp").Should().Be(1, "and keeps the other features");
        }

        [Test]
        public void DefaultTextStyle_FeaturesReachTheSpans()
        {
            var pdf = PdfWriterScope.GenerateWithLitoPdf(Document.Create(d => d.Page(page =>
            {
                page.DefaultTextStyle(x => x.Ligatures());
                page.Content().Text("office");
            })).WithMetadata(new DocumentMetadata { CreationDate = Date, ModifiedDate = Date }));

            using var document = PdfDocument.Open(pdf);
            document.GetPage(1).Letters.Should().HaveCountLessThan(6);
            document.GetPage(1).GetWords().Single().Text.Should().Be("office");
        }

        [Test]
        public void StylesWithTheSameFeatures_AreEqual()
        {
            var a = TextStyle.Default.FontFeature("tnum").FontFeature("liga", false);
            var b = TextStyle.Default.FontFeature("liga", false).FontFeature("tnum", 1);

            a.Should().Be(b);
            a.GetHashCode().Should().Be(b.GetHashCode());
            a.Should().NotBe(TextStyle.Default.FontFeature("tnum"));
        }

        [TestCase("lig")]
        [TestCase("ligatures")]
        [TestCase("liéa")]
        public void FontFeature_InvalidTag_IsRefused(string tag)
        {
            var act = () => TextStyle.Default.FontFeature(tag);
            act.Should().Throw<ArgumentException>();
        }

        [Test]
        public void FontFeature_NegativeValue_IsRefused()
        {
            var act = () => TextStyle.Default.FontFeature("salt", -1);
            act.Should().Throw<ArgumentOutOfRangeException>();
        }

        [Test]
        public void ShapingCache_SharesTheResultOfATextSeenTwice()
        {
            var style = TextStyle.Default.ApplyGlobalStyle();
            var shaper = FontManager.MakeDocumentSpecific().ToTextShaper(style);

            var first = shaper.Shape("Strana 1 z 3");
            var second = shaper.Shape("Strana 1 z 3");
            var third = shaper.Shape("Strana 1 z 3");

            first.Should().NotBeSameAs(second, "a text seen once is not kept");
            second.Should().BeSameAs(third);
            Enumerable.Range(0, first.Length).Select(i => first[i]).Should().Equal(Enumerable.Range(0, third.Length).Select(i => third[i]));

            var longText = new string('x', 100);
            shaper.Shape(longText);
            shaper.Shape(longText).Should().NotBeSameAs(shaper.Shape(longText), "long texts are not cached");
        }

        [Test]
        public void ShapingCache_RepeatedTexts_AreDrawnCorrectlyOnEveryPage()
        {
            var pdf = PdfWriterScope.GenerateWithLitoPdf(Document.Create(d => d.Page(page =>
            {
                page.Size(300, 200);
                page.Margin(10);
                page.Header().Text("Opakovaná hlavička");
                page.Content().Table(table =>
                {
                    table.ColumnsDefinition(c => c.RelativeColumn());
                    table.Header(h => h.Cell().Text("Sloupec"));

                    for (var i = 0; i < 60; i++)
                        table.Cell().Text(i % 3 == 0 ? "Stejná hodnota" : $"Řádek {i}");
                });
                page.Footer().Text(t =>
                {
                    t.Span("Strana ");
                    t.CurrentPageNumber();
                });
            })).WithMetadata(new DocumentMetadata { CreationDate = Date, ModifiedDate = Date }));

            using var document = PdfDocument.Open(pdf);
            document.NumberOfPages.Should().BeGreaterThan(2);

            var text = string.Join("\n", document.GetPages().Select(p => string.Join(" ", p.GetWords().Select(w => w.Text))));
            Enumerable.Range(1, document.NumberOfPages).Should().OnlyContain(n =>
                string.Join(" ", document.GetPage(n).GetWords().Select(w => w.Text)).StartsWith("Opakovaná hlavička Sloupec", StringComparison.Ordinal));
            text.Split("Stejná hodnota").Length.Should().Be(21);
        }
    }
}
