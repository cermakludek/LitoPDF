using System.Diagnostics;
using System.Linq;
using NUnit.Framework;
using LitoPDF.Drawing;
using LitoPDF.Examples.Engine;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;

namespace LitoPDF.Examples
{
    public class ContinuousPageDocument : IDocument
    {
        public DocumentMetadata GetMetadata() => DocumentMetadata.Default;

        public void Compose(IDocumentContainer container)
        {
            container.Page(page =>
            {
                page.Margin(20);
                page.ContinuousSize(150);
                
                page.Header().Text("Header");
                
                page.Content().PaddingVertical(10).Border(1).Padding(10).Column(column =>
                {
                    foreach (var index in Enumerable.Range(1, 100))
                        column.Item().Text($"Line {index}").FontColor(Placeholders.Color());
                });
                
                page.Footer().Text("Footer");
            });
        }
    }
    
    public class ContinuousPageExamples
    {
        [Test]
        public void ContinuousPage()
        {
            var path = "example.pdf";
            new ContinuousPageDocument().GeneratePdf(path);
            PlatformUtils.PlatformUtils.OpenResult(path);
        }
    }
}
