using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LitoPDF.Benchmarks;

/// <summary>Machine-readable summary of one benchmark run (<c>results.json</c>).</summary>
public sealed class BenchmarkResults
{
    public int SchemaVersion { get; set; } = 1;

    /// <summary><c>ci</c> (short, tuned job) or <c>full</c> (BenchmarkDotNet default job).</summary>
    public string Mode { get; set; } = "";

    public DateTime TimestampUtc { get; set; }

    /// <summary>Commit the run measured (<c>GITHUB_SHA</c> or <c>LITOPDF_COMMIT</c>), when known.</summary>
    public string? Commit { get; set; }

    public EnvironmentInfo Environment { get; set; } = new();

    public SortedDictionary<string, ScenarioResult> Scenarios { get; set; } = new(StringComparer.Ordinal);
}

public sealed class ScenarioResult
{
    /// <summary>Logical cores the scenario ran on.</summary>
    public int Cores { get; set; }

    /// <summary>BenchmarkDotNet mean time of one operation, in milliseconds.</summary>
    public double? MeanMs { get; set; }

    public double? StdDevMs { get; set; }

    public double? MedianMs { get; set; }

    /// <summary>BenchmarkDotNet managed allocation per operation (warm process, all threads). The gated value.</summary>
    public long? AllocatedBytes { get; set; }

    /// <summary>Peak working set (resident set) of a fresh process that generates the scenario once; median of the runs.</summary>
    public long? PeakWorkingSetBytes { get; set; }

    /// <summary>Peak private bytes (commit charge) of that process; Windows only, null elsewhere.</summary>
    public long? PeakPrivateBytes { get; set; }

    /// <summary>Peak working set of every fresh-process run, for spread.</summary>
    public List<long>? PeakWorkingSetRuns { get; set; }

    /// <summary>Managed allocation of the first (cold) generation in a fresh process, JIT and font loading included.</summary>
    public long? ColdAllocatedBytes { get; set; }

    /// <summary>Size of the generated PDF(s) in bytes.</summary>
    public long? PdfBytes { get; set; }
}

public sealed class EnvironmentInfo
{
    public string Os { get; set; } = "";
    public string OsDescription { get; set; } = "";
    public string Architecture { get; set; } = "";
    public string Runtime { get; set; } = "";
    public string Cpu { get; set; } = "";
    public int ProcessorCount { get; set; }
    public bool InContainer { get; set; }
    public bool GitHubActions { get; set; }
    public string BenchmarkDotNet { get; set; } = "";

    public static EnvironmentInfo Capture() => new()
    {
        Os = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsLinux() ? "linux" : OperatingSystem.IsMacOS() ? "macos" : "other",
        OsDescription = RuntimeInformation.OSDescription,
        Architecture = RuntimeInformation.OSArchitecture.ToString(),
        Runtime = RuntimeInformation.FrameworkDescription,
        Cpu = CpuName(),
        ProcessorCount = System.Environment.ProcessorCount,
        InContainer = System.Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER") == "true",
        GitHubActions = System.Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true",
        BenchmarkDotNet = typeof(BenchmarkDotNet.Running.BenchmarkRunner).Assembly.GetName().Version?.ToString() ?? "",
    };

    private static string CpuName()
    {
        try
        {
            if (OperatingSystem.IsLinux())
            {
                var line = File.ReadLines("/proc/cpuinfo").FirstOrDefault(l => l.StartsWith("model name", StringComparison.Ordinal));
                return line?.Split(':', 2)[1].Trim() ?? "";
            }

            if (OperatingSystem.IsWindows())
            {
                using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
                return (key?.GetValue("ProcessorNameString") as string)?.Trim() ?? "";
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // CPU name is informative only.
        }

        return "";
    }
}

public static class Json
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        // Files written for people too (the baseline is reviewed in diffs): keep apostrophes and dashes readable.
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static readonly JsonSerializerOptions Compact = new(Options) { WriteIndented = false };
}
