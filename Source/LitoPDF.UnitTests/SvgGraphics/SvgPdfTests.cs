#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using AwesomeAssertions;
using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.FontSubset.Glue;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;
using LitoPDF.Pdf.Objects;
using LitoPDF.Pdf.Reading;
using LitoPDF.UnitTests.Pdf;
using NUnit.Framework;
using UglyToad.PdfPig;

namespace LitoPDF.UnitTests.SvgGraphics
{
    /// <summary>
    /// The SVG element in LitoPDF's own PDF writer: vector content (paths, shading patterns, clips) instead of an image,
    /// text that stays text, sizing like images, tagging (a Figure), PDF/A, subset fonts, determinism and sharing one
    /// <see cref="SvgImage"/> between threads. The content streams are written uncompressed and read with LitoPDF's own reader.
    /// </summary>
    [NonParallelizable]
    public class SvgPdfTests
    {
        private static readonly DateTime Date = new(2026, 12, 12, 10, 0, 0, DateTimeKind.Utc);

        private const string Chart = """
            <svg xmlns="http://www.w3.org/2000/svg" width="240" height="160" viewBox="0 0 240 160">
              <defs>
                <linearGradient id="bar" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#42a5f5"/><stop offset="1" stop-color="#0d47a1"/></linearGradient>
                <radialGradient id="dot"><stop offset="0" stop-color="#fff"/><stop offset="1" stop-color="#d81b60"/></radialGradient>
                <clipPath id="plot"><rect x="30" y="10" width="200" height="120"/></clipPath>
              </defs>
              <g clip-path="url(#plot)">
                <rect x="40" y="50" width="30" height="80" fill="url(#bar)"/>
                <rect x="90" y="30" width="30" height="100" fill="url(#bar)"/>
                <circle cx="190" cy="60" r="20" fill="url(#dot)"/>
              </g>
              <path d="M30 130 H230 M30 10 V130" stroke="#424242" stroke-width="1.5" fill="none"/>
              <text x="135" y="152" text-anchor="middle" font-family="Arial, sans-serif" font-size="12">Tržby 2026</text>
            </svg>
            """;

        private static DocumentMetadata Metadata(PdfAccessibility accessibility = PdfAccessibility.None, PdfConformance conformance = PdfConformance.None) => new()
        {
            Title = "SVG",
            Language = "cs-CZ",
            CreationDate = Date,
            ModifiedDate = Date,
            Accessibility = accessibility,
            PdfConformance = conformance,
            Compression = PdfCompression.None,
        };

        private static byte[] Pdf(Action<IContainer> content, DocumentMetadata? metadata = null, float width = 300, float height = 200) =>
            PdfWriterScope.GenerateWithLitoPdf(Document.Create(document => document.Page(page =>
            {
                page.Size(width, height);
                page.Margin(0);
                page.Content().Element(content);
            })).WithMetadata(metadata ?? Metadata()));

        private static string PageContent(byte[] pdf)
        {
            var reader = new PdfFileReader(pdf);
            var stream = (PdfStreamObject)reader.Resolve(reader.Pages[0].Dictionary["Contents"]);
            return Encoding.Latin1.GetString(PdfFilters.Decode(stream.Dictionary, stream.Data, reader.ResolveOrNull));
        }

        private static PdfDictionary PageResources(byte[] pdf)
        {
            var reader = new PdfFileReader(pdf);
            return (PdfDictionary)reader.Resolve(reader.Pages[0].Resources);
        }

        [Test]
        public void Svg_IsWrittenAsVectorPaths_ShadingsAndClips_NotAsAnImage()
        {
            var pdf = Pdf(c => c.Svg(Chart));
            PdfWriterScope.Keep("svg-chart", pdf);

            var content = PageContent(pdf);
            var resources = PageResources(pdf);

            (resources["XObject"] != null).Should().BeFalse("an SVG is drawn as vector graphics, never as a raster image");
            (resources["Pattern"] != null).Should().BeTrue("the gradients are shading patterns");
            content.Should().Contain(" c\n", "the circle is drawn of cubic curves");
            content.Should().Contain("W n\n", "the clip path and the viewport clip");
            content.Should().Contain("/Pattern cs /P1 scn");
            content.Should().MatchRegex(@"\n[\d. ]+ m\n[\d. ]+ l\n", "the axes are lines");

            var raw = Encoding.Latin1.GetString(pdf);
            raw.Should().Contain("/ShadingType 2").And.Contain("/ShadingType 3");
        }

