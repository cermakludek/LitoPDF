namespace LitoPDF
{
    /// <summary>The PDF writer used by <c>GeneratePdf</c>, chosen with <see cref="Settings.PdfWriter"/>.</summary>
    public enum PdfWriter
    {
        /// <summary>SkiaSharp's PDF backend (<c>SKDocument</c>), the output of earlier LitoPDF versions.</summary>
        Skia,

        /// <summary>
        /// LitoPDF's own managed writer (docs/adr/0001-own-pdf-writer.md): PDF 1.7, deterministic, fonts embedded as
        /// subsets with ToUnicode maps, the free-drawing <c>Canvas</c> element rasterised at <c>DocumentMetadata.RasterDpi</c>.
        /// </summary>
        LitoPdf,
    }
}
