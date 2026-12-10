using System.Runtime.CompilerServices;

namespace LitoPDF.GoldenDocuments;

internal static class GoldenSettings
{
    /// <summary>
    /// The heavy golden documents (5 000-row export, 1 000 pages) exceed the default page limit of 250.
    /// Raised once when this assembly loads, so every process using the catalog (tests, benchmarks, export) agrees.
    /// </summary>
    [ModuleInitializer]
    internal static void RaisePageLimit() =>
        Settings.DocumentLayoutExceptionThreshold = Math.Max(Settings.DocumentLayoutExceptionThreshold, 2_000);
}
