using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;

namespace LitoPDF.GoldenDocuments.Documents;

/// <summary>
/// Edge case: a document of exactly 1 000 A5 pages (one section per page, explicit page breaks) with a running header
/// and "Strana X z Y" in the footer. Checks the page limit, page numbering with four digits and the cost per page.
/// </summary>
public sealed class ThousandPages : IDocument
{
    public const int PageCount = 1000;

    public DocumentMetadata GetMetadata() => Fixed.Metadata("Dokument o 1 000 stranách");

    public void Compose(IDocumentContainer container) => container.Page(page =>
    {
        page.Size(PageSizes.A5);
        page.Margin(30);
        page.DefaultTextStyle(x => x.FontSize(9));

        page.Header().BorderBottom(0.5f).PaddingBottom(4).Row(row =>
        {
            row.RelativeItem().Text("Sborník záznamů – zkušební dokument").SemiBold();
            row.ConstantItem(60).AlignRight().Text("EDGE-004");
        });

        page.Content().PaddingVertical(10).Column(column =>
        {
            for (var section = 1; section <= PageCount; section++)
            {
                var number = section;
                column.Item().Column(block =>
                {
                    block.Spacing(6);
                    block.Item().Text($"Oddíl {number}").FontSize(14).SemiBold();
                    block.Item().Text($"Záznam číslo {number} popisuje událost ze dne " +
                                      $"{Parts.Date(new DateTime(2026, 1, 1).AddDays(number % 365))}. " +
                                      "Žluťoučký kůň úpěl ďábelské ódy, zatímco účetní přepočítávala výkazy práce.");
                    block.Item().Row(row =>
                    {
                        row.RelativeItem().Text("Částka").FontColor(Colors.Grey.Darken1);
                        row.RelativeItem().AlignRight().Text(Parts.Money(number * 137.25m));
                    });
                });

                if (section < PageCount)
                    column.Item().PageBreak();
            }
        });

        page.Footer().Element(Parts.PageFooter);
    });
}
