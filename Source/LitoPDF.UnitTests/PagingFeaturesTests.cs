using System;
using System.Linq;
using AwesomeAssertions;
using LitoPDF.Drawing;
using LitoPDF.Drawing.Exceptions;
using LitoPDF.Elements;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;
using LitoPDF.UnitTests.TestEngine;
using NUnit.Framework;
using SkiaSharp;

namespace LitoPDF.UnitTests
{
    /// <summary>
    /// Paging features: PreventPageBreak, Shrink, page conditions (even/odd pages, ShowIf with the page number), table
    /// cells spanning rows across a page break, last cells extended to the bottom, and the layout exception that names
    /// the element that can never fit.
    /// </summary>
    [TestFixture]
    public class PagingFeaturesTests
    {
        // Page 300 × 200, margin 10: a content area of 280 × 180 pt. Text 10 pt: a line is 14.4 pt high.
        private static RenderedPdf Render(Action<IContainer> content, Action<PageDescriptor>? page = null)
        {
            return RenderedPdf.Render(document => document.Page(descriptor =>
            {
                descriptor.Size(300, 200);
                descriptor.Margin(10);
                descriptor.DefaultTextStyle(x => x.FontSize(10));
                page?.Invoke(descriptor);
                descriptor.Content().Element(content);
            }));
        }

        private static int PageOf(RenderedPdf pdf, string word) =>
            pdf.Pages.Single(p => p.Find(word).Any()).Number;

        private static void Lines(ColumnDescriptor column, string prefix, int count)
        {
            for (var i = 1; i <= count; i++)
                column.Item().Text($"{prefix}{i:00}");
        }

        private static void AllLinesOnce(RenderedPdf pdf, string prefix, int count)
        {
            var words = pdf.Pages.SelectMany(x => x.Words).Select(x => x.Text).ToList();

            for (var i = 1; i <= count; i++)
                words.Count(x => x == $"{prefix}{i:00}").Should().Be(1, $"{prefix}{i:00} is drawn exactly once");
        }

        #region PreventPageBreak

        [Test]
        public void PreventPageBreak_ContentThatFitsOnAnEmptyPage_MovesWholeToTheNextPage()
        {
            var pdf = Render(container => container.Column(column =>
            {
                column.Item().Height(150).Text("Filler");
                column.Item().PreventPageBreak().Column(inner => Lines(inner, "L", 5));
            }));

            PageOf(pdf, "Filler").Should().Be(1);
            foreach (var i in Enumerable.Range(1, 5))
                PageOf(pdf, $"L{i:00}").Should().Be(2);
        }

        [Test]
        public void PreventPageBreak_ContentThatFits_StaysOnTheCurrentPage()
        {
            var pdf = Render(container => container.Column(column =>
            {
                column.Item().Height(50).Text("Filler");
                column.Item().PreventPageBreak().Column(inner => Lines(inner, "L", 3));
            }));

            pdf.PageCount.Should().Be(1);
        }

        [Test]
        public void PreventPageBreak_ContentTallerThanAPage_IsSplitWhereItIs_UnlikeShowEntire()
        {
            var prevented = Render(container => container.Column(column =>
            {
                column.Item().Height(100).Text("Filler");
                column.Item().PreventPageBreak().Column(inner => Lines(inner, "L", 30));
            }));

            var shownEntire = Render(container => container.Column(column =>
            {
                column.Item().Height(100).Text("Filler");
                column.Item().ShowEntire().Column(inner => Lines(inner, "L", 30));
            }));

            AllLinesOnce(prevented, "L", 30);
            PageOf(prevented, "L01").Should().Be(1, "content that never fits on one page is laid out like any other content");

            AllLinesOnce(shownEntire, "L", 30);
            PageOf(shownEntire, "L01").Should().Be(2, "ShowEntire tries the next page first");
        }

        [Test]
        public void PreventPageBreak_ContentTallerThanAPage_AtTheTopOfAPage_IsSplit()
        {
            var pdf = Render(container => container.PreventPageBreak().Column(inner => Lines(inner, "L", 30)));

            AllLinesOnce(pdf, "L", 30);
            PageOf(pdf, "L01").Should().Be(1);
            pdf.PageCount.Should().Be(3);
        }

