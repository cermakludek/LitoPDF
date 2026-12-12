using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;

namespace LitoPDF.GoldenDocuments.Documents;

/// <summary>
/// Paragraph typography: justified Czech and Polish paragraphs with first-line indents and spacing between paragraphs,
/// spans of different styles inside a justified line, a heading in small capitals (Source Sans 3, which has the
/// <c>smcp</c> feature that Lato lacks), a line in small capitals from both cases (one glyph for "K" and "k", written with
/// <c>/ActualText</c>), descriptions clamped to two lines with an ellipsis, standard ligatures turned on and tabular
/// figures in a table of amounts.
/// </summary>
public sealed class ParagraphFeatures : IDocument
{
    /// <summary>The family of the small-capitals font, registered for this document only.</summary>
    public const string SmallCapsFamily = "Source Sans 3";

    public const string Title = "Typografie odstavců";
    public const string Heading = "Výroční zpráva o činnosti za rok 2026";

    public const string CzechFirst =
        "Společnost v roce 2026 dokončila převod všech provozních agend do jednotného informačního systému. " +
        "Žádosti o dovolenou, cestovní příkazy, výkazy práce i požadavky na fakturaci se nyní schvalují elektronicky, " +
        "takže průměrná doba vyřízení klesla z pěti pracovních dnů na necelé dva.";

    public const string CzechSecond =
        "Největší přínos přinesla automatická kontrola rozpočtu: objednávka, která by překročila schválený limit střediska, " +
        "se zastaví ještě před odesláním dodavateli a vedoucí dostane upozornění s přehledem čerpání.";

    public const string Polish =
        "W roku 2026 oddział w Krakowie przejął obsługę klientów z całej Polski południowej. Zespół wdrożył nowe zasady " +
        "rozliczania delegacji, dzięki którym zwrot kosztów podróży trwa teraz najwyżej tydzień, a wszystkie dokumenty " +
        "są przechowywane w jednym miejscu.";

    public const string Ligatures = "Ligatury zapnuté: office, affix, fluffy, flow, Kafka, offline.";

    public const string AllSmallCaps = "Kapitálky ze všech písmen: Kraków, Kladno";

    public static readonly (string Project, string Description, decimal Amount)[] Projects =
    [
        ("Modernizace skladu", "Výměna regálového systému, nové čtečky čárových kódů, napojení skladových pohybů na účetnictví a školení obsluhy ve dvou směnách.", 1_284_500.00m),
        ("Zákaznický portál", "Samoobsluha pro objednávky a reklamace, sledování zásilek, elektronické faktury ke stažení a přihlášení přes firemní účet.", 917_340.50m),
        ("Úspora energie", "Měření spotřeby po halách, regulace vytápění podle obsazenosti a výměna osvětlení za LED.", 211_110.00m),
        ("Bezpečnost", "Audit přístupů.", 48_000.00m),
    ];

    /// <summary>Source Sans 3 (the font file of the unit tests, embedded in this assembly), registered per document.</summary>
    internal static readonly byte[] SmallCapsFont = LoadFont();

    private static byte[] LoadFont()
    {
        using var stream = typeof(ParagraphFeatures).Assembly.GetManifestResourceStream("LitoPDF.GoldenDocuments.Fonts.SourceSans3-Regular.otf")
            ?? throw new InvalidOperationException("The Source Sans 3 font is not embedded in the golden documents.");
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    public DocumentMetadata GetMetadata()
    {
        var metadata = Fixed.Metadata(Title);
        metadata.Settings = new DocumentSettings { Fonts = { SmallCapsFont } };
        return metadata;
    }

    public void Compose(IDocumentContainer container) => container.Page(page =>
    {
        page.Size(PageSizes.A4);
        page.Margin(40);
        page.DefaultTextStyle(x => x.FontSize(10.5f));

        page.Header().Element(c => Parts.Header(c, Title, "TYP-00001", "Zarovnání do bloku, odsazení, zkrácení textu a funkce OpenType"));

        page.Content().PaddingVertical(12).Column(column =>
        {
            column.Spacing(12);

            column.Item().Heading(1).Text(Heading).FontFamily(SmallCapsFamily).FontSize(20).SmallCaps().FontColor(Colors.Blue.Darken3);

            column.Item().Text("Čeština – do bloku, odsazení prvního řádku, mezera mezi odstavci").FontSize(12).SemiBold();
            column.Item().Text(text =>
            {
                text.AlignJustify();
                text.FirstLineIndent(18);
                text.ParagraphSpacing(6);
                text.Span(CzechFirst + "\n");
                text.Span("Největší přínos ");
                text.Span("přinesla automatická kontrola rozpočtu").Bold();
                text.Span(CzechSecond["Největší přínos přinesla automatická kontrola rozpočtu".Length..]);
            });

            column.Item().Text("Polski – wyjustowany akapit z wcięciem").FontSize(12).SemiBold();
            column.Item().Text(text =>
            {
                text.AlignJustify();
                text.FirstLineIndent(18);
                text.Span(Polish);
            });

            column.Item().Text("Projekty – popis zkrácený na dva řádky, částky tabulkovými číslicemi").FontSize(12).SemiBold();
            column.Item().Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.RelativeColumn(2);
                    columns.RelativeColumn(4);
                    columns.RelativeColumn(2);
                });

                table.Header(header =>
                {
                    header.Cell().Element(Parts.HeaderCell).Text("Projekt").SemiBold();
                    header.Cell().Element(Parts.HeaderCell).Text("Popis").SemiBold();
                    header.Cell().Element(Parts.HeaderCell).AlignRight().Text("Rozpočet").SemiBold();
                });

                foreach (var (project, description, amount) in Projects)
                {
                    table.Cell().Element(Parts.BodyCell).Text(project);
                    table.Cell().Element(Parts.BodyCell).Text(text =>
                    {
                        text.ClampLines(2);
                        text.Span(description);
                    });
                    table.Cell().Element(Parts.BodyCell).AlignRight().Text(Parts.Money(amount)).TabularNumbers();
                }

                table.Cell().ColumnSpan(2).Element(Parts.BodyCell).Text("Celkem").SemiBold();
                table.Cell().Element(Parts.BodyCell).AlignRight().Text(Parts.Money(Projects.Sum(x => x.Amount))).SemiBold().TabularNumbers();
            });

            column.Item().Text("Funkce OpenType").FontSize(12).SemiBold();
            column.Item().Text(text =>
            {
                text.Line("Výchozí (bez ligatur): office, affix, fluffy, flow, Kafka, offline.");
                text.Span(Ligatures).Ligatures();
            });
            // all small capitals draw "K" and "k" with one glyph: the run of the second carries its text as /ActualText
            column.Item().Text(AllSmallCaps).FontFamily(SmallCapsFamily).FontSize(12).AllSmallCaps();
            column.Item().Text(text =>
            {
                text.Span("Proporcionální číslice: 1 111 111,11 Kč · 8 888 888,88 Kč");
            });
            column.Item().Text(text =>
            {
                text.Span("Tabulkové číslice: 1 111 111,11 Kč · 8 888 888,88 Kč").TabularNumbers();
            });

            column.Item().Width(150).Background(Colors.Grey.Lighten4).Padding(6).Text(text =>
            {
                text.AlignJustify(letterSpacingForSingleWords: true);
                text.Span("Nejpravděpodobnější výsledek");
            });
        });

        page.Footer().Element(Parts.PageFooter);
    });
}
