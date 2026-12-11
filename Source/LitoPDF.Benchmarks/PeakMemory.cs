using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace LitoPDF.Benchmarks;

/// <summary>Peak memory of one scenario, measured in a fresh process that generates it once.</summary>
public sealed record PeakSample(string Scenario, long PeakWorkingSetBytes, long? PeakPrivateBytes, long AllocatedBytes, long PdfBytes);

/// <summary>
/// Peak memory cannot be read from BenchmarkDotNet (its process runs every iteration and the harness itself), so each
/// scenario runs in its own child process of this executable (<c>peak &lt;scenario&gt;</c>), which generates the
/// document once and reports the operating system's peak counters:
/// Windows <c>PeakWorkingSet64</c> and <c>PeakPagedMemorySize64</c> (peak private bytes),
/// Linux <c>VmHWM</c> from <c>/proc/self/status</c> (peak resident set).
/// The child gets <c>DOTNET_PROCESSOR_COUNT</c> = scenario cores, so the runtime sizes the GC and the thread pool as
/// on the target machine; on Windows the affinity mask is also applied to the whole child.
/// </summary>
public static class PeakMemory
{
    private const string Marker = "PEAK ";
    private static readonly TimeSpan ChildTimeout = TimeSpan.FromMinutes(5);

    /// <summary>Child side: generate once and print one marked JSON line.</summary>
    public static int RunChild(string scenarioName)
    {
        var scenario = Scenarios.Get(scenarioName);
        var before = GC.GetTotalAllocatedBytes(precise: true);
        var pdfBytes = scenario.Run();
        var allocated = GC.GetTotalAllocatedBytes(precise: true) - before;

        var (peakWorkingSet, peakPrivate) = ReadPeaks();

        if (System.Environment.GetEnvironmentVariable("LITOPDF_PEAK_GC") == "1")
        {
            var info = GC.GetGCMemoryInfo(GCKind.Any);
            Console.Error.WriteLine(FormattableString.Invariant(
                $"GC: heap {info.HeapSizeBytes / 1048576.0:F1} MB, committed {info.TotalCommittedBytes / 1048576.0:F1} MB, promoted {info.PromotedBytes / 1048576.0:F1} MB, gen0 {GC.CollectionCount(0)}, gen1 {GC.CollectionCount(1)}, gen2 {GC.CollectionCount(2)}, server {System.Runtime.GCSettings.IsServerGC}, concurrent {System.Runtime.GCSettings.LatencyMode}"));
        }
        var sample = new PeakSample(scenario.Name, peakWorkingSet, peakPrivate, allocated, pdfBytes);
        Console.WriteLine(Marker + JsonSerializer.Serialize(sample, Json.Compact));
        return 0;
    }

    /// <summary>Parent side: run the scenario <paramref name="runs"/> times, each in a fresh process.</summary>
    public static List<PeakSample> Measure(Scenario scenario, int runs)
    {
        var samples = new List<PeakSample>();
        for (var i = 0; i < runs; i++)
            samples.Add(MeasureOnce(scenario));
        return samples;
    }

    private static PeakSample MeasureOnce(Scenario scenario)
    {
        var startInfo = new ProcessStartInfo(System.Environment.ProcessPath ?? throw new InvalidOperationException("Unknown process path."))
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };

        // Started as "dotnet LitoPDF.Benchmarks.dll": pass the assembly to the host again.
        if (Path.GetFileNameWithoutExtension(startInfo.FileName).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            startInfo.ArgumentList.Add(typeof(PeakMemory).Assembly.Location);

        startInfo.ArgumentList.Add("peak");
        startInfo.ArgumentList.Add(scenario.Name);
        startInfo.Environment["DOTNET_PROCESSOR_COUNT"] = scenario.Cores.ToString(CultureInfo.InvariantCulture);

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Child process did not start.");
        if (OperatingSystem.IsWindows())
            TrySetAffinity(process, scenario.Cores);

        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(ChildTimeout))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"Peak memory run of '{scenario.Name}' did not finish in {ChildTimeout}.");
        }

        var line = stdout.GetAwaiter().GetResult().Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith(Marker, StringComparison.Ordinal));
        if (process.ExitCode != 0 || line is null)
            throw new InvalidOperationException($"Peak memory run of '{scenario.Name}' failed (exit {process.ExitCode}): {stderr.GetAwaiter().GetResult()}");

        return JsonSerializer.Deserialize<PeakSample>(line[Marker.Length..], Json.Compact)
               ?? throw new InvalidOperationException("Empty peak sample.");
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void TrySetAffinity(Process process, int cores)
    {
        try
        {
            process.ProcessorAffinity = Scenarios.AffinityMask(cores);
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // The child may already have exited; DOTNET_PROCESSOR_COUNT still applies.
        }
    }

    private static (long PeakWorkingSet, long? PeakPrivate) ReadPeaks()
    {
        if (OperatingSystem.IsLinux())
        {
            // VmHWM = peak resident set size ("high water mark"), in kB.
            var line = File.ReadLines("/proc/self/status").First(l => l.StartsWith("VmHWM:", StringComparison.Ordinal));
            var kilobytes = long.Parse(line["VmHWM:".Length..].Trim().Split(' ')[0], CultureInfo.InvariantCulture);
            return (kilobytes * 1024, null);
        }

        using var self = Process.GetCurrentProcess();
        self.Refresh();
        return OperatingSystem.IsWindows()
            ? (self.PeakWorkingSet64, self.PeakPagedMemorySize64)
            : (self.PeakWorkingSet64, null);
    }
}
