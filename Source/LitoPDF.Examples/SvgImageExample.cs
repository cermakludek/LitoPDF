using NUnit.Framework;
using LitoPDF.Examples.Engine;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;

namespace LitoPDF.Examples
{
    public class SvgImageExample
    {
        // parsed once, shared by every document (an SvgImage is immutable and thread-safe)
        private static readonly SvgImage Icon = SvgImage.FromFile("pdf-icon.svg");

        [Test]
        public void BorderRadius()
        {
            RenderingTest
                .Create()
                .PageSize(175, 100)
                .ProduceImages()
                .ShowResults()
                .Render(container =>
                {
                    container
                        .Background(Colors.Grey.Lighten2)
                        .Padding(25)
                        .Svg(Icon, ImageScaling.FitArea);
                });
        }
    }
}