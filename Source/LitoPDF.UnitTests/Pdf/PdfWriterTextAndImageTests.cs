#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;
using NUnit.Framework;
using SkiaSharp;
using UglyToad.PdfPig;

namespace LitoPDF.UnitTests.Pdf
{
    /// <summary>Text and images written by LitoPDF's own writer (WI-07352): extraction, fonts, fake styles, image XObjects.</summary>
    [TestFixture]
    [NonParallelizable]
    public class PdfWriterTextAndImageTests
    {
        private const string CffFamily = "LitoPDF Writer Test Sans";
        private static readonly DateTime Date = new(2026, 12, 10, 13, 5, 9, DateTimeKind.Utc);

        [OneTimeSetUp]
        public void RegisterCffFont()
        {
            // Source Sans 3 has only the regular style here, so bold and italic are faked by Skia's font (embolden, skew)
            using var stream = File.OpenRead(Path.Combine(TestContext.CurrentContext.TestDirectory, "Resources", "Fonts", "SourceSans3-Regular.otf"));
            FontManager.RegisterFontWithCustomName(CffFamily, stream);
        }

        private static Document Create(Action<IDocumentContainer> compose) =>
            Document.Create(compose).WithMetadata(new DocumentMetadata { Title = "Writer", CreationDate = Date, ModifiedDate = Date });

        private static string[] Words(byte[] pdf, int page = 1)
        {
            using var document = PdfDocument.Open(pdf);
            return document.GetPage(page).GetWords().Select(x => x.Text).ToArray();
        }

        [Test]
        public void CzechPolishAndSlovakText_IsExtractedUnchanged()
        {
            const string text = "Příliš žluťoučký kůň úpěl ďábelské ódy. Zażółć gęślą jaźń. Ľúbostný ôsmy dážď ťa vábi.";
            var pdf = PdfWriterScope.GenerateWithLitoPdf(Create(d => d.Page(p => p.Content().Text(text))));
            PdfWriterScope.Keep("text-central-european", pdf);

            PdfFileChecks.CheckCrossReferenceTable(pdf);
            string.Join(" ", Words(pdf)).Should().Be(text);
        }

        [Test]
        public void Ligatures_AreExtractedAsTheirLetters()
        {
            var pdf = PdfWriterScope.GenerateWithLitoPdf(Create(d => d.Page(p => p.Content().Text("Bottom office affix fluffy"))));

            Words(pdf).Should().Equal("Bottom", "office", "affix", "fluffy");
        }

        [Test]
        public void EveryFont_IsAnEmbeddedType0FontWithIdentityH()
        {
            var pdf = PdfWriterScope.GenerateWithLitoPdf(Create(d => d.Page(p => p.Content().Column(c =>
            {
                c.Item().Text("Regular");
                c.Item().Text(t => t.Span("Bold").Bold());
                c.Item().Text(t => t.Span("CFF text").FontFamily(CffFamily));
            }))));
            PdfWriterScope.Keep("fonts", pdf);
            var raw = Encoding.Latin1.GetString(pdf);

            Regex.Matches(raw, "/Subtype /Type0").Count.Should().Be(3);
            Regex.Matches(raw, "/Encoding /Identity-H").Count.Should().Be(3);
            Regex.Matches(raw, "/Subtype /CIDFontType2").Count.Should().Be(2, "Lato regular and bold are TrueType");
            raw.Should().Contain("/Subtype /CIDFontType0 ", "Source Sans 3 is CFF-flavoured");
            raw.Should().Contain("/Subtype /CIDFontType0C");
            Regex.Matches(raw, @"/BaseFont /[A-Z]{6}\+").Count.Should().Be(6, "Type0 and CIDFont of each font name the subset");

            Words(pdf).Should().Equal("Regular", "Bold", "CFF", "text");
        }

