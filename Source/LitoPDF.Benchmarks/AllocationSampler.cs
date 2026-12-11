using System.Collections.Concurrent;
using System.Diagnostics.Tracing;
using System.Globalization;

namespace LitoPDF.Benchmarks;

/// <summary>
/// Sums the runtime's allocation tick events (GC keyword, verbose: one event per about 100 kB allocated, with the type of
/// the object that crossed the threshold) by type. A sampled view, enough to see which types dominate the allocations of a
/// scenario; used by the <c>profile</c> command with <c>LITOPDF_PROFILE_ALLOCATIONS=1</c>.
/// </summary>
internal sealed class AllocationSampler : EventListener
{
    private const EventKeywords GcKeyword = (EventKeywords)0x1;
    private readonly ConcurrentDictionary<string, long> _bytesByType = new();

    protected override void OnEventSourceCreated(EventSource eventSource)
    {
        if (eventSource.Name == "Microsoft-Windows-DotNETRuntime")
            EnableEvents(eventSource, EventLevel.Verbose, GcKeyword);
    }

    protected override void OnEventWritten(EventWrittenEventArgs eventData)
    {
        if (eventData.EventName is null || !eventData.EventName.StartsWith("GCAllocationTick", StringComparison.Ordinal) || eventData.Payload is null)
            return;

        var typeName = eventData.PayloadNames?.IndexOf("TypeName") is { } typeIndex and >= 0 ? eventData.Payload[typeIndex] as string : null;
        var amountIndex = eventData.PayloadNames?.IndexOf("AllocationAmount64") ?? -1;
        var amount = amountIndex >= 0 ? Convert.ToInt64(eventData.Payload[amountIndex], CultureInfo.InvariantCulture) : 100_000;
        _bytesByType.AddOrUpdate(typeName ?? "?", amount, (_, sum) => sum + amount);
    }

    public void Print(int top)
    {
        var total = _bytesByType.Values.Sum();
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Sampled allocations: {total / 1048576.0:F1} MB"));
        foreach (var (type, bytes) in _bytesByType.OrderByDescending(p => p.Value).Take(top))
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  {bytes / 1048576.0,8:F1} MB  {100.0 * bytes / total,5:F1} %  {type}"));
    }
}
