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
using UglyToad.PdfPig;

namespace LitoPDF.UnitTests
{
    /// <summary><c>MultiColumn</c>: sequential and balanced filling, pages, tables, divider, direction, tagging.</summary>
    [TestFixture]
    public class MultiColumnTests
    {
        private static readonly DateTime Date = new(2026, 12, 12, 9, 0, 0, DateTimeKind.Utc);

        // A5 with 30 pt margins: content 359.53 × 535.28 pt; two columns with a 10 pt gap are 174.765 pt wide
        private const float Left = 30;
        private static readonly float ColumnWidth = (PageSizes.A5.Width - 70) / 2;
        private static readonly float SecondColumn = R(Left + ColumnWidth + 10);

        private static float R(float value) => MathF.Round(value, 2);

        private static IDocument Create(Action<IContainer> content, PdfAccessibility accessibility = PdfAccessibility.None) =>
            Document.Create(document => document.Page(page =>
            {
                page.Size(PageSizes.A5);
                page.Margin(30);
                page.DefaultTextStyle(x => x.FontSize(9));
                page.Content().Element(content);
            })).WithMetadata(new DocumentMetadata
            {
                Title = "Sloupce",
                Language = "cs-CZ",
                CreationDate = Date,
                ModifiedDate = Date,
                Accessibility = accessibility,
                Compression = PdfCompression.None
            });

        /// <summary><paramref name="count"/> blocks of 50 pt, each with its position captured as <c>item-i</c>.</summary>
        private static Action<IContainer> Blocks(int count, bool balanced = false, int columns = 2) => container =>
            container.MultiColumn(multi =>
            {
                multi.Columns(columns);
                multi.Spacing(10);
                multi.Balanced(balanced);
                multi.Content().Column(column =>
                {
                    for (var i = 0; i < count; i++)
                        column.Item().CapturePosition($"item-{i}").Height(50).Text($"Blok {i}");
                });
            });

        private static (int Page, float X, float Y)[] Placement(IDocument document) =>
            document.GetPositions().Select(x => (x.PageNumber, R(x.X), R(x.Y))).ToArray();

        [Test]
        public void Sequential_FillsTheFirstColumnFirst()
        {
            var placement = Placement(Create(Blocks(3)));

            placement.Should().Equal((1, Left, 30f), (1, Left, 80f), (1, Left, 130f));
        }

        [Test]
        public void Balanced_GivesTheColumnsAboutTheSameHeight()
        {
            var placement = Placement(Create(Blocks(6, balanced: true)));

            placement.Select(x => x.X).Should().Equal(Left, Left, Left, SecondColumn, SecondColumn, SecondColumn);
            placement.Select(x => x.Y).Should().Equal(30f, 80f, 130f, 30f, 80f, 130f);
        }

        [Test]
        public void ContentContinuesOnTheNextPage_ColumnByColumn()
        {
            var placement = Placement(Create(Blocks(30)));

            // ten 50 pt blocks fit into a 535 pt column: page 1 holds 20, page 2 the rest in its first column
            for (var i = 0; i < 30; i++)
            {
                placement[i].Page.Should().Be(i / 20 + 1);
                placement[i].X.Should().BeApproximately(i % 20 < 10 ? Left : SecondColumn, 0.01f);
                placement[i].Y.Should().BeApproximately(30 + i % 10 * 50, 0.01f);
            }
        }

        [Test]
        public void Balanced_EvensOutOnlyThePageWhereTheContentEnds()
        {
            var placement = Placement(Create(Blocks(30, balanced: true)));

            placement.Take(20).Select(x => x.Page).Should().OnlyContain(x => x == 1);
            placement.Take(10).Select(x => x.X).Should().OnlyContain(x => x == Left);
            placement.Skip(20).Select(x => (x.Page, x.X)).Should().Equal(
                Enumerable.Range(0, 10).Select(i => (2, i < 5 ? Left : SecondColumn)));
        }

