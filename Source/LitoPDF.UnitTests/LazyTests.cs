#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using LitoPDF.Drawing;
using LitoPDF.Drawing.Exceptions;
using LitoPDF.Elements;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;
using LitoPDF.UnitTests.Pdf;
using NUnit.Framework;
using UglyToad.PdfPig;

namespace LitoPDF.UnitTests
{
    /// <summary><c>Lazy</c>: content composed when the layout reaches it, released when drawn, same output as composed up front.</summary>
    [TestFixture]
    public class LazyTests
    {
        private static readonly DateTime Date = new(2026, 12, 12, 9, 0, 0, DateTimeKind.Utc);

        private static DocumentMetadata Metadata(PdfAccessibility accessibility = PdfAccessibility.None) => new()
        {
            Title = "Lazy",
            Language = "cs-CZ",
            CreationDate = Date,
            ModifiedDate = Date,
            Accessibility = accessibility
        };

        private static IDocument Create(Action<IContainer> content, bool pageXOfY = true, Action<IContainer>? header = null,
            PdfAccessibility accessibility = PdfAccessibility.None) =>
            Document.Create(document => document.Page(page =>
            {
                page.Size(PageSizes.A5);
                page.Margin(30);
                page.DefaultTextStyle(x => x.FontSize(9));

                if (header != null)
                    page.Header().Element(header);

                page.Content().Element(content);

                if (pageXOfY)
                {
                    page.Footer().AlignCenter().Text(text =>
                    {
                        text.Span("Strana ");
                        text.CurrentPageNumber();
                        text.Span(" z ");
                        text.TotalPages();
                    });
                }
            })).WithMetadata(Metadata(accessibility));

        /// <summary>A table of <paramref name="rows"/> rows in chunks, each chunk a table of its own, lazy or composed up front.</summary>
        private static void Chunks(IContainer container, int rows, int chunk, bool lazy, Action? composed = null) => container.Column(column =>
        {
            for (var start = 1; start <= rows; start += chunk)
            {
                var first = start;
                var last = Math.Min(rows, start + chunk - 1);

                void Table(IContainer c)
                {
                    composed?.Invoke();
                    c.Table(table =>
                    {
                        table.ColumnsDefinition(columns =>
                        {
                            columns.ConstantColumn(40);
                            columns.RelativeColumn();
                            columns.ConstantColumn(70);
                        });

                        for (var r = first; r <= last; r++)
                        {
                            table.Cell().BorderBottom(0.5f).Padding(2).Text($"R{r}");
                            table.Cell().BorderBottom(0.5f).Padding(2).Text($"Položka {r} – žluťoučký kůň úpěl ďábelské ódy");
                            table.Cell().BorderBottom(0.5f).Padding(2).AlignRight().Text($"{r * 17} Kč");
                        }
                    });
                }

                if (lazy)
                    column.Item().Lazy(Table);
                else
                    column.Item().Element(Table);
            }
        });

        [Test]
        public void LazyContent_GivesTheSameBytesAsContentComposedUpFront()
        {
            var eager = PdfWriterScope.GenerateWithLitoPdf(Create(c => Chunks(c, 400, 50, lazy: false)));
            var lazy = PdfWriterScope.GenerateWithLitoPdf(Create(c => Chunks(c, 400, 50, lazy: true)));

            lazy.Should().Equal(eager);
            using var pdf = PdfDocument.Open(lazy);
            pdf.NumberOfPages.Should().BeGreaterThan(5);
        }

        [Test]
        public void LazyContent_GivesTheSameBytesInATaggedDocumentAndAsImages()
        {
            var eager = Create(c => Chunks(c, 120, 30, lazy: false), accessibility: PdfAccessibility.PdfUA1);
            var lazy = Create(c => Chunks(c, 120, 30, lazy: true), accessibility: PdfAccessibility.PdfUA1);

            PdfWriterScope.GenerateWithLitoPdf(lazy).Should().Equal(PdfWriterScope.GenerateWithLitoPdf(eager));
            lazy.GenerateImages().Should().BeEquivalentTo(eager.GenerateImages());
        }

        [Test]
        public void SinglePassDocument_ComposesEachChunkOnce_AndTwoPassDocumentOncePerPass()
        {
            var calls = 0;
            PdfWriterScope.GenerateWithLitoPdf(Create(c => Chunks(c, 200, 50, lazy: true, () => calls++), pageXOfY: false));
            calls.Should().Be(4);

            calls = 0;
            PdfWriterScope.GenerateWithLitoPdf(Create(c => Chunks(c, 200, 50, lazy: true, () => calls++), pageXOfY: true));
            calls.Should().Be(8, "page X of Y makes the document count its pages in a first pass");
        }