        [Test]
        public void GroupOpacity_OfOverlappingContent_IsOneTransparencyGroup_ASingleFillIsAConstantAlpha()
        {
            const string overlapping = """
                <svg xmlns="http://www.w3.org/2000/svg" width="200" height="100">
                  <g opacity="0.5"><rect width="80" height="60" fill="#ff0000"/><rect x="40" y="30" width="80" height="60" fill="#0000ff"/></g>
                </svg>
                """;
            const string fillAndStroke = """
                <svg xmlns="http://www.w3.org/2000/svg" width="200" height="100">
                  <rect x="10" y="10" width="80" height="60" fill="#ff0000" stroke="#0000ff" stroke-width="8" opacity="0.5"/>
                </svg>
                """;
            const string singleFill = """
                <svg xmlns="http://www.w3.org/2000/svg" width="200" height="100">
                  <g opacity="0.5"><rect width="80" height="60" fill="#ff0000"/></g>
                </svg>
                """;

            static int Forms(byte[] pdf) => Regex.Matches(Encoding.Latin1.GetString(pdf), @"/Subtype /Form /BBox [^/]*/Group <</Type /Group /S /Transparency /I true").Count;

            var group = Pdf(c => c.Svg(overlapping));
            Forms(group).Should().Be(1, "the overlapping children are composited as one layer");
            PageContent(group).Should().MatchRegex(@"q\n/G\d+ gs\n/Fm\d+ Do\nQ\n", "the layer is painted with the group's alpha");
            Regex.Matches(PageContent(group), " rg\n").Count.Should().Be(0, "the shapes are inside the form, not on the page");

            Forms(Pdf(c => c.Svg(fillAndStroke))).Should().Be(1, "the fill must not show through the translucent stroke");

            var single = Pdf(c => c.Svg(singleFill));
            Forms(single).Should().Be(0, "one fill under an opacity looks the same with a constant alpha");
            PageContent(single).Should().Contain("1 0 0 rg\n").And.MatchRegex(@"/G\d+ gs\n");
        }

        [Test]
        public void GroupOpacity_WithText_KeepsTheTextExtractable_AndTaggedPdfUa()
        {
            const string svg = """
                <svg xmlns="http://www.w3.org/2000/svg" width="200" height="60">
                  <g opacity="0.6"><rect width="200" height="60" fill="#1e88e5"/><text x="10" y="35" font-size="16" fill="#ffffff">Průhledná skupina</text></g>
                </svg>
                """;

            var pdf = Pdf(c => c.AlternativeText("Průhledná skupina").Svg(svg), Metadata(PdfAccessibility.PdfUA1), height: 100);

            using var document = PdfDocument.Open(pdf);
            document.GetPage(1).Text.Should().Contain("Průhledná skupina");
            Encoding.Latin1.GetString(pdf).Should().Contain("/Stm ", "the figure's content inside the layer is referenced in its form");
        }
        [Test]
        public void SvgText_StaysText_InTheDocumentFonts()
        {
            var pdf = Pdf(c => c.Svg(Chart));

            using var document = PdfDocument.Open(pdf);
            var page = document.GetPage(1);
            page.Text.Should().Contain("Tržby 2026");

            // "Arial" is not registered with LitoPDF: the text falls back to the document's font (Lato), never a system font
            page.GetWords().Select(w => w.Letters[0].FontName).Distinct().Should().ContainSingle().Which.Should().EndWith("Lato-Regular");
        }