        [Test]
        public void FollowingContent_StartsBelowTheLongestColumn()
        {
            var document = Create(c => c.Column(column =>
            {
                column.Item().Element(Blocks(5, balanced: true));
                column.Item().CapturePosition("after").Height(10);
            }));

            // balanced: three blocks in the first column, two in the second
            document.GetPositions().Single(x => x.Id == "after").Y.Should().BeApproximately(30 + 150, 0.01f);
        }

        [Test]
        public void Table_RepeatsItsHeaderInEveryColumn()
        {
            var document = Create(c => c.MultiColumn(multi =>
            {
                multi.Spacing(10);
                multi.Content().Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        columns.ConstantColumn(30);
                        columns.RelativeColumn();
                    });

                    table.Header(header =>
                    {
                        header.Cell().Text("Č.").Bold();
                        header.Cell().Text("Hlavička").Bold();
                    });

                    for (var i = 1; i <= 100; i++)
                    {
                        table.Cell().Text($"{i}");
                        table.Cell().Text($"Řádek tabulky {i}");
                    }
                });
            }));

            using var pdf = PdfDocument.Open(PdfWriterScope.GenerateWithLitoPdf(document));
            var words = pdf.GetPages().SelectMany(p => p.GetWords().Select(w => (Page: p.Number, w.Text, w.BoundingBox.Left))).ToList();

            var headers = words.Where(x => x.Text == "Hlavička").ToList();
            var columns = words.Where(x => x.Text == "tabulky").Select(x => (x.Page, Column: x.Left < SecondColumn ? 0 : 1)).Distinct().Count();
            headers.Should().HaveCount(columns);
            columns.Should().BeGreaterThan(2);

            // every row once, in order
            words.Where(x => x.Text == "tabulky").Should().HaveCount(100);
        }

        [Test]
        public void Divider_IsDrawnBetweenColumnsWithContent()
        {
            var document = Create(c => c.MultiColumn(multi =>
            {
                multi.Columns(3);
                multi.Spacing(12);
                multi.Divider(1, "#123456");
                multi.Content().Column(column =>
                {
                    for (var i = 0; i < 25; i++)
                        column.Item().Height(50);
                });
            }));

            var dividers = PaintRecordingCanvas.Paint(document).Rectangles.Where(x => x.Color == "#123456").ToList();

            // page 1: three full columns (10 blocks each would need 30): 2 dividers; content is 25 blocks: 10 + 10 + 5
            dividers.Should().HaveCount(2);
            var width = (359.53f - 24) / 3;
            dividers[0].Bounds.Left.Should().BeApproximately(Left + width + 5.5f, 0.01f);
            dividers[1].Bounds.Left.Should().BeApproximately(Left + 2 * width + 12 + 5.5f, 0.01f);
            dividers.Should().OnlyContain(x => Math.Abs(x.Bounds.Height - 500) < 0.01f && Math.Abs(x.Bounds.Width - 1) < 0.01f);
        }

        [Test]
        public void RightToLeft_PutsTheFirstColumnOnTheRight()
        {
            var document = Create(c => c.ContentFromRightToLeft().Element(Blocks(15)));
            var placement = Placement(document);

            placement[0].X.Should().BeApproximately(SecondColumn, 0.01f);
            placement[14].X.Should().BeApproximately(Left, 0.01f);
        }

        [Test]
        public void PageBreak_MovesToTheNextColumn()
        {
            var document = Create(c => c.MultiColumn(multi =>
            {
                multi.Spacing(10);
                multi.Content().Column(column =>
                {
                    column.Item().CapturePosition("first").Height(20);
                    column.Item().PageBreak();
                    column.Item().CapturePosition("second").Height(20);
                });
            }));

            var positions = document.GetPositions();
            positions.Select(x => (x.Id, x.PageNumber, R(x.X), R(x.Y))).Should().Equal(("first", 1, Left, 30f), ("second", 1, SecondColumn, 30f));
        }

        [Test]
        public void TaggedPdf_ReadsTheContentColumnByColumn()
        {
            var document = Create(c => c.MultiColumn(multi =>
            {
                multi.Spacing(10);
                multi.Divider();
                multi.Content().Column(column =>
                {
                    foreach (var name in new[] { "A", "B", "C", "D", "E", "F" })
                        column.Item().AlternativeText(name).Height(200).Background(Colors.Grey.Lighten2);
                });
            }), PdfAccessibility.PdfUA1);

            var pdf = new TaggedPdfReader(PdfWriterScope.GenerateWithLitoPdf(document));

            pdf.Describe().Should().Be("Document(Figure Figure Figure Figure Figure Figure)");
            var order = pdf.Document.Kids.Select(x => pdf.Elements[x.Element!.Value].Dictionary)
                .Select(x => x.Substring(x.IndexOf("/Alt (", StringComparison.Ordinal) + 6, 1));
            order.Should().Equal("A", "B", "C", "D", "E", "F");
            pdf.Pages.Should().HaveCount(2);
        }

        [Test]
        public void MeasuredWithSeveralSizes_DrawsEveryPartOnce()
        {
            // ScaleToFit measures the content at several scales before drawing it
            var document = Create(c => c.Height(150).ScaleToFit().MultiColumn(multi =>
            {
                multi.Columns(3);
                multi.Spacing(6);
                multi.Balanced();
                multi.Content().Column(column =>
                {
                    for (var i = 1; i <= 60; i++)
                        column.Item().Text($"Položka{i}");
                });
            }));

            using var pdf = PdfDocument.Open(PdfWriterScope.GenerateWithLitoPdf(document));
            pdf.NumberOfPages.Should().Be(1);
            var words = pdf.GetPage(1).GetWords().Select(x => x.Text).ToList();
            words.Should().HaveCount(60);
            words.Should().OnlyHaveUniqueItems();
        }

        [Test]
        public void OneColumn_PlacesTheContentLikeTheContentAlone()
        {
            IDocument Build(bool multiColumn) => Create(c =>
            {
                void Content(IContainer x) => x.Column(column =>
                {
                    column.Spacing(4);
                    for (var i = 0; i < 60; i++)
                        column.Item().CapturePosition($"line-{i}").Text($"Řádek {i}: text, který se na šířku stránky A5 zalomí do dvou řádků písmem devět bodů.");
                });

                if (multiColumn)
                {
                    c.MultiColumn(multi =>
                    {
                        multi.Columns(1);
                        multi.Content().Element(Content);
                    });
                }
                else
                {
                    c.Element(Content);
                }
            });

            var expected = Build(false).GetPositions();
            expected.Select(x => x.PageNumber).Distinct().Should().HaveCountGreaterThan(1);
            Build(true).GetPositions().Should().Equal(expected);
        }

        [Test]
        public void Handler_IsCalledTwice_AndTheOutputIsDeterministic()
        {
            var calls = 0;

            IDocument Build() => Create(c => c.MultiColumn(multi =>
            {
                calls++;
                multi.Columns(3);
                multi.Spacing(8);
                multi.Balanced();
                multi.Content().Text(text =>
                {
                    for (var i = 0; i < 30; i++)
                        text.Line($"Věta číslo {i}, která pokračuje ve sloupcích.");
                });
            }));

            var first = PdfWriterScope.GenerateWithLitoPdf(Build());
            calls.Should().Be(2);
            PdfWriterScope.GenerateWithLitoPdf(Build()).Should().Equal(first);
        }

        [Test]
        public void InvalidSettings_AreRejected()
        {
            Action noColumns = () => Create(c => c.MultiColumn(multi => multi.Columns(0))).GeneratePdf();
            noColumns.Should().Throw<ArgumentOutOfRangeException>();

            Action twice = () => Create(c => c.MultiColumn(multi =>
            {
                multi.Content().Text("A");
                multi.Content().Text("B");
            })).GeneratePdf();
            twice.Should().Throw<InvalidOperationException>();
        }
    }
}
