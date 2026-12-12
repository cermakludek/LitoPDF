using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;

namespace LitoPDF.GoldenDocuments.Documents;

/// <summary>
/// Edge case: the paging features in one document. Different headers on odd and even pages (<c>ShowOnOddPages</c>,
/// <c>ShowOnEvenPages</c>), a note in the footer of the last page only (<c>ShowIf</c> with the page info), record cards
/// kept on one page (<c>PreventPageBreak</c>) and a record taller than a page that is split where it starts, status
/// badges as wide as their text (<c>ShrinkHorizontal</c>), a table whose cells span the rows of a project across a page
/// break under a repeated header, and a remarks table whose last cells reach the bottom of the page
/// (<c>ExtendLastCellsToPageBottom</c>).
/// </summary>
public sealed class PagingFeatures : IDocument
{
    public const string Title = "Kniha záznamů o údržbě";

    public DocumentMetadata GetMetadata() => Fixed.Metadata(Title);

    public void Compose(IDocumentContainer container) => container.Page(page =>
    {
        page.Size(PageSizes.A4);
        page.Margin(36);
        page.DefaultTextStyle(x => x.FontSize(10));

        page.Header().Column(column =>
        {
            // a book: the outer edge of a right-hand (odd) page is on the right, of a left-hand (even) page on the left
            column.Item().ShowOnOddPages().Element(c => PageHeader(c, outerEdgeRight: true));
            column.Item().ShowOnEvenPages().Element(c => PageHeader(c, outerEdgeRight: false));
        });

        page.Content().PaddingVertical(10).Column(column =>
        {
            column.Spacing(8);

            column.Item().Text("1 Záznamy o zásazích").FontSize(14).Bold();
            column.Item().Text("Každý záznam je karta, která se nedělí mezi strany: když se na stranu už nevejde, " +
                               "začne celá na další straně. Záznam delší než celá strana se rozdělí hned tam, kde začíná.");

            for (var i = 0; i < Records.Length; i++)
                column.Item().PreventPageBreak().Element(c => RecordCard(c, i + 1, Records[i]));

            column.Item().PreventPageBreak().Element(LongRecord);

            column.Item().Text("2 Rozpis prací podle zakázek").FontSize(14).Bold();
            column.Item().Element(WorkTable);

            column.Item().PageBreak();
            column.Item().Text("3 Poznámky a převzetí").FontSize(14).Bold();
            column.Item().Element(RemarksTable);
        });

        page.Footer().Column(column =>
        {
            column.Item().ShowIf(info => info.IsLast).AlignCenter().PaddingBottom(2)
                .Text("Konec knihy záznamů – další záznamy pokračují v novém svazku.").FontSize(8).Italic();
            column.Item().Element(Parts.PageFooter);
        });
    });

    private static void PageHeader(IContainer container, bool outerEdgeRight) =>
        container.PaddingBottom(6).BorderBottom(1).BorderColor(Colors.Grey.Lighten1).PaddingBottom(4).Row(row =>
        {
            if (outerEdgeRight)
            {
                row.RelativeItem().Text(Title).SemiBold();
                row.AutoItem().Text("Lichá strana – vnější okraj vpravo").FontColor(Colors.Grey.Darken2);
            }
            else
            {
                row.AutoItem().Text("Sudá strana – vnější okraj vlevo").FontColor(Colors.Grey.Darken2);
                row.RelativeItem().AlignRight().Text("Provozovna Dolní Lhota, hala B").SemiBold();
            }
        });

    private sealed record Record(string Date, string Machine, string Status, string Color, string[] Lines);

