using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;
using LitoPDF.UnitTests.TestEngine;
using NUnit.Framework;
using SkiaSharp;
using UglyToad.PdfPig;
using Letter = UglyToad.PdfPig.Content.Letter;

namespace LitoPDF.UnitTests
{
    /// <summary>
    /// WI-07360: library gaps found by the parity check of Intercom's documents (QuestPDF reference against LitoPDF):
    /// line breaking, alignment by advance widths, page sizes, column spacing after a page break, rotation around the
    /// centre, ShowEntire with content taller than a page, Row height.
    /// </summary>
    public class ParityGapTests
    {
        #region Line breaking (UAX #14 subset)

        [TestCase('a', 'b', ' ', false, TestName = "No break before a space")]
        [TestCase('a', ' ', 'b', true, TestName = "Break after a space")]
        [TestCase('a', '-', 'b', true, TestName = "Break after a hyphen between letters")]
        [TestCase(' ', '-', '1', false, TestName = "Leading minus stays with its number")]
        [TestCase('R', '-', '0', false, TestName = "No break between a hyphen and a digit (LB25)")]
        [TestCase(' ', '-', 'a', false, TestName = "A word-initial hyphen stays with its word (LB20a)")]
        [TestCase('a', 'b', '-', false, TestName = "No break before a hyphen")]
        [TestCase('C', '/', 'D', true, TestName = "Break after a solidus")]
        [TestCase('C', '/', '2', true, TestName = "Break after a solidus before a number")]
        [TestCase('1', '/', '2', false, TestName = "No break inside a fraction or date")]
        [TestCase('a', 'b', '/', false, TestName = "No break before a solidus")]
        [TestCase('a', '\u200B', 'b', true, TestName = "Break after a zero width space")]
        [TestCase('a', '\u00AD', 'b', true, TestName = "Break after a soft hyphen")]
        [TestCase('0', '\u2013', '2', true, TestName = "Break after an en dash")]
        [TestCase('a', '\u2014', 'b', true, TestName = "Break after an em dash")]
        [TestCase('a', 'b', '\u2014', true, TestName = "Break before an em dash")]
        [TestCase('1', '\u00A0', '2', false, TestName = "No break after a no-break space")]
        [TestCase('1', '2', '\u00A0', false, TestName = "No break before a no-break space")]
        [TestCase('1', '\u202F', '2', false, TestName = "No break after a narrow no-break space")]
        [TestCase('a', 'b', 'c', false, TestName = "No break between letters")]
        public void LineBreakOpportunities(object beforeBefore, char before, char after, bool expected)
        {
            char? previous = beforeBefore is char c ? c : null;
            LineBreaking.IsBreakBetween(previous, before, after).Should().Be(expected);
        }

        private static IReadOnlyList<string> Lines(string text, float width, float fontSize = 10)
        {
            var pdf = RenderedPdf.Render(document => document.Page(page =>
            {
                page.Size(width + 20, 400);
                page.Margin(10);
                page.DefaultTextStyle(x => x.FontSize(fontSize));
                page.Content().Text(text);
            }));

            return pdf.Pages.Single().Lines;
        }

        [Test]
        public void LongCode_BreaksAfterAHyphen_NotInsideAWord()
        {
            var lines = Lines("BEZMEZER-0123456789-ABCDEFGHIJKLMNOPQRSTUVWXYZ-KONEC", 200);

            lines.Should().Equal("BEZMEZER-0123456789-", "ABCDEFGHIJKLMNOPQRSTUVWXYZ-", "KONEC");
        }

        [Test]
        public void EmailAddress_BreaksAfterTheHyphen()
        {
            var lines = Lines("Kontakt: podatelna@nemocnice-vzorov.example", 150);

            lines.Should().Equal("Kontakt: podatelna@nemocnice-", "vzorov.example");
        }

        [Test]
        public void CodeWithSolidus_BreaksAfterASolidus()
        {
            var lines = Lines("SML/2026/OBCHODNIODDELENI/00042", 180);

            lines.Should().Equal("SML/2026/OBCHODNIODDELENI/", "00042");
        }

