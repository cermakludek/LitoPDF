#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using LitoPDF.Drawing;
using LitoPDF.Drawing.Exceptions;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;
using NUnit.Framework;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Outline;
using UglyToad.PdfPig.Outline.Destinations;

namespace LitoPDF.UnitTests.Pdf
{
    /// <summary>
    /// Document outline (bookmarks) of LitoPDF's own writer (WI-07355): explicit bookmarks and headings, read back with
    /// PdfPig and from the raw objects.
    /// </summary>
    [TestFixture]
    public class OutlineTests
    {
        private const float Margin = 40;
        private static readonly DateTime Date = new(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);

        private static DocumentMetadata Metadata(bool bookmarksFromHeadings = true) => new()
        {
            Title = "Outline",
            CreationDate = Date,
            ModifiedDate = Date,
            BookmarksFromHeadings = bookmarksFromHeadings
        };

        private static IDocument Create(Action<ColumnDescriptor> content, Action<PageDescriptor>? page = null, bool bookmarksFromHeadings = true) =>
            Document.Create(document => document.Page(p =>
            {
                p.Size(PageSizes.A4);
                p.Margin(Margin);
                page?.Invoke(p);
                p.Content().Column(content);
            })).WithMetadata(Metadata(bookmarksFromHeadings));

        /// <summary>Chapters on three pages: H1, H2, H3 directly under H1, an explicit bookmark, a Czech title.</summary>
        private static IDocument Chapters() => Create(column =>
        {
            column.Item().Heading(1).Text("Chapter 1").FontSize(20);
            column.Item().Heading(2).Text("Section 1.1");
            column.Item().Height(100);
            column.Item().Heading(2).Text(text =>
            {
                text.Span("Section ");
                text.Span("1.2").Bold();
            });
            column.Item().PageBreak();
            column.Item().Heading(1).Text("Chapter 2");
            column.Item().Heading(3).Text("Deep 2.0.1");
            column.Item().Bookmark("Table 2", level: 2).Height(50).Background(Colors.Grey.Lighten2);
            column.Item().PageBreak();
            column.Item().Heading(1, "Kapitola 3 – Příliš žluťoučký kůň").Height(40).Background(Colors.Blue.Lighten3);
        });

        private static IReadOnlyList<BookmarkNode> Roots(byte[] pdf)
        {
            using var document = PdfDocument.Open(pdf);
            return document.TryGetBookmarks(out var bookmarks) ? bookmarks.Roots : [];
        }

        private static string Describe(IEnumerable<BookmarkNode> nodes, int depth = 0) => string.Concat(nodes.Select(x =>
            $"{new string(' ', depth * 2)}{x.Title} [{(x as DocumentBookmarkNode)?.PageNumber}]\n" + Describe(x.Children, depth + 1)));

        [Test]
        public void Outline_FollowsHeadingLevelsAndBookmarksInDrawingOrder()
        {
            var bytes = PdfWriterScope.GenerateWithLitoPdf(Chapters());
            PdfWriterScope.Keep("outline-chapters", bytes);
            PdfFileChecks.CheckCrossReferenceTable(bytes);

            Describe(Roots(bytes)).Should().Be(
                "Chapter 1 [1]\n" +
                "  Section 1.1 [1]\n" +
                "  Section 1.2 [1]\n" +
                "Chapter 2 [2]\n" +
                "  Deep 2.0.1 [2]\n" +
                "  Table 2 [2]\n" +
                "Kapitola 3 – Příliš žluťoučký kůň [3]\n");
        }

        [Test]
        public void Destinations_PointToTheTopLeftCornerOfTheElement()
        {
            var nodes = Flatten(Roots(PdfWriterScope.GenerateWithLitoPdf(Chapters()))).Cast<DocumentBookmarkNode>().ToList();

            foreach (var node in nodes)
            {
                node.Destination.Type.Should().Be(ExplicitDestinationType.XyzCoordinates, node.Title);
                node.Destination.Coordinates.Left.Should().BeApproximately(Margin, 0.01, node.Title);
            }

            nodes.Single(x => x.Title == "Chapter 1").Destination.Coordinates.Top.Should().BeApproximately(PageSizes.A4.Height - Margin, 0.01);
            nodes.Single(x => x.Title == "Chapter 2").Destination.Coordinates.Top.Should().BeApproximately(PageSizes.A4.Height - Margin, 0.01);

            // Section 1.1 follows the 20 pt heading; Section 1.2 follows a 100 pt box
            var section11 = nodes.Single(x => x.Title == "Section 1.1").Destination.Coordinates.Top!.Value;
            var section12 = nodes.Single(x => x.Title == "Section 1.2").Destination.Coordinates.Top!.Value;
            section11.Should().BeLessThan(PageSizes.A4.Height - Margin - 20);
            (section11 - section12).Should().BeGreaterThan(100);
        }

