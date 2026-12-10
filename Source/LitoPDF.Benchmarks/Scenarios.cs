using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.Infrastructure;
using LitoPDF.GoldenDocuments;

namespace LitoPDF.Benchmarks;

/// <summary>One measured scenario: a stable name (key in results and baseline) and the work it does.</summary>
/// <param name="Name">Stable kebab-case name; the golden document name for single-document scenarios.</param>
/// <param name="Cores">Logical cores the scenario runs on (affinity and <c>DOTNET_PROCESSOR_COUNT</c>).</param>
/// <param name="Run">Generates the PDF(s) in memory and returns the total size in bytes.</param>
public sealed record Scenario(string Name, string Description, int Cores, Func<long> Run);

public static class Scenarios
{
    /// <summary>
    /// Production (Azure App Service P0v3) has one vCPU, so the single-document scenarios run on one core.
    /// </summary>
    public const int SingleCore = 1;

    /// <summary>
    /// The parallel scenario runs on four cores: the size of a GitHub-hosted Linux runner, so local and CI numbers
    /// stay comparable. A machine with fewer cores uses all it has (the results record the real count).
    /// </summary>
    public static int ParallelCores => Math.Min(4, Environment.ProcessorCount);

    /// <summary>Number of documents generated at once in the parallel scenario.</summary>
    public const int ParallelDocuments = 8;

    public static long Generate(GoldenDocument document) => document.Create().GeneratePdf().LongLength;

    /// <summary>The document as a tagged PDF/A-3a that declares PDF/UA-1 (WI-07356), to measure the cost of tagging.</summary>
    public static long GenerateTagged(GoldenDocument document) => new Tagged(document.Create()).GeneratePdf().LongLength;

    public const string GridExportTaggedName = "grid-export-5000-pdfua";

    /// <summary>Generates <see cref="ParallelDocuments"/> acceptance protocols at once, each on its own task.</summary>
    public static long GenerateParallel()
    {
        var tasks = new Task<long>[ParallelDocuments];
        for (var i = 0; i < tasks.Length; i++)
            tasks[i] = Task.Run(() => Generate(GoldenCatalog.AcceptanceProtocol));

        return Task.WhenAll(tasks).GetAwaiter().GetResult().Sum();
    }

    public static IReadOnlyList<Scenario> All { get; } =
    [
        new(GoldenCatalog.GridExport5000.Name, GoldenCatalog.GridExport5000.Description, SingleCore,
            () => Generate(GoldenCatalog.GridExport5000)),
        new(GridExportTaggedName, GoldenCatalog.GridExport5000.Description + ", tagged PDF/A-3a + PDF/UA-1", SingleCore,
            () => GenerateTagged(GoldenCatalog.GridExport5000)),
        new(GoldenCatalog.AcceptanceProtocol.Name, GoldenCatalog.AcceptanceProtocol.Description, SingleCore,
            () => Generate(GoldenCatalog.AcceptanceProtocol)),
        new(GoldenCatalog.Small.Name, GoldenCatalog.Small.Description, SingleCore,
            () => Generate(GoldenCatalog.Small)),
        new(ParallelName, $"{ParallelDocuments} acceptance protocols generated at once (Task.Run)", ParallelCores,
            GenerateParallel),
    ];

    public const string ParallelName = "acceptance-protocol-parallel-8";

    public static Scenario Get(string name) =>
        All.FirstOrDefault(s => s.Name == name) ?? throw new ArgumentException($"Unknown scenario '{name}'.", nameof(name));

    /// <summary>Affinity mask of the first <paramref name="cores"/> logical processors.</summary>
    public static nint AffinityMask(int cores) => (nint)((1L << cores) - 1);
}

/// <summary>A golden document with PDF/A-3a and PDF/UA-1 instead of its own conformance.</summary>
internal sealed class Tagged(IDocument inner) : IDocument
{
    public DocumentMetadata GetMetadata()
    {
        var metadata = inner.GetMetadata();
        metadata.PdfConformance = PdfConformance.PdfA3a;
        metadata.Accessibility = PdfAccessibility.PdfUA1;
        return metadata;
    }

    public void Compose(IDocumentContainer container) => inner.Compose(container);
}
