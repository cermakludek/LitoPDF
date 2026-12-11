using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LitoPDF.Benchmarks;

/// <summary>
/// Compares a <c>results.json</c> with the committed baseline (<c>benchmarks/baseline.json</c>).
/// <list type="bullet">
/// <item>Allocated bytes per operation is deterministic for a given runtime, so growth over the threshold FAILS.</item>
/// <item>Mean time and peak memory only WARN: shared CI runners are noisy (other tenants, CPU model changes), and a
/// failing gate that nobody trusts would be ignored. A time regression shows in the job summary and as an annotation.</item>
/// </list>
/// Output: a markdown table to stdout and to <c>$GITHUB_STEP_SUMMARY</c> when that variable is set.
/// <item>Goals (<c>goals</c> in the baseline, WI-07358) are absolute limits per scenario: allocations and peak memory over
/// their goal FAIL, a mean time over its goal only WARNS (machine dependent). The gated peak is measured with the
/// reference GC gen0 budget (<see cref="PeakMemory.ReferenceGen0Size"/>), which makes it stable to a few percent on any
/// runner; the peak with the machine's default GC is shown beside it and never gates (it follows the CPU cache size).</item>
/// <c>--update-baseline</c> writes the results into the baseline (scenarios and environment; thresholds, targets and
/// goals kept).
/// </summary>
public static class Gate
{
    private const double DefaultThresholdPercent = 10;

    private enum Status { Ok, Improved, Warn, Fail, New, Missing }