        [Test]
        public void Destinations_MatchTheTextOfTheHeading()
        {
            var bytes = PdfWriterScope.GenerateWithLitoPdf(Chapters());
            using var pdf = PdfDocument.Open(bytes);
            pdf.TryGetBookmarks(out var bookmarks).Should().BeTrue();

            var chapter2 = (DocumentBookmarkNode)bookmarks!.Roots[1];
            var word = pdf.GetPage(chapter2.PageNumber).GetWords().First(x => x.Text == "Chapter");

            // the destination is the top of the line box, the glyphs start just below it
            word.BoundingBox.Top.Should().BeLessThanOrEqualTo(chapter2.Destination.Coordinates.Top!.Value + 0.01);
            word.BoundingBox.Top.Should().BeGreaterThan(chapter2.Destination.Coordinates.Top!.Value - 6);
        }

        [Test]
        public void Raw_OutlineObjectsHaveCorrectCountsLinksAndCatalogEntries()
        {
            var raw = Encoding.Latin1.GetString(PdfWriterScope.GenerateWithLitoPdf(Create(column =>
            {
                column.Item().Bookmark("A");
                column.Item().Bookmark("A1", 2);
                column.Item().Bookmark("A1a", 3);
                column.Item().Bookmark("A1b", 3);
                column.Item().Bookmark("A2", 2);
                column.Item().Bookmark("B");
                column.Item().Bookmark("B1", 2);
                column.Item().Bookmark("B1a", 3);
                column.Item().Bookmark("C");
                column.Item().Text("Body");
            })));

            // a dictionary object never crosses an "endobj" (stream objects such as the XMP packet are not matched)
            var objects = Regex.Matches(raw, @"(\d+) 0 obj\n(<<(?:(?!endobj).)*?>>)\nendobj", RegexOptions.Singleline)
                .ToDictionary(x => int.Parse(x.Groups[1].Value), x => x.Groups[2].Value);

            var catalog = objects.Values.Single(x => x.Contains("/Type /Catalog"));
            var outlinesNumber = int.Parse(Regex.Match(catalog, @"/Outlines (\d+) 0 R").Groups[1].Value);
            catalog.Should().Contain("/PageMode /UseOutlines");

            // top level open (A, B, C and their children visible), deeper levels closed
            var outlines = objects[outlinesNumber];
            outlines.Should().Contain("/Type /Outlines");
            Count(outlines).Should().Be(3 + 2 + 1, "A, B, C, A1, A2, B1");

            var items = objects.Where(x => x.Value.Contains("/Title (")).ToDictionary(x => Regex.Match(x.Value, @"/Title \((.*?)\)").Groups[1].Value, x => x);
            Count(items["A"].Value).Should().Be(2);
            Count(items["A1"].Value).Should().Be(-2, "closed, two children");
            Count(items["B"].Value).Should().Be(1);
            Count(items["B1"].Value).Should().Be(-1);
            Count(items["C"].Value).Should().BeNull("no children");
            Count(items["A1a"].Value).Should().BeNull();

            Ref(items["A"].Value, "Parent").Should().Be(outlinesNumber);
            Ref(items["A1a"].Value, "Parent").Should().Be(items["A1"].Key);
            Ref(items["A"].Value, "Next").Should().Be(items["B"].Key);
            Ref(items["B"].Value, "Prev").Should().Be(items["A"].Key);
            Ref(items["A"].Value, "Prev").Should().BeNull();
            Ref(items["C"].Value, "Next").Should().BeNull();
            Ref(items["A1"].Value, "First").Should().Be(items["A1a"].Key);
            Ref(items["A1"].Value, "Last").Should().Be(items["A1b"].Key);
            Ref(outlines, "First").Should().Be(items["A"].Key);
            Ref(outlines, "Last").Should().Be(items["C"].Key);

            // pre-order numbering: the outline dictionary, then A, A1, A1a, A1b, A2, B …
            new[] { "A", "A1", "A1a", "A1b", "A2", "B", "B1", "B1a", "C" }.Select(x => items[x].Key)
                .Should().BeInAscendingOrder().And.OnlyHaveUniqueItems();
            items["A"].Key.Should().Be(outlinesNumber + 1);

            static int? Count(string dictionary) => Regex.Match(dictionary, @"/Count (-?\d+)") is { Success: true } m ? int.Parse(m.Groups[1].Value) : null;
            static int? Ref(string dictionary, string key) => Regex.Match(dictionary, $@"/{key} (\d+) 0 R") is { Success: true } m ? int.Parse(m.Groups[1].Value) : null;
        }