        [Test]
        public void ZeroWidthSpace_IsABreakOpportunity_AndInvisible()
        {
            var lines = Lines("ABCDEFGHIJKLMNOPQRSTUV\u200BWXYZABCDEFGHIJ", 150);

            lines.Should().Equal("ABCDEFGHIJKLMNOPQRSTUV", "WXYZABCDEFGHIJ");
        }

        [Test]
        public void NoBreakSpace_KeepsANumberTogether()
        {
            // the amount does not fit after the label: it moves to the next line as a whole, minus sign included
            var lines = Lines("Celkem k úhradě: -1\u00A0234\u00A0567,00\u00A0Kč", 130);

            lines.Should().HaveCount(2);
            lines[1].Replace('\u00A0', ' ').Should().Be("-1 234 567,00 Kč");
        }

        [Test]
        public void WordWiderThanTheLine_IsBrokenBetweenCharacters()
        {
            var lines = Lines("ABCDEFGHIJKLMNOPQRSTUVWXYZABCDEFGHIJKLMNOPQRSTUVWXYZ", 100);

            lines.Should().HaveCountGreaterThan(1);
            string.Concat(lines).Should().Be("ABCDEFGHIJKLMNOPQRSTUVWXYZABCDEFGHIJKLMNOPQRSTUVWXYZ");
        }

        [Test]
        public void SoftHyphen_IsInvisible_WhenTheLineDoesNotBreakThere()
        {
            Lines("Ver\u00ADfahren", 200).Should().Equal("Verfahren");
        }

        [Test]
        public void SoftHyphen_ShowsAHyphen_WhereTheLineBreaks()
        {
            var pdf = RenderedPdf.Render(document => document.Page(page =>
            {
                page.Size(80, 400);
                page.Margin(10);
                page.DefaultTextStyle(x => x.FontSize(10));
                page.Content().Column(column =>
                {
                    // a hyphen drawn earlier gives the hyphen glyph its text, so the drawn hyphen can be read back
                    column.Item().Text("a-b");
                    column.Item().Text("Zpro\u00ADstřed\u00ADkování infor\u00ADmací");
                });
            }));

            var lines = pdf.Pages.Single().Lines;
            lines[0].Should().Be("a-b");
            var broken = lines.Skip(1).ToList();
            broken.Should().HaveCountGreaterThan(1);
            broken.Take(broken.Count - 1).Should().AllSatisfy(x => x.Should().EndWith("-"), "every line ends at a soft hyphen");
            string.Concat(broken).Replace("-", "").Replace(" ", "").Should().Be("Zprostředkováníinformací");
        }

        #endregion

        #region Alignment by advance widths

        private static IReadOnlyList<Letter> LettersOf(byte[] pdf)
        {
            using var document = PdfDocument.Open(pdf);
            return document.GetPage(1).Letters.ToList();
        }

        private static byte[] AlignedText(Action<TextDescriptor> align, string text = "Wolf Tf", bool rightToLeft = false) =>
            Document.Create(document => document.Page(page =>
            {
                page.Size(300, 100);
                page.Margin(20);
                page.DefaultTextStyle(x => x.FontSize(20).Italic());

                if (rightToLeft)
                    page.ContentFromRightToLeft();

                page.Content().Text(x =>
                {
                    align(x);
                    x.Span(text);
                });
            })).GeneratePdf();

        [Test]
        public void LeftAlignedText_StartsWithThePenPositionAtTheEdge()
        {
            var letters = LettersOf(AlignedText(x => x.AlignLeft()));

            letters.First().StartBaseLine.X.Should().BeApproximately(20, 0.01);
        }

        [Test]
        public void RightAlignedText_EndsWithTheLastAdvanceAtTheEdge()
        {
            var letters = LettersOf(AlignedText(x => x.AlignRight()));

            letters.Last().EndBaseLine.X.Should().BeApproximately(280, 0.05);
        }

