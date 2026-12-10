using System.Buffers.Binary;
using System.Text.Json;
using LitoPDF;
using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.GoldenDocuments;

// Exports the golden documents for the external validators (qpdf, pdfcpu, veraPDF), the rendering comparison and manual review.
//   export <dir> [name ...] [--writer skia|litopdf] [--conformance <level>[,pdfua1|,tagged]]
//                                                    writes <dir>/<name>.pdf for every (or the named) golden document,
//                                                    with the given PDF writer (default: Settings.PdfWriter), PDF/A
//                                                    level (none, pdfa2b, 2u, 2a, 3b, 3u, 3a; default none) and
//                                                    accessibility (pdfua1 or tagged; default none), e.g. pdfa3a,pdfua1
//   images <dir> [name ...] [--dpi N]                writes the Skia raster of the pages (GenerateImages, default 96 DPI) to
//                                                    <dir>/<name>/page-NNN.png (heavy documents: the first 3 pages) and
//                                                    <dir>/<name>/pages.json (page count of the whole document, DPI, pixel sizes)
//   list                                             prints the names

var arguments = args.ToList();

if (TakeOption("--writer") is { } writerText)
{
    if (!Enum.TryParse<PdfWriter>(writerText, ignoreCase: true, out var writer) || !Enum.IsDefined(writer))
        return Fail("--writer needs 'skia' or 'litopdf'.");

    Settings.PdfWriter = writer;
}

if (TakeOption("--conformance") is { } conformanceText)
{
    // a comma-separated list: a PDF/A level ("pdfa3u", "PdfA3u" or "3u"), "pdfua1" (or "ua1") and "tagged",
    // e.g. "pdfa3a,pdfua1"
    const string usage = "--conformance needs a comma-separated list of 'none', 'pdfa2b', 'pdfa2u', 'pdfa2a', 'pdfa3b', 'pdfa3u', 'pdfa3a', 'pdfua1' and 'tagged'.";
    var values = conformanceText.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    if (values.Length == 0)
        return Fail(usage);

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
            return Fail(usage);

        Fixed.Conformance = conformance;
    }
}

var dpi = 96;
if (TakeOption("--dpi") is { } dpiText && (!int.TryParse(dpiText, out dpi) || dpi is < 18 or > 600))
    return Fail("--dpi needs a whole number from 18 to 600.");

switch (arguments.ToArray())
{
    case ["list"]:
        foreach (var document in GoldenCatalog.All)
            Console.WriteLine($"{document.Name}\t{document.Kind}\t{document.Description}");
        return 0;

    case ["export", var directory, .. var names]:
        Directory.CreateDirectory(directory);
        foreach (var document in Select(names))
        {
            // a hybrid e-invoice exists only as PDF/A-3; PDF/A-2 cannot carry its XML
            if (document.PdfA3Only && Fixed.Conformance is PdfConformance.PdfA2b or PdfConformance.PdfA2u or PdfConformance.PdfA2a)
            {
                Console.WriteLine($"{document.Name}\tskipped: PDF/A-3 only, not {Fixed.Conformance}");
                continue;
            }

            var path = Path.Combine(directory, document.Name + ".pdf");
            document.Create().GeneratePdf(path);
            Console.WriteLine($"{path}\t{new FileInfo(path).Length} B");
        }
        return 0;

    case ["images", var directory, .. var names]:
        foreach (var document in Select(names))
        {
            var target = Path.Combine(directory, document.Name);
            if (Directory.Exists(target))
                Directory.Delete(target, recursive: true);
            Directory.CreateDirectory(target);

            var raster = GoldenRaster.Render(document, dpi);
            var pages = new List<object>();
            for (var index = 0; index < raster.Pages.Count; index++)
            {
                var png = raster.Pages[index];
                File.WriteAllBytes(Path.Combine(target, $"page-{index + 1:000}.png"), png);
                // IHDR: width and height are the big-endian integers at bytes 16 and 20 of every PNG
                pages.Add(new { width = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16)), height = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20)) });
            }

            var manifest = new { document = document.Name, heavy = document.Heavy, dpi, pageCount = raster.PageCount, pages };
            File.WriteAllText(Path.Combine(target, "pages.json"), JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));
            Console.WriteLine($"{target}\t{raster.Pages.Count} of {raster.PageCount} page(s) at {dpi} DPI");
        }
        return 0;

    default:
        return Fail("Usage: LitoPDF.GoldenDocuments export <dir> [name ...] [--writer skia|litopdf] [--conformance <level>[,pdfua1|,tagged]] | images <dir> [name ...] [--dpi N] | list");
}

string? TakeOption(string name)
{
    var index = arguments.IndexOf(name);
    if (index < 0)
        return null;

    var value = index + 1 < arguments.Count ? arguments[index + 1] : "";
    arguments.RemoveRange(index, Math.Min(2, arguments.Count - index));
    return value;
}

static IReadOnlyList<GoldenDocument> Select(string[] names) =>
    names.Length == 0 ? GoldenCatalog.All : names.Select(GoldenCatalog.Get).ToList();

static int Fail(string message)
{
    Console.Error.WriteLine(message);
    return 2;
}
