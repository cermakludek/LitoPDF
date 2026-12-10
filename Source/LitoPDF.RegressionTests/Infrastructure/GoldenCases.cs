using System.Collections.Concurrent;
using LitoPDF.Fluent;
using LitoPDF.GoldenDocuments;
using NUnit.Framework;

namespace LitoPDF.RegressionTests.Infrastructure;

/// <summary>Test case source over <see cref="GoldenCatalog.All"/>, and the PDF of each document generated once per run.</summary>
internal static class GoldenCases
{
    public const string Category = "Regression";

    /// <summary>Category of the cases of heavy documents (thousands of rows, 1 000 pages): slower, but they run in CI too.</summary>
    public const string SlowCategory = "Slow";

    private static readonly ConcurrentDictionary<string, Lazy<byte[]>> Pdfs = new();

    public static IEnumerable<TestCaseData> All() => GoldenCatalog.All.Select(document =>
    {
        var data = new TestCaseData(document).SetArgDisplayNames(document.Name);
        return document.Heavy ? data.SetCategory(SlowCategory) : data;
    });

    /// <summary>The PDF of the document, generated on first use and shared by the structural and determinism tests.</summary>
    public static byte[] Pdf(GoldenDocument document) =>
        Pdfs.GetOrAdd(document.Name, _ => new Lazy<byte[]>(() => document.Create().GeneratePdf())).Value;
}