        [Test]
        public void CentredText_HasEqualSpaceOnBothSidesOfItsAdvanceWidth()
        {
            var letters = LettersOf(AlignedText(x => x.AlignCenter()));

            var left = letters.First().StartBaseLine.X - 20;
            var right = 280 - letters.Last().EndBaseLine.X;
            left.Should().BeApproximately(right, 0.05);
        }

        [TestCase(HorizontalAlignment.Left, 20)]
        [TestCase(HorizontalAlignment.Right, 280)]
        [TestCase(HorizontalAlignment.Center, 150)]
        public void RightToLeftContent_AlignsTheLineInsideThePage(HorizontalAlignment alignment, double expected)
        {
            var letters = LettersOf(AlignedText(x =>
            {
                if (alignment == HorizontalAlignment.Left) x.AlignLeft();
                if (alignment == HorizontalAlignment.Right) x.AlignRight();
                if (alignment == HorizontalAlignment.Center) x.AlignCenter();
            }, text: "Alpha", rightToLeft: true));

            var start = letters.Min(x => x.StartBaseLine.X);
            var end = letters.Max(x => x.EndBaseLine.X);

            var actual = alignment switch
            {
                HorizontalAlignment.Left => start,
                HorizontalAlignment.Right => end,
                _ => (start + end) / 2
            };

            actual.Should().BeApproximately(expected, 0.05);
        }

        [Test]
        public void GlyphsAdvanceByTheirExactFontAdvance()
        {
            // shaping in the font's design units: no rounding of advances to 1/512 em (up to 0.01 pt per glyph at 10 pt)
            var pdf = Document.Create(document => document.Page(page =>
            {
                page.Size(300, 100);
                page.Margin(20);
                page.DefaultTextStyle(x => x.FontSize(10));
                page.Content().Text("zákoníku práce");
            })).GeneratePdf();

            var letters = LettersOf(pdf);

            // z → á and á → k have no kerning in Lato: the pen moves by exactly the advance of the glyph before
            (letters[1].StartBaseLine.X - letters[0].StartBaseLine.X).Should().BeApproximately(letters[0].Width, 0.001);
            (letters[2].StartBaseLine.X - letters[1].StartBaseLine.X).Should().BeApproximately(letters[1].Width, 0.001);
            // z is 904/2000 em in Lato 2 Regular
            letters[0].Width.Should().BeApproximately(4.52, 0.001);
        }

        [Test]
        public void TextFitsIntoItsOwnAdvanceWidth()
        {
            const string text = "Wolf Tf Wolf";

            var letters = LettersOf(AlignedText(x => x.AlignLeft(), text));
            var width = (float)(letters.Last().EndBaseLine.X - letters.First().StartBaseLine.X);

            var pdf = RenderedPdf.Render(document => document.Page(page =>
            {
                page.Size(300, 100);
                page.Margin(20);
                page.DefaultTextStyle(x => x.FontSize(20).Italic());
                page.Content().AlignLeft().Width(width + 0.01f).Text(text);
            }));

            pdf.Pages.Single().Lines.Should().Equal(text);
        }

        #endregion

        #region Page sizes

        [TestCase(nameof(PageSizes.A0), 841, 1189)]
        [TestCase(nameof(PageSizes.A3), 297, 420)]
        [TestCase(nameof(PageSizes.A4), 210, 297)]
        [TestCase(nameof(PageSizes.A5), 148, 210)]
        [TestCase(nameof(PageSizes.A10), 26, 37)]
        [TestCase(nameof(PageSizes.B4), 250, 353)]
        [TestCase(nameof(PageSizes.B5), 176, 250)]
        [TestCase(nameof(PageSizes.EnvC4), 229, 324)]
        [TestCase(nameof(PageSizes.EnvDL), 110, 220)]
        public void IsoPageSizes_AreTheirMillimetresInPoints(string name, float widthMm, float heightMm)
        {
            var size = (LitoPDF.Helpers.PageSize)typeof(PageSizes).GetProperty(name)!.GetValue(null)!;

            size.Width.Should().BeApproximately(widthMm / 25.4f * 72, 0.01f);
            size.Height.Should().BeApproximately(heightMm / 25.4f * 72, 0.01f);
        }

