#nullable enable
using System;
using System.Linq;
using AwesomeAssertions;
using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;
using LitoPDF.UnitTests.Pdf;
using LitoPDF.UnitTests.TestEngine;
using NUnit.Framework;

namespace LitoPDF.UnitTests
{
    /// <summary>
    /// <c>ZIndex</c>: paint order among the items of a column, a row, layers and a table; the layout is unchanged, documents
    /// without a z-index are unchanged, and a tagged PDF keeps the logical reading order.
    /// </summary>
    [TestFixture]
    public class ZIndexTests
    {
        private const string Red = "#ff0000";
        private const string Green = "#00ff00";
        private const string Blue = "#0000ff";

        private static readonly DateTime Date = new(2026, 12, 12, 9, 0, 0, DateTimeKind.Utc);

        private static DocumentMetadata Metadata(PdfAccessibility accessibility = PdfAccessibility.None) => new()
        {
            Title = "Z-index",
            Language = "cs-CZ",
            CreationDate = Date,
            ModifiedDate = Date,
            Accessibility = accessibility,
            Compression = PdfCompression.None
        };

        private static IDocument Create(Action<IContainer> content, PdfAccessibility accessibility = PdfAccessibility.None) =>
            Document.Create(document => document.Page(page =>
            {
                page.Size(PageSizes.A5);
                page.Margin(30);
                page.Content().Element(content);
            })).WithMetadata(Metadata(accessibility));

        private static string[] PaintOrder(IDocument document) =>
            PaintRecordingCanvas.Paint(document).Rectangles.Select(x => x.Color).Where(x => x != "#00000000").ToArray();

        [Test]
        public void Column_PaintsItemsByZIndex_KeepingTheLogicalOrderForEqualValues()
        {
            var document = Create(c => c.Column(column =>
            {
                column.Item().ZIndex(1).Height(20).Background(Red);
                column.Item().Height(20).Background(Green);
                column.Item().ZIndex(-1).Height(20).Background(Blue);
                column.Item().Height(20).Background(Colors.Black);
            }));

            PaintOrder(document).Should().Equal(Blue, Green, Colors.Black, Red);
        }

        [Test]
        public void ZIndex_BetweenItemAndContent_AppliesToTheWholeItem()
        {
            // a padding and a background between the column item and the z-index are painted with it
            var document = Create(c => c.Column(column =>
            {
                column.Item().Background(Red).Padding(2).ZIndex(5).Height(20).Background(Blue);
                column.Item().Height(20).Background(Green);
            }));

            PaintOrder(document).Should().Equal(Green, Red, Blue);
        }

        [Test]
        public void Row_PaintsItemsByZIndex()
        {
            var document = Create(c => c.Row(row =>
            {
                row.RelativeItem().ZIndex(2).Height(20).Background(Red);
                row.RelativeItem().ZIndex(1).Height(20).Background(Green);
                row.RelativeItem().Height(20).Background(Blue);
            }));

            PaintOrder(document).Should().Equal(Blue, Green, Red);
        }

        [Test]
        public void Layers_ZIndexPaintsABackgroundLayerOverThePrimaryLayer()
        {
            var document = Create(c => c.Layers(layers =>
            {
                layers.Layer().ZIndex(1).Height(10).Background(Red);
                layers.PrimaryLayer().Height(40).Background(Green);
                layers.Layer().Height(10).Background(Blue);
            }));

            PaintOrder(document).Should().Equal(Green, Blue, Red);
        }

        [Test]
        public void Table_PaintsACellWithAHigherZIndexAfterTheOthers()
        {
            var document = Create(c => c.Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.RelativeColumn();
                    columns.RelativeColumn();
                });