        [Test]
        public void Titles_AreTextStrings_Utf16WithBomWhenNotAscii()
        {
            var bytes = PdfWriterScope.GenerateWithLitoPdf(Create(column =>
            {
                column.Item().Bookmark("Plain (ASCII) \\ title");
                column.Item().Heading(1).Text("Řízení  změn\tv projektu");
                column.Item().Bookmark("Zelený čaj – ελληνικά", 2);
            }));

            var raw = Encoding.Latin1.GetString(bytes);
            raw.Should().Contain(@"/Title (Plain \(ASCII\) \\ title)");
            raw.Should().Contain("/Title <FEFF");

            Describe(Roots(bytes)).Should().Be(
                "Plain (ASCII) \\ title [1]\n" +
                "Řízení změn v projektu [1]\n" +
                "  Zelený čaj – ελληνικά [1]\n");
        }

        [Test]
        public void HeadingTitle_JoinsSpansAndTextBlocks_WithoutPageNumbers()
        {
            var bytes = PdfWriterScope.GenerateWithLitoPdf(Create(column =>
            {
                column.Item().Heading(1).Column(inner =>
                {
                    inner.Item().Text(text =>
                    {
                        text.Span("Part ");
                        text.Span("One");
                        text.Span(" (page ");
                        text.CurrentPageNumber();
                        text.Span(")");
                    });
                    inner.Item().Text("Subtitle\nsecond line");
                });
            }));

            Roots(bytes).Single().Title.Should().Be("Part One (page ) Subtitle second line");
        }

        [Test]
        public void RepeatedHeader_AddsOneItemOnly()
        {
            var bytes = PdfWriterScope.GenerateWithLitoPdf(Create(
                column =>
                {
                    foreach (var i in Enumerable.Range(1, 3))
                    {
                        column.Item().Heading(2).Text($"Part {i}");
                        column.Item().Height(300).Background(Colors.Grey.Lighten3);
                        if (i < 3)
                            column.Item().PageBreak();
                    }
                },
                page => page.Header().Column(header =>
                {
                    header.Item().Bookmark("Header bookmark").Text("Report");
                    header.Item().Heading(1).Text("Report title");
                })));

            using var pdf = PdfDocument.Open(bytes);
            pdf.NumberOfPages.Should().Be(3);
            pdf.GetPages().Select(x => x.GetWords().Count(w => w.Text == "Report")).Should().Equal([2, 2, 2], "the header with both items is drawn on every page");

            Describe(Roots(bytes)).Should().Be(
                "Header bookmark [1]\n" +
                "Report title [1]\n" +
                "  Part 1 [1]\n" +
                "  Part 2 [2]\n" +
                "  Part 3 [3]\n");
        }

        [Test]
        public void ElementOverSeveralPages_AddsOneItemOnItsFirstPage()
        {
            var bytes = PdfWriterScope.GenerateWithLitoPdf(Create(column =>
            {
                column.Item().Height(500);
                column.Item().Bookmark("Long list").Column(list =>
                {
                    foreach (var i in Enumerable.Range(1, 80))
                        list.Item().Text($"Row {i}");
                });
            }));

            using var pdf = PdfDocument.Open(bytes);
            pdf.NumberOfPages.Should().BeGreaterThan(1);
            Describe(Roots(bytes)).Should().Be("Long list [1]\n");
        }

