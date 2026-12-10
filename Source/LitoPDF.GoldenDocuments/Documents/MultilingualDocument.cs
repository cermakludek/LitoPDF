using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;

namespace LitoPDF.GoldenDocuments.Documents;

/// <summary>
/// Czech, Polish and Slovak on one page: every letter with a diacritic of the three alphabets (lower and upper case,
/// regular, bold and italic), a pangram per language, and a three-language table. The default font (Lato 2.015)
/// covers all of them; the regression tests also check that the text extracts back unchanged.
/// </summary>
public sealed class MultilingualDocument : IDocument
{
    public static readonly (string Language, string Lower, string Upper, string Pangram)[] Languages =
    [
        ("Čeština", "á č ď é ě í ň ó ř š ť ú ů ý ž", "Á Č Ď É Ě Í Ň Ó Ř Š Ť Ú Ů Ý Ž",
            "Příliš žluťoučký kůň úpěl ďábelské ódy."),
        ("Polski", "ą ć ę ł ń ó ś ź ż", "Ą Ć Ę Ł Ń Ó Ś Ź Ż",
            "Pchnąć w tę łódź jeża lub ośm skrzyń fig."),
        ("Slovenčina", "á ä č ď é í ĺ ľ ň ó ô ŕ š ť ú ý ž", "Á Ä Č Ď É Í Ĺ Ľ Ň Ó Ô Ŕ Š Ť Ú Ý Ž",
            "Kŕdeľ ďatľov učí koňa žrať kôru."),
    ];

    private static readonly (string Czech, string Polish, string Slovak)[] Phrases =
    [
        ("Žádost o dovolenou", "Wniosek urlopowy", "Žiadosť o dovolenku"),
        ("Cestovní příkaz", "Polecenie wyjazdu służbowego", "Cestovný príkaz"),
        ("Výkaz práce", "Ewidencja czasu pracy", "Výkaz práce"),
        ("Objednávka", "Zamówienie", "Objednávka"),
        ("Požadavek na fakturaci", "Żądanie wystawienia faktury", "Požiadavka na fakturáciu"),
        ("Schváleno", "Zatwierdzono", "Schválené"),
    ];

    public DocumentMetadata GetMetadata() => Fixed.Metadata("Čeština, polština, slovenština");

    public void Compose(IDocumentContainer container) => container.Page(page =>
    {
        page.Size(PageSizes.A4);
        page.Margin(40);
        page.DefaultTextStyle(x => x.FontSize(10.5f));

        page.Header().Element(c => Parts.Header(c, "Čeština · Polski · Slovenčina", "LNG-00003", "Diakritika tří jazyků"));

        page.Content().PaddingVertical(12).Column(column =>
        {
            column.Spacing(14);

            foreach (var (language, lower, upper, pangram) in Languages)
            {
                column.Item().Column(block =>
                {
                    block.Spacing(3);
                    block.Item().Text(language).FontSize(13).SemiBold();
                    block.Item().Text(lower);
                    block.Item().Text(upper);
                    block.Item().Text(upper).Bold();
                    block.Item().Text(lower).Italic();
                    block.Item().Text(pangram);
                });
            }

            column.Item().Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.RelativeColumn();
                    columns.RelativeColumn();
                    columns.RelativeColumn();
                });

                table.Header(header =>
                {
                    foreach (var title in new[] { "Česky", "Po polsku", "Po slovensky" })
                        header.Cell().Element(Parts.HeaderCell).Text(title).SemiBold();
                });

                foreach (var (czech, polish, slovak) in Phrases)
                {
                    table.Cell().Element(Parts.BodyCell).Text(czech);
                    table.Cell().Element(Parts.BodyCell).Text(polish);
                    table.Cell().Element(Parts.BodyCell).Text(slovak);
                }
            });

            column.Item().Background(Colors.Grey.Lighten4).Padding(8).Text(text =>
            {
                text.Span("Smíšený odstavec: ");
                text.Span("Dodávka do Łodzi byla potvrzena, ").Italic();
                text.Span("zamówienie zostało zrealizowane w terminie, ").Bold();
                text.Span("a faktúru pošleme v pondelok.");
            });
        });

        page.Footer().Element(Parts.PageFooter);
    });
}
