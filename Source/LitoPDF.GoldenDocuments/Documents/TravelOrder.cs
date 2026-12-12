using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;

namespace LitoPDF.GoldenDocuments.Documents;

/// <summary>
/// Travel order (cestovní příkaz) for a business trip to Kraków: traveller, purpose, transport, the legs of the
/// journey, per diems and advance, and a diagonal "KOPIE" watermark in the page foreground.
/// Imitates the travel order of an ERP.
/// </summary>
public sealed class TravelOrder : IDocument
{
    private static readonly (string When, string From, string To, string Transport, int Kilometres)[] Legs =
    [
        ("7. 12. 2026 6:30", "Brno", "Ostrava", "osobní automobil 4BA 1234", 170),
        ("7. 12. 2026 9:15", "Ostrava", "Kraków (Polsko)", "osobní automobil 4BA 1234", 165),
        ("9. 12. 2026 14:00", "Kraków (Polsko)", "Brno", "osobní automobil 4BA 1234", 335),
    ];

    public DocumentMetadata GetMetadata() => Fixed.Metadata("Cestovní příkaz CP-00031");

    public void Compose(IDocumentContainer container) => container.Page(page =>
    {
        page.Size(PageSizes.A4);
        page.Margin(40);
        page.DefaultTextStyle(x => x.FontSize(9.5f));

        page.Header().Element(c => Parts.Header(c, "Cestovní příkaz", "CP-00031", "Zahraniční pracovní cesta"));

        page.Content().PaddingVertical(12).Column(column =>
        {
            column.Spacing(12);

            column.Item().Column(fields =>
            {
                fields.Spacing(3);
                fields.Item().Element(c => Parts.Field(c, "Cestující:", "Ing. Václav Šťastný, osobní číslo 0312"));
                fields.Item().Element(c => Parts.Field(c, "Účel cesty:", "Zavedení modulu Cestovní příkazy u zákazníka Łódzkie Zakłady Mięsne Sp. z o.o."));
                fields.Item().Element(c => Parts.Field(c, "Místo jednání:", "ul. Świętego Wawrzyńca 22, 31-060 Kraków"));
                fields.Item().Element(c => Parts.Field(c, "Doba cesty:", "7. 12. 2026 6:30 – 9. 12. 2026 19:45"));
                fields.Item().Element(c => Parts.Field(c, "Spolucestující:", "Jiří Novotný"));
                fields.Item().Element(c => Parts.Field(c, "Projekt:", "PRJ-00262 Meridian"));
            });

            column.Item().Text("Průběh cesty").FontSize(12).SemiBold();

            column.Item().Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.RelativeColumn(1.6f);
                    columns.RelativeColumn(1.4f);
                    columns.RelativeColumn(1.4f);
                    columns.RelativeColumn(2.2f);
                    columns.RelativeColumn(0.7f);
                });

                table.Header(header =>
                {
                    foreach (var title in new[] { "Odjezd", "Odkud", "Kam", "Dopravní prostředek", "km" })
                        header.Cell().Element(Parts.HeaderCell).Text(title).SemiBold();
                });

                foreach (var (when, from, to, transport, kilometres) in Legs)
                {
                    table.Cell().Element(Parts.BodyCell).Text(when);
                    table.Cell().Element(Parts.BodyCell).Text(from);
                    table.Cell().Element(Parts.BodyCell).Text(to);
                    table.Cell().Element(Parts.BodyCell).Text(transport);
                    table.Cell().Element(Parts.BodyCell).AlignRight().Text($"{kilometres}");
                }

                table.Cell().ColumnSpan(4).PaddingTop(4).AlignRight().Text("Celkem km").SemiBold();
                table.Cell().PaddingTop(4).AlignRight().Text($"{Legs.Sum(x => x.Kilometres)}").SemiBold();
            });

            column.Item().Text("Náhrady").FontSize(12).SemiBold();

            column.Item().Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.RelativeColumn(3);
                    columns.RelativeColumn();
                });

                foreach (var (label, amount) in new[]
                         {
                             ("Zahraniční stravné 2 dny × 40 EUR (kurz 24,30 Kč/EUR)", 1_944m),
                             ("Tuzemské stravné 7. a 9. 12. 2026", 466m),
                             ("Jízdní náhrady 670 km × 5,80 Kč", 3_886m),
                             ("Ubytování – Hotel Pod Wawelem, 2 noci", 5_120m),
                             ("Záloha vyplacená před cestou", -8_000m),
                         })
                {
                    table.Cell().Element(Parts.BodyCell).Text(label);
                    table.Cell().Element(Parts.BodyCell).AlignRight().Text(Parts.Money(amount));
                }

                table.Cell().PaddingTop(4).AlignRight().Text("Doplatek zaměstnanci").Bold();
                table.Cell().PaddingTop(4).AlignRight().Text(Parts.Money(3_416m)).Bold();
            });

            column.Item().PaddingTop(20).Row(row =>
            {
                row.Spacing(30);
                foreach (var label in new[] { "Podpis cestujícího", "Schválil vedoucí", "Likvidace – účtárna" })
                {
                    row.RelativeItem().Column(c =>
                    {
                        c.Item().Height(36).BorderBottom(1);
                        c.Item().PaddingTop(3).Text(label).FontSize(8);
                    });
                }
            });
        });

        page.Footer().Element(Parts.PageFooter);

        page.Foreground().Element(c => Parts.Watermark(c, "KOPIE"));
    });
}
