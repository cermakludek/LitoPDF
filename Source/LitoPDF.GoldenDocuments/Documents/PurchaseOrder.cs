using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;

namespace LitoPDF.GoldenDocuments.Documents;

/// <summary>
/// Purchase order (objednávka) to a supplier: buyer, supplier, delivery address and terms, ordered items with
/// quantities, unit prices and totals, budget line, and the signature of the person who approved it.
/// Imitates the purchase order of an ERP.
/// </summary>
public sealed class PurchaseOrder : IDocument
{
    private static readonly (string Code, string Name, decimal Quantity, string Unit, decimal Price)[] Items =
    [
        ("NB-14-G5", "Notebook 14\" (32 GB RAM, 1 TB SSD), záruka 3 roky", 4, "ks", 38_900),
        ("DOCK-USB4", "Dokovací stanice USB4 se dvěma výstupy", 4, "ks", 5_490),
        ("MON-27-QHD", "Monitor 27\" QHD, výškově nastavitelný", 8, "ks", 7_250),
        ("KBD-CZ", "Klávesnice s českým rozložením, drátová", 4, "ks", 690),
        ("SRV-INST", "Instalace a nastavení pracovních stanic", 6, "hod", 950),
        ("DOPR", "Doprava a vynesení do 3. patra", 1, "ks", 1_200),
    ];

    public DocumentMetadata GetMetadata() => Fixed.Metadata("Objednávka OBJ-00123");

    public void Compose(IDocumentContainer container) => container.Page(page =>
    {
        page.Size(PageSizes.A4);
        page.Margin(40);
        page.DefaultTextStyle(x => x.FontSize(9.5f));

        page.Header().Element(c => Parts.Header(c, "Objednávka", "OBJ-00123", "Nákup vybavení pro vývojový tým"));

        page.Content().PaddingVertical(12).Column(column =>
        {
            column.Spacing(12);

            column.Item().Row(row =>
            {
                row.Spacing(12);
                row.RelativeItem().Element(c => Parts.Party(c, "Objednatel", "Alfaris s.r.o.",
                    "Vinohradská 1511/230, 100 00 Praha 10", "IČO 12345678, DIČ CZ12345678"));
                row.RelativeItem().Element(c => Parts.Party(c, "Dodavatel", "Výpočetní technika Řehoř s.r.o.",
                    "Křižíkova 148/34, 186 00 Praha 8", "IČO 24681357, DIČ CZ24681357"));
                row.RelativeItem().Element(c => Parts.Party(c, "Místo dodání", "Alfaris s.r.o. – kancelář Brno",
                    "Šumavská 416/15, 602 00 Brno", "Kontakt: Lucie Černá, +420 601 234 567"));
            });

            column.Item().Column(fields =>
            {
                fields.Spacing(2);
                fields.Item().Element(c => Parts.Field(c, "Termín dodání:", "nejpozději 18. 12. 2026"));
                fields.Item().Element(c => Parts.Field(c, "Způsob úhrady:", "převodem, splatnost 30 dní"));
                fields.Item().Element(c => Parts.Field(c, "Rozpočet / středisko:", "BUD-2026-07 Vybavení · středisko 410 Vývoj"));
                fields.Item().Element(c => Parts.Field(c, "Nabídka dodavatele:", "č. N-2026-1187 ze dne 1. 12. 2026"));
            });

            column.Item().Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.ConstantColumn(70);
                    columns.RelativeColumn(4);
                    columns.RelativeColumn(1.1f);
                    columns.RelativeColumn(0.7f);
                    columns.RelativeColumn(1.6f);
                    columns.RelativeColumn(1.8f);
                });

                table.Header(header =>
                {
                    foreach (var title in new[] { "Kód", "Název", "Množství", "MJ", "Cena za MJ", "Celkem" })
                        header.Cell().Element(Parts.HeaderCell).Text(title).SemiBold();
                });

                foreach (var (code, name, quantity, unit, price) in Items)
                {
                    table.Cell().Element(Parts.BodyCell).Text(code).FontSize(8);
                    table.Cell().Element(Parts.BodyCell).Text(name);
                    table.Cell().Element(Parts.BodyCell).AlignRight().Text(Fixed.Number(quantity, "N0"));
                    table.Cell().Element(Parts.BodyCell).Text(unit);
                    table.Cell().Element(Parts.BodyCell).AlignRight().Text(Parts.Money(price));
                    table.Cell().Element(Parts.BodyCell).AlignRight().Text(Parts.Money(quantity * price));
                }

                var total = Items.Sum(x => x.Quantity * x.Price);
                table.Cell().ColumnSpan(5).PaddingTop(4).AlignRight().Text("Celkem bez DPH").SemiBold();
                table.Cell().PaddingTop(4).AlignRight().Text(Parts.Money(total)).SemiBold();
                table.Cell().ColumnSpan(5).AlignRight().Text("DPH 21 %");
                table.Cell().AlignRight().Text(Parts.Money(total * 0.21m));
                table.Cell().ColumnSpan(5).AlignRight().Text("Celkem s DPH").Bold();
                table.Cell().AlignRight().Text(Parts.Money(total * 1.21m)).Bold();
            });

            column.Item().Text(text =>
            {
                text.Span("Dodací podmínky: ").SemiBold();
                text.Span("Zboží bude dodáno v originálním balení. Fakturu vystavte až po převzetí celé dodávky a uveďte na ní " +
                          "číslo této objednávky. Dodavatel potvrdí objednávku do tří pracovních dnů. Objednatel si vyhrazuje " +
                          "právo odmítnout dílčí plnění.");
            });

            column.Item().PaddingTop(24).AlignRight().Width(220).Column(signature =>
            {
                signature.Item().Height(40).BorderBottom(1);
                signature.Item().PaddingTop(3).Text("Schválil: Ing. Tomáš Dvořák, jednatel").FontSize(8);
            });
        });

        page.Footer().Element(Parts.PageFooter);
    });
}
