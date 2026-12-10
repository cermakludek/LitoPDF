using LitoPDF.Fluent;
using LitoPDF.GoldenDocuments;

// Exports the golden documents for the external validators (qpdf, pdfcpu, veraPDF) and for manual review.
//   export <dir> [name ...]   writes <dir>/<name>.pdf for every (or the named) golden document
//   list                      prints the names

switch (args)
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
        Console.Error.WriteLine("Usage: LitoPDF.GoldenDocuments export <dir> [name ...] | list");
        return 2;
}
