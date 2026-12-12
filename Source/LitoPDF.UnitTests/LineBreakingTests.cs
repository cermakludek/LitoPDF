using System.Collections.Generic;
using System.Linq;
using System.Text;
using AwesomeAssertions;
using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;
using LitoPDF.UnitTests.TestEngine;
using NUnit.Framework;

namespace LitoPDF.UnitTests
{
    /// <summary>
    /// The full UAX #14 line breaking (<see cref="LineBreaking"/>) in the text layout: the behaviour beyond the former
    /// subset (ideographs, brackets, quotation marks, spaces after an opening bracket) and what stays (spaces hang,
    /// emergency breaks, WrapAnywhere). The conformance suite is <see cref="LineBreakConformanceTests"/>.
    /// </summary>
    public class LineBreakingTests
    {
        /// <summary>The UTF-16 positions a line may break before.</summary>
        private static int[] Opportunities(string text)
        {
            var breaks = new byte[text.Length];
            LineBreaking.FindBreaks(text, breaks);
            return Enumerable.Range(0, text.Length).Where(i => breaks[i] != LineBreaking.NoBreak).ToArray();
        }

        [Test]
        public void Ideographs_BreakBetweenEveryCharacter()
        {
            Opportunities("日本語の文章").Should().Equal(1, 2, 3, 4, 5);
        }

        [Test]
        public void Ideographs_NoBreakBeforeClosingOrAfterOpeningPunctuation()
        {
            // 「 OP, 」 CL, 。 CL: no break after 「 (LB14), before 」 and 。 (LB13); between the ideographs and after 。
            Opportunities("「日本」。日").Should().Equal(2, 5);
        }

        [Test]
        public void SmallKana_IsANonStarter()
        {
            // ョ (CJ, resolved to NS by LB1): no break before it (LB21)
            Opportunities("チョコ").Should().Equal(2);
        }

        [Test]
        public void Thai_HasNoOpportunitiesWithoutSpaces()
        {
            // SA is resolved to AL (LB1 default): Thai words break only at spaces or by the emergency rule
            Opportunities("ภาษาไทย ภาษาไทย").Should().Equal(8);
        }

        [Test]
        public void Hangul_BreaksBetweenSyllables()
        {
            Opportunities("한국어").Should().Equal(1, 2);
        }

        [Test]
        public void EmojiZwjSequence_IsNotBroken()
        {
            // woman + ZWJ + laptop, then a space and a letter
            Opportunities("\U0001F469‍\U0001F4BB a").Should().Equal(6);
        }

        [Test]
        public void RegionalIndicators_BreakBetweenPairs()
        {
            // two flags (CZ, SK): a break only between the pairs (LB30a)
            Opportunities("\U0001F1E8\U0001F1FF\U0001F1F8\U0001F1F0").Should().Equal(4);
        }