        [Test]
        public void Content_IsComposedWhenReached_AndReleasedWhenDrawn()
        {
            var elements = new List<LazyElement>();
            var snapshots = new List<(int Index, bool[] Composed)>();

            var document = Create(c => c.Column(column =>
            {
                for (var i = 0; i < 12; i++)
                {
                    var index = i;
                    var lazy = new LazyElement
                    {
                        Handler = x => x.Column(items =>
                        {
                            // which chunks are composed when this one is composed
                            snapshots.Add((index, elements.Select(e => e.IsComposed).ToArray()));
                            for (var k = 0; k < 15; k++)
                                items.Item().Text($"Blok {index}, řádek {k}");
                        })
                    };
                    elements.Add(lazy);
                    column.Item().Element(lazy);
                }
            }), pageXOfY: false);

            var pages = PdfWriterScope.GenerateWithLitoPdf(document);

            using (var pdf = PdfDocument.Open(pages))
                pdf.NumberOfPages.Should().BeGreaterThan(3);

            elements.Should().OnlyContain(x => !x.IsComposed, "every chunk is released after it is drawn");
            elements.Should().OnlyContain(x => x.Compositions == 1);

            // about three chunks fit on a page: only the chunks of the page being laid out are composed at once
            snapshots.Should().OnlyContain(x => x.Composed.Count(c => c) <= 4);
            snapshots.Single(x => x.Index == 11).Composed[0].Should().BeFalse("the first chunk was released long before the last one");
        }

        [Test]
        public void LazyContentInARepeatedHeader_IsComposedForEveryPage()
        {
            var calls = 0;

            IDocument Build(bool lazy) => Create(
                c => c.Column(column =>
                {
                    for (var i = 0; i < 80; i++)
                        column.Item().Text($"Řádek {i}");
                }),
                pageXOfY: false,
                header: h =>
                {
                    void Header(IContainer x)
                    {
                        if (lazy)
                            calls++;
                        x.PaddingBottom(5).Text("Hlavička sestavy").Bold();
                    }

                    if (lazy)
                        h.Lazy(Header);
                    else
                        h.Element(Header);
                });

            var bytes = PdfWriterScope.GenerateWithLitoPdf(Build(true));
            bytes.Should().Equal(PdfWriterScope.GenerateWithLitoPdf(Build(false)));

            using var pdf = PdfDocument.Open(bytes);
            calls.Should().Be(pdf.NumberOfPages);
            pdf.GetPages().Should().OnlyContain(x => x.Text.Contains("Hlavička sestavy"));
        }

        [Test]
        public void InheritedTextStyleAndContentDirection_ApplyToLazyContent()
        {
            IDocument Build(bool lazy) => Create(c => c
                .DefaultTextStyle(x => x.FontColor(Colors.Blue.Darken2).Italic())
                .ContentFromRightToLeft()
                .Element(x =>
                {
                    void Content(IContainer inner) => inner.Row(row =>
                    {
                        row.ConstantItem(80).Text("první");
                        row.RelativeItem().Text("druhá");
                    });

                    if (lazy)
                        x.Lazy(Content);
                    else
                        x.Element(Content);
                }), pageXOfY: false);

            PdfWriterScope.GenerateWithLitoPdf(Build(true)).Should().Equal(PdfWriterScope.GenerateWithLitoPdf(Build(false)));
        }

        [Test]
        public void TotalPagesInLazyContent_WithoutCountingThePages_Fails()
        {
            var document = Create(c => c.Lazy(x => x.Text(text => text.TotalPages())), pageXOfY: false);

            var act = () => PdfWriterScope.GenerateWithLitoPdf(document);

            act.Should().Throw<DocumentLayoutException>()
                .WithMessage("*Lazy content shows a page number of a later page*");
        }

        [Test]
        public void TotalPagesInLazyContent_WorksWhenTheDocumentCountsItsPages()
        {
            var document = Create(c => c.Column(column =>
            {
                column.Item().PageBreak();
                column.Item().Lazy(x => x.Text(text =>
                {
                    text.Span("Celkem stran: ");
                    text.TotalPages();
                }));
            }), pageXOfY: true);

            using var pdf = PdfDocument.Open(PdfWriterScope.GenerateWithLitoPdf(document));
            pdf.GetPage(2).Text.Should().Contain("Celkem stran: 2");
        }

        [Test]
        public void FontSubsetCallback_SeesTheGlyphsOfLazyContent()
        {
            var requested = new HashSet<uint>();
            var settings = new DocumentSettings
            {
                FontSubsetting = FontSubsetting.Callback,
                SubsetCallback = (_, fonts) =>
                {
                    foreach (var font in fonts)
                        requested.UnionWith(font.Glyphs);
                }
            };

            var document = Create(c => c.Column(column =>
            {
                column.Item().Text("A");
                column.Item().Lazy(x => x.Text("Ž"));
            }), pageXOfY: false);

            document.GeneratePdf(settings);

            // two characters, two glyphs (nothing else is drawn)
            requested.Should().HaveCount(2);
        }

        [Test]
        public void LazyContent_WithZIndexAndCapturedPositions_Works()
        {
            var document = Create(c => c.Lazy(x => x.Column(column =>
            {
                column.Item().ZIndex(1).CapturePosition("first").Height(20).Background(Colors.Red.Medium);
                column.Item().CapturePosition("second").Height(20).Background(Colors.Green.Medium);
            })), pageXOfY: false);

            document.GetPositions().Select(x => x.Id).Should().Equal("second", "first");
            TestEngine.PaintRecordingCanvas.Paint(document).Rectangles.Select(x => x.Color).Where(x => x != "#00000000")
                .Should().Equal(Colors.Green.Medium, Colors.Red.Medium);
        }
    }
}
