using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.GoldenDocuments;
using LitoPDF.Infrastructure;

namespace LitoPDF.RegressionTests.Infrastructure;

/// <summary>Renders the pages of a golden document to PNG with the library's own raster output (<c>GenerateImages</c>).</summary>
internal static class PageRenderer
{
    /// <summary>
    /// 96 DPI: text stays legible in a diff (A4 = 794 × 1123 px) and a page stays around 50–100 kB as PNG.
    /// The raster DPI comes from the document metadata, so the document is wrapped with a changed <see cref="DocumentMetadata.RasterDpi"/>.
    /// </summary>
    public const int Dpi = 96;

    /// <summary>Of a heavy document only the first pages are compared visually.</summary>
    public const int HeavyDocumentPages = 3;

    public static IReadOnlyList<byte[]> Render(GoldenDocument document)
    {
        var pages = new RasterDocument(document.Create(), Dpi).GenerateImages();
        return (document.Heavy ? pages.Take(HeavyDocumentPages) : pages).ToList();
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
