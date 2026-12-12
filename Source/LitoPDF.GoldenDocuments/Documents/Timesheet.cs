using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;

namespace LitoPDF.GoldenDocuments.Documents;

/// <summary>
/// Monthly timesheet / work report (výkaz práce): two entries for every working day of November 2026 in a table that
/// flows over two pages with a repeated header, then a summary by project and signatures.
/// Imitates the timesheet of an ERP.
/// </summary>
public sealed class Timesheet : IDocument
{
    private static readonly string[] Projects = ["PRJ-00262 Meridian", "PRJ-00187 Portál zákazníka", "PRJ-00301 Účetní rozhraní"];

    private static readonly string[] Tasks =
    [
        "Návrh datového modelu žádostí o dovolenou",
        "Oprava řazení v přehledu výkazů",
        "Revize kódu – modul Cestovní příkazy",
        "Schůzka se zákazníkem, upřesnění požadavků",
        "Úprava exportu do PDF, česká diakritika",
        "Testování schvalovacího procesu",
        "Dokumentace rozhraní pro účetnictví",
    ];

    /// <summary>Working days of November 2026 without the public holiday on 17 November.</summary>
    private static IEnumerable<DateTime> WorkingDays() =>
        Enumerable.Range(1, 30)
            .Select(day => new DateTime(2026, 11, day))
            .Where(date => date.DayOfWeek is not DayOfWeek.Saturday and not DayOfWeek.Sunday && date.Day != 17);

    private static IReadOnlyList<(DateTime Date, string Project, string Task, decimal Hours)> Entries()
    {
        var entries = new List<(DateTime, string, string, decimal)>();
        var index = 0;
        foreach (var date in WorkingDays())
        {
            var first = 2 + index % 5 * 0.5m;
            entries.Add((date, Projects[index % 3], Tasks[index % Tasks.Length], first));
            entries.Add((date, Projects[(index + 1) % 3], Tasks[(index + 3) % Tasks.Length], 8 - first));
            index++;
        }
        return entries;
    }

    public DocumentMetadata GetMetadata() => Fixed.Metadata("Výkaz práce 11/2026 – Petra Svobodová");

    public void Compose(IDocumentContainer container) => container.Page(page =>
    {
        page.Size(PageSizes.A4);
        page.Margin(36);
        page.DefaultTextStyle(x => x.FontSize(9));

        page.Header().Element(c => Parts.Header(c, "Výkaz práce", "TS-2026-11-014", "Petra Svobodová · listopad 2026"));

        var entries = Entries();

        page.Content().PaddingVertical(10).Column(column =>
        {
            column.Spacing(12);

            column.Item().Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.ConstantColumn(62);
                    columns.ConstantColumn(24);
                    columns.RelativeColumn(2.2f);
                    columns.RelativeColumn(4);
                    columns.ConstantColumn(44);
                });

                table.Header(header =>
                {
                    foreach (var title in new[] { "Datum", "Den", "Projekt", "Činnost", "Hodiny" })
                        header.Cell().Element(Parts.HeaderCell).Text(title).SemiBold();
                });

                foreach (var (date, project, task, hours) in entries)
                {
                    table.Cell().Element(Parts.BodyCell).Text(Parts.Date(date));
                    table.Cell().Element(Parts.BodyCell).Text(date.ToString("ddd", Fixed.Culture));
                    table.Cell().Element(Parts.BodyCell).Text(project);
                    table.Cell().Element(Parts.BodyCell).Text(task);
                    table.Cell().Element(Parts.BodyCell).AlignRight().Text(Fixed.Number(hours));
                }

                table.Cell().ColumnSpan(3).PaddingTop(4).AlignRight().Text("Celkem odpracováno").Bold();
                // a cell without content still is a TD, so the totals row keeps its five columns (PDF/UA-1 rule 7.2-43)
                table.Cell().PaddingTop(4).Text("");
                table.Cell().PaddingTop(4).AlignRight().Text(Fixed.Number(entries.Sum(x => x.Hours))).Bold();
            });

            column.Item().ShowEntire().Column(summary =>
            {
                summary.Item().PaddingBottom(4).Text("Souhrn podle projektů").FontSize(11).SemiBold();
                foreach (var group in entries.GroupBy(x => x.Project).OrderBy(x => x.Key, StringComparer.Ordinal))
                {
                    summary.Item().Row(row =>
                    {
                        row.RelativeItem().Text(group.Key);
                        row.ConstantItem(60).AlignRight().Text($"{Fixed.Number(group.Sum(x => x.Hours))} h");
                    });
                }
            });

            column.Item().ShowEntire().PaddingTop(20).Row(row =>
            {
                row.Spacing(40);
                row.RelativeItem().Column(c =>
                {
                    c.Item().Height(36).BorderBottom(1);
                    c.Item().PaddingTop(3).Text("Vypracoval: Petra Svobodová").FontSize(8);
                });
                row.RelativeItem().Column(c =>
                {
                    c.Item().Height(36).BorderBottom(1);
                    c.Item().PaddingTop(3).Text("Schválil: Ing. Tomáš Dvořák").FontSize(8);
                });
            });
        });

        page.Footer().Element(Parts.PageFooter);
    });
}
