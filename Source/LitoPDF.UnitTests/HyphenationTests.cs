using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.Infrastructure;
using LitoPDF.UnitTests.TestEngine;
using NUnit.Framework;

namespace LitoPDF.UnitTests
{
    /// <summary>
    /// Automatic hyphenation: Liang's algorithm over TeX patterns (<see cref="Hyphenation"/>), the built-in Polish and
    /// Slovak patterns of hyph-utf8, patterns registered by the application, and hyphenated lines in the layout.
    /// </summary>
    public class HyphenationTests
    {
        // the example patterns of Liang's thesis (Word Hy-phen-a-tion by Com-put-er, 1983) and the TeXbook, appendix H
        private const string LiangPatterns = "hy3ph he2n hena4 hen5at 1na n2at 1tio 2io o2n";

        [Test]
        public void Liang_ExamplePatterns_HyphenateTheExampleWord()
        {
            var set = HyphenationPatternSet.Parse(LiangPatterns, null, 2, 3);
            set.Show("hyphenation").Should().Be("hy-phen-ation");
        }

        [Test]
        public void Exceptions_OverrideThePatterns()
        {
            var set = HyphenationPatternSet.Parse(LiangPatterns, "hyphen-ation ta-ble", 2, 2);
            set.Show("hyphenation").Should().Be("hyphen-ation");
            set.Show("Table").Should().Be("Ta-ble");
        }

        [Test]
        public void MinimumLengths_AreHonoured()
        {
            var set = HyphenationPatternSet.Parse("1b 1c 1d 1e 1f", null, 2, 3);
            set.Show("abcdef").Should().Be("ab-c-def");
        }

        [Test]
        public void TexPatternFile_IsParsed()
        {
            const string tex = "% comment {}\n\\patterns{ % patterns\nhy3ph he2n hena4 hen5at\n1na n2at 1tio 2io o2n\n}\n\\hyphenation{ta-ble}\n";
            var set = HyphenationPatternSet.Parse(tex, null, 2, 2);
            set.PatternCount.Should().Be(9);
            set.Show("table").Should().Be("ta-ble");
        }

        [Test]
        public void BuiltInLanguages_AreSlovakAndPolish()
        {
            Hyphenation.BuiltInLanguages.Should().BeEquivalentTo("pl", "sk");
            Hyphenation.IsAvailable("sk").Should().BeTrue();
            Hyphenation.IsAvailable("sk-SK").Should().BeTrue();
            Hyphenation.IsAvailable("pl_PL").Should().BeTrue();
            Hyphenation.IsAvailable("xx-unknown").Should().BeFalse();
        }

        [TestCase("sk", "spravodajstvo", "spra-vo-daj-stvo")]
        [TestCase("sk", "Bratislava", "Bra-ti-slava")]
        [TestCase("pl", "Rzeczpospolita", "Rzecz-po-spo-li-ta")]
        [TestCase("pl", "przedsiębiorstwo", "przed-się-bior-stwo")]
        public void BuiltInPatterns_HyphenateWords(string language, string word, string expected)
        {
            Hyphenation.Resolve(language)!.Show(word).Should().Be(expected);
        }

        [Test]
        public void Hyphenate_WithUnknownLanguage_Throws()
        {
            var act = () => TextStyle.Default.Hyphenate("xx-none");
            act.Should().Throw<ArgumentException>().WithMessage("*RegisterPatterns*");
        }

        [Test]
        public void RegisterPatterns_MakesALanguageAvailable()
        {
            Hyphenation.RegisterPatterns("x-liang", LiangPatterns, leftMin: 2, rightMin: 3);
            Hyphenation.IsAvailable("x-liang").Should().BeTrue();
            Hyphenation.Resolve("x-liang")!.Show("hyphenation").Should().Be("hy-phen-ation");
        }

        [Test]
        public void RegisterPatterns_ValidatesItsArguments()
        {
            ((Action)(() => Hyphenation.RegisterPatterns("", LiangPatterns))).Should().Throw<ArgumentException>();
            ((Action)(() => Hyphenation.RegisterPatterns("x-a", LiangPatterns, leftMin: 0))).Should().Throw<ArgumentOutOfRangeException>();
            ((Action)(() => Hyphenation.RegisterPatterns("x-a", "% only a comment"))).Should().Throw<FormatException>();
        }

        private static RenderedPdf Render(string text, float width, string language, string before = null)
        {
            return RenderedPdf.Render(document => document.Page(page =>
            {
                page.Size(width + 20, 600);
                page.Margin(10);
                page.DefaultTextStyle(x => x.FontSize(10));
                page.Content().Column(column =>
                {
                    if (before != null)
                        column.Item().Text(before);

                    column.Item().Text(t => t.Span(text).Hyphenate(language));
                });
            }));
        }

        private const string SlovakText = "Spravodajstvo Slovenskej republiky informuje";

        [Test]
        public void HyphenatedText_BreaksInsideWords_WithAHyphen()
        {
            // a hyphen drawn earlier gives the hyphen glyph its text, so the drawn hyphens can be read back
            var lines = Render(SlovakText, 70, "sk", before: "a-b").Pages.Single().Lines.Skip(1).ToList();

            lines.Should().HaveCountGreaterThan(2);
            lines.Take(lines.Count - 1).Should().Contain(line => line.EndsWith("-"));
            string.Concat(lines.Select(line => line.TrimEnd('-') + (line.EndsWith("-") ? "" : " ")))
                .TrimEnd().Should().Be(SlovakText);
        }

        [Test]
        public void HyphenatedText_DoesNotPutTheHyphenIntoTheText()
        {
            // without a real hyphen in the document the drawn hyphen glyph maps to no characters: copied text reads the
            // words whole
            var pdf = Render(SlovakText, 70, "sk");
            var text = string.Join(" ", pdf.Pages.Single().Lines);

            text.Should().NotContain("-");
            text.Replace(" ", "").Should().Be(SlovakText.Replace(" ", ""));
        }

        [Test]
        public void WithoutHyphenation_LongWordsMoveWhole()
        {
            var lines = Render(SlovakText, 70, null).Pages.Single().Lines;
            lines.Should().Equal("Spravodajstvo", "Slovenskej", "republiky", "informuje");
        }

        [Test]
        public void Hyphenation_LeavesWordsWithSoftHyphensAndNumbersAlone()
        {
            // "Bra­tislava" breaks only at its soft hyphen; "ABC123defghijk" touches a digit
            var lines = Render("Bra­tislava ABC123defghijk", 40, "sk", before: "a-b").Pages.Single().Lines.Skip(1).ToList();
            lines[0].Should().Be("Bra-");
            lines[1].Should().Be("tislava");
        }

        [Test]
        public void Hyphenation_CanBeTurnedOffForASpan()
        {
            var pdf = RenderedPdf.Render(document => document.Page(page =>
            {
                page.Size(90, 600);
                page.Margin(10);
                page.DefaultTextStyle(x => x.FontSize(10).Hyphenate("sk"));
                page.Content().Text(t => t.Span(SlovakText).Hyphenate(null));
            }));

            pdf.Pages.Single().Lines.Should().Equal("Spravodajstvo", "Slovenskej", "republiky", "informuje");
        }
    }
}
