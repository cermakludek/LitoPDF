using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;

namespace LitoPDF.GoldenDocuments.Documents;

/// <summary>
/// Annual project report over several pages with a document outline (WI-07355): chapters and sections marked as headings
/// of levels 1 to 3 (one level-3 heading directly under a level-1 heading), an explicit bookmark for the appendix and
/// one for a table, a heading with an explicit title, a repeated page header and "Strana X z Y".
/// </summary>
public sealed class ReportWithOutline : IDocument
{
    /// <summary>The expected outline: title, page and children, in document order.</summary>
    public static readonly OutlineItem[] Outline =
    [
        new("1 Úvod", 1,
        [
            new("1.1 Účel zprávy", 1),
            new("1.2 Rozsah a zdroje dat", 1),
        ]),
        new("2 Hospodaření projektů", 2,
        [
            new("2.1 Náklady a výnosy", 2,
            [
                new("2.1.1 Mzdové náklady", 2),
                new("Tabulka 1 – Přehled podle projektů", 3),
            ]),
            new("2.2 Odchylky od rozpočtu", 4),
        ]),
        new("3 Rizika a doporučení", 5,
        [
            new("3.0.1 Závislost na klíčových lidech", 5),
        ]),
        new("Příloha A – Seznam projektů", 6),
    ];

    private static readonly string[] Sentences =
    [
        "Zpráva shrnuje průběh projektů oddělení vývoje za rok 2026 a porovnává skutečnost s plánem.",
        "Údaje pocházejí z výkazů práce, schválených faktur a z evidence změnových požadavků.",
        "Čísla jsou uvedena v korunách českých bez DPH, není-li výslovně uvedeno jinak.",
        "Příliš žluťoučký kůň úpěl ďábelské ódy, zatímco tým dokončoval poslední iteraci.",
        "Odchylky nad deset procent jsou komentovány a mají přiřazeného odpovědného pracovníka.",
        "Rozpočet byl dvakrát upraven změnovým řízením, vždy se souhlasem zadavatele.",
    ];

    private static readonly (string Code, string Name, decimal Costs, decimal Revenue)[] Projects =
    [
        ("PRJ-00262", "Intercom – interní systém", 1_845_300m, 2_310_000m),
        ("PRJ-00187", "Portál zákazníka", 642_150.5m, 598_000m),
        ("PRJ-00301", "Účetní rozhraní", 318_900m, 405_500m),
        ("PRJ-00315", "Mobilní docházka", 127_400m, 0m),
        ("PRJ-00322", "Migrace dat Easy8", 88_250m, 120_000m),
    ];

    public DocumentMetadata GetMetadata() => Fixed.Metadata("Výroční zpráva projektů 2026");

    public void Compose(IDocumentContainer container) => container.Page(page =>
    {
        page.Size(PageSizes.A4);
        page.Margin(50);
        page.DefaultTextStyle(x => x.FontSize(10.5f).LineHeight(1.3f));

        page.Header().Element(c => Parts.Header(c, "Výroční zpráva projektů 2026", "RPT-2026-001", "Oddělení vývoje"));
        page.Footer().Element(Parts.PageFooter);

        page.Content().PaddingVertical(10).Column(column =>
        {
            column.Spacing(8);

            Chapter(column, "1 Úvod");
            Section(column, "1.1 Účel zprávy");
            Paragraphs(column, 3, 0);
            Section(column, "1.2 Rozsah a zdroje dat");
            Paragraphs(column, 4, 1);
            column.Item().PageBreak();

            Chapter(column, "2 Hospodaření projektů");
            Paragraphs(column, 2, 2);
            Section(column, "2.1 Náklady a výnosy");
            Paragraphs(column, 2, 3);
            column.Item().Heading(3).Text("2.1.1 Mzdové náklady").FontSize(11).SemiBold();
            Paragraphs(column, 6, 4);
            column.Item().Bookmark("Tabulka 1 – Přehled podle projektů", 3).Element(ProjectTable);
            Paragraphs(column, 8, 5);
            Section(column, "2.2 Odchylky od rozpočtu");
            Paragraphs(column, 5, 0);
            column.Item().PageBreak();

            Chapter(column, "3 Rizika a doporučení");
            // a level-3 heading right under a level-1 heading: it nests under chapter 3
            column.Item().Heading(3, "3.0.1 Závislost na klíčových lidech").Row(row =>
            {
                row.ConstantItem(16).Height(16).Background(Colors.Orange.Medium);
                row.ConstantItem(8);
                row.RelativeItem().Text("Riziko: závislost na klíčových lidech").FontSize(11).SemiBold();
            });
            Paragraphs(column, 4, 3);
            column.Item().PageBreak();

            column.Item().Bookmark("Příloha A – Seznam projektů").Text("Příloha A – Seznam projektů").FontSize(16).Bold();
            foreach (var project in Projects)
                column.Item().Element(c => Parts.Field(c, project.Code, project.Name));
        });
    });

    private static void Chapter(ColumnDescriptor column, string title) =>
        column.Item().PaddingTop(6).Heading(1).Text(title).FontSize(16).Bold();

    private static void Section(ColumnDescriptor column, string title) =>
        column.Item().PaddingTop(4).Heading(2).Text(title).FontSize(13).SemiBold();

    private static void Paragraphs(ColumnDescriptor column, int count, int offset)
    {
        for (var i = 0; i < count; i++)
        {
            var first = (offset + i) % Sentences.Length;
            column.Item().Text($"{Sentences[first]} {Sentences[(first + 2) % Sentences.Length]} {Sentences[(first + 4) % Sentences.Length]}");
        }
    }

    private static void ProjectTable(IContainer container) => container.Table(table =>
    {
        table.ColumnsDefinition(columns =>
        {
            columns.ConstantColumn(70);
            columns.RelativeColumn();
            columns.ConstantColumn(90);
            columns.ConstantColumn(90);
        });

        table.Header(header =>
        {
            header.Cell().Element(Parts.HeaderCell).Text("Projekt").SemiBold();
            header.Cell().Element(Parts.HeaderCell).Text("Název").SemiBold();
            header.Cell().Element(Parts.HeaderCell).AlignRight().Text("Náklady").SemiBold();
            header.Cell().Element(Parts.HeaderCell).AlignRight().Text("Výnosy").SemiBold();
        });

        foreach (var project in Projects)
        {
            table.Cell().Element(Parts.BodyCell).Text(project.Code);
            table.Cell().Element(Parts.BodyCell).Text(project.Name);
            table.Cell().Element(Parts.BodyCell).AlignRight().Text(Parts.Money(project.Costs));
            table.Cell().Element(Parts.BodyCell).AlignRight().Text(Parts.Money(project.Revenue));
        }
    });

    /// <summary>An outline item as a reader shows it: title, 1-based page number, children.</summary>
    public sealed record OutlineItem(string Title, int Page, OutlineItem[]? Children = null);
}