        [Test]
        public void PreventPageBreak_ContentThatFitsTheContentAreaButNotTheSpaceOnTheNextPage_MovesOnceAndIsSplit()
        {
            // the padding takes 60 pt of every page: 10 lines (144 pt) fit into the content area (180 pt) but never into
            // the 120 pt the block gets; it moves once and is split there instead of moving until the page limit
            var pdf = Render(container => container.PaddingTop(60).Column(column =>
            {
                column.Item().Height(50).Text("Filler");
                column.Item().PreventPageBreak().Column(inner => Lines(inner, "L", 10));
            }));

            AllLinesOnce(pdf, "L", 10);
            PageOf(pdf, "Filler").Should().Be(1);
            PageOf(pdf, "L01").Should().Be(2);
            PageOf(pdf, "L10").Should().Be(3);
        }

        [Test]
        public void PreventPageBreak_WithShowEntireInside_MovesWhole_AndTheInnerBlockKeepsItsState()
        {
            var pdf = Render(container => container.Column(column =>
            {
                column.Item().Height(130).Text("Filler");
                column.Item().PreventPageBreak().Column(inner =>
                {
                    inner.Item().ShowEntire().Column(block => Lines(block, "A", 3));
                    inner.Item().Column(block => Lines(block, "B", 3));
                });
                column.Item().Column(rest => Lines(rest, "C", 2));
            }));

            foreach (var word in new[] { "A01", "A03", "B01", "B03", "C01", "C02" })
                PageOf(pdf, word).Should().Be(2, word);
        }

        [Test]
        public void PreventPageBreak_RowsOfATableWithARepeatedHeader_MoveWhole()
        {
            var pdf = Render(container => container.Table(table =>
            {
                table.ColumnsDefinition(columns => columns.RelativeColumn());
                table.Header(header => header.Cell().Text("Head"));

                for (var row = 1; row <= 4; row++)
                    table.Cell().PreventPageBreak().Column(cell => Lines(cell, $"R{row}L", 4));
            }));

            foreach (var row in Enumerable.Range(1, 4))
            {
                var pages = pdf.Pages.Where(p => p.Words.Any(w => w.Text.StartsWith($"R{row}L"))).Select(p => p.Number).Distinct();
                pages.Should().HaveCount(1, $"row {row} is kept on one page");
            }

            pdf.Pages.Should().OnlyContain(p => p.Find("Head").Count() == 1, "the header repeats on every page");
        }

        [Test]
        public void PreventPageBreak_MeasureDraw_LikeShowEntire() => SimpleContainerTests.Draw<PreventPageBreak>();

        #endregion

        #region Shrink

        [Test]
        public void Shrink_Measure() => SimpleContainerTests.Measure<Shrink>();

        [Test]
        public void Shrink_Draw_GivesTheContentItsOwnSize()
        {
            TestPlan
                .For(x => new Shrink { Child = x.CreateChild() })
                .DrawElement(new Size(400, 300))
                .ExpectChildMeasure(new Size(400, 300), SpacePlan.FullRender(200, 100))
                .ExpectCanvasTranslate(0, 0)
                .ExpectChildDraw(new Size(200, 100))
                .ExpectCanvasTranslate(0, 0)
                .CheckDrawResult();
        }

        [Test]
        public void ShrinkHorizontal_Draw_KeepsTheWholeHeight()
        {
            TestPlan
                .For(x => new Shrink { Child = x.CreateChild(), Vertical = false })
                .DrawElement(new Size(400, 300))
                .ExpectChildMeasure(new Size(400, 300), SpacePlan.PartialRender(200, 100))
                .ExpectCanvasTranslate(0, 0)
                .ExpectChildDraw(new Size(200, 300))
                .ExpectCanvasTranslate(0, 0)
                .CheckDrawResult();
        }

