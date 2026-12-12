using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.GoldenDocuments;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;

namespace LitoPDF.Benchmarks;

/// <summary>
/// The grid export split into tables of <paramref name="chunk"/> rows, composed up front or each chunk lazily
/// (<c>Lazy</c>): the same output, to measure how much memory lazy composition saves on a large document. The rows
/// and the page are those of <see cref="GoldenDocuments.Documents.GridExport"/>; every chunk repeats the header row.
/// </summary>
public sealed class ChunkedGrid(int rows, int chunk, bool lazy) : IDocument
{
    public DocumentMetadata GetMetadata() => Fixed.Metadata($"Export gridu po částech ({rows} řádků)");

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

        page.Content().PaddingVertical(6).Column(column =>
        {
            for (var start = 1; start <= rows; start += chunk)
            {
                var first = start;
                var last = Math.Min(rows, start + chunk - 1);

                if (lazy)
                    column.Item().Lazy(c => Table(c, first, last));
                else
                    column.Item().Element(c => Table(c, first, last));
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

    private static void Table(IContainer container, int first, int last) => container.Table(table =>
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

        for (var r = first; r <= last; r++)
        {
            table.Cell().ShowEntire().Text($"R{r}");
            for (var c = 1; c <= 8; c++)
                table.Cell().ShowEntire().Text(c == 3
                    ? $"Delší popis položky {r} s diakritikou žluťoučký kůň"
                    : $"{Fixed.Number(r * c, "N0")} Kč");
        }
    });
}
