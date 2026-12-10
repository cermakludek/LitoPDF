using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;

namespace LitoPDF.GoldenDocuments.Documents;

/// <summary>
/// Leave request (žádost o dovolenou) still in draft: employee, leave type and dates, the balance of leave days, the
/// approval route, and a diagonal semi-transparent "NÁVRH" watermark in the page foreground over the content.
/// Imitates the leave request of an ERP.
/// </summary>
public sealed class LeaveRequest : IDocument
{
    public DocumentMetadata GetMetadata() => Fixed.Metadata("Žádost o dovolenou LV-00049");

    public void Compose(IDocumentContainer container) => container.Page(page =>
    {
        page.Size(PageSizes.A4);
        page.Margin(40);
        page.DefaultTextStyle(x => x.FontSize(10));

        page.Header().Element(c => Parts.Header(c, "Žádost o dovolenou", "LV-00049", "Stav: rozpracováno (návrh)"));

        page.Content().PaddingVertical(14).Column(column =>
        {
            column.Spacing(14);

            column.Item().Column(fields =>
            {
                fields.Spacing(3);
                fields.Item().Element(c => Parts.Field(c, "Zaměstnanec:", "Petra Svobodová, osobní číslo 0457"));
                fields.Item().Element(c => Parts.Field(c, "Útvar:", "410 Vývoj, Brno"));
                fields.Item().Element(c => Parts.Field(c, "Druh nepřítomnosti:", "Řádná dovolená"));
                fields.Item().Element(c => Parts.Field(c, "Od – do:", "21. 12. 2026 – 1. 1. 2027"));
                fields.Item().Element(c => Parts.Field(c, "Počet pracovních dní:", "7 (svátky 24.–26. 12. a 1. 1. se nezapočítávají)"));
                fields.Item().Element(c => Parts.Field(c, "Zástup:", "Jiří Novotný"));
            });

            column.Item().Text("Čerpání dovolené v roce 2026").FontSize(12).SemiBold();

            column.Item().Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.RelativeColumn(3);
                    columns.RelativeColumn();
                });

                foreach (var (label, days) in new[]
                         {
                             ("Nárok na dovolenou za rok 2026", 25m),
                             ("Převod z roku 2025", 3.5m),
                             ("Vyčerpáno k 10. 12. 2026", 19m),
                             ("Tato žádost", 7m),
                             ("Zůstatek po schválení", 2.5m),
                         })
                {
                    table.Cell().Element(Parts.BodyCell).Text(label);
                    table.Cell().Element(Parts.BodyCell).AlignRight().Text($"{Fixed.Number(days, "N1")} dne");
                }
            });

            column.Item().Text("Schvalovací postup").FontSize(12).SemiBold();

            column.Item().Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.ConstantColumn(24);
                    columns.RelativeColumn(2);
                    columns.RelativeColumn(2);
                    columns.RelativeColumn(1.5f);
                });

                table.Header(header =>
                {
                    foreach (var title in new[] { "#", "Schvalovatel", "Role", "Stav" })
                        header.Cell().Element(Parts.HeaderCell).Text(title).SemiBold();
                });

                foreach (var (step, person, role, state) in new[]
                         {
                             (1, "Ing. Tomáš Dvořák", "Vedoucí útvaru", "Čeká na odeslání"),
                             (2, "Mgr. Hana Kučerová", "Personální oddělení", "Čeká"),
                         })
                {
                    table.Cell().Element(Parts.BodyCell).Text($"{step}");
                    table.Cell().Element(Parts.BodyCell).Text(person);
                    table.Cell().Element(Parts.BodyCell).Text(role);
                    table.Cell().Element(Parts.BodyCell).Text(state);
                }
            });

            column.Item().Background(Colors.Grey.Lighten4).Padding(8)
                .Text("Žádost dosud nebyla odeslána ke schválení. Po schválení vedoucím útvaru bude dovolená zapsána do " +
                      "docházky a zaměstnanec obdrží potvrzení e-mailem.");
        });

        page.Footer().Element(Parts.PageFooter);

        page.Foreground().Element(c => Parts.Watermark(c, "NÁVRH"));
    });
}