        [Test]
        public void FakeBoldAndFakeItalic_UseStrokeAndSkew()
        {
            Document Build() => Create(d => d.Page(p => p.Content().Column(c =>
            {
                c.Item().Text(t => t.Span("Fake bold").FontFamily(CffFamily).FontSize(18).Bold());
                c.Item().Text(t => t.Span("Fake italic").FontFamily(CffFamily).FontSize(18).Italic());
                c.Item().Text(t => t.Span("Plain").FontFamily(CffFamily).FontSize(18));
            })));
            var pdf = PdfWriterScope.GenerateWithLitoPdf(Build());
            PdfWriterScope.Keep("fake-styles", pdf);
            PdfWriterScope.Keep("fake-styles.skia", Build().GeneratePdf());
            var content = PdfDocumentCanvasTests.RawContent(pdf, 1);

            // fake bold: fill and stroke with Skia's stroke width (18 pt: 18 × (1/24 + (1/32 - 1/24) × 9/27))
            var width = Math.Round(18 * (1.0 / 24 + (1.0 / 32 - 1.0 / 24) * 9 / 27), 3);
            content.Should().Contain($"{width.ToString(System.Globalization.CultureInfo.InvariantCulture)} w\n2 Tr");
            // fake italic: Skia's skew of -0.25 as the third element of the text matrix (Y flipped to page space)
            content.Should().MatchRegex(@"\n1 0 0\.25 1 -?[\d.]+ -?[\d.]+ Tm\n");
            // plain text returns to fill only
            content.Should().MatchRegex(@"0 Tr\n");

            Words(pdf).Should().Equal("Fake", "bold", "Fake", "italic", "Plain");
        }

        [Test]
        public void TextColourAndAlpha_AreWritten()
        {
            var pdf = PdfWriterScope.GenerateWithLitoPdf(Create(d => d.Page(p => p.Content().Column(c =>
            {
                c.Item().Text(t => t.Span("Red").FontColor(Colors.Red.Medium));
                c.Item().Text(t => t.Span("Half").FontColor("#80000000"));
            }))));
            var content = PdfDocumentCanvasTests.RawContent(pdf, 1);

            content.Should().Contain("0.957 0.263 0.212 rg");
            content.Should().MatchRegex(@"/G\d+ gs\n0 0 0 rg");
            Encoding.Latin1.GetString(pdf).Should().Contain("/ca 0.502 /CA 0.502");
        }

        [TestCase(null)]
        [TestCase(CffFamily)]
        public void GlyphPositions_FollowTheLayoutExactly(string? family)
        {
            Document Build() => Create(d => d.Page(p => p.Content().Text(t =>
            {
                var span = t.Span("AVATAR Wave To fluffy").FontSize(20);
                if (family != null)
                    span.FontFamily(family);
            })));

            var pdf = PdfWriterScope.GenerateWithLitoPdf(Build());
            var skia = Build().GeneratePdf();

            using var own = PdfDocument.Open(pdf);
            using var reference = PdfDocument.Open(skia);
            var ownLetters = own.GetPage(1).Letters;
            var referenceLetters = reference.GetPage(1).Letters;

            ownLetters.Select(x => x.Value).Should().Equal(referenceLetters.Select(x => x.Value));

            for (var i = 0; i < ownLetters.Count; i++)
            {
                ownLetters[i].StartBaseLine.X.Should().BeApproximately(referenceLetters[i].StartBaseLine.X, 0.01, $"letter {i} '{ownLetters[i].Value}' starts where Skia put it");
                ownLetters[i].StartBaseLine.Y.Should().BeApproximately(referenceLetters[i].StartBaseLine.Y, 0.01);
            }
        }

        [Test]
        public void RotatedText_IsExtracted()
        {
            Document Build() => Create(d => d.Page(p =>
            {
                p.Size(PageSizes.A5);
                p.Content().AlignCenter().AlignMiddle().Rotate(-30).Text("NÁVRH").FontSize(40).FontColor("#40FF0000");
            }));
            var pdf = PdfWriterScope.GenerateWithLitoPdf(Build());
            Words(pdf).Should().Equal(Words(Build().GeneratePdf()), "PdfPig reads the words of both writers alike");
            PdfWriterScope.Keep("rotated-text", pdf);

            // PdfPig splits rotated text into letters (it does so for the Skia output too); the letters are complete
            using var document = PdfDocument.Open(pdf);
            string.Concat(document.GetPage(1).Letters.Select(x => x.Value)).Should().Be("NÁVRH");
        }

