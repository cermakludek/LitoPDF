using LitoPDF;
using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.GoldenDocuments;

// Exports the golden documents for the external validators (qpdf, pdfcpu, veraPDF) and for manual review.
//   export <dir> [name ...] [--writer skia|litopdf] [--conformance <level>[,pdfua1|,tagged]]
//                                                    writes <dir>/<name>.pdf for every (or the named) golden document,
//                                                    with the given PDF writer (default: Settings.PdfWriter), PDF/A
//                                                    level (none, pdfa2b, 2u, 2a, 3b, 3u, 3a; default none) and
//                                                    accessibility (pdfua1 or tagged; default none), e.g. pdfa3a,pdfua1
//   list                                             prints the names

const string ConformanceUsage =
    "--conformance needs a comma-separated list of 'none', 'pdfa2b', 'pdfa2u', 'pdfa2a', 'pdfa3b', 'pdfa3u', 'pdfa3a', 'pdfua1' and 'tagged'.";

var arguments = args.ToList();
var writerIndex = arguments.IndexOf("--writer");

if (writerIndex >= 0)
{
    if (writerIndex + 1 >= arguments.Count || !Enum.TryParse<PdfWriter>(arguments[writerIndex + 1], ignoreCase: true, out var writer) || !Enum.IsDefined(writer))
    {
        Console.Error.WriteLine("--writer needs 'skia' or 'litopdf'.");
        return 2;
    }

    Settings.PdfWriter = writer;
    arguments.RemoveRange(writerIndex, 2);
}

var conformanceIndex = arguments.IndexOf("--conformance");

if (conformanceIndex >= 0)
{
    // a comma-separated list: a PDF/A level ("pdfa3u", "PdfA3u" or "3u"), "pdfua1" (or "ua1") and "tagged",
    // e.g. "pdfa3a,pdfua1"
    var values = conformanceIndex + 1 < arguments.Count ? arguments[conformanceIndex + 1].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : [];

    if (values.Length == 0)
    {
        Console.Error.WriteLine(ConformanceUsage);
        return 2;
    }

    foreach (var value in values)
    {
        if (value.Equals("pdfua1", StringComparison.OrdinalIgnoreCase) || value.Equals("ua1", StringComparison.OrdinalIgnoreCase))
        {
            Fixed.Accessibility = PdfAccessibility.PdfUA1;
            continue;
        }

        if (value.Equals("tagged", StringComparison.OrdinalIgnoreCase))
        {
            Fixed.Accessibility = PdfAccessibility.Tagged;
            continue;
        }

        var name = value.StartsWith("pdfa", StringComparison.OrdinalIgnoreCase) || value.Equals("none", StringComparison.OrdinalIgnoreCase) ? value : "pdfa" + value;

        if (!Enum.TryParse<PdfConformance>(name, ignoreCase: true, out var conformance) || !Enum.IsDefined(conformance))
        {
            Console.Error.WriteLine(ConformanceUsage);
            return 2;
        }

        Fixed.Conformance = conformance;
    }
    arguments.RemoveRange(conformanceIndex, 2);
}

switch (arguments.ToArray())
{
    case ["list"]:
        foreach (var document in GoldenCatalog.All)
            Console.WriteLine($"{document.Name}\t{document.Kind}\t{document.Description}");
        return 0;

    case ["export", var directory, .. var names]:
        Directory.CreateDirectory(directory);
        var selected = names.Length == 0 ? GoldenCatalog.All : names.Select(GoldenCatalog.Get).ToList();
        foreach (var document in selected)
        {
            var path = Path.Combine(directory, document.Name + ".pdf");
            document.Create().GeneratePdf(path);
            Console.WriteLine($"{path}\t{new FileInfo(path).Length} B");
        }
        return 0;

    default:
        Console.Error.WriteLine("Usage: LitoPDF.GoldenDocuments export <dir> [name ...] [--writer skia|litopdf] [--conformance <level>[,pdfua1|,tagged]] | list");
        return 2;
}