        [TestCase("(abc)def", new int[0], TestName = "No break inside parentheses around a word part (LB30)")]
        [TestCase("abc (def)", new[] { 4 }, TestName = "Break before an opening bracket after a space")]
        [TestCase("( abc", new int[0], TestName = "No break after an opening bracket, even after spaces (LB14)")]
        [TestCase("abc )", new int[0], TestName = "No break before a closing bracket, even after spaces (LB13)")]
        [TestCase("abc !", new int[0], TestName = "No break before an exclamation mark (LB13)")]
        [TestCase("abc, def", new[] { 5 }, TestName = "No break before a comma (LB15d)")]
        [TestCase("1 000,50 Kč", new[] { 2, 9 }, TestName = "A number breaks only at spaces")]
        [TestCase("100 %", new[] { 4 }, TestName = "A space before a percent sign is an opportunity")]
        [TestCase("100%", new int[0], TestName = "No break before a percent sign (LB25)")]
        [TestCase("$(12.35)", new int[0], TestName = "No break inside a bracketed amount (LB25)")]
        [TestCase("e.g. abc", new[] { 5 }, TestName = "No break after a full stop inside an abbreviation (LB29)")]
        [TestCase("„slovo“ další", new[] { 8 }, TestName = "Czech quotation marks stay with their word (LB19, LB19a)")]
        [TestCase("\"abc\" def", new[] { 6 }, TestName = "Straight quotation marks stay with their word")]
        [TestCase("a…b", new[] { 2 }, TestName = "No break before an ellipsis, a break after it (LB22)")]
        [TestCase("abc– def", new int[0], TestName = "No break between an en dash and a no-break space (LB12a, Unicode 18)")]
        [TestCase("abc- def", new[] { 4 }, TestName = "A break between a hyphen-minus and a no-break space (LB12a)")]
        [TestCase("http://example.com/a/b", new[] { 7, 19, 21 }, TestName = "A URL breaks after solidi before letters")]
        [TestCase("a⁠b c", new[] { 4 }, TestName = "No break at a word joiner (LB11)")]
        [TestCase("a​b", new[] { 2 }, TestName = "A break after a zero width space (LB8)")]
        [TestCase("a­b", new[] { 2 }, TestName = "A break after a soft hyphen, not before it (LB21, HH since Unicode 18)")]
        [TestCase("abc—def", new[] { 3, 4 }, TestName = "Breaks around an em dash (B2)")]
        [TestCase("a——b", new[] { 1, 3 }, TestName = "No break inside a double em dash (LB17)")]
        public void Opportunities_FollowUax14(string text, int[] expected)
        {
            Opportunities(text).Should().Equal(expected);
        }

        [Test]
        public void SurrogatePairs_AreNeverSplit()
        {
            // two supplementary ideographs: a break only between them
            Opportunities("\U00020000\U00020001").Should().Equal(2);
        }

        [Test]
        public void CombiningMarks_StayWithTheirBase()
        {
            // e + combining acute, then an ideograph: no break before the mark
            Opportunities("é日").Should().Equal(2);
        }

        [Test]
        public void LongText_IsClassifiedInOnePass()
        {
            // longer than the stack buffer of the algorithm: the rented buffer gives the same opportunities
            var text = string.Concat(Enumerable.Repeat("slovo ", 100));
            Opportunities(text).Should().Equal(Enumerable.Range(1, 99).Select(i => i * 6));
        }

        private static IReadOnlyList<string> Lines(string text, float width, float fontSize = 10, System.Action<TextSpanDescriptor> style = null)
        {
            var pdf = RenderedPdf.Render(document => document.Page(page =>
            {
                page.Size(width + 20, 400);
                page.Margin(10);
                page.DefaultTextStyle(x => x.FontSize(fontSize));
                page.Content().Text(t =>
                {
                    var span = t.Span(text);
                    style?.Invoke(span);
                });
            }));

            return pdf.Pages.Single().Lines;
        }

        [Test]
        public void SpacesAfterAnOpeningBracket_AreNoOpportunity()
        {
            // "AAAA ( " fits, but a line may not end after "( " (LB14): the bracket starts the next line
            Lines("AAAA ( BBBBBBBB", 60).Should().Equal("AAAA", "( BBBBBBBB");
        }

        [Test]
        public void SpacesStillHangAtTheEndOfALine()
        {
            Lines("slovo dalšíslovo", 60).Should().Equal("slovo", "dalšíslovo");
        }

        [Test]
        public void WrapAnywhere_StillBreaksAnywhere()
        {
            var lines = Lines("ABCDEFGHIJ KLMNOPQRST", 40, style: x => x.WrapAnywhere());
            lines.Should().HaveCountGreaterThan(2);
            lines[0].Length.Should().BeGreaterThan(4);
        }

        [Test]
        public void BracketedSuffix_StaysWithItsWord()
        {
            // "osoba(y)" has no opportunity (LB30): it moves to the next line whole
            Lines("Odpovědná osoba(y)", 70).Should().Equal("Odpovědná", "osoba(y)");
        }
    }
}