        [Test]
        public void ShrinkHorizontal_RightToLeft_SitsAtTheRightEdge()
        {
            TestPlan
                .For(x => new Shrink { Child = x.CreateChild(), Vertical = false, ContentDirection = ContentDirection.RightToLeft })
                .DrawElement(new Size(400, 300))
                .ExpectChildMeasure(new Size(400, 300), SpacePlan.FullRender(150, 100))
                .ExpectCanvasTranslate(250, 0)
                .ExpectChildDraw(new Size(150, 300))
                .ExpectCanvasTranslate(-250, 0)
                .CheckDrawResult();
        }

        [Test]
        public void ShrinkVertical_Draw_KeepsTheWholeWidth()
        {
            TestPlan
                .For(x => new Shrink { Child = x.CreateChild(), Horizontal = false, ContentDirection = ContentDirection.RightToLeft })
                .DrawElement(new Size(400, 300))
                .ExpectChildMeasure(new Size(400, 300), SpacePlan.FullRender(150, 100))
                .ExpectCanvasTranslate(0, 0)
                .ExpectChildDraw(new Size(400, 100))
                .ExpectCanvasTranslate(0, 0)
                .CheckDrawResult();
        }

        [Test]
        public void Shrink_Draw_Wrap_DrawsNothing()
        {
            TestPlan
                .For(x => new Shrink { Child = x.CreateChild() })
                .DrawElement(new Size(400, 300))
                .ExpectChildMeasure(new Size(400, 300), SpacePlan.Wrap())
                .CheckDrawResult();
        }

        [Test]
        public void ShrinkHorizontal_BackgroundCoversOnlyTheContentWidth()
        {
            using var bitmap = RenderImage(container => container.Height(50).ShrinkHorizontal().Background("#FF0000").Width(30));

            IsRed(bitmap.GetPixel(15, 40)).Should().BeTrue("the background reaches the whole height of the space");
            IsRed(bitmap.GetPixel(60, 25)).Should().BeFalse("but only the width of the content");
        }

        [Test]
        public void ShrinkVertical_BackgroundCoversOnlyTheContentHeight()
        {
            using var bitmap = RenderImage(container => container.Height(80).ShrinkVertical().Background("#FF0000").Height(20));

            IsRed(bitmap.GetPixel(90, 10)).Should().BeTrue("the background reaches the whole width of the space");
            IsRed(bitmap.GetPixel(50, 50)).Should().BeFalse("but only the height of the content");
        }

        private static SKBitmap RenderImage(Action<IContainer> content)
        {
            var image = Document.Create(document => document.Page(page =>
            {
                page.Size(100, 100);
                page.Content().Element(content);
            })).GenerateImages().Single();

            return SKBitmap.Decode(image);
        }

        private static bool IsRed(SKColor color) => color.Red > 200 && color.Green < 60 && color.Blue < 60;

        #endregion

        #region Page conditions

        private static RenderedPdf ThreePages(Action<PageDescriptor> page) => Render(container => container.Column(column =>
        {
            column.Item().Text("Body1");
            column.Item().PageBreak();
            column.Item().Text("Body2");
            column.Item().PageBreak();
            column.Item().Text("Body3");
        }), page);

        [Test]
        public void ShowOnEvenAndOddPages_GiveDifferentHeadersToEvenAndOddPages()
        {
            var pdf = ThreePages(page => page.Header().Column(column =>
            {
                column.Item().ShowOnOddPages().AlignRight().Text("OddHeader");
                column.Item().ShowOnEvenPages().Height(40).Text("EvenHeader");
            }));

            pdf.PageCount.Should().Be(3);
            pdf.Pages.Select(p => p.Find("OddHeader").Count()).Should().Equal(1, 0, 1);
            pdf.Pages.Select(p => p.Find("EvenHeader").Count()).Should().Equal(0, 1, 0);

            // the even header is taller: the content starts lower on page 2
            var top1 = pdf.Pages[0].Find("Body1").Single().Baseline;
            var top2 = pdf.Pages[1].Find("Body2").Single().Baseline;
            top2.Should().BeLessThan(top1 - 20);
        }

        [Test]
        public void ShowIf_WithThePageInfo_ShowsContentOnTheLastPageOnly()
        {
            var pdf = ThreePages(page => page.Footer().ShowIf(info => info.IsLast).Text("TheEnd"));

            pdf.Pages.Select(p => p.Find("TheEnd").Count()).Should().Equal(0, 0, 1);
        }

