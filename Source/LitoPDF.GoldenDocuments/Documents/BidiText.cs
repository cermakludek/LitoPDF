using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;

namespace LitoPDF.GoldenDocuments.Documents;

/// <summary>
/// Edge case: bidirectional text (Unicode UAX #9). Czech and Polish paragraphs with Hebrew and Arabic phrases and
/// numbers inside the sentences, right-to-left paragraphs with embedded Latin text and numbers, brackets that mirror in
/// right-to-left runs, an isolated name, and a table whose cells take their direction from their text. The default font
/// Lato has neither script: the document registers Noto Sans Hebrew and Noto Sans Arabic (test fonts of this project,
/// <see cref="TestFonts"/>) and the automatic font fallback draws those characters with them. The language of the
/// document is Czech; per-span languages (<c>/Lang</c> on a structure element) are not supported by LitoPDF yet.
/// </summary>
public sealed class BidiText : IDocument
{
    public const string CzechSentence =
        "Smlouvu o podpoře (hebrejsky הסכם שירות) podepsala firma חברת אור בע״מ dne 12.\u00A03.\u00A02026; arabský partner " +
        "شركة النور للتجارة potvrdil objednávku č. 2026/118 na částku 1\u00A0250,50\u00A0Kč a poděkoval: شكرا جزيلا!";

    public const string PolishSentence =
        "Dostawca z Tel Awiwu (חברת אור בע״מ) potwierdził zamówienie nr 47/2026 z dnia 15.12.2026 na kwotę 3\u00A0400,00\u00A0zł; " +
        "odpowiedź po arabsku brzmiała «مرحبا بالعالم», a po hebrajsku „שלום עולם”.";

    public const string HebrewParagraph =
        "החשבונית מספר INV-2026-0042 על סך 1,250.50 ₪ נשלחה לחברת Modrý Kámen s.r.o. בתאריך 12/03/2026 (כולל מע״מ 21%).";

    public const string ArabicParagraph =
        "تم استلام الطلب رقم ١١٨ من شركة Alfaris s.r.o. بتاريخ 15/12/2026، والمبلغ 3400 CZK.";

    public const string HebrewBrackets = "המחיר (סופי) [מאושר] {לתשלום} <מיידי>.";

    public const string CzechBrackets = "Poznámka (הערה) a odkaz [ראה נספח] zůstávají v závorkách.";

    public const string Isolated = "Hodnocení od \u2067שרה\u2069: 3 hvězdičky.";
    public const string NotIsolated = "Hodnocení od שרה: 3 hvězdičky.";

    public static readonly (string Language, string Text, string Amount)[] Rows =
    [
        ("Čeština", "Platba přijata", "1\u00A0250,50\u00A0Kč"),
        ("Hebrejština", "התשלום התקבל", "₪ 1,250.50"),
        ("Arabština", "تم استلام الدفعة", "١٢٥٠ درهم"),
        ("Smíšený", "Faktura INV-7 pro חברת אור", "3\u00A0400\u00A0Kč"),
        ("Smíšený", "חשבונית INV-7 עבור Alfaris", "₪ 3,400"),
    ];

    public DocumentMetadata GetMetadata()
    {
        var metadata = Fixed.Metadata("Obousměrný text");
        metadata.Settings = new DocumentSettings { Fonts = [TestFonts.NotoSansArabic, TestFonts.NotoSansHebrew] };
        return metadata;
    }

    public void Compose(IDocumentContainer container) => container.Page(page =>
    {
        page.Size(PageSizes.A4);
        page.Margin(40);
        page.DefaultTextStyle(x => x.FontSize(10.5f));

        page.Header().Element(c => Parts.Header(c, "Obousměrný text", "EDGE-004", "Hebrejština a arabština v české a polské větě"));

        page.Content().PaddingVertical(10).Column(column =>
        {
            column.Spacing(9);

            column.Item().Text("Český odstavec s hebrejskými a arabskými výrazy").SemiBold();
            column.Item().Text(CzechSentence);

            column.Item().Text("Polski akapit").SemiBold();
            column.Item().Text(PolishSentence);

            column.Item().Text("Odstavec zprava doleva s latinkou a čísly").SemiBold();
            column.Item().ContentFromRightToLeft().Text(HebrewParagraph);
            column.Item().ContentFromRightToLeft().Text(ArabicParagraph);

            column.Item().Text("Závorky (zrcadlí se v textu zprava doleva)").SemiBold();
            column.Item().ContentFromRightToLeft().Text(HebrewBrackets);
            column.Item().Text(CzechBrackets);

            column.Item().Text("Izolované jméno (RLI … PDI) a totéž bez izolace").SemiBold();
            column.Item().Text(Isolated);
            column.Item().Text(NotIsolated);

            column.Item().Text("Tabulka: směr buňky podle jejího textu").SemiBold();
            column.Item().Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.ConstantColumn(80);
                    columns.RelativeColumn(3);
                    columns.RelativeColumn(2);
                });

                table.Header(header =>
                {
                    foreach (var title in new[] { "Jazyk", "Text", "Částka" })
                        header.Cell().Element(Parts.HeaderCell).Text(title).SemiBold();
                });

                foreach (var (language, text, amount) in Rows)
                {
                    table.Cell().Element(Parts.BodyCell).Text(language);
                    table.Cell().Element(Parts.BodyCell).Text(t =>
                    {
                        t.ParagraphDirectionFromText();
                        t.Span(text);
                    });
                    table.Cell().Element(Parts.BodyCell).Text(t =>
                    {
                        t.ParagraphDirectionFromText();
                        t.Span(amount);
                    });
                }
            });

            column.Item().Text("Dlouhý odstavec zprava doleva (zalomení řádků, zarovnání k pravému okraji)").SemiBold();
            column.Item().ContentFromRightToLeft().Text(string.Join(" ", Enumerable.Repeat(HebrewParagraph, 2)));
        });

        page.Footer().Element(Parts.PageFooter);
    });
}
