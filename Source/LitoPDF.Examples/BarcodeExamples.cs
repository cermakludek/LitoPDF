using System.IO;
using NUnit.Framework;
using LitoPDF.Drawing;
using LitoPDF.Examples.Engine;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;

namespace LitoPDF.Examples
{
    public class BarcodeExamples
    {
        [Test]
        public void Example()
        {
            FontManager.RegisterFont(File.OpenRead("LibreBarcode39-Regular.ttf"));
            
            RenderingTest
                .Create()
                .PageSize(400, 200)
                .ShowResults()
                .Render(container =>
                {
                    container
                        .Background(Colors.White)
                        .AlignCenter()
                        .AlignMiddle()
                        .Text("*LitoPDF*")
                        .FontFamily("Libre Barcode 39")
                        .FontSize(64);
                });
        }
    }
}