        [Test]
        public void SameImageDrawnTwice_IsEmbeddedOnceWithItsSoftMask()
        {
            var png = EncodeBitmap(SKEncodedImageFormat.Png, opaque: false);
            var pdf = PdfWriterScope.GenerateWithLitoPdf(Create(d =>
            {
                d.Page(p => p.Content().Column(c =>
                {
                    c.Item().Width(100).Image(png);
                    c.Item().Width(50).Image(png);
                }));
                d.Page(p => p.Content().Width(80).Image(png));
            }));
            PdfWriterScope.Keep("images-png", pdf);
            var raw = Encoding.Latin1.GetString(pdf);

            Regex.Matches(raw, "/Subtype /Image").Count.Should().Be(2, "one image and its soft mask");
            raw.Should().MatchRegex(@"/SMask \d+ 0 R");

            using var document = PdfDocument.Open(pdf);
            document.GetPage(1).GetImages().Count().Should().Be(2);
            document.GetPage(2).GetImages().Count().Should().Be(1);
            PdfDocumentCanvasTests.RawContent(pdf, 1).Should().Contain("q 100 0 0 100 ").And.Contain(" cm /Im1 Do Q");
        }

        [Test]
        public void JpegImage_IsPassedThrough()
        {
            var jpeg = EncodeBitmap(SKEncodedImageFormat.Jpeg, opaque: true);
            var pdf = PdfWriterScope.GenerateWithLitoPdf(Create(d => d.Page(p => p.Content().Width(100).Image(jpeg))));
            PdfWriterScope.Keep("images-jpeg", pdf);

            Encoding.Latin1.GetString(pdf).Should().Contain("/Filter /DCTDecode");
            pdf.AsSpan().IndexOf(jpeg).Should().BeGreaterThan(0, "the JPEG bytes are embedded unchanged");
        }

        [Test]
        public void CanvasElement_IsRasterisedAtTheRasterDpi()
        {
            var document = Document.Create(d => d.Page(p => p.Content().Width(144).Height(72).Canvas((canvas, size) =>
            {
                using var paint = new SKPaint { Color = SKColors.Blue, IsAntialias = true };
                canvas.DrawCircle(size.Width / 2, size.Height / 2, 30, paint);
            }))).WithMetadata(new DocumentMetadata { RasterDpi = 144, CreationDate = Date, ModifiedDate = Date });

            var pdf = PdfWriterScope.GenerateWithLitoPdf(document);
            PdfWriterScope.Keep("canvas", pdf);

            using var read = PdfDocument.Open(pdf);
            var image = read.GetPage(1).GetImages().Single();
            image.WidthInSamples.Should().Be(288);
            image.HeightInSamples.Should().Be(144);
            image.BoundingBox.Width.Should().BeApproximately(144, 0.01);
        }

        [Test]
        public void DocumentWithTextAndImages_IsDeterministic()
        {
            var png = EncodeBitmap(SKEncodedImageFormat.Png, opaque: false);
            Document Build() => Create(d => d.Page(p => p.Content().Column(c =>
            {
                c.Item().Text("Příliš žluťoučký kůň");
                c.Item().Text(t => t.Span("Fake bold").FontFamily(CffFamily).Bold());
                c.Item().Width(60).Image(png);
            })));

            PdfWriterScope.GenerateWithLitoPdf(Build()).Should().Equal(PdfWriterScope.GenerateWithLitoPdf(Build()));
        }

        [TestCase("Resources/Fonts/SourceSans3-Regular.otf")]
        [TestCase("Resources/FontContent.ttf")]
        public void WriterAdvances_AgreeWithTheEmbeddedFontWidths(string file)
        {
            using var typeface = SKTypeface.FromFile(Path.Combine(TestContext.CurrentContext.TestDirectory, file))!;
            var advances = LitoPDF.Pdf.Resources.GlyphAdvances.Read(typeface);
            var glyphs = Enumerable.Range(0, Math.Min(typeface.GlyphCount, 300)).ToDictionary(x => (ushort)x, _ => string.Empty);
            var font = LitoPDF.Pdf.Fonts.FontEmbedder.Embed(typeface, glyphs);

            foreach (var (glyph, width) in font.Widths)
                advances[glyph].Should().BeApproximately(width, 0.5, $"glyph {glyph}");
        }

        private static byte[] EncodeBitmap(SKEncodedImageFormat format, bool opaque)
        {
            using var bitmap = new SKBitmap(new SKImageInfo(40, 40, SKColorType.Rgba8888, opaque ? SKAlphaType.Opaque : SKAlphaType.Unpremul));
            for (var y = 0; y < 40; y++)
            for (var x = 0; x < 40; x++)
                bitmap.SetPixel(x, y, new SKColor((byte)(x * 6), (byte)(y * 6), 128, opaque ? (byte)255 : (byte)(x * 6)));

            using var data = bitmap.Encode(format, 90);
            return data.ToArray();
        }
    }
}
