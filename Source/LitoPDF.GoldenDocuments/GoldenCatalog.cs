using LitoPDF.GoldenDocuments.Documents;

namespace LitoPDF.GoldenDocuments;

/// <summary>
/// Every golden document. Tests, validators and benchmarks iterate this list, so a document added here is
/// covered everywhere. Names are stable (see <see cref="GoldenDocument.Name"/>).
/// </summary>
public static class GoldenCatalog
{
    public static readonly GoldenDocument GridExport5000 = new(
        "grid-export-5000", "Grid export, 5 000 rows, A4 landscape, repeated header, page X of Y",
        GoldenDocumentKind.Business, () => new GridExport(5000), Heavy: true);

    public static readonly GoldenDocument AcceptanceProtocol = new(
        "acceptance-protocol", "Client acceptance protocol with hyperlink placeholders for signatures",
        GoldenDocumentKind.Business, () => new AcceptanceProtocol());

    public static readonly GoldenDocument Small = new(
        "small", "One page, heading and two paragraphs",
        GoldenDocumentKind.Business, () => new SmallDocument());

    public static IReadOnlyList<GoldenDocument> All { get; } =
    [
        GridExport5000,
        AcceptanceProtocol,
        Small,
    ];

    public static GoldenDocument Get(string name) =>
        All.FirstOrDefault(d => d.Name == name) ?? throw new ArgumentException($"Unknown golden document '{name}'.", nameof(name));
}
