using System.Text;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using AwesomeAssertions.Execution;
using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.GoldenDocuments;
using LitoPDF.Infrastructure;
using LitoPDF.RegressionTests.Infrastructure;
using NUnit.Framework;
using UglyToad.PdfPig;

namespace LitoPDF.RegressionTests;

/// <summary>
/// Every golden document generated as a tagged PDF/A-3a with PDF/UA-1: generation succeeds with the semantic
/// calls the documents make, the output is byte-deterministic, the text is unchanged, the page count is that of the
/// untagged document, and the structure tree has the expected shape (one table per table however many pages it spans).
/// veraPDF checks PDF/UA-1, PDF/A-2a and 3a in scripts/validate-pdfs.ps1.
/// </summary>
[TestFixture]
[Category(GoldenCases.Category)]
public class TaggedPdfTests
{
    public static IEnumerable<TestCaseData> Documents() =>
        GoldenCatalog.All.Where(x => !x.Heavy).Select(x => new TestCaseData(x).SetArgDisplayNames(x.Name));

    private static byte[] Generate(GoldenDocument document) => new Accessible(document.Create()).GeneratePdf();

    [TestCaseSource(nameof(Documents))]
    public void PdfUA_IsDeterministic_AndKeepsTheText(GoldenDocument document)
    {
        var first = Generate(document);
        var second = Generate(document);
        first.AsSpan().SequenceEqual(second).Should().BeTrue($"'{document.Name}' as PDF/UA is byte-deterministic");

        var expectation = Expectation.ByName[document.Name];
        using var reader = PdfDocument.Open(first);
        var text = string.Join("\n", reader.GetPages().Select(page => string.Join(" ", page.GetWords().Select(w => w.Text))));
        var raw = Encoding.Latin1.GetString(first);

        using (new AssertionScope(document.Name))
        {
            reader.NumberOfPages.Should().Be(expectation.Pages);
            expectation.Texts.Where(x => !NormalizeSpaces(text).Contains(NormalizeSpaces(x), StringComparison.Ordinal))
                .Should().BeEmpty("tagging does not change the text");
            raw.Should().Contain("/MarkInfo <</Marked true>>").And.MatchRegex(@"/StructTreeRoot \d+ 0 R");
            // pages only: a transparency group form XObject with tagged content has a /StructParents of its own
            Regex.Matches(raw, @"/Type /Page\b[^\n]*/StructParents \d+").Count.Should().Be(expectation.Pages, "every page has tagged content");
        }
    }

    [Test]
    public void GridExport_IsOneTable_WithOneRowPerRecord()
    {
        var raw = Encoding.Latin1.GetString(Generate(GoldenCatalog.GridExport5000));

        Regex.Matches(raw, @"/S /Table\b").Count.Should().Be(1, "the table spans hundreds of pages but is one structure element");
        Regex.Matches(raw, @"/S /THead\b").Count.Should().Be(1, "the header repeated on every page is tagged once");
        Regex.Matches(raw, @"/S /TR\b").Count.Should().Be(5001);
        Regex.Matches(raw, @"/S /TH\b").Count.Should().Be(9);
        Regex.Matches(raw, @"/S /TD\b").Count.Should().Be(5000 * 9);
    }

    private static string NormalizeSpaces(string text) => string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>A golden document as PDF/A-3a with PDF/UA-1.</summary>
    private sealed class Accessible(IDocument inner) : IDocument
    {
        public DocumentMetadata GetMetadata()
        {
            var metadata = inner.GetMetadata();
            metadata.PdfConformance = PdfConformance.PdfA3a;
            metadata.Accessibility = PdfAccessibility.PdfUA1;
            metadata.Compression = PdfCompression.None;
            return metadata;
        }

        public void Compose(IDocumentContainer container) => inner.Compose(container);
    }
}
