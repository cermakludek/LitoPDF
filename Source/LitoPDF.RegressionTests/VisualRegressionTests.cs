using LitoPDF.GoldenDocuments;
using LitoPDF.RegressionTests.Infrastructure;
using NUnit.Framework;

namespace LitoPDF.RegressionTests;

/// <summary>
/// Every golden document rendered to PNG (96 DPI) and compared with the baseline of the current platform.
/// <list type="bullet">
/// <item>A missing baseline fails the test; run with <c>LITOPDF_UPDATE_BASELINES=1</c> to (re)write the baselines of the
/// current platform, review the PNGs and commit them (Linux baselines are made in the <c>mcr.microsoft.com/dotnet/sdk:10.0</c>
/// container, see README.md).</item>
/// <item>On a mismatch the actual, expected and diff images are written to <c>RegressionResults/</c> in the test work
/// directory and attached to the test, so they land in the test results that CI uploads.</item>
/// </list>
/// </summary>
[TestFixture]
[Category(GoldenCases.Category)]
public class VisualRegressionTests
{
    [TestCaseSource(typeof(GoldenCases), nameof(GoldenCases.All))]
    public void PagesMatchBaseline(GoldenDocument document)
    {
        var pages = PageRenderer.Render(document);
        var baselineDirectory = Baselines.DirectoryOf(document);

        var resultsDirectory = Baselines.ResultsDirectoryOf(document);
        if (Directory.Exists(resultsDirectory))
            Directory.Delete(resultsDirectory, recursive: true);

        if (Baselines.UpdateRequested)
        {
            WriteBaselines(pages, baselineDirectory);
            Assert.Pass($"{pages.Count} baseline page(s) written to {baselineDirectory}.");
        }

        var baselineFiles = Directory.Exists(baselineDirectory)
            ? Directory.GetFiles(baselineDirectory, "page-*.png").Select(Path.GetFileName).ToHashSet(StringComparer.Ordinal)
            : [];

        if (baselineFiles.Count == 0)
        {
            for (var index = 0; index < pages.Count; index++)
                Save(document, Baselines.PageFileName(index), pages[index], null, null);

            Assert.Fail($"No baseline of '{document.Name}' for the platform '{Baselines.Platform}' in {baselineDirectory}. " +
                        $"Run the tests with {Baselines.UpdateVariable}=1 to create it, review the PNGs and commit them. " +
                        $"The rendered pages are in {Baselines.ResultsDirectoryOf(document)} and attached to the test.");
        }

        var failures = new List<string>();
        for (var index = 0; index < pages.Count; index++)
        {
            var fileName = Baselines.PageFileName(index);
            var actual = pages[index];

            if (!baselineFiles.Remove(fileName))
            {
                failures.Add($"{fileName}: no baseline (the document has more pages than its baseline)");
                Save(document, fileName, actual, null, null);
                continue;
            }

            var expected = File.ReadAllBytes(Path.Combine(baselineDirectory, fileName));
            var result = ImageComparison.Compare(actual, expected, out var diff);
            TestContext.Out.WriteLine($"{fileName}: {result}");

            if (!result.Matches)
            {
                failures.Add($"{fileName}: {result}");
                Save(document, fileName, actual, expected, diff);
            }
        }

        foreach (var missing in baselineFiles.Order(StringComparer.Ordinal))
            failures.Add($"{missing}: baseline page not produced any more (the document has fewer pages than its baseline)");

        if (failures.Count > 0)
        {
            Assert.Fail($"'{document.Name}' differs from its {Baselines.Platform} baseline:{Environment.NewLine}" +
                        string.Join(Environment.NewLine, failures) + Environment.NewLine +
                        $"Images: {Baselines.ResultsDirectoryOf(document)}. If the change is intended, run with " +
                        $"{Baselines.UpdateVariable}=1 on every platform and commit the new baselines.");
        }
    }

    private static void WriteBaselines(IReadOnlyList<byte[]> pages, string directory)
    {
        Directory.CreateDirectory(directory);
        foreach (var stale in Directory.GetFiles(directory, "page-*.png"))
            File.Delete(stale);

        for (var index = 0; index < pages.Count; index++)
            File.WriteAllBytes(Path.Combine(directory, Baselines.PageFileName(index)), pages[index]);
    }

    private static void Save(GoldenDocument document, string fileName, byte[] actual, byte[]? expected, byte[]? diff)
    {
        var directory = Baselines.ResultsDirectoryOf(document);
        Directory.CreateDirectory(directory);
        // the document name is part of the file name: the attachments of all tests can end up side by side
        var stem = $"{document.Name}.{Path.GetFileNameWithoutExtension(fileName)}";

        Write($"{stem}.actual.png", actual);
        if (expected != null)
            Write($"{stem}.expected.png", expected);
        if (diff != null)
            Write($"{stem}.diff.png", diff);

        void Write(string name, byte[] data)
        {
            var path = Path.Combine(directory, name);
            File.WriteAllBytes(path, data);
            TestContext.AddTestAttachment(path, name);
        }
    }
}