    public static int Run(string resultsPath, string baselinePath, bool updateBaseline)
    {
        var results = JsonSerializer.Deserialize<BenchmarkResults>(File.ReadAllText(resultsPath), Json.Options)
                      ?? throw new InvalidDataException($"Empty results file {resultsPath}.");
        var baseline = File.Exists(baselinePath)
            ? JsonNode.Parse(File.ReadAllText(baselinePath))!.AsObject()
            : new JsonObject();

        var thresholds = baseline["thresholds"];
        var allocatedThreshold = thresholds?["allocatedPercent"]?.GetValue<double>() ?? DefaultThresholdPercent;
        var meanThreshold = thresholds?["meanPercent"]?.GetValue<double>() ?? DefaultThresholdPercent;
        var peakThreshold = thresholds?["peakWorkingSetPercent"]?.GetValue<double>() ?? DefaultThresholdPercent;

        var baseScenarios = baseline["scenarios"]?.AsObject();
        var targets = baseline["targets"]?.AsObject();
        var goals = baseline["goals"]?.AsObject();

        var markdown = new StringBuilder();
        markdown.AppendLine(CultureInfo.InvariantCulture, $"### LitoPDF benchmarks ({results.Mode} mode, {results.Environment.Os}, {results.Environment.ProcessorCount} cores, {results.Environment.Runtime})");
        markdown.AppendLine();
        markdown.AppendLine(CultureInfo.InvariantCulture,
            $"Allocations over +{allocatedThreshold}% fail the gate; mean time over +{meanThreshold}% and peak memory over +{peakThreshold}% only warn (shared runners are noisy). Baseline times are informative. Goals are absolute limits: allocations and peak memory over the goal fail, a mean time over the goal warns.");
        markdown.AppendLine();
        var hostBudget = results.Scenarios.Values.Select(r => r.HostGcGen0BudgetBytes).FirstOrDefault(b => b is not null);
        markdown.AppendLine(CultureInfo.InvariantCulture,
            $"\"peak working set\" = the library's footprint independent of the host: one generation in a fresh process with the **reference GC gen0 budget of {Format.Megabytes(PeakMemory.ReferenceGen0SizeBytes)}** (`DOTNET_GCgen0size={PeakMemory.ReferenceGen0Size}`); compared with the baseline and the goal. " +
            $"\"peak, host GC\" = what an application with default GC settings sees on this machine: gen0 budget {Format.Megabytes(hostBudget)}, sized by the runtime from the CPU cache (here {Format.Megabytes(results.Environment.LargestCacheBytes)}; 80 MB on a Xeon with a 260 MB L3, as server CPUs of large cloud hosts, likely including production, have); informative, not gated. " +
            $"An application bounds it with the environment variable `DOTNET_GCgen0size` (the runtimeconfig keys are not honoured by .NET 10). See CONTRIBUTING.md, Benchmarks.");
        markdown.AppendLine();
        markdown.AppendLine("| Scenario | Metric | Current | Baseline | Delta | Goal | QuestPDF target | Status |");
        markdown.AppendLine("|---|---|---:|---:|---:|---:|---:|---|");

        var annotations = new List<string>();
        var failed = false;
        var names = results.Scenarios.Keys.Union(baseScenarios?.Select(p => p.Key) ?? []).Order(StringComparer.Ordinal);

        foreach (var name in names)
        {
            results.Scenarios.TryGetValue(name, out var current);
            var basis = baseScenarios?[name];
            var target = targets?[name];
            var goal = goals?[name];

            Row("allocated", current?.AllocatedBytes, Long(basis, "allocatedBytes"), allocatedThreshold, gating: true,
                Format.Megabytes, TargetBytes(target, "allocatedBytes"), Long(goal, "allocatedBytesMax"), goalGating: true);
            Row("mean time", current?.MeanMs, Double(basis, "meanMs"), meanThreshold, gating: false,
                Format.Milliseconds, TargetTime(target), Double(goal, "meanMsMax"), goalGating: false);
            Row("peak working set", current?.PeakWorkingSetBytes, Long(basis, "peakWorkingSetBytes"), peakThreshold, gating: false,
                Format.Megabytes, TargetBytes(target, "peakWorkingSetBytes"), Long(goal, "peakWorkingSetBytesMax"), goalGating: true);
            // informative: the same peak with this machine's default gen0 budget; neither gated nor held to the goal
            Row("peak, host GC", current?.PeakWorkingSetHostGcBytes, Long(basis, "peakWorkingSetHostGcBytes"), peakThreshold, gating: false,
                Format.Megabytes, "-", (long?)null, goalGating: false);

            void Row<T>(string metric, T? now, T? before, double threshold, bool gating, Func<T?, string> format, string targetText,
                T? goalMax, bool goalGating)
                where T : struct, IConvertible
            {
                double? delta = now is { } n && before is { } b && b.ToDouble(CultureInfo.InvariantCulture) > 0
                    ? (n.ToDouble(CultureInfo.InvariantCulture) / b.ToDouble(CultureInfo.InvariantCulture) - 1) * 100
                    : null;

                var status = now is null ? Status.Missing
                    : before is null ? Status.New
                    : delta > threshold ? (gating ? Status.Fail : Status.Warn)
                    : delta < -threshold ? Status.Improved
                    : Status.Ok;

                // an absolute goal over the relative comparison: missing it fails (or warns) whatever the baseline says
                var overGoal = now is { } value && goalMax is { } limit
                               && value.ToDouble(CultureInfo.InvariantCulture) > limit.ToDouble(CultureInfo.InvariantCulture);
                if (overGoal)
                    status = goalGating ? Status.Fail : (status == Status.Fail ? Status.Fail : Status.Warn);

                var deltaText = delta is null ? "-" : string.Create(CultureInfo.InvariantCulture, $"{delta:+0.0;-0.0;0.0} %");
                markdown.AppendLine(CultureInfo.InvariantCulture,
                    $"| {name} | {metric} | {format(now)} | {format(before)} | {deltaText} | {(goalMax is null ? "-" : "≤ " + format(goalMax))} | {targetText} | {StatusText(status)} |");

                var message = overGoal
                    ? $"{name} {metric}: {format(now)} is over the goal {format(goalMax)}"
                    : $"{name} {metric}: {format(now)} vs baseline {format(before)} ({deltaText})";
                switch (status)
                {
                    case Status.Fail:
                        failed = true;
                        annotations.Add(overGoal
                            ? $"::error title=Benchmark goal missed::{message}"
                            : $"::error title=Benchmark regression::{message}, over the +{threshold}% limit");
                        break;
                    case Status.Warn:
                        annotations.Add($"::warning title=Benchmark slower::{message}, over +{threshold}% (warning only)");
                        break;
                    case Status.Improved:
                        annotations.Add($"::notice title=Benchmark improved::{message}; consider refreshing the baseline");
                        break;
                    case Status.Missing when gating:
                        annotations.Add($"::warning title=Benchmark missing::{name} is in the baseline but not in the results");
                        break;
                }
            }
        }

        markdown.AppendLine();
        markdown.AppendLine(failed
            ? "**Result: FAILED** — allocations grew over the limit, or a goal is missed. Fix the regression, or refresh the baseline if the growth is intended (CONTRIBUTING.md, Benchmarks)."
            : "**Result: passed.**");

        var text = markdown.ToString();
        Console.WriteLine(text);
        if (System.Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true")
            foreach (var annotation in annotations)
                Console.WriteLine(annotation);

        var summaryFile = System.Environment.GetEnvironmentVariable("GITHUB_STEP_SUMMARY");
        if (!string.IsNullOrEmpty(summaryFile))
            File.AppendAllText(summaryFile, text + System.Environment.NewLine);

        if (updateBaseline)
        {
            WriteBaseline(baseline, results, baselinePath);
            Console.WriteLine($"Baseline updated: {baselinePath}");
            return 0;
        }

        return failed ? 1 : 0;
    }

    private static void WriteBaseline(JsonObject baseline, BenchmarkResults results, string path)
    {
        var scenarios = new JsonObject();
        foreach (var (name, r) in results.Scenarios)
            scenarios[name] = new JsonObject
            {
                ["allocatedBytes"] = r.AllocatedBytes,
                ["meanMs"] = r.MeanMs,
                ["peakWorkingSetBytes"] = r.PeakWorkingSetBytes,
                ["peakWorkingSetHostGcBytes"] = r.PeakWorkingSetHostGcBytes,
                ["hostGcGen0BudgetBytes"] = r.HostGcGen0BudgetBytes,
                ["cores"] = r.Cores,
            };

        baseline["schemaVersion"] = 1;
        baseline["thresholds"] ??= new JsonObject
        {
            ["allocatedPercent"] = DefaultThresholdPercent,
            ["meanPercent"] = DefaultThresholdPercent,
            ["peakWorkingSetPercent"] = DefaultThresholdPercent,
        };
        baseline["updatedUtc"] = results.TimestampUtc;
        baseline["mode"] = results.Mode;
        baseline["commit"] = results.Commit;
        baseline["environment"] = JsonSerializer.SerializeToNode(results.Environment, Json.Options);
        baseline["scenarios"] = scenarios;

        File.WriteAllText(path, baseline.ToJsonString(Json.Options) + "\n");
    }

    private static long? Long(JsonNode? node, string property) => node?[property]?.GetValue<long>();

    private static double? Double(JsonNode? node, string property) => node?[property]?.GetValue<double>();

    private static string TargetBytes(JsonNode? target, string property) => Format.Megabytes(Long(target, property));

    private static string TargetTime(JsonNode? target)
    {
        var min = Double(target, "meanMsMin");
        var max = Double(target, "meanMsMax");
        return (min, max) switch
        {
            (null, null) => "-",
            ({ } a, { } b) => string.Create(CultureInfo.InvariantCulture, $"{a:F0}–{b:F0} ms"),
            _ => Format.Milliseconds(min ?? max),
        };
    }

    private static string StatusText(Status status) => status switch
    {
        Status.Ok => "ok",
        Status.Improved => "improved",
        Status.Warn => "WARN",
        Status.Fail => "FAIL",
        Status.New => "new (no baseline)",
        Status.Missing => "missing",
        _ => status.ToString(),
    };
}
