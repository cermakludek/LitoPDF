namespace LitoPDF.Drawing
{
    /// <summary>
    /// The PDF/A conformance level the PDF writer produces (<see cref="DocumentMetadata.PdfConformance"/>). PDF/A
    /// (ISO 19005) is the archival profile of PDF: every font embedded, colours tied to an ICC output intent, XMP metadata,
    /// no encryption and no external content.
    /// </summary>
    /// <remarks>
    /// Levels "b" (basic: the visual appearance is preserved) and "u" (as "b", and all text maps to Unicode, so it can be
    /// searched and copied) and "a" (accessible: "u" and a tagged PDF) are supported by LitoPDF's own writer. PDF/UA-1 is
    /// declared separately (<see cref="DocumentMetadata.Accessibility"/>) and combines with any level, e.g. PDF/A-3a with
    /// PDF/UA-1.
    /// </remarks>
    public enum PdfConformance
    {
        /// <summary>No PDF/A declaration (the default). <see cref="DocumentMetadata.PdfA"/> = true still means <see cref="PdfA2b"/>.</summary>
        None = 0,

        /// <summary>PDF/A-2b (ISO 19005-2, level B).</summary>
        PdfA2b = 1,

        /// <summary>PDF/A-2u (ISO 19005-2, level U: PDF/A-2b and Unicode text).</summary>
        PdfA2u = 2,

        /// <summary>PDF/A-3b (ISO 19005-3, level B; PDF/A-2b that may carry embedded files of any kind).</summary>
        PdfA3b = 3,

        /// <summary>PDF/A-3u (ISO 19005-3, level U).</summary>
        PdfA3u = 4,

        /// <summary>
        /// PDF/A-2a (ISO 19005-2, level A: PDF/A-2u and a tagged PDF with its logical structure). Implies tagging
        /// (<see cref="DocumentMetadata.Accessibility"/> at least <see cref="PdfAccessibility.Tagged"/>) and needs
        /// <see cref="DocumentMetadata.Language"/>.
        /// </summary>
        PdfA2a = 5,

        /// <summary>PDF/A-3a (ISO 19005-3, level A); as <see cref="PdfA2a"/>.</summary>
        PdfA3a = 6,
    }

    /// <summary>How LitoPDF's own writer compresses streams (<see cref="DocumentMetadata.Compression"/>).</summary>
    /// <remarks>
    /// Applies to page content streams, font programs, ToUnicode maps, the ICC profile and images that are not JPEG
    /// (JPEG data is always embedded unchanged). The XMP metadata stream is never compressed, as PDF/A practice expects.
    /// </remarks>
    public enum PdfCompression
    {
        /// <summary>Flate with the balanced level of .NET's <c>CompressionLevel.Optimal</c> (the default).</summary>
        Optimal = 0,

        /// <summary>Flate with the fastest level: larger files, less CPU.</summary>
        Fastest = 1,

        /// <summary>Flate with the strongest level: the smallest files, the most CPU.</summary>
        SmallestSize = 2,

        /// <summary>No compression: streams are written as plain bytes. Meant for reading the PDF source while debugging.</summary>
        None = 3,
    }
}
