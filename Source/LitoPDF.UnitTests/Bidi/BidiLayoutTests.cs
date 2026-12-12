#nullable enable
using System.Linq;
using System.Text;
using AwesomeAssertions;
using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;
using NUnit.Framework;
using UglyToad.PdfPig.Content;

namespace LitoPDF.UnitTests.Bidi
{
    /// <summary>
    /// Text laid out by the Unicode bidirectional algorithm, read back from the PDF: visual order of the glyphs, logical
    /// order of the extracted text (ActualText of right-to-left runs), mirroring, the paragraph direction, line breaking.
    /// </summary>
    [TestFixture]
    public class BidiLayoutTests
    {
        private const string Hebrew = "שלום עולם";
        private const string Arabic = "مرحبا بالعالم";

        private static Letter[] LettersOf(byte[] pdf, string characters) =>
            BidiPdf.Letters(pdf).Where(x => characters.Contains(x.Value) && x.Value != " ").ToArray();

        [Test]
        public void ArabicAndHebrewInsideACzechSentence_ExtractInLogicalOrder()
        {
            var text = $"Zákazník napsal {Hebrew} a pak {Arabic} dne 12. 3. 2026 (částka 1 250,50 Kč).";
            var pdf = BidiPdf.Text(text);

            BidiPdf.LogicalText(pdf).Should().Be(text);
        }

        [Test]
        public void RightToLeftRun_IsDrawnFromRightToLeft()
        {
            var pdf = BidiPdf.Text($"abc {Hebrew} def");
            var hebrew = LettersOf(pdf, Hebrew);

            // the glyphs of a right-to-left run are written in logical order, each placed further left: the content
            // stream keeps the reading order, and the logically first letter (shin) is the rightmost one
            hebrew.Select(x => x.StartBaseLine.X).Should().BeInDescendingOrder();
            hebrew.MaxBy(x => x.StartBaseLine.X)!.Value.Should().Be("ש");

            // the Latin words stay around the Hebrew run
            var letters = BidiPdf.Letters(pdf);
            letters.First(x => x.Value == "c").StartBaseLine.X.Should().BeLessThan(hebrew.Min(x => x.StartBaseLine.X));
            letters.First(x => x.Value == "d").StartBaseLine.X.Should().BeGreaterThan(hebrew.Max(x => x.StartBaseLine.X));
        }

        [Test]
        public void TwoHebrewWords_AreOrderedRightToLeft()
        {
            var pdf = BidiPdf.Text($"x {Hebrew} y");
            var shin = LettersOf(pdf, "ש").Single();
            var ayin = LettersOf(pdf, "ע").Single();

            // "shalom" is read first, so it is to the right of "olam"
            shin.StartBaseLine.X.Should().BeGreaterThan(ayin.StartBaseLine.X);
        }

        [Test]
        public void RightToLeftParagraph_WithLatinAndNumbers()
        {
            const string text = "החשבונית INV-2026 נשלחה ל-Alfaris בסך 1,250.50 ש״ח.";
            var pdf = BidiPdf.Text(text, rightToLeft: true);
            var letters = BidiPdf.Letters(pdf);

            BidiPdf.LogicalText(pdf).Should().Be(text);

            // visual order from the right: the first Hebrew word, then INV-2026, then Alfaris, then the amount
            double X(string value) => letters.First(x => x.Value == value).StartBaseLine.X;
            X("ה").Should().BeGreaterThan(X("I"));
            X("I").Should().BeGreaterThan(X("A"));
            X("A").Should().BeGreaterThan(X("5"));

            // a left-to-right run keeps its order: INV-2026 reads left to right
            X("I").Should().BeLessThan(X("V"));
            X("6").Should().BeGreaterThan(X("V"));

            // the final full stop is at the visual end of the line: the far left
            letters.Where(x => x.Value != " ").MinBy(x => x.StartBaseLine.X)!.Value.Should().Be(".");

            // the line is aligned to the right edge (page 500 - margin 20)
            letters.Max(x => x.EndBaseLine.X).Should().BeApproximately(480, 0.5);
        }

