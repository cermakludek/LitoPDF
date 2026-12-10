using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;

namespace LitoPDF.GoldenDocuments.Documents;

/// <summary>One A4 page with a heading and two paragraphs: the fixed cost of generating any document.</summary>
public sealed class SmallDocument : IDocument
{
    public DocumentMetadata GetMetadata() => Fixed.Metadata("Malý dokument");

    public void Compose(IDocumentContainer container) => container.Page(page =>
    {
        page.Size(PageSizes.A4);
        page.Margin(50);
        page.DefaultTextStyle(x => x.FontSize(11));

        page.Content().Column(column =>
        {
            column.Spacing(10);
            column.Item().Text("Oznámení o změně termínu").FontSize(16).SemiBold();
            column.Item().Text("Vážený zákazníku, oznamujeme Vám, že termín předání díla se posouvá na 15. 1. 2027. " +
                               "Důvodem je rozšíření rozsahu o modul Dovolené, který byl schválen změnovým řízením.");
            column.Item().Text("S pozdravem").Italic();
            column.Item().Text("Intelis s.r.o.");
        });
    });
}
