using System.Reflection;
using LitoPDF.GoldenDocuments;
using NUnit.Framework;

namespace LitoPDF.RegressionTests.Infrastructure;

/// <summary>
/// Baseline PNGs in <c>Source/LitoPDF.RegressionTests/Baselines/&lt;platform&gt;/&lt;document&gt;/page-NNN.png</c>.
/// Text rasterization differs between Windows (DirectWrite) and Linux (FreeType), so every platform has its own set.
/// </summary>
internal static class Baselines
{
    public const string UpdateVariable = "LITOPDF_UPDATE_BASELINES";

    public static bool UpdateRequested => Environment.GetEnvironmentVariable(UpdateVariable) == "1";

    public static string Platform =>
        OperatingSystem.IsWindows() ? "windows" :
        OperatingSystem.IsLinux() ? "linux" :
        OperatingSystem.IsMacOS() ? "macos" : "other";

    public static string Root { get; } = typeof(Baselines).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(x => x.Key == "BaselineDirectory").Value!;

    public static string DirectoryOf(GoldenDocument document) => Path.Combine(Root, Platform, document.Name);

    public static string PageFileName(int pageIndex) => $"page-{pageIndex + 1:000}.png";

    /// <summary>
    /// Folder for the actual, expected and diff images of a failed comparison. It is under the test results
    /// directory, and every file is also attached to the test, so the trx logger copies it into the results folder that CI uploads.
    /// </summary>
    public static string ResultsDirectoryOf(GoldenDocument document) =>
        Path.Combine(TestContext.CurrentContext.WorkDirectory, "RegressionResults", Platform, document.Name);
}
