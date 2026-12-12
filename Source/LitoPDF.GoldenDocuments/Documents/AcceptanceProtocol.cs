using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;

namespace LitoPDF.GoldenDocuments.Documents;

/// <summary>
/// Client acceptance protocol: parties, a table of delivered items with totals, a box for the client's remarks and two
/// signature areas, all of them native form fields: a multi-line text field and two empty signature fields over
/// the boxes, which stay ordinary content (borders), so the page looks as before. Imitates the acceptance protocol of
/// the host application, which drew hyperlink placeholders and turned them into fields afterwards.
/// </summary>
public sealed class AcceptanceProtocol : IDocument
{
    private static readonly (string Item, decimal Hours, decimal Rate)[] Lines =
    [
        ("Analýza požadavků a návrh řešení", 24, 1_450),
        ("Implementace modulu Cestovní příkazy", 86.5m, 1_450),
        ("Úprava tiskových sestav – čeština, polština, slovenština", 12, 1_200),
        ("Testování a akceptace u zákazníka", 16, 1_100),
        ("Školení uživatelů (2 dny)", 16, 1_300),
        ("Projektové řízení", 10.25m, 1_600),
    ];

    /// <summary>The names of the form fields.</summary>
    public const string RemarksField = "remarks";
    public const string SupplierSignatureField = "supplierSignature";
    public const string ClientSignatureField = "clientSignature";

    public DocumentMetadata GetMetadata() => Fixed.Metadata("Akceptační protokol ACP-00042");

    public void Compose(IDocumentContainer container) => container.Page(page =>
    {
        page.Size(PageSizes.A4);
        page.Margin(40);
        page.DefaultTextStyle(x => x.FontSize(10));

        page.Header().Row(row =>
        {
            row.RelativeItem().Column(column =>
            {
                column.Item().Text("Akceptační protokol").FontSize(18).Bold();
                column.Item().Text("ACP-00042 · projekt PRJ-00262 Meridian").FontColor(Colors.Grey.Darken2);
            });
            row.ConstantItem(140).AlignRight().Text($"Datum: {Fixed.Timestamp.ToString("d. M. yyyy", Fixed.Culture)}");
        });

        page.Content().PaddingVertical(16).Column(column =>
        {
            column.Spacing(12);

            column.Item().Row(row =>
            {
                row.Spacing(20);
                row.RelativeItem().Element(c => Party(c, "Dodavatel", "Alfaris s.r.o.", "Vinohradská 1511/230, 100 00 Praha 10", "IČO 12345678"));
                row.RelativeItem().Element(c => Party(c, "Odběratel", "Zákazník a.s.", "Žižkova 42, 602 00 Brno", "IČO 87654321"));
            });

            column.Item().Text("Odběratel potvrzuje převzetí těchto plnění:");

            column.Item().Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.ConstantColumn(24);
                    columns.RelativeColumn(5);
                    columns.RelativeColumn(1.2f);
                    columns.RelativeColumn(1.5f);
                    columns.RelativeColumn(1.8f);
                });

                table.Header(header =>
                {
                    foreach (var title in new[] { "#", "Položka", "Hodiny", "Sazba", "Celkem" })
                        header.Cell().BorderBottom(1).PaddingBottom(4).Text(title).SemiBold();
                });

                var total = 0m;
                for (var i = 0; i < Lines.Length; i++)
                {
                    var (item, hours, rate) = Lines[i];
                    var amount = hours * rate;
                    total += amount;
                    table.Cell().PaddingVertical(3).Text($"{i + 1}");
                    table.Cell().PaddingVertical(3).Text(item);
                    table.Cell().PaddingVertical(3).AlignRight().Text(Fixed.Number(hours));
                    table.Cell().PaddingVertical(3).AlignRight().Text($"{Fixed.Number(rate)} Kč");
                    table.Cell().PaddingVertical(3).AlignRight().Text($"{Fixed.Number(amount)} Kč");
                }

                table.Cell().ColumnSpan(4).BorderTop(1).PaddingTop(4).AlignRight().Text("Celkem bez DPH").SemiBold();
                table.Cell().BorderTop(1).PaddingTop(4).AlignRight().Text($"{Fixed.Number(total)} Kč").SemiBold();
            });

            column.Item().Text("Výhrady odběratele:");
            column.Item().Height(60).Border(1).BorderColor(Colors.Grey.Lighten1)
                .TextField(RemarksField, new TextFieldOptions { Multiline = true, Tooltip = "Výhrady odběratele" });

            column.Item().PaddingTop(20).Row(row =>
            {
                row.Spacing(40);
                row.RelativeItem().Element(c => Signature(c, "Za dodavatele", SupplierSignatureField));
                row.RelativeItem().Element(c => Signature(c, "Za odběratele", ClientSignatureField));
            });
        });

        page.Footer().AlignCenter().Text(text =>
        {
            text.Span("Strana ");
            text.CurrentPageNumber();
            text.Span(" z ");
            text.TotalPages();
        });
    });

    private static void Party(IContainer container, string role, string name, string address, string id) =>
        container.Border(1).BorderColor(Colors.Grey.Lighten1).Padding(8).Column(column =>
        {
            column.Item().Text(role).FontSize(8).FontColor(Colors.Grey.Darken1);
            column.Item().Text(name).SemiBold();
            column.Item().Text(address);
            column.Item().Text(id);
        });

    private static void Signature(IContainer container, string label, string field) =>
        container.Column(column =>
        {
            column.Item().Height(50).BorderBottom(1).SignatureField(field, $"{label} – podpis");
            column.Item().PaddingTop(4).Text(label).FontSize(9);
            column.Item().Text("Jméno, datum, podpis").FontSize(8).FontColor(Colors.Grey.Darken1);
        });
}
