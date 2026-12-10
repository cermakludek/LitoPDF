using LitoPDF;
using LitoPDF.Fluent;
using LitoPDF.GoldenDocuments;

// Exports the golden documents for the external validators (qpdf, pdfcpu, veraPDF) and for manual review.
//   export <dir> [name ...] [--writer skia|litopdf]   writes <dir>/<name>.pdf for every (or the named) golden document,
//                                                    with the given PDF writer (default: Settings.PdfWriter)
//   list                                             prints the names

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
        Console.Error.WriteLine("Usage: LitoPDF.GoldenDocuments export <dir> [name ...] [--writer skia|litopdf] | list");
        return 2;
}
