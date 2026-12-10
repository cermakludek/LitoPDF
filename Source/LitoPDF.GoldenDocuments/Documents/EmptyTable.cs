using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;

namespace LitoPDF.GoldenDocuments.Documents;

/// <summary>
/// Edge case: tables without any body row. One has only a header, one a header and a footer, and the page goes on
/// with text after them, as an export of a grid with no matching records does.
/// </summary>
public sealed class EmptyTable : IDocument
{
    public DocumentMetadata GetMetadata() => Fixed.Metadata("Prázdná tabulka");

    public void Compose(IDocumentContainer container) => container.Page(page =>
    {
        page.Size(PageSizes.A4.Landscape());
        page.Margin(30);
        page.DefaultTextStyle(x => x.FontSize(9));

        page.Header().Element(c => Parts.Header(c, "Přehled výkazů – export", "EDGE-003", "Filtr: období 1. 1. 2030 – 31. 1. 2030 (bez záznamů)"));

        page.Content().PaddingVertical(10).Column(column =>
        {
            column.Spacing(12);

            column.Item().Table(table =>
            {
                Columns(table);
                table.Header(header =>
                {
                    foreach (var title in Titles)
                        header.Cell().Element(Parts.HeaderCell).Text(title).SemiBold();
                });
            });

            column.Item().Text("Žádné záznamy neodpovídají filtru.").Italic().FontColor(Colors.Grey.Darken1);

            column.Item().Table(table =>
            {
                Columns(table);
                table.Header(header =>
                {
                    foreach (var title in Titles)
                        header.Cell().Element(Parts.HeaderCell).Text(title).SemiBold();
                });
                table.Footer(footer =>
                {
                    footer.Cell().ColumnSpan((uint)Titles.Length).BorderTop(1).PaddingTop(4).AlignRight().Text("Celkem: 0 záznamů, 0,00 h");
                });
            });
        });

        page.Footer().Element(Parts.PageFooter);
    });

    private static readonly string[] Titles = ["Datum", "Pracovník", "Projekt", "Úkol", "Popis", "Hodiny", "Stav"];

    private static void Columns(TableDescriptor table) => table.ColumnsDefinition(columns =>
    {
        columns.ConstantColumn(60);
        columns.RelativeColumn(1.5f);
        columns.RelativeColumn(1.5f);
        columns.RelativeColumn(1.5f);
        columns.RelativeColumn(3);
        columns.ConstantColumn(50);
        columns.ConstantColumn(70);
    });
}
