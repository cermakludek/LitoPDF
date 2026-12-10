using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;

namespace LitoPDF.GoldenDocuments.Documents;

/// <summary>
/// Edge case: right-to-left content direction (<c>ContentFromRightToLeft</c> on the page) with Latin text. Rows,
/// tables and inline text mirror: the first row item and the first table column are on the right, text aligns right.
/// The default font Lato has no Hebrew or Arabic glyphs (a missing glyph throws), so real right-to-left scripts
/// come with the font fallback of WI-07353; until then this document covers the mirrored layout only.
/// </summary>
public sealed class RightToLeftLayout : IDocument
{
    public DocumentMetadata GetMetadata() => Fixed.Metadata("Rozvržení zprava doleva");

    public void Compose(IDocumentContainer container) => container.Page(page =>
    {
        page.Size(PageSizes.A4);
        page.Margin(40);
        page.DefaultTextStyle(x => x.FontSize(10));
        page.ContentFromRightToLeft();

        page.Header().Element(c => Parts.Header(c, "Rozvržení zprava doleva", "EDGE-002", "Latinka v obráceném směru obsahu"));

        page.Content().PaddingVertical(12).Column(column =>
        {
            column.Spacing(14);

            column.Item().Text("První položka řádku je vpravo, poslední vlevo:").SemiBold();
            column.Item().Row(row =>
            {
                row.Spacing(10);
                row.ConstantItem(80).Background(Colors.Blue.Lighten4).Padding(6).Text("1. pevná");
                row.RelativeItem().Background(Colors.Green.Lighten4).Padding(6).Text("2. relativní, roztažená");
                row.ConstantItem(80).Background(Colors.Orange.Lighten4).Padding(6).Text("3. pevná");
            });

            column.Item().Text("Tabulka – první sloupec vpravo:").SemiBold();
            column.Item().Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.ConstantColumn(30);
                    columns.RelativeColumn(3);
                    columns.RelativeColumn();
                });

                table.Header(header =>
                {
                    foreach (var title in new[] { "#", "Položka", "Částka" })
                        header.Cell().Element(Parts.HeaderCell).Text(title).SemiBold();
                });

                foreach (var (index, item, amount) in new[] { (1, "Analýza", 34_800m), (2, "Implementace", 125_425m), (3, "Školení", 20_800m) })
                {
                    table.Cell().Element(Parts.BodyCell).Text($"{index}");
                    table.Cell().Element(Parts.BodyCell).Text(item);
                    table.Cell().Element(Parts.BodyCell).Text(Parts.Money(amount));
                }
            });

            column.Item().Text("Odstavec bez zarovnání se v tomto směru zarovná doprava. Druhá věta je delší, aby se " +
                               "odstavec zalomil na více řádků a bylo vidět zarovnání všech řádků k pravému okraji.");

            column.Item().AlignLeft().Width(200).Border(1).Padding(6).Text("Box zarovnaný vlevo");

            column.Item().ContentFromLeftToRight().Row(row =>
            {
                row.ConstantItem(80).Background(Colors.Grey.Lighten3).Padding(6).Text("zleva 1");
                row.RelativeItem().Padding(6).Text("Vnořený obsah zleva doprava uvnitř stránky zprava doleva.");
            });
        });

        page.Footer().Element(Parts.PageFooter);
    });
}
