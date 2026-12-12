using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;

namespace LitoPDF.GoldenDocuments.Documents;

/// <summary>
/// Edge case: words longer than the column they are in (a long Czech word and an identifier without any break
/// opportunity, a URL that may break only after its slashes and hyphens, UAX #14) in narrow table columns and a narrow
/// row item. The text must stay inside its column and the layout must not fail.
/// </summary>
public sealed class LongWordNarrowColumn : IDocument
{
    public const string CzechWord = "Nejneobhospodařovávatelnějšími";
    public const string Identifier = "INV_REQ_2026_11_PRJ00262_ZAKAZNIK_AS_BRNO_KOREKCE_DPH_DRUHA_VERZE_FINALNI";
    public const string Url = "https://meridian.example/projekty/PRJ-00262/pozadavky-na-fakturaci/IRQ-00017/prilohy/vykaz";

    public DocumentMetadata GetMetadata() => Fixed.Metadata("Dlouhé slovo v úzkém sloupci");

    public void Compose(IDocumentContainer container) => container.Page(page =>
    {
        page.Size(PageSizes.A4);
        page.Margin(40);
        page.DefaultTextStyle(x => x.FontSize(8.5f));

        page.Header().Element(c => Parts.Header(c, "Dlouhé slovo v úzkém sloupci", "EDGE-001"));

        page.Content().PaddingVertical(12).Column(column =>
        {
            column.Spacing(16);

            column.Item().Text("Tabulka s úzkými sloupci (40, 60 a 80 bodů):").SemiBold();
            column.Item().Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.ConstantColumn(40);
                    columns.ConstantColumn(60);
                    columns.ConstantColumn(80);
                    columns.RelativeColumn();
                });

                foreach (var title in new[] { "40 b", "60 b", "80 b", "Zbytek" })
                    table.Cell().Element(Parts.HeaderCell).Text(title).SemiBold();

                foreach (var word in new[] { CzechWord, Identifier, Url })
                {
                    table.Cell().Element(Cell).Text(word);
                    table.Cell().Element(Cell).Text(word);
                    table.Cell().Element(Cell).Text(word);
                    table.Cell().Element(Cell).Text(word);
                }
            });

            column.Item().Text("Řádek s úzkou položkou vlevo a vpravo:").SemiBold();
            column.Item().Row(row =>
            {
                row.Spacing(8);
                row.ConstantItem(50).Element(Cell).Text(CzechWord);
                row.RelativeItem().Element(Cell).Text($"Obsah mezi úzkými položkami. {Identifier}");
                row.ConstantItem(50).Element(Cell).Text(Url).FontSize(8);
            });

            column.Item().Text("Dlouhé slovo uprostřed běžného odstavce:").SemiBold();
            column.Item().Width(220).Element(Cell).Text(
                $"Tato věta obsahuje slovo {CzechWord} a také identifikátor {Identifier}, za nímž text pokračuje.");
        });

        page.Footer().Element(Parts.PageFooter);
    });

    private static IContainer Cell(IContainer container) =>
        container.Border(0.5f).BorderColor(Colors.Grey.Lighten1).Padding(3);
}
