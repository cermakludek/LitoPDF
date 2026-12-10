using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;

namespace LitoPDF.GoldenDocuments.Documents;

/// <summary>
/// Invoice request (požadavek na fakturaci): customer, project, invoiced lines with VAT rates, a VAT recapitulation
/// and payment terms on one A4 page. Imitates the invoice request of an ERP.
/// </summary>
public sealed class InvoiceRequest : IDocument
{
    private static readonly (string Text, decimal Quantity, string Unit, decimal Price, int Vat)[] Lines =
    [
        ("Vývoj modulu Cestovní příkazy – listopad 2026", 86.5m, "hod", 1_450, 21),
        ("Konzultace k evidenci dovolených", 12, "hod", 1_300, 21),
        ("Licence – roční podpora (1. 1. 2027 – 31. 12. 2027)", 1, "ks", 48_000, 21),
        ("Školení uživatelů, Brno", 2, "den", 9_800, 21),
        ("Odborná literatura pro tým zákazníka", 3, "ks", 640, 12),
        ("Cestovné Praha – Brno – Praha", 412, "km", 5.6m, 21),
    ];

    public DocumentMetadata GetMetadata()
    {
        // a caller-defined XMP property, so the PDF/A validation covers the extension schema description
        var metadata = Fixed.Metadata("Požadavek na fakturaci IRQ-00017");
        metadata.XmpProperties.Add(new XmpProperty(Fixed.XmpNamespace, "lpgd", "DocumentCode", "IRQ-00017")
        {
            Description = "Business code of the document in Intercom",
            SchemaDescription = "LitoPDF golden documents",
        });
        return metadata;
    }

    public void Compose(IDocumentContainer container) => container.Page(page =>
    {
        page.Size(PageSizes.A4);
        page.Margin(40);
        page.DefaultTextStyle(x => x.FontSize(9.5f));

        page.Header().Element(c => Parts.Header(c, "Požadavek na fakturaci", "IRQ-00017", "Projekt PRJ-00262 · Informační systém Intercom"));

        page.Content().PaddingVertical(12).Column(column =>
        {
            column.Spacing(12);

            column.Item().Row(row =>
            {
                row.Spacing(20);
                row.RelativeItem().Element(c => Parts.Party(c, "Dodavatel", "Intelis s.r.o.",
                    "Vinohradská 1511/230, 100 00 Praha 10", "IČO 12345678, DIČ CZ12345678"));
                row.RelativeItem().Element(c => Parts.Party(c, "Odběratel", "Zákazník a.s.",
                    "Žižkova 42, 602 00 Brno", "IČO 87654321, DIČ CZ87654321"));
            });

            column.Item().Column(fields =>
            {
                fields.Spacing(2);
                fields.Item().Element(c => Parts.Field(c, "Objednávka zákazníka:", "OBJ-2026-0815 ze dne 3. 2. 2026"));
                fields.Item().Element(c => Parts.Field(c, "Období plnění:", "1. 11. 2026 – 30. 11. 2026"));
                fields.Item().Element(c => Parts.Field(c, "Datum zdan. plnění:", "30. 11. 2026"));
                fields.Item().Element(c => Parts.Field(c, "Splatnost:", "14 dní od vystavení faktury"));
                fields.Item().Element(c => Parts.Field(c, "Zadal:", "Jiří Novotný, projektový manažer"));
            });

            column.Item().Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.ConstantColumn(20);
                    columns.RelativeColumn(5);
                    columns.RelativeColumn(1.2f);
                    columns.RelativeColumn(0.8f);
                    columns.RelativeColumn(1.6f);
                    columns.RelativeColumn(0.8f);
                    columns.RelativeColumn(1.9f);
                });

                table.Header(header =>
                {
                    foreach (var title in new[] { "#", "Text položky", "Množství", "MJ", "Cena za MJ", "DPH", "Celkem bez DPH" })
                        header.Cell().Element(Parts.HeaderCell).Text(title).SemiBold();
                });

                for (var i = 0; i < Lines.Length; i++)
                {
                    var (text, quantity, unit, price, vat) = Lines[i];
                    table.Cell().Element(Parts.BodyCell).Text($"{i + 1}");
                    table.Cell().Element(Parts.BodyCell).Text(text);
                    table.Cell().Element(Parts.BodyCell).AlignRight().Text(Fixed.Number(quantity));
                    table.Cell().Element(Parts.BodyCell).Text(unit);
                    table.Cell().Element(Parts.BodyCell).AlignRight().Text(Parts.Money(price));
                    table.Cell().Element(Parts.BodyCell).AlignRight().Text($"{vat} %");
                    table.Cell().Element(Parts.BodyCell).AlignRight().Text(Parts.Money(quantity * price));
                }
            });

            column.Item().AlignRight().Width(300).Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.RelativeColumn();
                    columns.RelativeColumn(1.4f);
                    columns.RelativeColumn(1.2f);
                    columns.RelativeColumn(1.4f);
                });

                table.Header(header =>
                {
                    foreach (var title in new[] { "Sazba", "Základ", "DPH", "Celkem" })
                        header.Cell().Element(Parts.HeaderCell).AlignRight().Text(title).SemiBold();
                });

                var grandTotal = 0m;
                foreach (var group in Lines.GroupBy(x => x.Vat).OrderByDescending(x => x.Key))
                {
                    var basis = group.Sum(x => x.Quantity * x.Price);
                    var vat = Math.Round(basis * group.Key / 100m, 2, MidpointRounding.AwayFromZero);
                    grandTotal += basis + vat;
                    table.Cell().Element(Parts.BodyCell).AlignRight().Text($"{group.Key} %");
                    table.Cell().Element(Parts.BodyCell).AlignRight().Text(Fixed.Number(basis));
                    table.Cell().Element(Parts.BodyCell).AlignRight().Text(Fixed.Number(vat));
                    table.Cell().Element(Parts.BodyCell).AlignRight().Text(Fixed.Number(basis + vat));
                }

                table.Cell().ColumnSpan(3).PaddingTop(4).AlignRight().Text("Celkem k úhradě").Bold();
                table.Cell().PaddingTop(4).AlignRight().Text(Parts.Money(grandTotal)).Bold();
            });

            column.Item().Background(Colors.Grey.Lighten4).Padding(8).Column(note =>
            {
                note.Item().Text("Poznámka pro účtárnu").SemiBold();
                note.Item().Text("Fakturu prosíme zaslat elektronicky na adresu faktury@zakaznik.example. " +
                                 "Ke faktuře přiložte akceptační protokol ACP-00042 a výkaz práce za listopad.");
            });
        });

        page.Footer().Element(Parts.PageFooter);
    });
}