        [Test]
        public void A4_Is595_28By841_89Points()
        {
            PageSizes.A4.Width.Should().BeApproximately(595.28f, 0.005f);
            PageSizes.A4.Height.Should().BeApproximately(841.89f, 0.005f);
        }

        [TestCase(nameof(PageSizes.Letter), 612, 792)]
        [TestCase(nameof(PageSizes.Legal), 612, 1008)]
        [TestCase(nameof(PageSizes.Executive), 522, 756)]
        [TestCase(nameof(PageSizes.Env10), 684, 297)]
        [TestCase(nameof(PageSizes.ARCH_A), 648, 864)]
        [TestCase(nameof(PageSizes.ARCH_E), 2592, 3456)]
        [TestCase(nameof(PageSizes.ARCH_E1), 2160, 3024)]
        public void InchPageSizes_AreExact(string name, float width, float height)
        {
            var size = (LitoPDF.Helpers.PageSize)typeof(PageSizes).GetProperty(name)!.GetValue(null)!;

            size.Width.Should().BeApproximately(width, 0.001f);
            size.Height.Should().BeApproximately(height, 0.001f);
        }

        [Test]
        public void EveryPageSize_IsDefined()
        {
            foreach (var property in typeof(PageSizes).GetProperties())
            {
                var size = (LitoPDF.Helpers.PageSize)property.GetValue(null)!;
                size.Width.Should().BePositive(property.Name);
                size.Height.Should().BePositive(property.Name);
            }
        }

        #endregion

        #region Column spacing after a page break

        [Test]
        public void ColumnSpacing_IsNotAddedAtTheTopOfThePageAfterAPageBreak()
        {
            var pdf = RenderedPdf.Render(document => document.Page(page =>
            {
                page.Size(200, 200);
                page.Margin(10);
                page.Content().Column(column =>
                {
                    column.Spacing(40);
                    column.Item().Text("First");
                    column.Item().PageBreak();
                    column.Item().Text("Second");
                    column.Item().Text("Third");
                });
            }));

            pdf.PageCount.Should().Be(2);
            var first = pdf.Pages[0].Find("First").Single();
            var second = pdf.Pages[1].Find("Second").Single();
            var third = pdf.Pages[1].Find("Third").Single();

            second.Baseline.Should().BeApproximately(first.Baseline, 0.01);
            (second.Baseline - third.Baseline).Should().BeGreaterThan(40, "the spacing between items stays");
        }

        #endregion

        #region Rotation around the centre

        private static SKBitmap RenderImage(Action<IContainer> content, int width = 100, int height = 100)
        {
            var image = Document.Create(document => document.Page(page =>
            {
                page.Size(width, height);
                page.Content().Element(content);
            })).GenerateImages().Single();

            return SKBitmap.Decode(image);
        }

        private static bool IsRed(SKColor color) => color.Red > 200 && color.Green < 60 && color.Blue < 60;

        [Test]
        public void RotateAroundCenter_KeepsTheContentInItsSpace()
        {
            using var bitmap = RenderImage(x => x
                .RotateAroundCenter(180)
                .AlignLeft().AlignTop().Width(50).Height(50).Background("#FF0000"));

            IsRed(bitmap.GetPixel(75, 75)).Should().BeTrue("the top-left square turned half around the centre lies bottom right");
            IsRed(bitmap.GetPixel(25, 25)).Should().BeFalse();
        }

        [Test]
        public void Rotate_StillTurnsAroundTheTopLeftCorner()
        {
            using var bitmap = RenderImage(x => x
                .TranslateX(50).TranslateY(50)
                .Rotate(90)
                .AlignLeft().AlignTop().Width(40).Height(20).Background("#FF0000"));

            // 90 degrees clockwise around (50, 50): the 40 × 20 box lies left of the point, below it
            IsRed(bitmap.GetPixel(40, 70)).Should().BeTrue();
            IsRed(bitmap.GetPixel(70, 60)).Should().BeFalse();
        }

        #endregion

        #region ShowEntire with content taller than a page

        private static string TallText => string.Join("\n", Enumerable.Range(1, 60).Select(i => "line" + i));