        [Test]
        public void TextAnchorMiddle_CentresTheTextOnItsX()
        {
            const string svg = """<svg xmlns="http://www.w3.org/2000/svg" width="400" height="100"><text x="200" y="50" text-anchor="middle" font-size="20">Střed</text><text x="390" y="90" text-anchor="end" font-size="10">Konec</text></svg>""";
            var pdf = Pdf(c => c.Svg(svg), width: 300, height: 75);

            using var document = PdfDocument.Open(pdf);
            var words = document.GetPage(1).GetWords().ToList();

            // 400 px wide drawn into 300 pt: x = 200 px is 150 pt, 390 px is 292.5 pt
            var middle = words.Single(w => w.Text == "Střed");
            ((middle.BoundingBox.Left + middle.BoundingBox.Right) / 2).Should().BeApproximately(150, 1.5);
            words.Single(w => w.Text == "Konec").BoundingBox.Right.Should().BeApproximately(292.5, 1);
        }

        [Test]
        public void RegisteredFontFamily_IsUsed_AndFontWeightAndStyleSelectTheFace()
        {
            const string svg = """<svg xmlns="http://www.w3.org/2000/svg" width="300" height="100"><text x="10" y="30" font-family="'Lato'" font-weight="bold">Tučně</text><text x="10" y="60" font-family="lato" font-style="italic" font-weight="300">Kurzíva</text></svg>""";
            var pdf = Pdf(c => c.Svg(svg));

            using var document = PdfDocument.Open(pdf);
            var words = document.GetPage(1).GetWords().ToList();
            words.Single(w => w.Text == "Tučně").Letters[0].FontName.Should().EndWith("Lato-Bold");
            words.Single(w => w.Text == "Kurzíva").Letters[0].FontName.Should().EndWith("Lato-LightItalic");
        }

        [Test]
        public void TextFallsBackToTheSurroundingDefaultTextStyle()
        {
            const string svg = """<svg xmlns="http://www.w3.org/2000/svg" width="300" height="100"><text x="10" y="30" font-family="sans-serif">Výchozí</text></svg>""";
            var pdf = PdfWriterScope.GenerateWithLitoPdf(Document.Create(document => document.Page(page =>
            {
                page.Size(300, 200);
                page.DefaultTextStyle(x => x.FontFamily(Fonts.Lato).Black());
                page.Content().Svg(svg);
            })).WithMetadata(Metadata()));

            // the family comes from the surrounding style; weight and style are the SVG's own (normal)
            using var document = PdfDocument.Open(pdf);
            document.GetPage(1).GetWords().Single().Letters[0].FontName.Should().EndWith("Lato-Regular");
        }

        [Test]
        public void TextWhitespace_IsCollapsed_AndTspansContinueTheLine()
        {
            const string svg = """
                <svg xmlns="http://www.w3.org/2000/svg" width="300" height="100">
                  <text x="10" y="30">
                     Dobrý   <tspan font-weight="bold">den</tspan>,
                     světe
                  </text>
                  <text x="10" y="60" xml:space="preserve">a  b</text>
                </svg>
                """;
            var pdf = Pdf(c => c.Svg(svg));

            using var document = PdfDocument.Open(pdf);
            var words = document.GetPage(1).GetWords().Select(w => w.Text).ToList();
            words.Should().ContainInOrder("Dobrý", "den,", "světe");
            document.GetPage(1).Text.Should().Contain("a  b", "xml:space=preserve keeps both spaces");
        }

        [Test]
        public void TextWithACharacterTheFontLacks_FailsTheDocument_UnlessTheCheckIsOff()
        {
            const string svg = """<svg xmlns="http://www.w3.org/2000/svg" width="300" height="100"><text x="10" y="30">Znak 中</text></svg>""";

            var action = () => Pdf(c => c.Svg(svg));
            action.Should().Throw<LitoPDF.Drawing.Exceptions.DocumentDrawingException>().Where(x => x.ToString().Contains("U+4E2D"));

            var metadata = Metadata();
            metadata.Settings = new DocumentSettings { CheckIfAllTextGlyphsAreAvailable = false };
            Pdf(c => c.Svg(svg), metadata).Length.Should().BeGreaterThan(0);
        }

        [Test]
        public void Scaling_FollowsImages_FitWidthKeepsTheAspectRatio()
        {
            // 240 × 160 px: fitted to a width of 300 pt it is 200 pt high; under it a text line starts at 200
            var pdf = PdfWriterScope.GenerateWithLitoPdf(Document.Create(document => document.Page(page =>
            {
                page.Size(300, 400);
                page.Margin(0);
                page.Content().Column(column =>
                {
                    column.Item().Svg(SvgImage.FromText(Chart));
                    column.Item().Text("Pod grafem");
                });
            })).WithMetadata(Metadata()));

            using var document = PdfDocument.Open(pdf);
            var word = document.GetPage(1).GetWords().Single(w => w.Text == "Pod");
            (400 - word.BoundingBox.Top).Should().BeInRange(200, 205);
        }

