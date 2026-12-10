using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.Infrastructure;

namespace LitoPDF.GoldenDocuments;

/// <summary>
/// The pages of a golden document rasterized by LitoPDF itself (<c>GenerateImages</c>, Skia), the reference of the visual
/// regression tests and of the rendering comparison with PDF viewers (<c>scripts/render-compare.ps1</c>).
/// </summary>
public static class GoldenRaster
{
    /// <summary>Of a heavy document (<see cref="GoldenDocument.Heavy"/>) only the first pages are compared visually.</summary>
    public const int HeavyDocumentPages = 3;

    /// <param name="Pages">PNG of every page compared visually (heavy documents: the first <see cref="HeavyDocumentPages"/>).</param>
    /// <param name="PageCount">Number of pages of the whole document.</param>
    public sealed record Result(IReadOnlyList<byte[]> Pages, int PageCount);

    /// <summary>
    /// Renders the document at <paramref name="dpi"/>. The raster DPI comes from the document metadata, so the document is
    /// wrapped with a changed <see cref="DocumentMetadata.RasterDpi"/>. A page is <c>(int)(size in points × dpi / 72)</c> pixels.
    /// </summary>
    public static Result Render(GoldenDocument document, int dpi)
    {
        var pages = new RasterDocument(document.Create(), dpi).GenerateImages().ToList();
        return new Result(document.Heavy ? pages.Take(HeavyDocumentPages).ToList() : pages, pages.Count);
    }

    private sealed class RasterDocument(IDocument inner, int dpi) : IDocument
    {
        public DocumentMetadata GetMetadata()
        {
            var metadata = inner.GetMetadata();
            metadata.RasterDpi = dpi;
            return metadata;
        }

        public void Compose(IDocumentContainer container) => inner.Compose(container);
    }
}
