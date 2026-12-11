#nullable enable
using System;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;
using NUnit.Framework;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Actions;
using UglyToad.PdfPig.Annotations;
using UglyToad.PdfPig.Tokens;

namespace LitoPDF.UnitTests.Pdf
{
    /// <summary>Documents without text and images written by LitoPDF's own writer (WI-07352), read back with PdfPig.</summary>
    [TestFixture]
    public class PdfDocumentCanvasTests
    {
        private static readonly DateTime Date = new(2026, 12, 10, 13, 5, 9, DateTimeKind.Utc);

        private static DocumentMetadata Metadata() => new()
        {
            Title = "Shapes – tvary",
            Author = "Intelis",
            Subject = "Writer test",
            Keywords = "pdf, writer",
            Creator = "LitoPDF tests",
            Producer = "LitoPDF",
            CreationDate = Date,
            ModifiedDate = Date.AddHours(1)
        };

        /// <summary>A5 pages, margin 20: boxes, a semi-transparent box, links, a rotated link, a section on page 2.</summary>
        private static Document ShapesDocument() => Document.Create(document =>
        {
            document.Page(page =>
            {
                page.Size(PageSizes.A5);
                page.Margin(20);
                page.Content().Column(column =>
                {
                    column.Item().Width(100).Height(30).Hyperlink("https://example.com/a?b=(c)").Extend().Background(Colors.Red.Medium);
                    column.Item().Width(100).Height(30).SectionLink("chapter-2").Extend().Border(2).BorderColor(Colors.Blue.Medium);
                    column.Item().Width(100).Height(30).Background("#80FF0000");
                    column.Item().Width(100).Height(30).Background(Colors.Transparent);
                    column.Item().Height(60);
                    column.Item().Width(100).Height(30).Rotate(90).Width(30).Height(30).Hyperlink("https://example.com/rotated").Extend().Background(Colors.Green.Medium);
                    column.Item().PageBreak();
                    column.Item().Section("chapter-2").Width(50).Height(50).Background(Colors.Grey.Darken2);
                    column.Item().Scale(2).Width(20).Height(10).Background(Colors.Black);
                });
            });
            document.Page(page =>
            {
                page.Size(PageSizes.A4.Landscape());
                page.Content().Background(Colors.Yellow.Lighten3);
            });
        }).WithMetadata(Metadata());

        [Test]
        public void Document_HasAValidFileStructure()
        {
            var bytes = PdfWriterScope.GenerateWithLitoPdf(ShapesDocument());
            PdfWriterScope.Keep("shapes", bytes);

            PdfFileChecks.CheckCrossReferenceTable(bytes);
        }

        [Test]
        public void Pages_HaveTheirSizes()
        {
            using var pdf = PdfDocument.Open(PdfWriterScope.GenerateWithLitoPdf(ShapesDocument()));

            pdf.NumberOfPages.Should().Be(3);
            pdf.GetPages().Select(x => (Math.Round(x.Width, 2), Math.Round(x.Height, 2))).Should().Equal(
                (419.53, 595.28), (419.53, 595.28), (841.89, 595.28));
        }

        [Test]
        public void Rectangles_AreFilledAtTheirPagePositionsWithTheirColours()
        {
            var text = RawContent(PdfWriterScope.GenerateWithLitoPdf(ShapesDocument()), 1);

            // red 100 × 30 at the top-left corner of the content area: y = 595.276 - 20 - 30 (A5 of PageSizes, 148 × 210 mm)
            text.Should().Contain("0.957 0.263 0.212 rg\n20 545.276 100 30 re f");
            // the uniform 2 pt border is one blue rectangle stroked along the edge of its box (line centred on it)
            text.Should().Contain("0.129 0.588 0.953 RG\n2 w\n20 515.276 100 30 re S");
        }

        [Test]
        public void SemiTransparentColour_UsesAnExtGStateWithConstantAlpha()
        {
            var bytes = PdfWriterScope.GenerateWithLitoPdf(ShapesDocument());
            var raw = Encoding.Latin1.GetString(bytes);

            raw.Should().Contain("<</Type /ExtGState /ca 0.502 /CA 0.502>>");
            RawContent(bytes, 1).Should().MatchRegex(@"/G1 gs\n1 0 0 rg\n20 \S+ 100 30 re f");
        }

        [Test]
        public void TransparentColour_DrawsNothing()
        {
            var bytes = PdfWriterScope.GenerateWithLitoPdf(ShapesDocument());

            // four boxes of the first page: red, the blue border (one stroked rectangle), semi-transparent red, the rotated green
            Regex.Matches(RawContent(bytes, 1), " re f| l h f| re S").Count.Should().Be(4);
        }

        [Test]
        public void Hyperlink_IsAUriLinkAnnotationOverTheElement()
        {
            using var pdf = PdfDocument.Open(PdfWriterScope.GenerateWithLitoPdf(ShapesDocument()));
            var links = pdf.GetPage(1).GetAnnotations().Where(x => x.Type == AnnotationType.Link).ToList();

            var link = links.Single(x => (x.Action as UriAction)?.Uri == "https://example.com/a?b=(c)");
            link.Rectangle.Left.Should().BeApproximately(20, 0.001);
            link.Rectangle.Right.Should().BeApproximately(120, 0.001);
            link.Rectangle.Top.Should().BeApproximately(575.2756, 0.001);
            link.Rectangle.Bottom.Should().BeApproximately(545.2756, 0.001);

            // no visible border
            var border = (ArrayToken)link.AnnotationDictionary.Data["Border"];
            border.Data.Select(x => ((NumericToken)x).Int).Should().Equal(0, 0, 0);
        }

