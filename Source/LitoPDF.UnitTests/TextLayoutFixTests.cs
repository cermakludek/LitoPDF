using System.Linq;
using AwesomeAssertions;
using LitoPDF.Fluent;
using System.Collections.Generic;
using LitoPDF.Elements.Text.Calculation;
using LitoPDF.Elements.Text.Items;
using LitoPDF.Infrastructure;
using LitoPDF.UnitTests.TestEngine;
using NUnit.Framework;

namespace LitoPDF.UnitTests
{
    /// <summary>WI-07353: text layout bugs found while building the golden documents.</summary>
    public class TextLayoutFixTests
    {
        [Test]
        public void RowTextAlreadyDrawnIsNotDrawnAgainAfterPageBreak()
        {
            var longText = string.Join(" ", Enumerable.Range(1, 400).Select(i => "word" + i));

            var pdf = RenderedPdf.Render(document => document.Page(page =>
            {
                page.Size(200, 200);
                page.Margin(10);
                page.Content().Row(row =>
                {
                    row.RelativeItem().Text("ShortLeft");
                    row.RelativeItem().Text(longText);
                });
            }));

            pdf.PageCount.Should().BeGreaterThan(1);
            pdf.Pages.SelectMany(x => x.Find("ShortLeft")).Should().HaveCount(1);
            pdf.Pages.SelectMany(x => x.Find("word1")).Should().HaveCount(1);
            pdf.Pages.SelectMany(x => x.Find("word400")).Should().HaveCount(1);
        }

        [Test]
        public void RowTextOfTwoSplittingItemsIsDrawnOnce()
        {
            var longText = string.Join(" ", Enumerable.Range(1, 300).Select(i => "a" + i));
            var longer = string.Join(" ", Enumerable.Range(1, 600).Select(i => "b" + i));

            var pdf = RenderedPdf.Render(document => document.Page(page =>
            {
                page.Size(200, 200);
                page.Margin(10);
                page.Content().Row(row =>
                {
                    row.Spacing(20);
                    row.RelativeItem().Text(longText);
                    row.RelativeItem().Text(longer);
                });
            }));

            var words = pdf.Pages.SelectMany(x => x.Words).Select(x => x.Text).ToList();
            words.Count(x => x.StartsWith('a')).Should().Be(300);
            words.Count(x => x.StartsWith('b')).Should().Be(600);
        }

        private static string[] LeftToRightWords(bool rightToLeftPage)
        {
            var pdf = RenderedPdf.Render(document => document.Page(page =>
            {
                page.Size(400, 200);
                page.Margin(10);

                if (rightToLeftPage)
                    page.ContentFromRightToLeft();

                page.Content().Text(text =>
                {
                    text.Span("Alpha ");
                    text.Span("Beta").Bold();
                    text.Span(" Gamma ");
                    text.Span("Delta").Italic();
                });
            }));

            return pdf.Pages.Single().Words.OrderBy(x => x.Left).Select(x => x.Text).ToArray();
        }

        [Test]
        public void RightToLeftPageKeepsTheOrderOfLatinSpans()
        {
            LeftToRightWords(rightToLeftPage: true).Should().Equal("Alpha", "Beta", "Gamma", "Delta");
            LeftToRightWords(rightToLeftPage: false).Should().Equal("Alpha", "Beta", "Gamma", "Delta");
        }

        [Test]
        public void RightToLeftPageStillStartsTheLineAtTheRightEdge()
        {
            var pdf = RenderedPdf.Render(document => document.Page(page =>
            {
                page.Size(400, 200);
                page.Margin(10);
                page.ContentFromRightToLeft();
                page.Content().Text(text =>
                {
                    text.Span("Alpha ");
                    text.Span("Beta").Bold();
                });
            }));

            pdf.Pages.Single().Words.Max(x => x.Right).Should().BeInRange(385, 391);
        }

        private static TextLineElement Element(string text, float width, TextDirection direction = TextDirection.Auto) => new()
        {
            Item = new TextBlockSpan { Text = text, Style = TextStyle.Default with { Direction = direction } },
            Measurement = new TextMeasurementResult { Width = width }
        };

        [Test]
        public void RightToLeftLineLayoutOrdersRunsRightToLeftAndKeepsLeftToRightRunsInReadingOrder()
        {
            // logical: English "one" "two", Hebrew "shalom", English "three" (spaces are neutral)
            var line = new List<TextLineElement>
            {
                Element("one ", 10),
                Element("two ", 20),
                Element("שלום ", 30),
                Element("three", 40)
            };

            var distances = RightToLeftLineLayout.GetDistancesFromRightEdge(line);

            // run 1 (one, two) takes the rightmost 30: "one" then "two" left to right, so "two" is the rightmost item
            distances[1].Should().Be(0);
            distances[0].Should().Be(20);
            // the Hebrew run follows to the left of it, "three" further left
            distances[2].Should().Be(30);
            distances[3].Should().Be(60);
        }

        [Test]
        public void RightToLeftLineLayoutOfPureRightToLeftTextIsUnchanged()
        {
            var line = new List<TextLineElement>
            {
                Element("שלום ", 30),
                Element("עולם", 20)
            };

            RightToLeftLineLayout.GetDistancesFromRightEdge(line).Should().Equal(0f, 30f);
        }

        [Test]
        public void RightToLeftPageKeepsPageNumbersInReadingOrder()
        {
            var pdf = RenderedPdf.Render(document => document.Page(page =>
            {
                page.Size(300, 200);
                page.Margin(10);
                page.ContentFromRightToLeft();
                page.Content().Text("body");
                page.Footer().AlignCenter().Text(text =>
                {
                    text.Span("Page ");
                    text.CurrentPageNumber();
                    text.Span(" of ");
                    text.TotalPages();
                });
            }));

            pdf.Pages.Single().Lines.Last().Should().Be("Page 1 of 1");
        }
    }
}