    private static readonly Record[] Records =
    [
        new("2. 11. 2026", "Lis LP-400", "Hotovo", "#2E7D32",
        [
            "Výměna těsnění hydraulického válce, kontrola tlaku 21 MPa.",
            "Doplněn olej HM 46 (4 l), únik oleje odstraněn.",
            "Zkušební provoz 30 minut bez závad.",
        ]),
        new("5. 11. 2026", "Frézka FV-25", "Čeká na díl", "#EF6C00",
        [
            "Hlučnost vřetene při otáčkách nad 2 000 ot./min.",
            "Objednáno ložisko 7206 BEP (dodání do 14 dnů).",
            "Stroj provozovat jen do 1 500 ot./min.",
            "Obsluha poučena, záznam podepsán vedoucím směny.",
        ]),
        new("9. 11. 2026", "Kompresor K-12", "Hotovo", "#2E7D32",
        [
            "Pravidelná údržba po 1 000 motohodinách.",
            "Vyměněn vzduchový filtr a olej, vyčištěn chladič.",
            "Zkontrolován pojistný ventil, revizní štítek obnoven.",
        ]),
        new("12. 11. 2026", "Pásová pila PP-310", "Hotovo", "#2E7D32",
        [
            "Prasklý pilový pás vyměněn za nový (bimetal 27 × 0,9 mm).",
            "Seřízeno vedení pásu a napnutí podle návodu výrobce.",
            "Ochranný kryt doplněn o chybějící šroub.",
        ]),
        new("16. 11. 2026", "Jeřábová dráha JD-5", "Kontrola", "#1565C0",
        [
            "Roční revize jeřábové dráhy podle ČSN ISO 9927-1.",
            "Opotřebení kol pojezdu v toleranci, mazání provedeno.",
            "Koncové vypínače funkční, zkouška přetížení 125 % bez závad.",
            "Revizní zpráva č. RZ-118/2026 uložena v kanceláři mistra.",
            "Další revize nejpozději 16. 11. 2027.",
        ]),
        new("20. 11. 2026", "Svářečka MIG-250", "Hotovo", "#2E7D32",
        [
            "Vyměněn bovden hořáku a kontaktní průvlak.",
            "Kalibrace proudu ověřena měřicím přístrojem.",
            "Kabely bez poškození izolace.",
        ]),
        new("24. 11. 2026", "Vrtačka VR-32", "Čeká na díl", "#EF6C00",
        [
            "Vůle v pinole, opravu nutno provést v servisu výrobce.",
            "Stroj označen cedulkou „mimo provoz“ a odpojen.",
            "Přeprava do servisu domluvena na 3. 12. 2026.",
        ]),
    ];

    /// <summary>A record card: date, machine and a status badge as wide as its text, then the record lines.</summary>
    private static void RecordCard(IContainer container, int number, Record record) =>
        container.Border(1).BorderColor(Colors.Grey.Lighten1).Background(Colors.Grey.Lighten5).Padding(8).Column(column =>
        {
            column.Spacing(3);

            column.Item().Row(row =>
            {
                row.RelativeItem().Text($"Záznam č. {number} · {record.Date} · {record.Machine}").SemiBold();

                // the badge takes only the width of its text, at the end of the row
                row.ConstantItem(110).AlignRight().ShrinkHorizontal()
                    .Background(record.Color).PaddingHorizontal(6).PaddingVertical(1)
                    .Text(record.Status).FontSize(8).Bold().FontColor(Colors.White);
            });

            foreach (var line in record.Lines)
                column.Item().PaddingLeft(10).Text($"– {line}");

            column.Item().PaddingTop(2).Text("Provedl: J. Novotný · Převzal: mistr směny").FontSize(8).FontColor(Colors.Grey.Darken1);
        });

    /// <summary>A record taller than a page: kept together where possible, so it is split where it starts.</summary>
    private static void LongRecord(IContainer container) =>
        container.Border(1).BorderColor(Colors.Grey.Lighten1).Padding(8).Column(column =>
        {
            column.Spacing(2);
            column.Item().Text("Záznam č. 8 · 27. 11. 2026 · Generální oprava linky L2 (protokol měření)").SemiBold();

            for (var i = 1; i <= 64; i++)
                column.Item().PaddingLeft(10).Text($"Měřicí bod {i:00}: vůle {Fixed.Number(0.02m + i % 7 * 0.01m)} mm, " +
                                                    $"teplota ložiska {40 + i % 9} °C – v toleranci.");
        });

    private sealed record Job(string Code, string Name, string[] Tasks);

