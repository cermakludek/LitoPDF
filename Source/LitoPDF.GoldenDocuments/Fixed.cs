using LitoPDF.Drawing;

namespace LitoPDF.GoldenDocuments;

/// <summary>
/// Fixed inputs of the golden documents. Every document must be byte-deterministic: no clock, no random numbers,
/// no culture-dependent formatting (numbers and dates are formatted with <see cref="Culture"/>).
/// </summary>
public static class Fixed
{
    public static readonly DateTime Timestamp = new(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>Czech formatting regardless of the culture of the machine or CI runner.</summary>
    public static readonly System.Globalization.CultureInfo Culture = System.Globalization.CultureInfo.GetCultureInfo("cs-CZ");

    public static DocumentMetadata Metadata(string title) => new()
    {
        Title = title,
        Author = "LitoPDF golden documents",
        Subject = "Golden document for tests and benchmarks",
        Creator = "LitoPDF.GoldenDocuments",
        CreationDate = Timestamp,
        ModifiedDate = Timestamp,
        Language = "cs-CZ",
        PdfConformance = Conformance,
        Accessibility = Accessibility,
    };

    /// <summary>
    /// The PDF/A level of every golden document created after it is set (the export tool's <c>--conformance</c>);
    /// default none.
    /// </summary>
    public static PdfConformance Conformance { get; set; } = PdfConformance.None;

    /// <summary>Tagged PDF or PDF/UA-1 of every golden document created after it is set (<c>--conformance pdfua1</c>); default none.</summary>
    public static PdfAccessibility Accessibility { get; set; } = PdfAccessibility.None;

    /// <summary>Namespace of the caller-defined XMP properties of the golden documents.</summary>
    public const string XmpNamespace = "https://github.com/cermakludek/LitoPDF/ns/golden-documents/1.0/";

    /// <summary>Formats a number the Czech way ("12 345,50"), independent of the current culture.</summary>
    public static string Number(decimal value, string format = "N2") => value.ToString(format, Culture);
}