        [Test]
        public void ShowIf_WithThePageInfo_SeesThePageNumberAndTheTotal()
        {
            var pdf = ThreePages(page => page.Header().Column(column =>
            {
                column.Item().ShowIf(info => info.Number > 1).Text("Continued");
                column.Item().ShowIf(info => info.TotalPages == 3 && info.IsFirst).Text("FirstOfThree");
            }));

            pdf.Pages.Select(p => p.Find("Continued").Count()).Should().Equal(0, 1, 1);
            pdf.Pages.Select(p => p.Find("FirstOfThree").Count()).Should().Equal(1, 0, 0);
        }

        [Test]
        public void PageConditions_EvenOdd_NeedNoCountingPass_ShowIfWithTheTotalDoes()
        {
            DocumentGenerator.DependsOnLaterPages(new Column { Items = { new ColumnItem { Child = new ShowIfPage { Condition = x => x.IsEven } } } })
                .Should().BeFalse();

            DocumentGenerator.DependsOnLaterPages(new Column { Items = { new ColumnItem { Child = new ShowIfPage { Condition = x => x.IsLast, UsesTotalPages = true } } } })
                .Should().BeTrue();
        }

        [Test]
        public void ShowIfPage_Hidden_TakesNoSpaceAndDrawsNothing()
        {
            TestPlan
                .For(x => new ShowIfPage { Child = x.CreateChild(), Condition = _ => false })
                .MeasureElement(new Size(400, 300))
                .CheckMeasureResult(SpacePlan.FullRender(0, 0));

            TestPlan
                .For(x => new ShowIfPage { Child = x.CreateChild(), Condition = _ => false })
                .DrawElement(new Size(400, 300))
                .CheckDrawResult();
        }

        [Test]
        public void ShowIfPage_Visible_IsTransparent()
        {
            TestPlan
                .For(x => new ShowIfPage { Child = x.CreateChild(), Condition = _ => true })
                .MeasureElement(new Size(400, 300))
                .ExpectChildMeasure(new Size(400, 300), SpacePlan.PartialRender(100, 50))
                .CheckMeasureResult(SpacePlan.PartialRender(100, 50));

            TestPlan
                .For(x => new ShowIfPage { Child = x.CreateChild(), Condition = _ => true })
                .DrawElement(new Size(400, 300))
                .ExpectChildDraw(new Size(400, 300))
                .CheckDrawResult();
        }

        [Test]
        public void PageInfo_Properties()
        {
            var first = new PageInfo(1, 4);
            var last = new PageInfo(4, 4);

            first.IsFirst.Should().BeTrue();
            first.IsLast.Should().BeFalse();
            first.IsOdd.Should().BeTrue();
            first.IsEven.Should().BeFalse();
            last.IsLast.Should().BeTrue();
            last.IsEven.Should().BeTrue();
            last.ToString().Should().Be("page 4 of 4");
        }

        [Test]
        public void ShowIf_NullCondition_Throws()
        {
            var act = () => Render(container => container.ShowIf((Func<PageInfo, bool>)null!).Text("x"));

            act.Should().Throw<ArgumentNullException>();
        }

        #endregion

        #region Tables

