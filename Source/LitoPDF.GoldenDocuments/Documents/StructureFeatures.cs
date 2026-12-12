using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;

namespace LitoPDF.GoldenDocuments.Documents;

/// <summary>
/// The structure elements together: text in two columns with a divider flowing over a page break, a table in three
/// balanced columns that repeats its header in every column, cards that overlap where the z-index decides what is on top,
/// a long table in lazily composed chunks, a stateless dynamic note with the page number, and positions captured for
/// the headings. "Strana X z Y" in the footer.
/// </summary>
public sealed class StructureFeatures : IDocument
{
    private static readonly string[] Sentences =
    [
        "Zpravodaj shrnuje novinky oddělení provozu za listopad 2026 a výhled na první čtvrtletí příštího roku.",
        "Servisní tým uzavřel všechny požadavky s vysokou prioritou do dvou pracovních dnů od nahlášení.",
        "Příliš žluťoučký kůň úpěl ďábelské ódy, zatímco účetní kontrolovala poslední faktury měsíce.",
        "Nové rozhraní pro výkazy práce zkrátilo schvalování o třetinu a snížilo počet vrácených výkazů.",
        "Školení bezpečnosti absolvovalo devadesát dva procent zaměstnanců; zbývající termín je v lednu.",
        "Sklad v Brně přešel na čárové kódy, inventura proto proběhne v polovině obvyklého času.",
        "Zákaznická linka přijala o čtvrtinu méně dotazů díky přehlednějším pokynům v aplikaci.",
    ];

    public static readonly string[] Headings =
    [
        "1 Novinky ve dvou sloupcích",
        "2 Ceník ve třech vyvážených sloupcích",
        "3 Překrývající se karty",
        "4 Přehled požadavků po částech",
    ];

    public DocumentMetadata GetMetadata() => Fixed.Metadata("Zpravodaj provozu – struktura obsahu");

    public void Compose(IDocumentContainer container) => container.Page(page =>
    {
        page.Size(PageSizes.A4);
        page.Margin(40);
        page.DefaultTextStyle(x => x.FontSize(10).LineHeight(1.3f));

        page.Header().Element(c => Parts.Header(c, "Zpravodaj provozu", "ZPR-2026-11", "Listopad 2026"));
        page.Footer().Column(column =>
        {
            // stateless dynamic content: the note depends only on the page number and the total
            column.Item().Dynamic((context, note) => note.AlignCenter().Text(context.PageNumber == context.TotalPages
                    ? "Konec zpravodaje"
                    : "Pokračování na další straně")
                .FontSize(7).FontColor(Colors.Grey.Darken1));
            column.Item().Element(Parts.PageFooter);
        });

        page.Content().PaddingVertical(8).Column(column =>
        {
            column.Spacing(10);

            Heading(column, 0);
            column.Item().MultiColumn(columns =>
            {
                columns.Columns(2);
                columns.Spacing(18);
                columns.Divider(0.5f, Colors.Grey.Lighten1);
                columns.Content().Column(text =>
                {
                    text.Spacing(6);
                    for (var i = 0; i < 26; i++)
                        text.Item().Text($"{i + 1}. {Sentences[i % Sentences.Length]} {Sentences[(i + 3) % Sentences.Length]}");
                });
            });

            Heading(column, 1);
            column.Item().MultiColumn(columns =>
            {
                columns.Columns(3);
                columns.Spacing(12);
                columns.Balanced();
                columns.Content().Table(PriceList);
            });

            Heading(column, 2);
            column.Item().Element(Cards);

            Heading(column, 3);
            column.Item().Column(chunks =>
            {
                // the table in chunks of 12 rows, each composed only when the layout reaches it
                for (var start = 1; start <= 48; start += 12)
                {
                    var first = start;
                    chunks.Item().Lazy(c => RequestChunk(c, first, first + 11));
                }
            });
        });
    });

    private static void Heading(ColumnDescriptor column, int index) =>
        column.Item().PaddingTop(4).CapturePosition($"heading-{index + 1}").Heading(1).Text(Headings[index]).FontSize(14).Bold();

    private static void PriceList(TableDescriptor table)
    {
        table.ColumnsDefinition(columns =>
        {
            columns.RelativeColumn(3);
            columns.RelativeColumn(2);
        });

        table.Header(header =>
        {
            header.Cell().Element(Parts.HeaderCell).Text("Služba").SemiBold();
            header.Cell().Element(Parts.HeaderCell).AlignRight().Text("Cena").SemiBold();
        });

        for (var i = 1; i <= 36; i++)
        {
            table.Cell().Element(Parts.BodyCell).Text($"Služba {i:00}");
            table.Cell().Element(Parts.BodyCell).AlignRight().Text(Parts.Money(150m * i + 49.9m));
        }
    }

    /// <summary>
    /// Three cards in a row, each moved over its left neighbour; the middle card has a higher z-index and lies on top of
    /// both neighbours, the others follow their order.
    /// </summary>
    private static void Cards(IContainer container) => container.Row(row =>
    {
        (string Title, string Color, int ZIndex)[] cards =
        [
            ("Hlášení", Colors.Blue.Lighten4, 0),
            ("Priorita", Colors.Orange.Lighten3, 1),
            ("Archiv", Colors.Green.Lighten4, 0),
        ];

        for (var i = 0; i < cards.Length; i++)
        {
            var (title, color, zIndex) = cards[i];

            row.ConstantItem(150).ZIndex(zIndex).TranslateX(-20 * i).Height(60)
                .Background(color).Border(1).BorderColor(Colors.Grey.Darken1).Padding(8).Column(card =>
                {
                    card.Item().Text(title).Bold();
                    card.Item().Text($"Vrstva {zIndex}").FontSize(8);
                });
        }
    });

    private static void RequestChunk(IContainer container, int first, int last) => container.Table(table =>
    {
        table.ColumnsDefinition(columns =>
        {
            columns.ConstantColumn(60);
            columns.RelativeColumn();
            columns.ConstantColumn(80);
        });

        for (var r = first; r <= last; r++)
        {
            table.Cell().Element(Parts.BodyCell).Text($"POZ-{r:0000}");
            table.Cell().Element(Parts.BodyCell).Text($"Požadavek {r}: {Sentences[r % Sentences.Length].Split(',')[0].TrimEnd('.')}");
            table.Cell().Element(Parts.BodyCell).AlignRight().Text(r % 3 == 0 ? "Vyřízeno" : "Otevřeno");
        }
    });
}
