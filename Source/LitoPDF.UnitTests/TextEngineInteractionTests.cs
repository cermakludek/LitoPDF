#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.Infrastructure;
using LitoPDF.UnitTests.Bidi;
using LitoPDF.UnitTests.Pdf;
using LitoPDF.UnitTests.TestEngine;
using NUnit.Framework;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace LitoPDF.UnitTests
{
    /// <summary>
    /// The text engine's features working together: justification of bidirectional text (space spread in visual order after
    /// rule L2), line clamping of right-to-left text, justified hyphenated lines, one <c>/ActualText</c> per run whatever
    /// asks for it (right to left, shared glyphs, break hyphens), the shaping cache keyed by direction, and the automatic
    /// font fallback with OpenType features. The page is 300 pt wide with a 20 pt margin: lines run from X = 20 to X = 280.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class TextEngineInteractionTests
    {
        private const float Left = 20, Right = 280;

        // Source Sans 3 (Resources/Fonts) has small capitals (smcp, c2sc), which Lato lacks
        private const string SmallCapsFamily = "LitoPDF Interaction Test Sans";

        private const string HebrewParagraph =
            "החשבונית נשלחה ללקוח ביום שני בבוקר, והתשלום התקבל אחרי שבוע ימים בלבד, כפי שסוכם בחוזה החדש שנחתם בחודש שעבר בין הצדדים.";

        private const string MixedParagraph =
            "Zákazník napsal שלום עולם a pak مرحبا بالعالم v dopise ze dne 12. 3. 2026, který přišel s fakturou a s poděkováním za spolupráci.";

        private const string RightToLeftWithLatin =
            "החשבונית INV-2026 נשלחה ל-Alfaris בסך 1,250.50 ש״ח, והלקוח Contoso אישר את קבלתה ביום שני בבוקר לפני הפגישה.";

        private const string Polish =
            "Rzeczpospolita Polska jest demokratycznym państwem prawnym, urzeczywistniającym zasady sprawiedliwości społecznej.";

        private static readonly DateTime Date = new(2026, 12, 10, 13, 5, 9, DateTimeKind.Utc);

        [OneTimeSetUp]
        public void RegisterFont()
        {
            using var stream = File.OpenRead(Path.Combine(TestContext.CurrentContext.TestDirectory, "Resources", "Fonts", "SourceSans3-Regular.otf"));
            FontManager.RegisterFontWithCustomName(SmallCapsFamily, stream);
        }

        private static IDocument Create(Action<TextDescriptor> text, bool rightToLeft = false, DocumentMetadata? metadata = null) =>
            Document.Create(d => d.Page(page =>
            {
                page.Size(300, 800);
                page.Margin(20);
                page.DefaultTextStyle(x => x.FontSize(11));

                if (rightToLeft)
                    page.ContentFromRightToLeft();

                page.Content().Text(text);
            })).WithMetadata(metadata ?? new DocumentMetadata
            {
                CreationDate = Date,
                ModifiedDate = Date,
                Settings = BidiPdf.Settings()
            });

        /// <summary>
        /// The drawn lines, top to bottom, each in its order of X. Glyphs are grouped by baseline with a tolerance: Arabic
        /// and Hebrew marks are placed above or below the baseline of their letter.
        /// </summary>
        private static RecordedLine[] Lines(Action<TextDescriptor> text, bool rightToLeft = false)
        {
            var lines = new List<List<RecordedGlyph>>();

            foreach (var glyph in GlyphRecordingCanvas.Draw(Create(text, rightToLeft)).Glyphs.OrderBy(x => x.Page).ThenBy(x => x.Y))
            {
                var current = lines.Count > 0 ? lines[^1] : null;

                if (current == null || current[0].Page != glyph.Page || glyph.Y - current[0].Y > 6)
                    lines.Add(current = new List<RecordedGlyph>());

                current.Add(glyph);
            }

            return lines.Select(x => new RecordedLine(x[0].Page, x[0].Y, x.OrderBy(g => g.X).ToList())).ToArray();
        }

        private static byte[] Pdf(Action<TextDescriptor> text, bool rightToLeft = false, Action<DocumentMetadata>? metadata = null)
        {
            var meta = new DocumentMetadata { CreationDate = Date, ModifiedDate = Date, Settings = BidiPdf.Settings(), Title = "text engine", Language = "cs-CZ" };
            metadata?.Invoke(meta);
            return PdfWriterScope.GenerateWithLitoPdf(Create(text, rightToLeft, meta));
        }

        /// <summary>The glyphs of a line, left to right, do not overlap: every one starts at or after the end of the one before.</summary>
        private static void ShouldNotOverlap(RecordedLine line)
        {
            var glyphs = line.Glyphs.Where(x => x.Advance > 0).ToList();

            for (var i = 1; i < glyphs.Count; i++)
                glyphs[i].X.Should().BeGreaterThanOrEqualTo(glyphs[i - 1].X + glyphs[i - 1].Advance - 1.2f, $"glyph {i} of '{line.Text}'");
        }

        private static void ShouldReachBothEdges(RecordedLine line)
        {
            var visible = line.Glyphs.Where(x => x.Characters != " ").ToList();
            visible.Min(x => x.X).Should().BeApproximately(Left, 1.5f, line.Text);
            visible.Max(x => x.Right).Should().BeApproximately(Right, 1.5f, line.Text);
        }

        #region Justify and bidi

        [Test]
        public void JustifiedRightToLeftParagraph_ReachesBothEdges_InVisualOrder()
        {
            var lines = Lines(t =>
            {
                t.AlignJustify();
                t.Span(HebrewParagraph);
            }, rightToLeft: true);

            lines.Length.Should().BeGreaterThan(2);

            foreach (var line in lines[..^1])
            {
                ShouldReachBothEdges(line);
                ShouldNotOverlap(line);
            }

            // the last line keeps the start alignment of a right-to-left paragraph: the right edge
            var last = lines[^1].Glyphs.Where(x => x.Characters != " ").ToList();
            last.Max(x => x.Right).Should().BeApproximately(Right, 1.5f);
            last.Min(x => x.X).Should().BeGreaterThan(Left + 5);
        }

        [Test]
        public void JustifiedRightToLeftParagraph_WidensTheSpacesBetweenWords_NotTheLetters()
        {
            var plain = Lines(t => t.Span(HebrewParagraph), rightToLeft: true);
            var justified = Lines(t =>
            {
                t.AlignJustify();
                t.Span(HebrewParagraph);
            }, rightToLeft: true);

            justified.Select(x => x.Text).Should().Equal(plain.Select(x => x.Text), "justification does not change the line breaks");

            // inside a word (no space between two neighbouring glyphs) the distance stays the same
            var original = plain[0].Glyphs;
            var widened = justified[0].Glyphs;

            for (var i = 1; i < original.Count; i++)
            {
                if (original[i].Characters == " " || original[i - 1].Characters == " ")
                    continue;

                (widened[i].X - widened[i - 1].X).Should().BeApproximately(original[i].X - original[i - 1].X, 0.02f);
            }
        }

        [Test]
        public void JustifiedMixedParagraph_ReachesBothEdges_AndExtractsInLogicalOrder()
        {
            var lines = Lines(t =>
            {
                t.AlignJustify();
                t.Span(MixedParagraph);
            });

            lines.Length.Should().BeGreaterThan(2);

            foreach (var line in lines[..^1])
            {
                ShouldReachBothEdges(line);
                ShouldNotOverlap(line);
            }

            var pdf = Pdf(t =>
            {
                t.AlignJustify();
                t.Span(MixedParagraph);
            });

            NoSpaces(BidiPdf.LogicalText(pdf)).Should().Be(NoSpaces(MixedParagraph), "spaces at line ends hang and are not drawn (rule L1)");
        }

        [Test]
        public void JustifiedRightToLeftParagraphWithLatin_ReachesBothEdges_AndKeepsTheLatinRunsInOrder()
        {
            var lines = Lines(t =>
            {
                t.AlignJustify();
                t.Span(RightToLeftWithLatin);
            }, rightToLeft: true);

            lines.Length.Should().BeGreaterThan(1);

            foreach (var line in lines[..^1])
            {
                ShouldReachBothEdges(line);
                ShouldNotOverlap(line);
            }

            // a left-to-right run keeps its reading order inside the justified line
            var all = lines.SelectMany(x => x.Glyphs).ToList();
            all.First(x => x.Characters == "I").X.Should().BeLessThan(all.First(x => x.Characters == "V").X);
            all.First(x => x.Characters == "C").X.Should().BeLessThan(all.First(x => x.Characters == "t").X);

            var pdf = Pdf(t =>
            {
                t.AlignJustify();
                t.Span(RightToLeftWithLatin);
            }, rightToLeft: true);

            NoSpaces(BidiPdf.LogicalText(pdf)).Should().Be(NoSpaces(RightToLeftWithLatin), "spaces at line ends hang and are not drawn (rule L1)");
        }

        [Test]
        public void FirstLineIndent_OfABidiRightToLeftParagraph_IsAtTheRightEdge()
        {
            var lines = Lines(t =>
            {
                t.AlignJustify();
                t.FirstLineIndent(30);
                t.Span(HebrewParagraph);
            }, rightToLeft: true);

            var first = lines[0].Glyphs.Where(x => x.Characters != " ").ToList();
            first.Max(x => x.Right).Should().BeApproximately(Right - 30, 1.5f);
            first.Min(x => x.X).Should().BeApproximately(Left, 1.5f);

            ShouldReachBothEdges(lines[1]);
        }

        #endregion

        #region Clamp and bidi

        [Test]
        public void ClampedRightToLeftText_EndsWithTheEllipsisAtItsLogicalEnd_TheLeft()
        {
            var lines = Lines(t =>
            {
                t.ClampLines(2);
                t.Span(HebrewParagraph);
            }, rightToLeft: true);

            lines.Should().HaveCount(2);

            var last = lines[1].Glyphs.Where(x => x.Characters != " ").ToList();
            last.MinBy(x => x.X)!.Characters.Should().Be("…", "the logical end of a right-to-left line is its left end");
            last.Max(x => x.Right).Should().BeApproximately(Right, 1.5f);
            ShouldNotOverlap(lines[1]);

            var pdf = Pdf(t =>
            {
                t.ClampLines(2);
                t.Span(HebrewParagraph);
            }, rightToLeft: true);

            BidiPdf.LogicalText(pdf).Should().EndWith("…");
        }

        [Test]
        public void ClampedJustifiedMixedText_JustifiesTheLinesBeforeTheClampedOne()
        {
            var lines = Lines(t =>
            {
                t.AlignJustify();
                t.ClampLines(2);
                t.Span(MixedParagraph);
            });

            lines.Should().HaveCount(2);
            ShouldReachBothEdges(lines[0]);
            lines[1].Glyphs.MaxBy(x => x.X)!.Characters.Should().Be("…");
        }

        #endregion

        #region Extraction across lines of bidi text

        private const string ArabicParagraph =
            "تم استلام الطلب رقم ١١٨ من شركة Alfaris s.r.o. بتاريخ 15/12/2026، والمبلغ 3400 CZK، وسيتم شحن البضاعة خلال أسبوع واحد بعد تأكيد الدفع من قسم المحاسبة.";

        [TestCase(HebrewParagraph, true, false)]
        [TestCase(HebrewParagraph, true, true)]
        [TestCase(ArabicParagraph, true, false)]
        [TestCase(RightToLeftWithLatin, true, true)]
        [TestCase(MixedParagraph, false, false)]
        [TestCase(MixedParagraph, false, true)]
        public void MultiLineBidiText_ExtractsWithASeparatorBetweenLines(string text, bool rightToLeft, bool justify)
        {
            var pdf = Pdf(t =>
            {
                if (justify)
                    t.AlignJustify();

                t.Span(text);
            }, rightToLeft, m => m.Accessibility = PdfAccessibility.PdfUA1);

            Lines(t => t.Span(text), rightToLeft).Length.Should().BeGreaterThan(1, "the text has several lines");

            // an extractor that honours ActualText and reads in content order, without any line detection
            Words(BidiPdf.LogicalText(pdf)).Should().Equal(Words(text), "no word of a line is merged with the first word of the next");

            using var document = PdfDocument.Open(pdf);
            var page = document.GetPage(1);

            // PdfPig's content-order extractor (glyph text through ToUnicode, in content-stream order, no ActualText): the
            // same words; Arabic only by count, because Noto Sans Arabic draws the dots of some letters as glyphs of their
            // own (the base glyph of "ش" is that of "س"), which only the run's ActualText restores
            var contentOrder = Words(ContentOrderTextExtractor.GetText(page));

            if (text == ArabicParagraph)
                contentOrder.Should().HaveCount(Words(text).Length);
            else
                contentOrder.Should().Equal(Words(text));

            // PdfPig's word extraction: no word spans two lines
            foreach (var word in page.GetWords())
                word.Letters.Select(x => Math.Round(x.StartBaseLine.Y)).Distinct().Should().HaveCount(1, word.Text);
        }

        [Test]
        public void HangingSpaces_TakeNoRoom()
        {
            // the drawn line-end spaces are beyond the visual end of the line: the visible glyphs stay where they were
            var lines = Lines(t => t.Span(HebrewParagraph), rightToLeft: true);

            foreach (var line in lines[..^1])
            {
                var visible = line.Glyphs.Where(x => x.Characters != " ").ToList();
                visible.Max(x => x.Right).Should().BeApproximately(Right, 1.5f);
                line.Glyphs.Where(x => x.Characters == " ").Min(x => x.X).Should().BeLessThan(visible.Min(x => x.X), "the hanging space is at the left end");
            }
        }

        private static string[] Words(string text) => text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

        #endregion

        #region Line breaking across pieces of a span

        [Test]
        public void ANumberSplitByFont_BreaksAsOneNumber()
        {
            // Noto Sans Arabic has digits but no '/': the date is drawn as "15" (Arabic font) and "/12/2026" (Lato), and the
            // line must not break after "15/" (UAX #14 LB25 needs the digits before the slash, which are in the other piece)
            const string arabic = "تم استلام الطلب رقم ١١٨ من شركة Alfaris s.r.o. بتاريخ 15/12/2026، والمبلغ 3400 CZK، وسيتم شحن البضاعة خلال أسبوع واحد.";

            var document = Document.Create(d => d.Page(page =>
            {
                page.Size(400, 400);
                page.Margin(10);
                page.DefaultTextStyle(x => x.FontSize(10.5f));
                page.Content().Width(288).ContentFromRightToLeft().Text(arabic);
            })).WithMetadata(new DocumentMetadata { CreationDate = Date, ModifiedDate = Date, Settings = BidiPdf.Settings() });

            var glyphs = GlyphRecordingCanvas.Draw(document).Glyphs;
            var five = glyphs.Single(x => x.Characters == "5");
            var six = glyphs.Single(x => x.Characters == "6");

            five.Style!.FontFamily.Should().NotBe(glyphs.First(x => x.Characters == "/").Style!.FontFamily, "the date is split by font");
            six.Y.Should().BeApproximately(five.Y, 0.01f, "15/12/2026 stays on one line");
        }

        #endregion

        #region Hyphenation and justify

        [Test]
        public void HyphenatedLines_AreJustified_AndTheHyphenIsNotText()
        {
            // a real hyphen-minus in the text gives the hyphen glyph the ToUnicode text "-"
            const string text = "Faktura ABC-123: " + Polish;

            Action<TextDescriptor> content = t =>
            {
                t.AlignJustify();
                t.Span(text).Hyphenate("pl");
            };

            var lines = Lines(content);
            var hyphenated = lines[..^1].Where(x => x.Glyphs[^1].Characters.Length == 0).ToList();
            hyphenated.Should().NotBeEmpty("narrow lines of long Polish words break at hyphenation points");

            foreach (var line in lines[..^1])
                ShouldReachBothEdges(line);

            var pdf = Pdf(content);
            var extracted = BidiPdf.LogicalText(pdf);

            extracted.Replace(" ", "").Should().Be(text.Replace(" ", ""), "only the real hyphen of ABC-123 is text");

            // every hyphenated run carries its text without the hyphen
            using var document = PdfDocument.Open(pdf);
            var actualTexts = ActualTexts(document.GetPage(1)).ToList();
            actualTexts.Should().HaveCount(hyphenated.Count);
            actualTexts.Should().OnlyContain(x => !x.EndsWith("-") && x.Length > 0);
        }

        #endregion

        #region ActualText and ToUnicode

        [Test]
        public void RightToLeftRunWithSharedGlyphs_GetsOneActualText_NotNested()
        {
            // RLO makes the Latin letters a right-to-left run, and all small capitals draw "a" and "A" with one glyph:
            // both ask for a replacement text, which is written once
            var pdf = Pdf(t =>
            {
                t.Span("Ref. ");
                t.Span("‮aA bB‬").FontFamily(SmallCapsFamily).AllSmallCaps();
                t.Span(" konec");
            }, metadata: m => m.Accessibility = PdfAccessibility.PdfUA1);

            using var document = PdfDocument.Open(pdf);
            var page = document.GetPage(1);

            ShouldNotNestActualText(page.GetMarkedContents());
            ActualTexts(page).Should().Equal("aA bB");
            BidiPdf.LogicalText(pdf).Should().Be("Ref. aA bB konec");
        }

        [Test]
        public void TaggedJustifiedBidiText_NestsNoActualText()
        {
            var pdf = Pdf(t =>
            {
                t.AlignJustify();
                t.Span(MixedParagraph).Ligatures();
                t.Span(" office (" + "שלום" + ") ").FontFamily(SmallCapsFamily).AllSmallCaps();
            }, metadata: m => m.Accessibility = PdfAccessibility.PdfUA1);

            using var document = PdfDocument.Open(pdf);
            ShouldNotNestActualText(document.GetPage(1).GetMarkedContents());
        }

        [Test]
        public void MirroredBracketAndLigature_KeepOneToUnicodeTextPerGlyph()
        {
            // a ligature "ffi" in left-to-right text and a mirrored bracket in a right-to-left run: the left-to-right text
            // extracts through ToUnicode alone (no ActualText), so its glyphs must map to their own characters
            var pdf = Pdf(t =>
            {
                t.Span("(שלום) ").Ligatures();
                t.Span("office (x) end").Ligatures();
            });

            using var document = PdfDocument.Open(pdf);
            var page = document.GetPage(1);
            var latin = string.Concat(page.Letters.Select(x => x.Value)).Replace(" ", "");

            latin.Should().Contain("office(x)end");
            page.Letters.Should().Contain(x => x.Value == "ffi", "the ligature glyph maps to its three letters");
            BidiPdf.LogicalText(pdf).Should().Be("(שלום) office (x) end");
        }

        private static IEnumerable<string> ActualTexts(Page page)
        {
            foreach (var element in page.GetMarkedContents())
            {
                foreach (var text in Collect(element))
                    yield return text;
            }

            static IEnumerable<string> Collect(MarkedContentElement element)
            {
                if (element.ActualText != null)
                    yield return element.ActualText;

                foreach (var text in element.Children.SelectMany(Collect))
                    yield return text;
            }
        }

        private static void ShouldNotNestActualText(IEnumerable<MarkedContentElement> elements, bool insideActualText = false)
        {
            foreach (var element in elements)
            {
                var has = element.ActualText != null;
                (insideActualText && has).Should().BeFalse("an /ActualText span is never inside another one");
                ShouldNotNestActualText(element.Children, insideActualText || has);
            }
        }

        #endregion

        #region Shaping cache

        [Test]
        public void ShapingCache_KeepsLeftToRightAndRightToLeftResultsApart()
        {
            var shaper = FontManager.MakeDocumentSpecific().ToTextShaper(TextStyle.Default.ApplyGlobalStyle());

            // three sightings each: the second admits a text to the cache
            for (var i = 0; i < 3; i++)
            {
                shaper.Shape("abc", TextDirection.RightToLeft).Direction.Should().Be(HarfBuzzSharp.Direction.RightToLeft);
                shaper.Shape("abc").Direction.Should().Be(HarfBuzzSharp.Direction.LeftToRight);
                shaper.Shape("abc", TextDirection.LeftToRight).Direction.Should().Be(HarfBuzzSharp.Direction.LeftToRight);
            }

            shaper.Shape("abc", TextDirection.RightToLeft).Should().BeSameAs(shaper.Shape("abc", TextDirection.RightToLeft), "the right-to-left result is cached");
            shaper.Shape("abc").Should().NotBeSameAs(shaper.Shape("abc", TextDirection.RightToLeft));
        }

        [Test]
        public void RepeatedTextInBothDirections_IsDrawnInBothDirections()
        {
            // the same text and style, plain (left to right) and inside a right-to-left override, three times each
            var lines = Lines(t =>
            {
                for (var i = 0; i < 3; i++)
                {
                    t.Line("abc");
                    t.Line("‮abc‬");
                }
            });

            lines.Should().HaveCount(6);

            for (var i = 0; i < 6; i++)
            {
                var text = string.Concat(lines[i].Glyphs.Where(x => x.Characters.Length > 0).Select(x => x.Characters));
                text.Should().Be(i % 2 == 0 ? "abc" : "cba", $"line {i}");
            }
        }

        [Test]
        public void ShapingCache_KeepsFeatureResultsApart()
        {
            var lines = Lines(t =>
            {
                for (var i = 0; i < 3; i++)
                {
                    t.Line("office").Ligatures();
                    t.Line("office");
                }
            });

            for (var i = 0; i < 6; i++)
                lines[i].Glyphs.Count.Should().Be(i % 2 == 0 ? 4 : 6, $"line {i}: ligatures 'ffi' only where asked for");
        }

        #endregion

        #region Font fallback and features

        [Test]
        public void AutomaticFallback_KeepsTheOpenTypeFeaturesAndTheHyphenationOfTheText()
        {
            var canvas = GlyphRecordingCanvas.Draw(Create(t =>
            {
                for (var i = 0; i < 3; i++)
                    t.Line("office שלום office").Ligatures().Hyphenate("pl");
            }));

            var hebrew = canvas.Glyphs.Where(x => x.Characters.Length > 0 && x.Characters[0] is >= '֐' and <= '׿').ToList();
            hebrew.Should().NotBeEmpty();
            hebrew.Should().OnlyContain(x => x.Style!.FontFamily == BidiPdf.HebrewFamily, "Lato has no Hebrew: the registered Noto Sans Hebrew draws it");
            hebrew.Should().OnlyContain(x => x.Style!.FontFeatures != null && x.Style.HyphenationLanguage == "pl", "the fallback piece keeps the style of its span");

            canvas.Glyphs.Count(x => x.Characters == "ffi").Should().Be(6, "both Latin words of every line have the ligature");
        }

        #endregion

        private static string NoSpaces(string text) => text.Replace(" ", "");
    }
}