        /// <summary>Two groups of four rows; the cell in column 1 spans the four rows of its group and holds 8 lines.</summary>
        private static RenderedPdf SpanningTable(int fillerHeight)
        {
            return Render(container => container.Column(column =>
            {
                if (fillerHeight > 0)
                    column.Item().Height(fillerHeight).Text("Filler");

                column.Item().Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        columns.RelativeColumn();
                        columns.RelativeColumn();
                    });

                    table.Header(header =>
                    {
                        header.Cell().Text("HeadA");
                        header.Cell().Text("HeadB");
                    });

                    foreach (var group in new[] { 1, 2 })
                    {
                        table.Cell().RowSpan(4).Column(cell => Lines(cell, $"S{group}L", 8));
                        for (var row = 1; row <= 4; row++)
                            table.Cell().Height(20).Text($"G{group}R{row}");
                    }
                });
            }));
        }

        [Test]
        public void RowSpan_CellThatContinuesOnTheNextPage_IsNotCutOff()
        {
            // the rows of group 1 fit on page 1, its spanning cell does not (8 lines × 14.4 pt): the rest of the cell
            // continues at the top of page 2, under the repeated header, beside nothing (its rows are done)
            var pdf = SpanningTable(60);

            AllLinesOnce(pdf, "S1L", 8);
            AllLinesOnce(pdf, "S2L", 8);

            PageOf(pdf, "G1R4").Should().Be(1);
            PageOf(pdf, "S1L01").Should().Be(1);
            PageOf(pdf, "S1L08").Should().Be(2);

            var page2 = pdf.Pages[1];
            page2.Find("HeadA").Should().ContainSingle("the header repeats");
            page2.Find("S1L08").Single().Baseline.Should().BeGreaterThan(page2.Find("S2L01").Single().Baseline,
                "the rest of the spanning cell comes before the next group");
            page2.Find("S2L01").Single().Baseline.Should().BeApproximately(page2.Find("G2R1").Single().Baseline, 1,
                "the next group starts on one line");
        }

        [Test]
        public void RowSpan_CellWhoseRowsBreakAcrossPages_ContinuesBesideItsRemainingRows()
        {
            // three rows of group 1 fit on page 1: row 4 continues on page 2 beside the rest of the spanning cell
            var pdf = SpanningTable(100);

            AllLinesOnce(pdf, "S1L", 8);
            AllLinesOnce(pdf, "S2L", 8);

            PageOf(pdf, "G1R1").Should().Be(1);
            var page2 = pdf.Pages[1];
            PageOf(pdf, "G1R4").Should().Be(2);
            page2.Find("HeadA").Should().ContainSingle();

            var continued = page2.Words.Where(w => w.Text.StartsWith("S1L")).ToList();
            continued.Should().NotBeEmpty("the spanning cell continues on page 2");
            continued.Max(w => w.Baseline).Should().BeApproximately(page2.Find("G1R4").Single().Baseline, 1,
                "it continues at the top of the table, beside its remaining rows");
        }

        [Test]
        public void RowSpan_WithoutPageBreaks_IsUnchanged()
        {
            var pdf = SpanningTable(0);

            pdf.PageCount.Should().Be(2);
            AllLinesOnce(pdf, "S1L", 8);
            AllLinesOnce(pdf, "S2L", 8);
            PageOf(pdf, "S2L01").Should().Be(1);
        }

        private static void ShortAndTallColumns(TableDescriptor table)
        {
            table.ColumnsDefinition(columns =>
            {
                columns.ConstantColumn(40);
                columns.ConstantColumn(40);
            });

            // column 1: one short cell in row 1, spanning rows 1–2; column 2: three cells of 20 pt
            table.Cell().Row(1).Column(1).RowSpan(2).Background("#FF0000").Height(10);
            table.Cell().Row(1).Column(2).Height(20);
            table.Cell().Row(2).Column(2).Height(20);
            table.Cell().Row(3).Column(2).Height(20);
        }

        [Test]
        public void ExtendLastCellsToTableBottom_ExtendsTheShortColumnToTheTableBottom()
        {
            using var extended = RenderImage(container => container.Table(table =>
            {
                ShortAndTallColumns(table);
                table.ExtendLastCellsToTableBottom();
            }));

            using var plain = RenderImage(container => container.Table(ShortAndTallColumns));

            IsRed(extended.GetPixel(20, 55)).Should().BeTrue("the last cell of column 1 reaches the bottom of the table (60 pt)");
            IsRed(extended.GetPixel(20, 75)).Should().BeFalse("but not further");
            IsRed(plain.GetPixel(20, 55)).Should().BeFalse("without the option it ends with its rows (40 pt)");
        }

        [Test]
        public void ExtendLastCellsToPageBottom_ExtendsTheLastCellsToTheEndOfTheSpace_AndMovesTheNextContent()
        {
            using var bitmap = RenderImage(container => container.Column(column =>
            {
                column.Item().Table(table =>
                {
                    ShortAndTallColumns(table);
                    table.ExtendLastCellsToPageBottom();
                });
            }));

            IsRed(bitmap.GetPixel(20, 97)).Should().BeTrue("the last cell of column 1 reaches the bottom of the page");

            var pdf = Render(container => container.Column(column =>
            {
                column.Item().Table(table =>
                {
                    table.ColumnsDefinition(columns => columns.RelativeColumn());
                    table.Cell().Text("Cell");
                    table.ExtendLastCellsToPageBottom();
                });
                column.Item().Text("After");
            }));

            PageOf(pdf, "Cell").Should().Be(1);
            PageOf(pdf, "After").Should().Be(2, "the table takes the rest of the page");
        }

        [Test]
        public void ExtendLastCellsToPageBottom_WithAFooter_KeepsTheFooterAtTheBottom()
        {
            var pdf = Render(container => container.Table(table =>
            {
                table.ColumnsDefinition(columns => columns.RelativeColumn());
                table.Cell().Text("Cell");
                table.Footer(footer => footer.Cell().Text("Foot"));
                table.ExtendLastCellsToPageBottom();
            }));

            pdf.PageCount.Should().Be(1);
            pdf.Pages[0].Find("Foot").Single().Baseline.Should().BeLessThan(25, "the footer sits at the bottom of the content area");
        }

        #endregion

        #region Layout exception

        [Test]
        public void ContentLargerThanAPage_FailsAtOnce_NamingTheElementAndTheSpace()
        {
            var act = () => Document.Create(document => document.Page(page =>
            {
                page.Size(300, 200);
                page.Margin(10);
                page.Content().Column(column =>
                {
                    column.Item().Text("Before");
                    column.Item().Width(10).Height(400).Background("#0000FF");
                });
            })).GeneratePdf(new DocumentSettings { MaxPages = 100_000, EnableDebugging = false });

            var exception = act.Should().Throw<DocumentLayoutException>().Which;

            exception.Message.Should().Contain("does not fit on page 2");
            exception.Message.Should().Contain("\"Page content\" > Column > Constrained");
            exception.Message.Should().Contain("needs 10 x 400 pt");
            exception.Message.Should().Contain("available to it is 280 x 180 pt");
            exception.Message.Should().Contain("Min Height: 400");
            exception.ElementTrace.Should().Contain("Page content", "the trace is built even without debugging");
        }

        [Test]
        public void EnsureSpaceLargerThanAPage_FailsWithItsMinimalHeight()
        {
            var act = () => Render(container => container.EnsureSpace(1000).Column(column => Lines(column, "L", 30)));

            act.Should().Throw<DocumentLayoutException>()
                .WithMessage("*does not fit on page 1*\"Page content\" > EnsureSpace*Min Height: 1000*");
        }

        [Test]
        public void ElementTooTallInATableHeader_NamesTheTable()
        {
            var act = () => Render(container => container.Table(table =>
            {
                table.ColumnsDefinition(columns => columns.RelativeColumn());
                table.Header(header => header.Cell().Height(400));
                table.Cell().Text("a");
            }));

            act.Should().Throw<DocumentLayoutException>()
                .WithMessage("*\"Page content\" > StructureElement > Decoration > Table > Constrained*needs 0 x 400 pt*");
        }

        [Test]
        public void PageLimit_KeepsItsOwnMessage()
        {
            var act = () => Document.Create(document => document.Page(page =>
            {
                page.Size(300, 200);
                page.Content().Column(column => Lines(column, "L", 99));
            })).GeneratePdf(new DocumentSettings { MaxPages = 2 });

            act.Should().Throw<DocumentLayoutException>().WithMessage("*more than 2 pages*");
        }

        [Test]
        public void ShowEntireTallerThanAPage_IsStillSplitAfterOneMove()
        {
            var pdf = Render(container => container.Column(column =>
            {
                column.Item().Text("Before");
                column.Item().ShowEntire().Column(inner => Lines(inner, "L", 30));
            }));

            AllLinesOnce(pdf, "L", 30);
            PageOf(pdf, "L01").Should().Be(2);
        }

        #endregion
    }
}