        [Test]
        public void Brackets_AreMirroredInRightToLeftRuns_AndPairedByRuleN0()
        {
            // LTR paragraph, Hebrew inside brackets: the brackets take the paragraph direction (N0) and stay outside
            var pdf = BidiPdf.Text("Viz (הערה) na str. 2.");
            var letters = BidiPdf.Letters(pdf);
            var open = letters.First(x => x.Value == "(").StartBaseLine.X;
            var close = letters.First(x => x.Value == ")").StartBaseLine.X;
            var hebrew = LettersOf(pdf, "הערה");

            open.Should().BeLessThan(hebrew.Min(x => x.StartBaseLine.X));
            close.Should().BeGreaterThan(hebrew.Max(x => x.StartBaseLine.X));
            BidiPdf.LogicalText(pdf).Should().Be("Viz (הערה) na str. 2.");

            // RTL paragraph: "(" logically first is on the right and drawn as ")" (mirrored), extraction stays logical
            var rtl = BidiPdf.Text("מחיר (סופי) כאן", rightToLeft: true);
            var rtlLetters = BidiPdf.Letters(rtl);
            var brackets = rtlLetters.Where(x => x.Value is "(" or ")").OrderBy(x => x.StartBaseLine.X).ToArray();
            brackets.Should().HaveCount(2);
            BidiPdf.LogicalText(rtl).Should().Be("מחיר (סופי) כאן");
        }

        [Test]
        public void AMirroredBracket_DoesNotChangeTheTextOfTheSameGlyphInLeftToRightText()
        {
            // the right-to-left paragraph first draws '[' with the glyph of ']' (mirrored): that glyph keeps the text ']'
            var pdf = BidiPdf.Generate(page => page.Content().Column(column =>
            {
                column.Item().ContentFromRightToLeft().Text("מחיר [סופי]");
                column.Item().Text("odkaz [x] konec");
            }));

            using var document = UglyToad.PdfPig.PdfDocument.Open(pdf);
            var latinLine = document.GetPage(1).Letters.Where(x => x.Value is "[" or "]" or "x").OrderBy(x => x.StartBaseLine.Y).Take(3)
                .OrderBy(x => x.StartBaseLine.X).Select(x => x.Value);

            latinLine.Should().Equal("[", "x", "]");
            BidiPdf.LogicalText(pdf).Should().Be("מחיר [סופי]odkaz [x] konec");
        }

        [Test]
        public void ExplicitIsolatesAndOverrides_AreApplied_AndTheirControlsAreNotDrawn()
        {
            // RLO … PDF reverses Latin letters; the controls draw nothing
            var pdf = BidiPdf.Text("ab\u202Ecde\u202Cfg");
            var letters = BidiPdf.Letters(pdf);

            string.Concat(letters.Select(x => x.Value)).Should().Be("abcdefg", "the content keeps the logical order");
            letters.OrderBy(x => x.StartBaseLine.X).Select(x => x.Value).Should().Equal("a", "b", "e", "d", "c", "f", "g");
            BidiPdf.LogicalText(pdf).Should().Be("abcdefg");
        }

        [Test]
        public void ParagraphDirectionFromText_TakesTheFirstStrongCharacter()
        {
            byte[] Generate(string text) => BidiPdf.Generate(page => page.Content().Width(460).Text(t =>
            {
                t.ParagraphDirectionFromText();
                t.Span(text);
            }));

            // Hebrew first: right to left, aligned right by default
            var hebrewFirst = BidiPdf.Letters(Generate($"{Hebrew} abc"));
            hebrewFirst.Max(x => x.EndBaseLine.X).Should().BeApproximately(480, 0.5);
            hebrewFirst.First(x => x.Value == "a").StartBaseLine.X.Should().BeLessThan(hebrewFirst.First(x => x.Value == "ש").StartBaseLine.X);

            // Latin first: left to right even inside right-to-left content
            var latinFirst = BidiPdf.Letters(BidiPdf.Generate(page =>
            {
                page.ContentFromRightToLeft();
                page.Content().Width(460).Text(t =>
                {
                    t.ParagraphDirectionFromText();
                    t.Span($"abc {Hebrew}");
                });
            }));
            latinFirst.Min(x => x.StartBaseLine.X).Should().BeApproximately(20, 0.5);
        }

        [Test]
        public void LongRightToLeftParagraph_BreaksIntoLines_ThatReadFromTheRight()
        {
            var words = Enumerable.Range(1, 30).Select(i => i % 2 == 0 ? "שלום" : "עולם").ToArray();
            var text = string.Join(" ", words);
            var pdf = BidiPdf.Text(text, rightToLeft: true, width: 150);
            var letters = BidiPdf.Letters(pdf);
            var lines = letters.GroupBy(x => System.Math.Round(x.StartBaseLine.Y)).OrderByDescending(x => x.Key).ToList();

            lines.Count.Should().BeGreaterThan(3);

            // every line ends at the right edge of the column
            var rightEdge = lines[0].Max(x => x.EndBaseLine.X);
            foreach (var line in lines)
                line.Max(x => x.EndBaseLine.X).Should().BeApproximately(rightEdge, 0.5);

            // the first logical word starts the first line at the right
            lines[0].MaxBy(x => x.StartBaseLine.X)!.Value.Should().Be("ע");
            BidiPdf.LogicalText(pdf).Replace(" ", "").Should().Be(text.Replace(" ", ""));
        }

