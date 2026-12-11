using LitoPDF.Benchmarks;

// LitoPDF benchmarks (WI-07351). Run from Source/ in Release:
//   dotnet run -c Release --project LitoPDF.Benchmarks -- run [--ci] [--out <dir>] [--scenario <name> ...]
//       BenchmarkDotNet (time, allocations) + peak memory in fresh processes -> <out>/results.json
//       --ci: short tuned job for CI; without it BenchmarkDotNet's full default job.
//       <out> defaults to <repository>/benchmarks/results (git-ignored).
//   dotnet run -c Release --project LitoPDF.Benchmarks -- gate [--results <file>] [--baseline <file>] [--update-baseline]
//       compares results with benchmarks/baseline.json; exit 1 when allocations grew over the threshold.
//   list                 prints the scenarios
//   peak <scenario>      internal: one generation in this process, prints its peak memory (used by "run")

return args switch
{
    ["peak", var scenario] => PeakMemory.RunChild(scenario),
    ["profile", var scenario, .. var rest] => Profile(scenario, rest.Length > 0 ? int.Parse(rest[0], System.Globalization.CultureInfo.InvariantCulture) : 20),
    ["list", ..] => List(),
    ["run", .. var rest] => BenchmarkRun.Run(
        ci: rest.Contains("--ci"),
        outputDirectory: Option(rest, "--out") ?? DefaultResultsDirectory(),
        filter: Options(rest, "--scenario")),
    ["gate", .. var rest] => Gate.Run(
        resultsPath: Option(rest, "--results") ?? Path.Combine(DefaultResultsDirectory(), "results.json"),
        baselinePath: Option(rest, "--baseline") ?? Path.Combine(RepositoryRoot(), "benchmarks", "baseline.json"),
        updateBaseline: rest.Contains("--update-baseline")),
    _ => Usage(),
};

static int List()
{
    foreach (var scenario in Scenarios.All)
        Console.WriteLine($"{scenario.Name}\t{scenario.Cores} core(s)\t{scenario.Description}");
    return 0;
}

// Runs a scenario repeatedly in this process, for a profiler (dotnet-trace, dotnet-gcdump) attached from outside:
//   dotnet-trace collect --profile gc-verbose -- dotnet LitoPDF.Benchmarks.dll profile grid-export-5000 5
// With LITOPDF_PROFILE_ALLOCATIONS=1 it also prints the allocations by type, sampled by the runtime's allocation ticks
// (about one sample per 100 kB), which needs no tool at all.
static int Profile(string name, int iterations)
{
    var scenario = Scenarios.Get(name);
    using var allocations = Environment.GetEnvironmentVariable("LITOPDF_PROFILE_ALLOCATIONS") == "1" ? new AllocationSampler() : null;
    for (var i = 0; i < iterations; i++)
    {
        var allocatedBefore = GC.GetTotalAllocatedBytes(precise: true);
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        var bytes = scenario.Run();
        stopwatch.Stop();
        var allocated = GC.GetTotalAllocatedBytes(precise: true) - allocatedBefore;
        Console.WriteLine(System.FormattableString.Invariant(
            $"{name} #{i + 1}: {stopwatch.Elapsed.TotalMilliseconds:F1} ms, allocated {allocated / 1048576.0:F2} MB, PDF {bytes} B"));
    }

    allocations?.Print(30);
    return 0;
}

static int Usage()
{
    Console.Error.WriteLine("Usage: LitoPDF.Benchmarks run [--ci] [--out <dir>] [--scenario <name> ...] | gate [--results <file>] [--baseline <file>] [--update-baseline] | list");
    return 2;
}

static string? Option(string[] args, string name)
{
    var index = Array.IndexOf(args, name);
    return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
}

static string[] Options(string[] args, string name) =>
    args.Select((value, index) => (value, index)).Where(p => p.index > 0 && args[p.index - 1] == name).Select(p => p.value).ToArray();

static string DefaultResultsDirectory() => Path.Combine(RepositoryRoot(), "benchmarks", "results");

// The repository root is the first folder upwards (from the current directory, then from the executable) that holds
// Source/LitoPDF.sln; the current directory when there is none.
static string RepositoryRoot()
{
    foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        for (var directory = new DirectoryInfo(start); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "Source", "LitoPDF.sln")))
                return directory.FullName;

    return Directory.GetCurrentDirectory();
}
