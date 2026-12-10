using AwesomeAssertions;
using AwesomeAssertions.Execution;
using LitoPDF.GoldenDocuments;
using LitoPDF.RegressionTests.Infrastructure;
using NUnit.Framework;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Actions;
using UglyToad.PdfPig.Annotations;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Parser.Parts;
using UglyToad.PdfPig.Tokens;

namespace LitoPDF.RegressionTests;

/// <summary>
/// The PDF of every golden document read back with PdfPig: page count and size, extractable text on every page
/// that equals the source text including diacritics (ToUnicode maps), embedded fonts, text inside the page,
/// link annotations, and a correct "Strana X z Y" footer on each page.
/// </summary>
[TestFixture]
[Category(GoldenCases.Category)]
public class StructureTests
{
    private const double SizeTolerance = 0.5;

    [TestCaseSource(typeof(GoldenCases), nameof(GoldenCases.All))]
    public void PdfStructure(GoldenDocument document)
    {
        using var pdf = PdfDocument.Open(GoldenCases.Pdf(document));
        var pages = pdf.GetPages().Select(page => new PageText(page)).ToList();
        Expectation.ByName.TryGetValue(document.Name, out var expectation);

        using (new AssertionScope(document.Name))
        {
            pages.Should().NotBeEmpty();
            pages.Where(x => x.Words.Count == 0).Select(x => x.Number).Should().BeEmpty("every page has extractable text");
            FontsWithoutEmbeddedProgram(pdf).Should().BeEmpty("every font is embedded");
            WordsOutsideThePage(pages).Should().BeEmpty("no text runs off the page");

            if (expectation == null)
            {
                TestContext.Out.WriteLine($"No specific expectations of '{document.Name}', only the generic checks ran.");
                return;
            }

            pages.Count.Should().Be(expectation.Pages, "the page count");
            pages.Where(x => Math.Abs(x.Width - expectation.Size.Width) > SizeTolerance || Math.Abs(x.Height - expectation.Size.Height) > SizeTolerance)
                .Select(x => $"page {x.Number}: {x.Width} × {x.Height}")
                .Should().BeEmpty($"every page is {expectation.Size.Width} × {expectation.Size.Height} pt");

            var allText = string.Join("\n", pages.Select(x => x.Text));
            expectation.Texts.Where(text => !allText.Contains(text, StringComparison.Ordinal))
                .Should().BeEmpty("the text extracted from the PDF equals the source text, diacritics included");

            if (expectation.PageXOfY)
            {
                pages.Where(x => x.Lines[^1] != $"Strana {x.Number} z {pages.Count}")
                    .Select(x => $"page {x.Number}: '{x.Lines[^1]}'")
                    .Should().BeEmpty("the last line of every page is 'Strana X z Y'");
            }

            var links = pdf.GetPages()
                .SelectMany(x => x.GetAnnotations())
                .Where(x => x.Type == AnnotationType.Link)
                .Select(x => (x.Action as UriAction)?.Uri ?? x.Action?.Type.ToString() ?? "(no action)")
                .ToList();
            links.Should().BeEquivalentTo(expectation.Links ?? [], "the link annotations of the document");
        }

        expectation?.Extra?.Invoke(pdf);
    }

    /// <summary>Lines of words with the same baseline, top to bottom, words left to right.</summary>
    private sealed class PageText
    {
        public PageText(Page page)
        {
            Number = page.Number;
            Width = page.Width;
            Height = page.Height;
            Words = page.GetWords().ToList();
            Lines = Words
                .GroupBy(x => Math.Round(x.Letters[0].StartBaseLine.Y, 0))
                .OrderByDescending(x => x.Key)
                .Select(x => string.Join(" ", x.OrderBy(w => w.BoundingBox.Left).Select(w => w.Text)))
                .ToList();
        }

        public int Number { get; }
        public double Width { get; }
        public double Height { get; }
        public IReadOnlyList<Word> Words { get; }
        public IReadOnlyList<string> Lines { get; }
        public string Text => string.Join("\n", Lines);
    }

    private static IEnumerable<string> WordsOutsideThePage(IEnumerable<PageText> pages) => pages.SelectMany(page => page.Words
        .Where(w => w.BoundingBox.Left < -SizeTolerance || w.BoundingBox.Right > page.Width + SizeTolerance ||
                    w.BoundingBox.Bottom < -SizeTolerance || w.BoundingBox.Top > page.Height + SizeTolerance)
        .Select(w => $"page {page.Number}: '{w.Text}' at {w.BoundingBox}"));

    /// <summary>
    /// Fonts (by resource name and base font) whose descriptor has no font program (FontFile, FontFile2 or FontFile3).
    /// For a Type0 font the descriptor of its descendant CID font is checked; Type3 fonts carry their glyphs inline.
    /// </summary>
    private static IEnumerable<string> FontsWithoutEmbeddedProgram(PdfDocument pdf)
    {
        var scanner = pdf.Structure.TokenScanner;
        var missing = new SortedSet<string>(StringComparer.Ordinal);
        var checkedFonts = new HashSet<IndirectReferenceToken>();

        foreach (var page in pdf.GetPages())
        {
            if (!page.Dictionary.TryGet(NameToken.Resources, scanner, out DictionaryToken? resources) || resources == null ||
                !resources.TryGet(NameToken.Font, scanner, out DictionaryToken? fonts) || fonts == null)
                continue;

            foreach (var (resourceName, fontToken) in fonts.Data)
            {
                if (fontToken is IndirectReferenceToken reference && !checkedFonts.Add(reference))
                    continue;

                var font = DirectObjectFinder.Get<DictionaryToken>(fontToken, scanner)!;
                var subtype = NameValue(font, NameToken.Subtype);
                if (subtype == NameToken.Type3.Data)
                    continue;

                var described = font;
                if (subtype == NameToken.Type0.Data)
                {
                    var descendants = DirectObjectFinder.Get<ArrayToken>(font.Data[NameToken.DescendantFonts.Data], scanner)!;
                    described = DirectObjectFinder.Get<DictionaryToken>(descendants.Data[0], scanner)!;
                }

                var embedded = described.TryGet(NameToken.FontDescriptor, scanner, out DictionaryToken? descriptor) && descriptor != null &&
                               (descriptor.ContainsKey(NameToken.FontFile) || descriptor.ContainsKey(NameToken.FontFile2) ||
                                descriptor.ContainsKey(NameToken.FontFile3));
                if (!embedded)
                {
                    var baseFont = NameValue(font, NameToken.BaseFont);
                    missing.Add($"{resourceName} ({subtype} {baseFont})");
                }
            }
        }

        return missing;
    }

    private static string NameValue(DictionaryToken dictionary, NameToken key) =>
        dictionary.Data.TryGetValue(key.Data, out var token) && token is NameToken name ? name.Data : "?";
}