        [Test]
        public void IntrinsicSize_IsInPoints_FromWidthHeightOrViewBox()
        {
            SvgImage.FromText(Chart).Width.Should().Be(180);
            SvgImage.FromText(Chart).Height.Should().Be(120);

            var millimetres = SvgImage.FromText("""<svg xmlns="http://www.w3.org/2000/svg" width="210mm" height="99mm"/>""");
            millimetres.Width.Should().BeApproximately(595.28f, 0.01f);
            millimetres.Height.Should().BeApproximately(280.63f, 0.01f);

            var viewBoxOnly = SvgImage.FromText("""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24"/>""");
            viewBoxOnly.Width.Should().Be(18);

            var widthAndViewBox = SvgImage.FromText("""<svg xmlns="http://www.w3.org/2000/svg" width="48" viewBox="0 0 40 20"/>""");
            widthAndViewBox.Height.Should().Be(18);

            var nothing = SvgImage.FromText("""<svg xmlns="http://www.w3.org/2000/svg" width="100%"/>""");
            nothing.Width.Should().Be(225);
            nothing.Height.Should().Be(112.5f);
        }

        [Test]
        public void TaggedDocument_TheSvgIsAFigure_WithItsTextInside()
        {
            var pdf = Pdf(c => c.AlternativeText("Sloupcový graf tržeb").Svg(Chart), Metadata(PdfAccessibility.PdfUA1));
            PdfWriterScope.Keep("svg-chart-pdfua1", pdf);

            var tagged = new TaggedPdfReader(pdf);
            var figure = tagged.All("Figure").Single();
            figure.Dictionary.Should().Contain("/Alt");
            tagged.All("P").Should().BeEmpty("the text of an SVG is part of its figure");

            var content = PageContent(pdf);
            content.Should().Contain("/Figure <</MCID 0>> BDC");
            content.Should().NotContain("/Artifact");
        }

        [Test]
        public void PdfUA_RequiresAnAlternativeText_UnlessDecorative()
        {
            var withoutText = () => Pdf(c => c.Svg(Chart), Metadata(PdfAccessibility.PdfUA1));
            withoutText.Should().Throw<Exception>().Where(x => x.ToString().Contains("alternative text"));

            var decorative = Encoding.Latin1.GetString(Pdf(c => c.Decorative().Svg(Chart), Metadata(PdfAccessibility.PdfUA1)));
            decorative.Should().Contain("/Artifact BMC").And.NotContain("/Figure");
        }

        [TestCase(PdfConformance.PdfA2b)]
        [TestCase(PdfConformance.PdfA3u)]
        [TestCase(PdfConformance.PdfA2a)]
        public void PdfA_WithGradientsClipsAndText_IsWritten(PdfConformance conformance)
        {
            var metadata = Metadata(conformance == PdfConformance.PdfA2a ? PdfAccessibility.PdfUA1 : PdfAccessibility.None, conformance);
            var pdf = Pdf(c => c.AlternativeText("Graf").Svg(Chart), metadata);
            PdfWriterScope.Keep($"svg-chart-{conformance.ToString().ToLowerInvariant()}", pdf);

            var raw = Encoding.Latin1.GetString(pdf);
            raw.Should().Contain("/OutputIntents");
            raw.Should().NotContain("/TR").And.NotContain("/BM").And.NotContain("/FunctionType 4").And.NotContain("/JavaScript");
            new PdfFileReader(pdf).Pages.Should().HaveCount(1);
        }

        [Test]
        public void Generation_IsDeterministic_AndOneSvgImageIsSharedSafelyByParallelDocuments()
        {
            var svg = SvgImage.FromText(Chart);
            var expected = Pdf(c => c.Svg(svg));

            var results = new byte[16][];
            Parallel.For(0, results.Length, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i => results[i] = Pdf(c => c.Svg(svg)));

            foreach (var result in results)
                result.Should().Equal(expected);
        }

