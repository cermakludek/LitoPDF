using System.Linq;
using AwesomeAssertions;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;
using LitoPDF.UnitTests.TestEngine;
using NUnit.Framework;

namespace LitoPDF.UnitTests
{
    [TestFixture]
    public class PageFlowRenderingTests
    {
        // Page 200 high, margin 10: 180pt of content. Fonts are 10pt.
        private static RenderedPdf Render(System.Action<ColumnDescriptor> column)
        {
            return RenderedPdf.Render(document => document.Page(page =>
            {
                page.Size(300, 200);
                page.Margin(10);
                page.DefaultTextStyle(x => x.FontSize(10));
                page.Content().Column(column);
            }));
        }

        private static int PageOf(RenderedPdf pdf, string word) =>
            pdf.Pages.Single(p => p.Find(word).Any()).Number;

        private static void Lines(ColumnDescriptor column, string prefix, int count)
        {
            for (var i = 1; i <= count; i++)
                column.Item().Text($"{prefix}{i:00}");
        }

        // EnsureSpace only matters for content that has to be split: it starts on the next page
        // when less than minHeight is left, instead of leaving a few lines at the bottom.
        [Test]
        public void EnsureSpace_WithEnoughSpace_StartsOnTheCurrentPage()
        {
            var pdf = Render(column =>
            {
                column.Item().Height(50).Text("Filler");
                column.Item().EnsureSpace(100).Column(inner => Lines(inner, "E", 20));
            });

            PageOf(pdf, "E01").Should().Be(1);
            PageOf(pdf, "E20").Should().Be(2);
        }

        [Test]
        public void EnsureSpace_WithoutEnoughSpace_MovesSplitContentToTheNextPage()
        {
            var pdf = Render(column =>
            {
                column.Item().Height(150).Text("Filler");
                column.Item().EnsureSpace(100).Column(inner => Lines(inner, "E", 30));
            });

            PageOf(pdf, "Filler").Should().Be(1);
            PageOf(pdf, "E01").Should().Be(2);
        }

        [Test]
        public void WithoutEnsureSpace_TheSameSplitContentStartsOnTheFirstPage()
        {
            var pdf = Render(column =>
            {
                column.Item().Height(150).Text("Filler");
                column.Item().Column(inner => Lines(inner, "E", 30));
            });

            PageOf(pdf, "E01").Should().Be(1);
        }
        [Test]
        public void ShowEntire_BlockThatDoesNotFit_MovesWholeToTheNextPage()
        {
            var pdf = Render(column =>
            {
                column.Item().Height(150).Text("Filler");
                column.Item().ShowEntire().Column(inner =>
                {
                    foreach (var line in new[] { "L1", "L2", "L3", "L4", "L5" })
                        inner.Item().Text(line);
                });
            });

            foreach (var line in new[] { "L1", "L2", "L3", "L4", "L5" })
                PageOf(pdf, line).Should().Be(2, line);
        }

        [Test]
        public void WithoutShowEntire_TheSameBlockIsSplit()
        {
            var pdf = Render(column =>
            {
                column.Item().Height(150).Text("Filler");
                column.Item().Column(inner =>
                {
                    foreach (var line in new[] { "L1", "L2", "L3", "L4", "L5" })
                        inner.Item().Text(line);
                });
            });

            PageOf(pdf, "L1").Should().Be(1);
            PageOf(pdf, "L5").Should().Be(2);
        }

        [Test]
        public void ShowEntire_BlockThatFits_StaysOnTheCurrentPage()
        {
            var pdf = Render(column =>
            {
                column.Item().Height(50).Text("Filler");
                column.Item().ShowEntire().Column(inner =>
                {
                    foreach (var line in new[] { "L1", "L2", "L3" })
                        inner.Item().Text(line);
                });
            });

            pdf.PageCount.Should().Be(1);
        }

        [Test]
        public void PageBreak_StartsANewPage_Everywhere()
        {
            var pdf = Render(column =>
            {
                column.Item().Text("First");
                column.Item().PageBreak();
                column.Item().Text("Second");
                column.Item().PageBreak();
                column.Item().Text("Third");
            });

            pdf.PageCount.Should().Be(3);
            PageOf(pdf, "First").Should().Be(1);
            PageOf(pdf, "Second").Should().Be(2);
            PageOf(pdf, "Third").Should().Be(3);
        }

        [Test]
        public void PageBreak_AtTheEndOfTheContent_DoesNotAddAnEmptyPageBeyondTheBreak()
        {
            var pdf = Render(column =>
            {
                column.Item().Text("Only");
                column.Item().PageBreak();
            });

            pdf.PageCount.Should().BeInRange(1, 2);
            PageOf(pdf, "Only").Should().Be(1);
        }

        [Test]
        public void TextLongerThanThePage_FlowsToNextPagesWithoutLosingLines()
        {
            var pdf = Render(column =>
            {
                for (var i = 1; i <= 60; i++)
                    column.Item().Text($"Line{i:00}");
            });

            pdf.PageCount.Should().BeGreaterThan(1);
            pdf.Pages.SelectMany(x => x.Words).Select(x => x.Text)
                .Should().Equal(Enumerable.Range(1, 60).Select(i => $"Line{i:00}"));
        }
    }
}