    private static readonly Job[] Jobs =
    [
        new("ZAK-2611", "Rekonstrukce lisovny", ["Demontáž starého lisu", "Úprava základu", "Montáž lisu LP-400", "Připojení hydrauliky", "Revize elektroinstalace", "Zkušební provoz"]),
        new("ZAK-2614", "Údržba kompresorové stanice", ["Výměna filtrů", "Kontrola rozvodů", "Těsnost spojů"]),
        new("ZAK-2620", "Modernizace jeřábové dráhy", ["Výměna kolejnic", "Nové koncové vypínače", "Zatěžovací zkouška", "Revizní zpráva", "Školení obsluhy"]),
        new("ZAK-2627", "Generální oprava linky L2", ["Demontáž převodovky", "Výměna ložisek", "Vyvážení rotoru", "Měření vibrací", "Kompletace", "Seřízení", "Předání do provozu"]),
    ];

    /// <summary>
    /// The project cell spans the rows of its tasks and holds a longer description, so a project continues across a page
    /// break: the rest of its cell goes on at the top of the next page under the repeated header.
    /// </summary>
    private static void WorkTable(IContainer container) => container.Table(table =>
    {
        table.ColumnsDefinition(columns =>
        {
            columns.RelativeColumn(2.2f);
            columns.RelativeColumn(3);
            columns.ConstantColumn(60);
        });

        table.Header(header =>
        {
            header.Cell().Element(Parts.HeaderCell).Text("Zakázka").SemiBold();
            header.Cell().Element(Parts.HeaderCell).Text("Úkon").SemiBold();
            header.Cell().Element(Parts.HeaderCell).AlignRight().Text("Hodiny").SemiBold();
        });

        var hours = 0;

        foreach (var job in Jobs)
        {
            table.Cell().RowSpan((uint)job.Tasks.Length).BorderBottom(1).BorderColor(Colors.Grey.Lighten1).Padding(3).Column(column =>
            {
                column.Item().Text(job.Code).SemiBold();
                column.Item().Text(job.Name);

                foreach (var note in new[] { "Odpovědný: Ing. Petr Malý", "Termín: do 31. 12. 2026", "Rozpočet schválen", "Materiál ze skladu B2", "Práce v sobotu jen po dohodě" })
                    column.Item().Text(note).FontSize(8).FontColor(Colors.Grey.Darken2);
            });

            for (var i = 0; i < job.Tasks.Length; i++)
            {
                hours = hours % 11 + 2;
                var last = i == job.Tasks.Length - 1;

                table.Cell().Element(c => TaskCell(c, last)).Text(job.Tasks[i]);
                table.Cell().Element(c => TaskCell(c, last)).AlignRight().Text($"{hours},0");
            }
        }
    });

    private static IContainer TaskCell(IContainer container, bool lastOfJob) => lastOfJob
        ? container.BorderBottom(1).BorderColor(Colors.Grey.Lighten1).PaddingVertical(3).PaddingHorizontal(2)
        : Parts.BodyCell(container);

    /// <summary>A form for handwritten remarks: the last row reaches the bottom of the page, the signatures are its footer.</summary>
    private static void RemarksTable(IContainer container) => container.Table(table =>
    {
        table.ColumnsDefinition(columns =>
        {
            columns.ConstantColumn(70);
            columns.RelativeColumn();
        });

        table.Header(header =>
        {
            header.Cell().Element(Parts.HeaderCell).Text("Datum").SemiBold();
            header.Cell().Element(Parts.HeaderCell).Text("Poznámka").SemiBold();
        });

        foreach (var (date, remark) in new[]
                 {
                     ("30. 11. 2026", "Frézka FV-25: ložisko dodáno, výměna naplánována na 2. 12. 2026."),
                     ("1. 12. 2026", "Vrtačka VR-32 předána do servisu, předpokládaný návrat 15. 12. 2026."),
                     ("", ""),
                 })
        {
            table.Cell().Border(0.5f).BorderColor(Colors.Grey.Lighten1).Padding(4).Text(date);
            table.Cell().Border(0.5f).BorderColor(Colors.Grey.Lighten1).Padding(4).Text(remark);
        }

        table.ExtendLastCellsToPageBottom();

        table.Footer(footer =>
        {
            footer.Cell().ColumnSpan(2).PaddingTop(12).Row(row =>
            {
                row.RelativeItem().Text("Předal: ____________________");
                row.RelativeItem().AlignRight().Text("Převzal: ____________________");
            });
        });
    });
}