        [Test]
        public void RotatedHyperlink_UsesTheBoundingBoxOfTheTransformedRectangle()
        {
            using var pdf = PdfDocument.Open(PdfWriterScope.GenerateWithLitoPdf(ShapesDocument()));
            var link = pdf.GetPage(1).GetAnnotations().Single(x => (x.Action as UriAction)?.Uri == "https://example.com/rotated");

            // 30 × 30 rotated by 90° around its top-left corner: the square lies to the left of that corner
            link.Rectangle.Width.Should().BeApproximately(30, 0.001);
            link.Rectangle.Height.Should().BeApproximately(30, 0.001);
            link.Rectangle.Right.Should().BeApproximately(20, 0.001);
        }

        [Test]
        public void SectionLink_GoesToANamedDestinationOnTheSectionPage()
        {
            var bytes = PdfWriterScope.GenerateWithLitoPdf(ShapesDocument());
            var raw = Encoding.Latin1.GetString(bytes);

            raw.Should().Contain("/A <</S /GoTo /D (chapter-2)>>");

            var tree = Regex.Match(raw, @"<</Names \[\(chapter-2\) \[(\d+) 0 R /XYZ (\S+) (\S+) null\]\]>>");
            tree.Success.Should().BeTrue("the catalog's Dests name tree holds the section");
            raw.Should().MatchRegex(@"/Names <</Dests \d+ 0 R>>");
            tree.Groups[2].Value.Should().Be("20");
            tree.Groups[3].Value.Should().Be("575.2756");

            using var pdf = PdfDocument.Open(bytes);
            var secondPage = pdf.GetPage(2);
            raw.Should().Contain($"{tree.Groups[1].Value} 0 obj\n<</Type /Page");
            pdf.GetPage(1).GetAnnotations().Should().Contain(x => x.Action != null && x.Action.Type == ActionType.GoTo);
            secondPage.Number.Should().Be(2);
        }

        [Test]
        public void ScaledElement_IsDrawnScaled()
        {
            var content = RawContent(PdfWriterScope.GenerateWithLitoPdf(ShapesDocument()), 2);

            // 20 × 10 scaled by 2 below the 50 pt section box
            content.Should().Contain("0 0 0 rg\n20 505.276 40 20 re f");
        }

        [Test]
        public void Metadata_IsWrittenToTheInfoDictionary()
        {
            var bytes = PdfWriterScope.GenerateWithLitoPdf(ShapesDocument());
            using var pdf = PdfDocument.Open(bytes);
            var info = pdf.Information;

            info.Title.Should().Be("Shapes – tvary");
            info.Author.Should().Be("Intelis");
            info.Subject.Should().Be("Writer test");
            info.Keywords.Should().Be("pdf, writer");
            info.Creator.Should().Be("LitoPDF tests");
            info.Producer.Should().Be("LitoPDF");
            info.CreationDate.Should().Be("D:20261210130509+00'00'");
            info.ModifiedDate.Should().Be("D:20261210140509+00'00'");
            pdf.Version.Should().Be(1.7);
        }

        [Test]
        public void SameDocument_GivesIdenticalBytes()
        {
            var first = PdfWriterScope.GenerateWithLitoPdf(ShapesDocument());
            var second = PdfWriterScope.GenerateWithLitoPdf(ShapesDocument());

            second.Should().Equal(first);
        }

        [Test]
        public void DocumentId_DependsOnTheMetadata()
        {
            var first = PdfWriterScope.GenerateWithLitoPdf(ShapesDocument());
            var other = ShapesDocument().WithMetadata(new DocumentMetadata { Title = "Other", CreationDate = Date, ModifiedDate = Date });
            var second = PdfWriterScope.GenerateWithLitoPdf(other);

            Id(first).Should().NotBe(Id(second));

            static string Id(byte[] pdf) => Regex.Match(Encoding.Latin1.GetString(pdf), @"/ID \[(<[0-9A-F]{32}>) \1\]").Groups[1].Value;
        }

        [Test]
        public void DefaultWriter_IsLitoPdf()
        {
            Settings.PdfWriter.Should().Be(Environment.GetEnvironmentVariable("LITOPDF_PDF_WRITER") is { Length: > 0 } value
                ? Enum.Parse<PdfWriter>(value, ignoreCase: true)
                : PdfWriter.LitoPdf);
        }

        [Test]
        public void ManyPages_AreAllInThePageTree()
        {
            var document = Document.Create(container => container.Page(page =>
            {
                page.Size(PageSizes.A6);
                page.Content().Column(column =>
                {
                    for (var i = 0; i < 300; i++)
                        column.Item().Height(100).Background(i % 2 == 0 ? Colors.Grey.Lighten2 : Colors.Grey.Darken1);
                });
            })).WithMetadata(new DocumentMetadata { CreationDate = Date, ModifiedDate = Date });

            var bytes = PdfWriterScope.GenerateWithLitoPdf(document);
            PdfFileChecks.CheckCrossReferenceTable(bytes);

            using var pdf = PdfDocument.Open(bytes);
            pdf.NumberOfPages.Should().Be(75);
        }

        /// <summary>The decompressed content stream of a page.</summary>
        internal static string RawContent(byte[] bytes, int pageNumber)
        {
            using var pdf = PdfDocument.Open(bytes);
            var page = pdf.GetPage(pageNumber);
            var contents = page.Dictionary.Data["Contents"];
            var stream = (StreamToken)pdf.Structure.GetObject(((IndirectReferenceToken)contents).Data).Data;
            using var zlib = new System.IO.Compression.ZLibStream(new System.IO.MemoryStream(stream.Data.ToArray()), System.IO.Compression.CompressionMode.Decompress);
            using var reader = new System.IO.StreamReader(zlib, Encoding.Latin1);
            return reader.ReadToEnd();
        }
    }
}
