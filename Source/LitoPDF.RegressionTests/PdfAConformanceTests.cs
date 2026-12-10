using System.Text;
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
/// Golden documents generated as PDF/A-3u (WI-07355): the text read back with PdfPig equals the source text (Czech,
/// Polish, Slovak), the XMP identification is there, and the output is byte-deterministic. veraPDF checks every golden
/// document at every PDF/A level in scripts/validate-pdfs.ps1.
/// </summary>
[TestFixture]
[Category(GoldenCases.Category)]
public class PdfAConformanceTests
{
    public static IEnumerable<TestCaseData> Documents() =>
        new[] { GoldenCatalog.Multilingual, GoldenCatalog.InvoiceRequest, GoldenCatalog.LeaveRequest, GoldenCatalog.AcceptanceProtocol, GoldenCatalog.Small }
            .Select(x => new TestCaseData(x).SetArgDisplayNames(x.Name));

    [TestCaseSource(nameof(Documents))]
    public void PdfA3u_TextEqualsTheSource(GoldenDocument document)
    {
        var pdf = new WithConformance(document.Create(), PdfConformance.PdfA3u).GeneratePdf();
        var expectation = Expectation.ByName[document.Name];

        using var reader = PdfDocument.Open(pdf);
        var text = string.Join("\n", reader.GetPages().Select(page => string.Join(" ", page.GetWords().Select(w => w.Text))));
        var raw = Encoding.UTF8.GetString(pdf);

        using (new AssertionScope(document.Name))
        {
            reader.NumberOfPages.Should().Be(expectation.Pages);
            expectation.Texts.Where(x => !NormalizeSpaces(text).Contains(NormalizeSpaces(x), StringComparison.Ordinal))
                .Should().BeEmpty("the text extracted from the PDF/A-3u file equals the source text, diacritics included");
            raw.Should().Contain("<pdfaid:part>3</pdfaid:part>").And.Contain("<pdfaid:conformance>U</pdfaid:conformance>");
            raw.Should().Contain("/Lang (cs-CZ)");
        }
    }

    [TestCaseSource(nameof(Documents))]
    public void PdfA3u_GeneratedTwice_GivesIdenticalBytes(GoldenDocument document)
    {
        var first = new WithConformance(document.Create(), PdfConformance.PdfA3u).GeneratePdf();
        var second = new WithConformance(document.Create(), PdfConformance.PdfA3u).GeneratePdf();

        first.AsSpan().SequenceEqual(second).Should().BeTrue($"'{document.Name}' as PDF/A-3u is byte-deterministic");
    }

    private static string NormalizeSpaces(string text) => string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>A golden document with the PDF/A level set in its metadata.</summary>
    private sealed class WithConformance(IDocument inner, PdfConformance conformance) : IDocument
    {
        public DocumentMetadata GetMetadata()
        {
            var metadata = inner.GetMetadata();
            metadata.PdfConformance = conformance;
            return metadata;
        }

        public void Compose(IDocumentContainer container) => inner.Compose(container);
    }
}
