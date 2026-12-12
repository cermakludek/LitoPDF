#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;
using LitoPDF.UnitTests.Pdf;
using NUnit.Framework;

namespace LitoPDF.UnitTests
{
    /// <summary><c>CapturePosition</c>, <c>GetPositions</c> and <see cref="DocumentSettings.PositionsCaptured"/>.</summary>
    [TestFixture]
    public class PositionCaptureTests
    {
        private static readonly DateTime Date = new(2026, 12, 12, 9, 0, 0, DateTimeKind.Utc);
        private const float PageWidth = 419.53f;
        private const float PageHeight = 595.28f;

        private static IDocument Create(Action<ColumnDescriptor> content, bool pageXOfY = false, DocumentSettings? settings = null) =>
            Document.Create(document => document.Page(page =>
            {
                page.Size(PageSizes.A5);
                page.Margin(30);
                page.Content().Column(content);

                if (pageXOfY)
                {
                    page.Footer().Text(text =>
                    {
                        text.CurrentPageNumber();
                        text.Span(" / ");
                        text.TotalPages();
                    });
                }
            })).WithMetadata(new DocumentMetadata { Title = "Positions", CreationDate = Date, ModifiedDate = Date, Settings = settings });

        private static void ShouldBe(ElementPosition actual, string id, int page, float x, float y, float width, float height)
        {
            actual.Id.Should().Be(id);
            actual.PageNumber.Should().Be(page);
            actual.X.Should().BeApproximately(x, 0.01f);
            actual.Y.Should().BeApproximately(y, 0.01f);
            actual.Width.Should().BeApproximately(width, 0.01f);
            actual.Height.Should().BeApproximately(height, 0.01f);
            actual.PageWidth.Should().BeApproximately(PageWidth, 0.01f);
            actual.PageHeight.Should().BeApproximately(PageHeight, 0.01f);
        }

        [Test]
        public void GetPositions_GivesThePageAndTheRectangleOnThePage()
        {
            var document = Create(column =>
            {
                column.Item().Height(40);
                column.Item().PaddingLeft(10).Width(100).Height(50).CapturePosition("box");
                column.Item().AlignRight().Width(60).Height(20).CapturePosition("right");
            });

            var positions = document.GetPositions();

            positions.Should().HaveCount(2);
            ShouldBe(positions[0], "box", 1, 40, 70, 100, 50);
            ShouldBe(positions[1], "right", 1, PageWidth - 30 - 60, 120, 60, 20);
        }

        [Test]
        public void ContentOverSeveralPages_GivesOneEntryPerPage()
        {
            var document = Create(column =>
            {
                column.Item().Height(500);
                column.Item().CapturePosition("list").Column(list =>
                {
                    for (var i = 0; i < 20; i++)
                        list.Item().Height(20);
                });
            });

            var positions = document.GetPositions();

            positions.Select(x => x.PageNumber).Should().Equal(1, 2);
            positions.Should().OnlyContain(x => x.Id == "list");
            positions[0].Y.Should().BeApproximately(530, 0.01f);
            positions[0].Height.Should().BeApproximately(20, 0.01f); // one 20 pt item fits under the first 500 pt
            positions[1].Y.Should().BeApproximately(30, 0.01f);
            positions[1].Height.Should().BeApproximately(380, 0.01f);
        }

        [Test]
        public void RotatedAndScaledContent_GivesItsBoundingBox()
        {
            var document = Create(column =>
            {
                column.Item().Height(100).TranslateX(100).TranslateY(50).Rotate(90).Width(40).Height(20).CapturePosition("rotated");
                column.Item().Scale(2).Width(30).Height(10).CapturePosition("scaled");
            });

            var positions = document.GetPositions();

            // rotated by 90° clockwise around the top-left corner: 20 wide (leftwards) and 40 tall
            ShouldBe(positions[0], "rotated", 1, 30 + 100 - 20, 30 + 50, 20, 40);
            ShouldBe(positions[1], "scaled", 1, 30, 130, 60, 20);
        }

