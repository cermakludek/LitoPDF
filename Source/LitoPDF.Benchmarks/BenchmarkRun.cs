using System.Globalization;
using System.Text.Json;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Diagnosers;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Reports;
using BenchmarkDotNet.Running;

namespace LitoPDF.Benchmarks;

/// <summary>Runs BenchmarkDotNet and the peak memory children, and writes <c>results.json</c>.</summary>
public static class BenchmarkRun
{
    /// <summary>Fresh-process runs per scenario for peak memory; the median is reported.</summary>
    private const int PeakRuns = 3;

    public static int Run(bool ci, string outputDirectory, IReadOnlyCollection<string> filter)
    {
        Directory.CreateDirectory(outputDirectory);
        var artifacts = Path.Combine(outputDirectory, "bdn");
        bool Selected(string scenario) => filter.Count == 0 || filter.Contains(scenario);

        var results = new BenchmarkResults
        {
            Mode = ci ? "ci" : "full",
            TimestampUtc = DateTime.UtcNow,
            Commit = System.Environment.GetEnvironmentVariable("GITHUB_SHA") ?? System.Environment.GetEnvironmentVariable("LITOPDF_COMMIT"),
            Environment = EnvironmentInfo.Capture(),
        };

        foreach (var scenario in Scenarios.All.Where(s => Selected(s.Name)))
            results.Scenarios[scenario.Name] = new ScenarioResult { Cores = scenario.Cores };

        var summaries = new List<Summary>();
        var single = BenchmarkConverter.TypeToBenchmarks(typeof(SingleCoreBenchmarks), CreateConfig(ci, Scenarios.SingleCore, artifacts));
        var parallel = BenchmarkConverter.TypeToBenchmarks(typeof(ParallelBenchmarks), CreateConfig(ci, Scenarios.ParallelCores, artifacts));
        foreach (var info in new[] { single, parallel })
        {
            var cases = info.BenchmarksCases.Where(c => Selected(ScenarioOf(c.Descriptor.WorkloadMethod.Name))).ToArray();
            if (cases.Length > 0)
                summaries.Add(BenchmarkRunner.Run(new BenchmarkRunInfo(cases, info.Type, info.Config)));
        }

        var failed = false;
        foreach (var report in summaries.SelectMany(s => s.Reports))
        {
            var name = ScenarioOf(report.BenchmarkCase.Descriptor.WorkloadMethod.Name);
            var result = results.Scenarios[name];
            if (!report.Success || report.ResultStatistics is null)
            {
                Console.Error.WriteLine($"Benchmark of '{name}' failed.");
                failed = true;
                continue;
            }

            const double nanosecondsPerMillisecond = 1_000_000;
            result.MeanMs = Math.Round(report.ResultStatistics.Mean / nanosecondsPerMillisecond, 3);
            result.StdDevMs = Math.Round(report.ResultStatistics.StandardDeviation / nanosecondsPerMillisecond, 3);
            result.MedianMs = Math.Round(report.ResultStatistics.Median / nanosecondsPerMillisecond, 3);
            result.AllocatedBytes = report.GcStats.GetBytesAllocatedPerOperation(report.BenchmarkCase);
        }

        foreach (var scenario in Scenarios.All.Where(s => Selected(s.Name)))
        {
            Console.WriteLine($"Peak memory: {scenario.Name} ({PeakRuns} fresh processes per GC configuration, {scenario.Cores} core(s))");
            var result = results.Scenarios[scenario.Name];

            var samples = PeakMemory.Measure(scenario, PeakRuns, PeakMemory.GcMode.Reference);
            var median = Median(samples);
            result.PeakWorkingSetBytes = median.PeakWorkingSetBytes;
            result.PeakPrivateBytes = median.PeakPrivateBytes;
            result.PeakWorkingSetRuns = samples.Select(s => s.PeakWorkingSetBytes).ToList();
            result.Gen0Collections = median.Gen0Collections;
            result.ColdAllocatedBytes = median.AllocatedBytes;
            result.PdfBytes = median.PdfBytes;

            var host = PeakMemory.Measure(scenario, PeakRuns, PeakMemory.GcMode.HostDefault);
            var hostMedian = Median(host);
            result.PeakWorkingSetHostGcBytes = hostMedian.PeakWorkingSetBytes;
            result.PeakWorkingSetHostGcRuns = host.Select(s => s.PeakWorkingSetBytes).ToList();
            result.HostGcGen0BudgetBytes = hostMedian.Gen0BudgetBytes;
            result.HostGcGen0Collections = hostMedian.Gen0Collections;
        }

        var path = Path.Combine(outputDirectory, "results.json");
        File.WriteAllText(path, JsonSerializer.Serialize(results, Json.Options));
        Console.WriteLine();
        Console.WriteLine($"Results: {path}");
        foreach (var (name, r) in results.Scenarios)
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"  {name,-32} mean {r.MeanMs,10:F1} ms   allocated {Format.Megabytes(r.AllocatedBytes),10}   peak WS {Format.Megabytes(r.PeakWorkingSetBytes),10} (host GC {Format.Megabytes(r.PeakWorkingSetHostGcBytes)}, gen0 budget {Format.Megabytes(r.HostGcGen0BudgetBytes)})   cores {r.Cores}"));

        return failed ? 1 : 0;
    }

    private static PeakSample Median(List<PeakSample> samples) =>
        samples.OrderBy(s => s.PeakWorkingSetBytes).ElementAt(samples.Count / 2);

    private static string ScenarioOf(string method) => BenchmarkNames.ScenarioByMethod[method];

    /// <summary>
    /// <paramref name="ci"/>: one launch, 2 warm-up and 6 measured iterations; short enough for a shared runner,
    /// enough for a stable mean of the 2-second grid export. Otherwise BenchmarkDotNet's default (auto-sized) job.
    /// Both pin the process to the first <paramref name="cores"/> logical processors and tell the runtime the same
    /// number through <c>DOTNET_PROCESSOR_COUNT</c> (affinity alone is applied only after the runtime started).
    /// </summary>
    private static IConfig CreateConfig(bool ci, int cores, string artifacts)
    {
        var job = ci
            ? Job.Default.WithLaunchCount(1).WithWarmupCount(2).WithIterationCount(6)
            : Job.Default;

        job = job
            .WithAffinity(Scenarios.AffinityMask(cores))
            .WithEnvironmentVariables(new EnvironmentVariable("DOTNET_PROCESSOR_COUNT", cores.ToString(CultureInfo.InvariantCulture)))
            .WithId($"{(ci ? "ci" : "full")}-{cores}core");

        return DefaultConfig.Instance
            .AddJob(job)
            .AddDiagnoser(MemoryDiagnoser.Default)
            .WithArtifactsPath(artifacts);
    }
}

public static class Format
{
    private const double Mebibyte = 1024 * 1024;

    /// <summary>Megabytes as BenchmarkDotNet prints them (1 MB = 1 048 576 B).</summary>
    public static string Megabytes(long? bytes) =>
        bytes is null ? "-" : string.Create(CultureInfo.InvariantCulture, $"{bytes.Value / Mebibyte:F2} MB");

    public static string Milliseconds(double? ms) =>
        ms is null ? "-" : string.Create(CultureInfo.InvariantCulture, $"{ms.Value:F1} ms");
}
