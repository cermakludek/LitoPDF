using System.Diagnostics;

namespace LitoPDF.PlatformUtils;

public class PlatformUtils
{
    /// <summary>Environment variable that lets example tests open their output (e.g. a PDF) after rendering.</summary>
    public const string OpenResultsVariable = "LITOPDF_OPEN_RESULTS";

    public static string GetFileExplorerForPlatform()
    {
        // Linux uses xdg-open, macOS uses open, Windows uses explorer.
        if (OperatingSystem.IsLinux())
            return "xdg-open";

        if (OperatingSystem.IsMacOS())
            return "open";

        return "explorer";
    }

    /// <summary>
    /// Opens a generated file in the default viewer, but only when LITOPDF_OPEN_RESULTS=1.
    /// Tests run unattended by default (CI, command line) and must not start a viewer.
    /// </summary>
    public static void OpenResult(string path)
    {
        if (Environment.GetEnvironmentVariable(OpenResultsVariable) != "1")
            return;

        Process.Start(GetFileExplorerForPlatform(), path);
    }
}