        private static void AssertAllLinesOnce(RenderedPdf pdf)
        {
            var words = pdf.Pages.SelectMany(x => x.Words).Select(x => x.Text).ToList();

            for (var i = 1; i <= 60; i++)
                words.Count(x => x == "line" + i).Should().Be(1, "line" + i);
        }

        [Test]
        public void ShowEntire_TallerThanAPage_AfterOtherContent_IsSplitOnTheNextPage()
        {
            var pdf = RenderedPdf.Render(document => document.Page(page =>
            {
                page.Size(300, 300);
                page.Margin(10);
                page.Header().Text("Header");
                page.Content().Column(column =>
                {
                    column.Item().Text("before");
                    column.Item().ShowEntire().Text(TallText);
                });
            }));

            AssertAllLinesOnce(pdf);
            pdf.Pages[0].Words.Select(x => x.Text).Should().NotContain("line1", "it moves to a fresh page once");
            pdf.Pages[1].Find("line1").Should().ContainSingle();
        }

        [Test]
        public void ShowEntire_TallerThanAPage_AtTheTopOfTheFirstPage_IsSplit()
        {
            var pdf = RenderedPdf.Render(document => document.Page(page =>
            {
                page.Size(300, 300);
                page.Margin(10);
                page.Content().ShowEntire().Text(TallText);
            }));

            AssertAllLinesOnce(pdf);
            pdf.Pages[0].Find("line1").Should().ContainSingle();
        }

        [Test]
        public void ShowEntire_TallerThanAPage_InATableWithARepeatedHeader_IsSplit()
        {
            var pdf = RenderedPdf.Render(document => document.Page(page =>
            {
                page.Size(300, 300);
                page.Margin(10);
                page.Content().Table(table =>
                {
                    table.ColumnsDefinition(columns => columns.RelativeColumn());
                    table.Header(header => header.Cell().Text("Head"));
                    table.Cell().Text("before");
                    table.Cell().ShowEntire().Text(TallText);
                });
            }));

            AssertAllLinesOnce(pdf);
            pdf.PageCount.Should().BeLessThan(7);
        }

        [Test]
        public void ShowEntire_ThatFitsOnTheNextPage_StillMovesThereWhole()
        {
            var shortText = string.Join("\n", Enumerable.Range(1, 5).Select(i => "part" + i));

            var pdf = RenderedPdf.Render(document => document.Page(page =>
            {
                page.Size(300, 300);
                page.Margin(10);
                page.Content().Column(column =>
                {
                    column.Item().Height(240).Text("filler");
                    column.Item().ShowEntire().Text(shortText);
                });
            }));

            pdf.PageCount.Should().Be(2);
            pdf.Pages[1].Words.Select(x => x.Text).Should().Equal("part1", "part2", "part3", "part4", "part5");
        }

        #endregion

        #region Row height

        [Test]
        public void RowItems_TakeTheHeightOfTheTallestItem_NotOfTheContainer()
        {
            // documented behaviour: a row is as tall as its tallest item; Height() of the container limits it, it
            // does not stretch the items
            using var bitmap = RenderImage(x => x.Height(80).Row(row =>
            {
                row.RelativeItem().Background("#FF0000").Height(20);
                row.RelativeItem().Height(40);
            }));

            IsRed(bitmap.GetPixel(25, 30)).Should().BeTrue("the item is stretched to the tallest item (40)");
            IsRed(bitmap.GetPixel(25, 60)).Should().BeFalse("but not to the container (80)");
        }

        [Test]
        public void RowItems_ExtendToTheContainer_WhenAnItemExtendsVertically()
        {
            using var bitmap = RenderImage(x => x.Height(80).Row(row =>
            {
                row.RelativeItem().Background("#FF0000").Height(20);
                row.RelativeItem().ExtendVertical();
            }));

            IsRed(bitmap.GetPixel(25, 75)).Should().BeTrue("the extended item makes the row as tall as the container");
            IsRed(bitmap.GetPixel(25, 85)).Should().BeFalse();
        }

        #endregion
    }
}
