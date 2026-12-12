using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;

namespace LitoPDF.GoldenDocuments.Documents;

/// <summary>
/// Export of a data grid to A4 landscape: title and filter in the header, a table with a repeated header row,
/// rows kept whole across pages, "Strana X z Y" in the footer. Imitates the grid exports of a business application.
/// </summary>
public sealed class GridExport(int rows) : IDocument
{
    public DocumentMetadata GetMetadata() => Fixed.Metadata($"Export gridu ({rows} řádků)");

    public void Compose(IDocumentContainer container) => container.Page(page =>
    {
        page.Size(PageSizes.A4.Landscape());
        page.Margin(30);
        page.DefaultTextStyle(x => x.FontSize(8));

        page.Header().Column(column =>
        {
            column.Item().Text("Přehled výkazů – export").FontSize(14).SemiBold();
            column.Item().Text("Filtr: období 1. 1. 2026 – 31. 12. 2026, všichni pracovníci");
        });

        page.Content().PaddingVertical(6).Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                columns.ConstantColumn(50);
                for (var i = 0; i < 8; i++)
                    columns.RelativeColumn();
            });

            table.Header(header =>
            {
                header.Cell().Text("Řádek").SemiBold();
                for (var i = 1; i <= 8; i++)
                    header.Cell().Text($"Sloupec {i}").SemiBold();
            });

            for (var r = 1; r <= rows; r++)
            {
                table.Cell().ShowEntire().Text($"R{r}");
                for (var c = 1; c <= 8; c++)
                    table.Cell().ShowEntire().Text(c == 3
                        ? $"Delší popis položky {r} s diakritikou žluťoučký kůň"
                        : $"{Fixed.Number(r * c, "N0")} Kč");
            }
        });

        page.Footer().AlignRight().Text(text =>
        {
            text.Span("Strana ");
            text.CurrentPageNumber();
            text.Span(" z ");
            text.TotalPages();
        });
    });
}
