using LitoPDF.GoldenDocuments;

namespace LitoPDF.RegressionTests.Infrastructure;

/// <summary>Renders the pages of a golden document to PNG with the library's own raster output (<c>GenerateImages</c>).</summary>
internal static class PageRenderer
{
    /// <summary>96 DPI: text stays legible in a diff (A4 = 794 × 1123 px) and a page stays around 50–100 kB as PNG.</summary>
    public const int Dpi = 96;

    /// <summary>Heavy documents: only the first <see cref="GoldenRaster.HeavyDocumentPages"/> pages.</summary>
    public static IReadOnlyList<byte[]> Render(GoldenDocument document) => GoldenRaster.Render(document, Dpi).Pages;
}