        [Test]
        public void FontSubsetCallback_CollectsTheGlyphsOfSvgText()
        {
            var full = Pdf(c => c.Svg(Chart));

            try
            {
                FontManager.RegisterSubsetCallback(BuiltInFontSubsetting.Callback);
                var subset = Pdf(c => c.Svg(Chart));

                using var fullDocument = PdfDocument.Open(full);
                using var subsetDocument = PdfDocument.Open(subset);
                subsetDocument.GetPage(1).Text.Should().Be(fullDocument.GetPage(1).Text);
                subsetDocument.GetPage(1).Text.Should().Contain("Tržby 2026");
            }
            finally
            {
                FontManager.RegisterSubsetCallback(null!);
            }
        }

        [Test]
        public void ImageScalingResize_FillsTheSpace_WithTheRootsPreserveAspectRatio()
        {
            const string square = """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 10 10" preserveAspectRatio="xMaxYMid meet"><rect width="10" height="10" fill="#ff0000"/></svg>""";
            var content = PageContent(Pdf(c => c.Svg(square, ImageScaling.Resize)));

            // 300 × 200 pt: the 10 × 10 square is scaled to 200 pt and aligned right; the page flips y (200 − y)
            content.Should().Contain("100 200 m\n300 200 l\n300 0 l\n100 0 l\nh\nf\n");
        }

        [Test]
        public void SvgFromStream_AndFromFile_ReadTheSameImage()
        {
            var bytes = Encoding.UTF8.GetBytes(Chart);
            var path = Path.Combine(Path.GetTempPath(), $"litopdf-svg-{Guid.NewGuid():N}.svg");
            File.WriteAllBytes(path, bytes);

            try
            {
                var fromText = Pdf(c => c.Svg(Chart));
                Pdf(c => c.Svg(new MemoryStream(bytes))).Should().Equal(fromText);
                Pdf(c => c.Svg(SvgImage.FromFile(path))).Should().Equal(fromText);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Test]
        public void EmbeddedDataUriImage_IsDrawn_AsAnImage()
        {
            using var bitmap = new SkiaSharp.SKBitmap(2, 2);
            bitmap.Erase(SkiaSharp.SKColors.Red);
            using var png = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
            var svg = $"""<svg xmlns="http://www.w3.org/2000/svg" width="100" height="100"><image x="10" y="10" width="50" height="50" href="data:image/png;base64,{Convert.ToBase64String(png.ToArray())}"/></svg>""";

            var pdf = Pdf(c => c.Svg(svg, ImageScaling.FitArea));
            (PageResources(pdf)["XObject"] != null).Should().BeTrue();
            PageContent(pdf).Should().Contain("/Im1 Do");
        }

        [Test]
        public void SkiaWriterAndImages_DrawTheSvgToo()
        {
            using (PdfWriterScope.Use(PdfWriter.Skia))
            {
                var pdf = Document.Create(document => document.Page(page =>
                {
                    page.Size(300, 200);
                    page.Content().Svg(Chart);
                })).GeneratePdf();

                using var document = PdfDocument.Open(pdf);
                document.GetPage(1).Text.Should().Contain("Tržby");
            }

            var images = Document.Create(document => document.Page(page =>
            {
                page.Size(300, 200);
                page.Content().Svg(Chart);
            })).GenerateImages().ToList();
            images.Should().ContainSingle();

            var svgOutput = Document.Create(document => document.Page(page =>
            {
                page.Size(300, 200);
                page.Content().Svg(Chart);
            })).GenerateSvg().Single();
            svgOutput.Should().Contain("<path");
        }

        [Test]
        public void RotatedAndScaledContainer_TransformsTheSvg()
        {
            var content = PageContent(Pdf(c => c.TranslateX(50).Rotate(90).Svg("""<svg xmlns="http://www.w3.org/2000/svg" width="40" height="40"><rect width="40" height="40" fill="blue"/></svg>""", ImageScaling.Resize)));
            Regex.Matches(content, @"\bm\n").Count.Should().BeGreaterThan(0);
            content.Should().Contain("0 0 1 rg");
        }
    }
}
