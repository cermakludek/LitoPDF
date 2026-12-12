#nullable enable
using System;
using System.Linq;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.Infrastructure;
using LitoPDF.UnitTests.Pdf;
using LitoPDF.UnitTests.TestEngine;
using NUnit.Framework;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace LitoPDF.UnitTests
{
    /// <summary>
    /// Paragraph settings of a text: justification, first-line indent, spacing between paragraphs and the line limit with
    /// an ellipsis. The page is 220 pt wide with a 10 pt margin, so lines run from X = 10 to X = 210.
    /// </summary>
    [TestFixture]
    public class ParagraphLayoutTests
    {
        private const float Left = 10, Right = 210;

        private const string Czech =
            "Příliš žluťoučký kůň úpěl ďábelské ódy, zatímco v zahradě kvetly růže a vítr čechral listí starých lip u cesty k lesu.";

        private static readonly DateTime Date = new(2026, 12, 10, 13, 5, 9, DateTimeKind.Utc);

        private static Document Create(Action<TextDescriptor> text, bool rightToLeft = false, DocumentMetadata? metadata = null) =>
            Document.Create(d => d.Page(page =>
            {
                page.Size(220, 600);
                page.Margin(10);
                page.DefaultTextStyle(x => x.FontSize(11));

                if (rightToLeft)
                    page.ContentFromRightToLeft();

                page.Content().Text(text);
            })).WithMetadata(metadata ?? new DocumentMetadata { CreationDate = Date, ModifiedDate = Date });

        private static RecordedLine[] Lines(Action<TextDescriptor> text, bool rightToLeft = false) =>
            GlyphRecordingCanvas.Draw(Create(text, rightToLeft)).Lines.ToArray();

        /// <summary>
        /// The lines end where right-aligned lines of the same text end: the pen position after the last glyph, with its
        /// kerning (the recorded advance of a glyph is Skia's, without kerning, so it cannot give the pen position).
        /// </summary>
        private static void ShouldEndAtTheRightEdge(RecordedLine[] lines, Action<TextDescriptor> content, bool rightToLeft = false)
        {
            var reference = Lines(t =>
            {
                if (!rightToLeft)
                    t.AlignRight();
                content(t);
            }, rightToLeft);

            foreach (var line in lines)
            {
                var match = reference.Single(x => x.Page == 1 && Math.Abs(x.Y - line.Y) < 0.01);
                match.Text.Should().Be(line.Text);
                line.Glyphs[^1].X.Should().BeApproximately(match.Glyphs[^1].X, 0.02f, line.Text);
            }
        }

        #region Justify

        [Test]
        public void Justify_EveryLineButTheLastReachesBothEdges()
        {
            var lines = Lines(t =>
            {
                t.AlignJustify();
                t.Span(Czech);
            });

            lines.Length.Should().BeGreaterThan(2);
            ShouldEndAtTheRightEdge(lines[..^1], t => t.Span(Czech));

            foreach (var line in lines[..^1])
                line.Left.Should().BeApproximately(Left, 0.01f);

            lines[^1].Left.Should().BeApproximately(Left, 0.01f);
            lines[^1].Right.Should().BeLessThan(Right - 5, "the last line of a paragraph keeps the start alignment");
        }

        [Test]
        public void Justify_WithoutIt_TheLinesEndWhereTheirWordsEnd()
        {
            var lines = Lines(t => t.Span(Czech));

            lines[..^1].Should().Contain(x => x.Right < Right - 1);
        }

        [Test]
        public void Justify_WidensOnlyTheSpacesBetweenWords_AllByTheSameAmount()
        {
            var plain = Lines(t => t.Span(Czech));
            var justified = Lines(t =>
            {
                t.AlignJustify();
                t.Span(Czech);
            });

            justified.Select(x => x.Text).Should().Equal(plain.Select(x => x.Text), "justification does not change the line breaks");

            var first = justified[0];
            var original = plain[0];
            var spaces = first.Text.Count(x => x == ' ');
            var extra = (first.Glyphs[^1].X - original.Glyphs[^1].X) / spaces;
            extra.Should().BeGreaterThan(0);

            // every glyph moves by the extra space of the spaces before it, letters inside a word keep their distances
            var spacesBefore = 0;

            for (var i = 0; i < first.Glyphs.Count; i++)
            {
                (first.Glyphs[i].X - original.Glyphs[i].X).Should().BeApproximately(spacesBefore * extra, 0.01f);

                if (first.Glyphs[i].Characters == " ")
                    spacesBefore++;
            }
        }

        [Test]
        public void Justify_SpansOfDifferentStyles_FormOneJustifiedLine()
        {
            var lines = Lines(t =>
            {
                t.AlignJustify();
                t.Span("Příliš žluťoučký ");
                t.Span("kůň úpěl ").Bold();
                t.Span("ďábelské ódy, zatímco ").Italic().FontSize(13);
                t.Span("v zahradě kvetly růže a vítr čechral listí starých lip.");
            });

            lines.Length.Should().BeGreaterThan(2);
            ShouldEndAtTheRightEdge(lines[..^1], Content);

            void Content(TextDescriptor t)
            {
                t.Span("Příliš žluťoučký ");
                t.Span("kůň úpěl ").Bold();
                t.Span("ďábelské ódy, zatímco ").Italic().FontSize(13);
                t.Span("v zahradě kvetly růže a vítr čechral listí starých lip.");
            }
        }

        [Test]
        public void Justify_TheLastLineBeforeALineBreak_IsNotJustified()
        {
            var lines = Lines(t =>
            {
                t.AlignJustify();
                t.Span(Czech + "\n" + Czech);
            });

            var paragraphEnds = lines.Where(x => x.Text.EndsWith("lesu.", StringComparison.Ordinal)).ToArray();
            paragraphEnds.Should().HaveCount(2);
            paragraphEnds.Should().OnlyContain(x => x.Right < Right - 5);
            ShouldEndAtTheRightEdge(lines.Except(paragraphEnds).ToArray(), t => t.Span(Czech + "\n" + Czech));
        }

        [Test]
        public void Justify_ALineWithOneWord_StaysAtTheStart_UnlessLetterSpacingIsAllowed()
        {
            const string text = "Nevyhodnotitelnými polnostmi";

            var plain = Lines(t =>
            {
                t.AlignJustify();
                t.Span(text).FontSize(16);
            });

            var stretched = Lines(t =>
            {
                t.AlignJustify(letterSpacingForSingleWords: true);
                t.Span(text).FontSize(16);
            });

            plain.Length.Should().Be(2);
            plain[0].Text.Trim().Should().Be("Nevyhodnotitelnými");
            plain[0].Right.Should().BeLessThan(Right - 1);

            stretched[0].Left.Should().BeApproximately(Left, 0.01f);
            ShouldEndAtTheRightEdge(stretched[..1], t => t.Span(text).FontSize(16));

            // equal letter spacing: every gap between neighbouring letters grows by the same amount
            var growth = stretched[0].Glyphs.Zip(plain[0].Glyphs, (s, p) => s.X - p.X).ToArray();
            var step = growth[1] - growth[0];
            step.Should().BeGreaterThan(0);

            for (var i = 1; i < growth.Length - 1; i++)
                (growth[i] - growth[i - 1]).Should().BeApproximately(step, 0.01f);

            stretched[1].Right.Should().BeLessThan(Right - 1, "the last line is not justified");
        }

        [Test]
        public void Justify_RightToLeftContent_FillsTheLineFromTheRightEdge()
        {
            var lines = Lines(t =>
            {
                t.AlignJustify();
                t.Span(Czech);
            }, rightToLeft: true);

            lines.Length.Should().BeGreaterThan(2);
            ShouldEndAtTheRightEdge(lines, t => t.Span(Czech), rightToLeft: true);

            foreach (var line in lines[..^1])
                line.Left.Should().BeApproximately(Left, 0.01f, line.Text);

            lines[^1].Left.Should().BeGreaterThan(Left + 5, "the last line starts at the start edge, the right one");
        }

        [Test]
        public void Justify_ExtractedTextKeepsOneSpaceBetweenWords()
        {
            var pdf = PdfWriterScope.GenerateWithLitoPdf(Create(t =>
            {
                t.AlignJustify();
                t.Span(Czech);
            }));

            using var document = PdfDocument.Open(pdf);
            var page = document.GetPage(1);

            string.Join(" ", page.GetWords().Select(x => x.Text)).Should().Be(Czech);

            // the space glyphs stay (only their positions move): the letters in content order read the text with single
            // spaces, and a layout-aware extractor does not invent further spaces in the wider gaps
            var letters = string.Concat(page.Letters.Select(x => x.Value));
            Regex.Replace(letters, " +", " ").Should().Be(letters);
            letters.Replace(" ", "").Should().Be(Czech.Replace(" ", ""));

            var ordered = ContentOrderTextExtractor.GetText(page).ReplaceLineEndings(" ");
            Regex.Replace(ordered, " +", " ").Trim().Should().Be(Czech);
            ordered.Should().NotContain("  ");
        }

        [Test]
        public void Justify_TaggedPdf_HasTheSameStructureAsUnjustifiedText()
        {
            DocumentMetadata Metadata() => new()
            {
                Title = "Justify",
                Language = "cs-CZ",
                CreationDate = Date,
                ModifiedDate = Date,
                Accessibility = PdfAccessibility.PdfUA1,
                Compression = PdfCompression.None
            };

            var justified = new TaggedPdfReader(PdfWriterScope.GenerateWithLitoPdf(Create(t =>
            {
                t.AlignJustify();
                t.Span(Czech + "\n" + Czech);
            }, metadata: Metadata())));

            var plain = new TaggedPdfReader(PdfWriterScope.GenerateWithLitoPdf(Create(t => t.Span(Czech + "\n" + Czech), metadata: Metadata())));

            justified.Describe().Should().Be(plain.Describe());
            justified.MarkedContent(justified.Pages[0]).Should().Equal(plain.MarkedContent(plain.Pages[0]));
        }

        [Test]
        public void Justify_AlignLeftAfterwards_TurnsItOff()
        {
            var lines = Lines(t =>
            {
                t.AlignJustify();
                t.AlignLeft();
                t.Span(Czech);
            });

            lines[..^1].Should().Contain(x => x.Right < Right - 1);
        }

        #endregion

        #region First-line indent and paragraph spacing

        [Test]
        public void FirstLineIndent_IndentsTheFirstLineOfEveryParagraph()
        {
            var lines = Lines(t =>
            {
                t.FirstLineIndent(15);
                t.Span(Czech + "\n" + Czech);
            });

            var firstLines = lines.Where(x => x.Text.StartsWith("Příliš", StringComparison.Ordinal)).ToArray();
            firstLines.Should().HaveCount(2);
            firstLines.Should().OnlyContain(x => Math.Abs(x.Left - (Left + 15)) < 0.01f);
            lines.Except(firstLines).Should().OnlyContain(x => Math.Abs(x.Left - Left) < 0.01f);
            lines.Should().OnlyContain(x => x.Right <= Right + 0.01f, "the indented line has less room");
        }

        [Test]
        public void FirstLineIndent_WithJustify_TheFirstLineRunsFromTheIndentToTheEdge()
        {
            var lines = Lines(t =>
            {
                t.AlignJustify();
                t.FirstLineIndent(1, Unit.Centimetre);
                t.Span(Czech);
            });

            lines[0].Left.Should().BeApproximately(Left + 28.3465f, 0.01f);
            lines[1].Left.Should().BeApproximately(Left, 0.01f);

            // the first line ends where the right-aligned first line of the same indented text ends
            var reference = Lines(t =>
            {
                t.AlignRight();
                t.FirstLineIndent(1, Unit.Centimetre);
                t.Span(Czech);
            });
            reference[0].Text.Should().Be(lines[0].Text);
            lines[0].Glyphs[^1].X.Should().BeApproximately(reference[0].Glyphs[^1].X, 0.02f);
        }

        [Test]
        public void FirstLineIndent_RightToLeft_IndentsFromTheRightEdge()
        {
            var lines = Lines(t =>
            {
                t.FirstLineIndent(20);
                t.Span(Czech);
            }, rightToLeft: true);

            // the pen position after the last glyph includes its kerning, which the recorded advance does not: 0.5 pt
            lines[0].Right.Should().BeApproximately(Right - 20, 0.5f);
            lines[1].Right.Should().BeApproximately(Right, 0.5f);
            (lines[1].Right - lines[0].Right).Should().BeGreaterThan(19);
        }

        [Test]
        public void FirstLineIndent_NegativeValue_IsRefused()
        {
            var act = () => Create(t => t.FirstLineIndent(-1)).GeneratePdf();
            act.Should().Throw<ArgumentOutOfRangeException>();
        }

        [Test]
        public void ParagraphSpacing_AddsSpaceBetweenParagraphsOnly()
        {
            var tight = Lines(t => t.Span(Czech + "\n" + Czech));
            var spaced = Lines(t =>
            {
                t.ParagraphSpacing(12);
                t.Span(Czech + "\n" + Czech);
            });

            var linesPerParagraph = tight.Length / 2;
            var lineHeight = tight[1].Y - tight[0].Y;

            (spaced[1].Y - spaced[0].Y).Should().BeApproximately(lineHeight, 0.01);
            (spaced[linesPerParagraph].Y - spaced[linesPerParagraph - 1].Y).Should().BeApproximately(lineHeight + 12, 0.01);
        }

        #endregion

        #region ClampLines

        [Test]
        public void ClampLines_ShowsTheLimitAndEndsTheLastLineWithAnEllipsis()
        {
            var full = Lines(t => t.Span(Czech));
            var clamped = Lines(t =>
            {
                t.ClampLines(2);
                t.Span(Czech);
            });

            full.Length.Should().BeGreaterThan(2);
            clamped.Should().HaveCount(2);
            clamped[0].Text.Should().Be(full[0].Text);
            clamped[1].Text.Should().EndWith("…");
            clamped[1].Right.Should().BeLessThanOrEqualTo(Right + 0.01f, "the ellipsis fits into the line");
        }

        [Test]
        public void ClampLines_TextThatFits_HasNoEllipsis()
        {
            var lines = Lines(t =>
            {
                t.ClampLines(10);
                t.Span(Czech);
            });

            lines.Should().NotContain(x => x.Text.Contains('…'));
            string.Concat(lines.Select(x => x.Text)).Replace(" ", "").Should().Be(Czech.Replace(" ", ""));
        }

        [Test]
        public void ClampLines_CountsTheLinesOfAllParagraphs()
        {
            var full = Lines(t => t.Span("Krátký první odstavec.\n" + Czech + "\nTřetí odstavec."));
            var clamped = Lines(t =>
            {
                t.ClampLines(3);
                t.Span("Krátký první odstavec.\n" + Czech + "\nTřetí odstavec.");
            });

            clamped.Should().HaveCount(3);
            clamped[0].Text.Should().Be("Krátký první odstavec.");
            clamped[1].Text.Should().Be(full[1].Text);
            clamped[2].Text.Should().EndWith("…");
            clamped.Should().NotContain(x => x.Text.Contains("Třetí"));
        }

        [Test]
        public void ClampLines_AParagraphEndingAtTheLimitBeforeAnotherOne_GetsTheEllipsis()
        {
            var clamped = Lines(t =>
            {
                t.ClampLines(1);
                t.Span("První řádek.\nDruhý řádek.");
            });

            clamped.Should().HaveCount(1);
            clamped[0].Text.Should().Be("První řádek.…");
        }

        [Test]
        public void ClampLines_CustomEllipsis_IsUsed()
        {
            var clamped = Lines(t =>
            {
                t.ClampLines(1, " [dále]");
                t.Span(Czech);
            });

            clamped.Should().HaveCount(1);
            clamped[0].Text.Should().EndWith(" [dále]");
        }

        [Test]
        public void ClampLines_InATable_LimitsTheCellHeight_AndExtractsTheEllipsis()
        {
            var pdf = PdfWriterScope.GenerateWithLitoPdf(Document.Create(d => d.Page(page =>
            {
                page.Size(300, 300);
                page.Margin(10);
                page.Content().Table(table =>
                {
                    table.ColumnsDefinition(c =>
                    {
                        c.ConstantColumn(100);
                        c.RelativeColumn();
                    });

                    table.Cell().Text(t =>
                    {
                        t.ClampLines(2);
                        t.Span(Czech);
                    });
                    table.Cell().Text("Vedle");
                });
            })).WithMetadata(new DocumentMetadata { CreationDate = Date, ModifiedDate = Date }));

            using var document = PdfDocument.Open(pdf);
            var words = document.GetPage(1).GetWords().Select(x => x.Text).ToArray();
            words.Should().Contain(x => x.EndsWith('…'));
            words.Should().NotContain("lesu.");
        }

        [Test]
        public void ClampLines_ZeroLines_IsRefused()
        {
            var act = () => Create(t => t.ClampLines(0)).GeneratePdf();
            act.Should().Throw<ArgumentOutOfRangeException>();
        }

        [Test]
        public void ClampLines_AcrossPages_CountsTheLinesOfEveryPage()
        {
            var text = string.Join(" ", Enumerable.Range(1, 400).Select(i => "slovo" + i));

            var canvas = GlyphRecordingCanvas.Draw(Document.Create(d => d.Page(page =>
            {
                page.Size(220, 120);
                page.Margin(10);
                page.Content().Text(t =>
                {
                    t.ClampLines(12);
                    t.Span(text);
                });
            })));

            canvas.Lines.Should().HaveCount(12);
            canvas.Page.Should().BeGreaterThan(1);
            canvas.Lines[^1].Text.Should().EndWith("…");
        }

        #endregion
    }
}