        [Test]
        public void ElementThatDoesNotFit_PointsToThePageWhereItStarts()
        {
            var bytes = PdfWriterScope.GenerateWithLitoPdf(Create(column =>
            {
                column.Item().Height(PageSizes.A4.Height - 2 * Margin - 10);
                column.Item().Heading(1).Text("Moved").FontSize(20);
            }));

            using var pdf = PdfDocument.Open(bytes);
            pdf.NumberOfPages.Should().Be(2);
            var node = (DocumentBookmarkNode)Roots(bytes).Single();
            node.PageNumber.Should().Be(2);
            node.Destination.Coordinates.Top.Should().BeApproximately(PageSizes.A4.Height - Margin, 0.01);
        }

        [Test]
        public void BookmarksFromHeadings_Off_KeepsOnlyExplicitBookmarks()
        {
            var bytes = PdfWriterScope.GenerateWithLitoPdf(Create(column =>
            {
                column.Item().Heading(1).Text("Heading");
                column.Item().Bookmark("Bookmark", 2);
            }, bookmarksFromHeadings: false));

            Describe(Roots(bytes)).Should().Be("Bookmark [1]\n");
        }

        [Test]
        public void NoBookmarks_NoOutlineAndNoPageMode()
        {
            var raw = Encoding.Latin1.GetString(PdfWriterScope.GenerateWithLitoPdf(Create(column =>
            {
                column.Item().Heading(1).Text("Heading");
            }, bookmarksFromHeadings: false)));

            raw.Should().NotContain("/Outlines");
            raw.Should().NotContain("/PageMode");
        }

        [Test]
        public void Output_IsDeterministic()
        {
            var first = PdfWriterScope.GenerateWithLitoPdf(Chapters());
            var second = PdfWriterScope.GenerateWithLitoPdf(Chapters());

            second.Should().Equal(first);
        }

        [Test]
        public void HeadingsAndBookmarks_DoNotChangeTheDrawing()
        {
            static IDocument Plain() => Create(column =>
            {
                column.Item().Text("Chapter 1").FontSize(20);
                column.Item().Height(50).Background(Colors.Grey.Lighten2);
            });

            static IDocument Marked() => Create(column =>
            {
                column.Item().Heading(1).Text("Chapter 1").FontSize(20);
                column.Item().Bookmark("Box").Height(50).Background(Colors.Grey.Lighten2);
            });

            Marked().GenerateImages().Should().BeEquivalentTo(Plain().GenerateImages(), options => options.WithStrictOrdering());
        }

        [Test]
        public void SkiaWriter_IgnoresBookmarks()
        {
            byte[] bytes;
            using (PdfWriterScope.Use(PdfWriter.Skia))
                bytes = Chapters().GeneratePdf();

            using var pdf = PdfDocument.Open(bytes);
            pdf.NumberOfPages.Should().Be(3);
            pdf.GetPage(2).Text.Should().Contain("Chapter 2");
            pdf.TryGetBookmarks(out _).Should().BeFalse();
        }

        [Test]
        public void HeadingWithoutText_NeedsAnExplicitTitle()
        {
            var document = Create(column => column.Item().Heading(2).Height(20).Background(Colors.Red.Medium));

            var act = () => PdfWriterScope.GenerateWithLitoPdf(document);

            act.Should().Throw<DocumentDrawingException>()
                .WithInnerException<DocumentComposeException>()
                .WithMessage("*heading of level 2 contains no text*Heading(level, title)*");
        }

        [Test]
        public void InvalidArguments_AreRejected()
        {
            new Action(() => new LitoPDF.Elements.Container().Heading(0)).Should().Throw<ArgumentOutOfRangeException>();
            new Action(() => new LitoPDF.Elements.Container().Heading(7)).Should().Throw<ArgumentOutOfRangeException>();
            new Action(() => new LitoPDF.Elements.Container().Heading(1, " \t ")).Should().Throw<ArgumentException>();
            new Action(() => new LitoPDF.Elements.Container().Bookmark("", 1)).Should().Throw<ArgumentException>();
            new Action(() => new LitoPDF.Elements.Container().Bookmark("Title", 0)).Should().Throw<ArgumentOutOfRangeException>();
        }

        private static IEnumerable<BookmarkNode> Flatten(IEnumerable<BookmarkNode> nodes) =>
            nodes.SelectMany(x => new[] { x }.Concat(Flatten(x.Children)));
    }
}