                table.Cell().ZIndex(1).Height(20).Background(Red);
                table.Cell().Height(20).Background(Green);
                table.Cell().Height(20).Background(Blue);
                table.Cell().Height(20).Background(Colors.Black);
            }));

            PaintOrder(document).Should().Equal(Green, Blue, Colors.Black, Red);
        }

        [Test]
        public void ZIndex_DoesNotChangeTheLayout()
        {
            IDocument Build(bool withZIndex) => Create(c => c.Column(column =>
            {
                column.Spacing(5);
                for (var i = 0; i < 30; i++)
                {
                    var item = column.Item();
                    if (withZIndex)
                        item = item.ZIndex(30 - i);
                    item.CapturePosition($"item-{i}").Text($"Položka {i} s textem, který se zalomí na více řádků podle šířky stránky A5.");
                }
            }));

            static string[] Layout(IDocument document) => document.GetPositions()
                .Select(x => FormattableString.Invariant($"{x.Id} {x.PageNumber} {x.X:F3} {x.Y:F3} {x.Width:F3} {x.Height:F3}"))
                .OrderBy(x => x, StringComparer.Ordinal).ToArray();

            Layout(Build(withZIndex: true)).Should().Equal(Layout(Build(withZIndex: false)));
        }

        [Test]
        public void ZeroZIndex_GivesTheSameBytesAsNoZIndex()
        {
            IDocument Build(bool withZIndex) => Create(c => c.Column(column =>
            {
                column.Item().Element(x => withZIndex ? x.ZIndex(0) : x).Height(20).Background(Red);
                column.Item().Element(x => withZIndex ? x.ZIndex(0) : x).Text("Text");
            }));

            PdfWriterScope.GenerateWithLitoPdf(Build(true)).Should().Equal(PdfWriterScope.GenerateWithLitoPdf(Build(false)));
        }

        [Test]
        public void TaggedPdf_ReadingOrderStaysLogical_WhilePaintOrderFollowsTheZIndex()
        {
            var document = Create(c => c.Column(column =>
            {
                column.Item().ZIndex(1).AlternativeText("A").Height(20).Background(Red);
                column.Item().AlternativeText("B").Height(20).Background(Green);
                column.Item().Text("C");
                column.Item().ZIndex(-1).AlternativeText("D").Height(20).Background(Blue);
            }), PdfAccessibility.PdfUA1);

            var pdf = new TaggedPdfReader(PdfWriterScope.GenerateWithLitoPdf(document));

            pdf.Describe().Should().Be("Document(Figure Figure P Figure)");
            var figures = pdf.Document.Kids.Where(x => x.Element != null).Select(x => pdf.Elements[x.Element!.Value])
                .Where(x => x.Type == "Figure").Select(x => x.Dictionary.Contains("/Alt (A)") ? "A" : x.Dictionary.Contains("/Alt (B)") ? "B" : "D");
            figures.Should().Equal("A", "B", "D");

            // painted D, B, C, A: the marked content of the page is in paint order
            var marked = pdf.MarkedContent(pdf.Pages[0]).Select(x => x.Tag).ToList();
            marked.Should().Equal("Figure", "Figure", "P", "Figure");
            var parentTree = pdf.ParentTree();
            var mcids = TaggedPdfReader.References(pdf.Objects[parentTree[0]]);
            var paintedTypes = pdf.MarkedContent(pdf.Pages[0]).Select(x => pdf.Elements[mcids[x.Mcid]]).ToList();
            paintedTypes[0].Dictionary.Should().Contain("/Alt (D)");
            paintedTypes[3].Dictionary.Should().Contain("/Alt (A)");
        }

        [Test]
        public void TaggedPdf_TextOfReorderedItemsInOneElement_StaysInLogicalOrder()
        {
            // the items' text goes straight into the table cell (TD holds its text): one MCID per item, sorted back
            var document = Create(c => c.Table(table =>
            {
                table.ColumnsDefinition(columns => columns.RelativeColumn());
                table.Cell().Column(column =>
                {
                    column.Item().ZIndex(1).Text("první");
                    column.Item().Text("druhý");
                    column.Item().Text("třetí");
                });
            }), PdfAccessibility.PdfUA1);

            var pdf = new TaggedPdfReader(PdfWriterScope.GenerateWithLitoPdf(document));
            var cell = pdf.All("TD").Single();
            var mcids = cell.Kids.Where(x => x.Mcid != null).Select(x => x.Mcid!.Value).ToList();

            // painted: druhý (0), třetí (1), první (2); read: první, druhý, třetí
            mcids.Should().Equal(2, 0, 1);
        }
    }
}