        [Test]
        public void PositionsCaptured_GivesThePositionsOfTheOutput_ForEveryWriterAndOutput()
        {
            static void Content(ColumnDescriptor column)
            {
                column.Item().Text("Nadpis").FontSize(20);
                column.Item().CapturePosition("signature").Height(60).Border(1);
                for (var i = 0; i < 40; i++)
                    column.Item().CapturePosition($"line-{i}").Text($"Řádek {i}");
            }

            static string[] Rounded(IReadOnlyList<ElementPosition>? positions) => positions!
                .Select(x => FormattableString.Invariant($"{x.Id} {x.PageNumber} {x.X:F2} {x.Y:F2} {x.Width:F2} {x.Height:F2}")).ToArray();

            var expected = Create(Content, pageXOfY: true).GetPositions();
            expected.Select(x => x.PageNumber).Distinct().Should().HaveCountGreaterThan(1);

            IReadOnlyList<ElementPosition>? reported = null;
            var settings = new DocumentSettings { PositionsCaptured = x => reported = x };

            Create(Content, pageXOfY: true, settings).GeneratePdf();
            Rounded(reported).Should().Equal(Rounded(expected), "the own writer");

            reported = null;
            Create(Content, pageXOfY: true, new DocumentSettings { PositionsCaptured = x => reported = x, PdfWriter = PdfWriter.Skia }).GeneratePdf();
            Rounded(reported).Should().Equal(Rounded(expected), "the Skia writer");

            reported = null;
            _ = Create(Content, pageXOfY: true, settings).GenerateImages().ToList();
            Rounded(reported).Should().Equal(Rounded(expected), "images");
        }

        [Test]
        public void TwoPassDocument_CapturesEveryElementOnce()
        {
            var document = Create(column =>
            {
                column.Item().CapturePosition("a").Text("A");
                column.Item().CapturePosition("b").Text("B");
            }, pageXOfY: true);

            document.GetPositions().Select(x => x.Id).Should().Equal("a", "b");
        }

        [Test]
        public void CapturePosition_DoesNotChangeTheOutput()
        {
            IDocument Build(bool capture) => Create(column =>
            {
                column.Item().Element(x => capture ? x.CapturePosition("title") : x).Text("Nadpis").FontSize(20);
                column.Item().Element(x => capture ? x.CapturePosition("body") : x).Text(Placeholders.LoremIpsum());
            });

            PdfWriterScope.GenerateWithLitoPdf(Build(true)).Should().Equal(PdfWriterScope.GenerateWithLitoPdf(Build(false)));
        }

        [Test]
        public void TableOfContents_BuiltFromThePositionsOfAFirstLayout()
        {
            // a common use: lay the document out once to learn the pages of the chapters, then generate it with them
            IDocument Report(IReadOnlyDictionary<string, int> pages) => Create(column =>
            {
                column.Item().Text("Obsah").FontSize(16);
                foreach (var chapter in new[] { "Úvod", "Rozpočet", "Závěr" })
                    column.Item().Text($"{chapter} … {(pages.TryGetValue(chapter, out var page) ? page : 0)}");

                foreach (var chapter in new[] { "Úvod", "Rozpočet", "Závěr" })
                {
                    column.Item().PageBreak();
                    column.Item().CapturePosition(chapter).Text(chapter).FontSize(16);
                }
            });

            var pages = Report(new Dictionary<string, int>()).GetPositions().ToDictionary(x => x.Id, x => x.PageNumber);
            pages.Should().Equal(new Dictionary<string, int> { ["Úvod"] = 2, ["Rozpočet"] = 3, ["Závěr"] = 4 });

            var final = Report(pages).GetPositions().ToDictionary(x => x.Id, x => x.PageNumber);
            final.Should().Equal(pages);
        }
    }
}
