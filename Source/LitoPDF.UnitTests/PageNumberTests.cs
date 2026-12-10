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
    public class PageNumberTests
    {
        private const float PageWidth = 400;
        private const float Margin = 30;

        private static RenderedPdf RenderPages(int pages, System.Action<TextDescriptor> footer)
        {
            return RenderedPdf.Render(document => document.Page(page =>
            {
                page.Size(PageWidth, 200);
                page.Margin(Margin);
                page.DefaultTextStyle(x => x.FontSize(12));
                page.Content().Column(column =>
                {
                    for (var i = 0; i < pages; i++)
                    {
                        if (i > 0)
                            column.Item().PageBreak();

                        column.Item().Text($"Content {i + 1}");
                    }
                });
                page.Footer().Text(footer);
            }));
        }

        private static void PageXOfY(TextDescriptor text)
        {
            text.Span("Page ");
            text.CurrentPageNumber();
            text.Span(" of ");
            text.TotalPages();
        }

        [Test]
        public void PageXOfY_IsCorrectOnEveryPage()
        {
            var pdf = RenderPages(7, PageXOfY);

            pdf.PageCount.Should().Be(7);

            for (var i = 0; i < 7; i++)
            {
                pdf.Pages[i].Lines.Should().Contain($"Page {i + 1} of 7", $"page {i + 1}");
                pdf.Pages[i].Lines.Should().Contain($"Content {i + 1}");
            }
        }

        [Test]
        public void CurrentPageNumberAlone_IsCorrectOnEveryPage()
        {
            var pdf = RenderPages(12, text => text.CurrentPageNumber());

            for (var i = 0; i < 12; i++)
                pdf.Pages[i].Lines.Should().Contain((i + 1).ToString(), $"page {i + 1}");
        }

        [Test]
        public void TotalPages_ShowsAllDigitsOfAMultiDigitCount()
        {
            var pdf = RenderPages(12, text => text.TotalPages());

            pdf.Pages.Select(x => x.Lines.Last()).Should().OnlyContain(x => x == "12");
        }

        [Test]
        public void SinglePageDocument_ShowsOneOfOne()
        {
            var pdf = RenderPages(1, PageXOfY);

            pdf.Pages.Single().Lines.Should().Contain("Page 1 of 1");
        }

        [Test]
        public void PageNumberFormat_IsApplied()
        {
            var pdf = RenderPages(3, text =>
            {
                text.Span("No. ");
                text.CurrentPageNumber().Format(x => $"<{x}>");
            });

            pdf.Pages.Select(x => x.Lines.Last()).Should().Equal("No. <1>", "No. <2>", "No. <3>");
        }

        [Test]
        [Category("FixedByMerge")]
        public void RightAlignedMultiSpanFooter_EndsAtTheRightMargin_OnEveryPage()
        {
            var pdf = RenderPages(5, text =>
            {
                text.AlignRight();
                PageXOfY(text);
            });

            for (var i = 0; i < 5; i++)
            {
                var words = pdf.Pages[i].Words.Where(x => x.Baseline < 60).ToList();
                string.Join(" ", words.OrderBy(x => x.Left).Select(x => x.Text)).Should().Be($"Page {i + 1} of 5");
                words.Max(x => x.Right).Should().BeApproximately(PageWidth - Margin, 2, $"page {i + 1}");
            }
        }

        [Test]
        [Category("FixedByMerge")]
        public void CenterAlignedMultiSpanFooter_IsCentered_OnEveryPage()
        {
            var pdf = RenderPages(5, text =>
            {
                text.AlignCenter();
                PageXOfY(text);
            });

            for (var i = 0; i < 5; i++)
            {
                var words = pdf.Pages[i].Words.Where(x => x.Baseline < 60).ToList();
                string.Join(" ", words.OrderBy(x => x.Left).Select(x => x.Text)).Should().Be($"Page {i + 1} of 5");
                var middle = (words.Min(x => x.Left) + words.Max(x => x.Right)) / 2;
                middle.Should().BeApproximately(PageWidth / 2, 2, $"page {i + 1}");
            }
        }

        [Test]
        public void PageNumberWithinSection_And_SectionBounds_AreCorrect()
        {
            var pdf = RenderedPdf.Render(document =>
            {
                document.Page(page =>
                {
                    page.Size(400, 200);
                    page.Margin(30);
                    page.Content().Section("S").Column(column =>
                    {
                        column.Item().Text("A");
                        column.Item().PageBreak();
                        column.Item().Text("B");
                    });
                    page.Footer().Text(text =>
                    {
                        text.PageNumberWithinSection("S");
                        text.Span("/");
                        text.TotalPagesWithinSection("S");
                    });
                });
            });

            pdf.Pages.Select(x => x.Lines.Last()).Should().Equal("1/2", "2/2");
        }
    }
}
