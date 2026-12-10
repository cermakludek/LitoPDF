using BenchmarkDotNet.Attributes;
using LitoPDF.GoldenDocuments;

namespace LitoPDF.Benchmarks;

/// <summary>
/// Single-document scenarios. The job (see <see cref="BenchmarkConfigs"/>) pins the process to one core, like the
/// one vCPU of the production App Service plan. The PDF is generated into a byte array; nothing touches the disk.
/// </summary>
[MemoryDiagnoser]
public class SingleCoreBenchmarks
{
    [Benchmark]
    public long GridExport5000() => Scenarios.Generate(GoldenCatalog.GridExport5000);

    [Benchmark]
    public long GridExport5000PdfUA() => Scenarios.GenerateTagged(GoldenCatalog.GridExport5000);

    [Benchmark]
    public long AcceptanceProtocol() => Scenarios.Generate(GoldenCatalog.AcceptanceProtocol);

    [Benchmark]
    public long Small() => Scenarios.Generate(GoldenCatalog.Small);
}

/// <summary>
/// Several documents generated at once: shows contention and memory of concurrent generation.
/// Runs on <see cref="Scenarios.ParallelCores"/> cores.
/// </summary>
[MemoryDiagnoser]
public class ParallelBenchmarks
{
    [Benchmark]
    public long AcceptanceProtocolParallel8() => Scenarios.GenerateParallel();
}

public static class BenchmarkNames
{
    /// <summary>Benchmark method name → scenario name used in the results and the baseline.</summary>
    public static readonly IReadOnlyDictionary<string, string> ScenarioByMethod = new Dictionary<string, string>
    {
        [nameof(SingleCoreBenchmarks.GridExport5000)] = GoldenCatalog.GridExport5000.Name,
        [nameof(SingleCoreBenchmarks.GridExport5000PdfUA)] = Scenarios.GridExportTaggedName,
        [nameof(SingleCoreBenchmarks.AcceptanceProtocol)] = GoldenCatalog.AcceptanceProtocol.Name,
        [nameof(SingleCoreBenchmarks.Small)] = GoldenCatalog.Small.Name,
        [nameof(ParallelBenchmarks.AcceptanceProtocolParallel8)] = Scenarios.ParallelName,
    };
}