        [Test]
        public void ABracketInOneFont_StaysOnTheLineOfTheWordInAnotherFont()
        {
            // "(" is in Lato, the Hebrew word in Noto Sans Hebrew: two items without a break opportunity between them
            var text = string.Join(" ", Enumerable.Range(0, 12).Select(i => $"slovo{i} ({Hebrew})"));
            var letters = BidiPdf.Letters(BidiPdf.Text(text, width: 130));
            var lines = letters.GroupBy(x => System.Math.Round(x.StartBaseLine.Y)).ToList();

            lines.Count.Should().BeGreaterThan(5);

            foreach (var line in lines)
            {
                var values = line.Select(x => x.Value).ToList();

                if (values.Contains("("))
                    values.Should().Contain("ש", "an opening bracket is not left alone at the end of a line");
                if (values.Contains("ש"))
                    values.Should().Contain(")", "a closing bracket does not start a line");
            }
        }

        [Test]
        public void PageNumbers_StayLeftToRight_InARightToLeftParagraph()
        {
            var pdf = BidiPdf.Generate(page =>
            {
                page.ContentFromRightToLeft();
                page.Content().Text(t =>
                {
                    t.Span("עמוד ");
                    t.CurrentPageNumber();
                    t.Span(" מתוך ");
                    t.Span("12");
                });
            });

            var letters = BidiPdf.Letters(pdf);
            // the page number and "12" are numbers (left to right); "12" is read last, so it is the leftmost
            var digitsOfTwelve = letters.Where(x => x.Value is "1" or "2").Skip(1).ToArray();
            digitsOfTwelve.Select(x => x.Value).Should().Equal("1", "2");
            digitsOfTwelve[0].StartBaseLine.X.Should().BeLessThan(digitsOfTwelve[1].StartBaseLine.X);
            letters.First(x => x.Value == "1").StartBaseLine.X.Should().BeGreaterThan(digitsOfTwelve[1].StartBaseLine.X);
            BidiPdf.LogicalText(pdf).Should().Be("עמוד 1 מתוך 12");
        }

        [Test]
        public void HyperlinkWithHebrewText_KeepsItsAnnotation()
        {
            var pdf = BidiPdf.Generate(page => page.Content().Text(t =>
            {
                t.Span("Odkaz: ");
                t.Hyperlink(Hebrew, "https://example.com/");
            }));

            using var document = UglyToad.PdfPig.PdfDocument.Open(pdf);
            document.GetPage(1).GetAnnotations().Count(x => x.Type == UglyToad.PdfPig.Annotations.AnnotationType.Link).Should().BeGreaterThan(0);
        }

        [Test]
        public void TaggedDocument_NestsTheActualTextInsideTheParagraph()
        {
            var text = $"Věta s hebrejštinou {Hebrew}.";
            var pdf = BidiPdf.Generate(page => page.Content().Text(text), metadata: x => x.Accessibility = PdfAccessibility.PdfUA1);

            BidiPdf.LogicalText(pdf).Should().Be(text);

            using var document = UglyToad.PdfPig.PdfDocument.Open(pdf);
            var paragraph = document.GetPage(1).GetMarkedContents().Single(x => x.Tag == "P");
            paragraph.Children.Should().Contain(x => x.ActualText == Hebrew);
        }

        [Test]
        public void LatinText_HasNoActualText_AndTheSameBytesWithAndWithoutTheTestFonts()
        {
            byte[] Generate(DocumentSettings settings) => BidiPdf.Generate(page => page.Content().Column(column =>
            {
                column.Item().Text("Žluťoučký kůň úpěl ďábelské ódy – 1 250,50 Kč „uvozovky“ (závorky) [a] {b}.");
                column.Item().AlignRight().Text("Zarovnáno vpravo.");
            }), settings, x => { x.CreationDate = new System.DateTime(2026, 1, 1); x.ModifiedDate = x.CreationDate; });

            var pdf = Generate(new DocumentSettings());
            Encoding.Latin1.GetString(pdf).Should().NotContain("/ActualText");

            // registered fonts that the text does not need change nothing
            Generate(BidiPdf.Settings()).Should().Equal(pdf);
        }

        [Test]
        public void RightToLeftContentWithLatinOnly_KeepsTheRunLevelLayout()
        {
            // the fast path: no right-to-left characters, the earlier layout (spans keep their order, punctuation too)
            var pdf = BidiPdf.Text("První položka:", rightToLeft: true);
            var letters = BidiPdf.Letters(pdf);

            letters.MaxBy(x => x.StartBaseLine.X)!.Value.Should().Be(":");
        }
    }
}
