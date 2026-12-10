using System.Net.Http;
using NUnit.Framework;
using LitoPDF.Examples.Engine;
using LitoPDF.Fluent;
using LitoPDF.Infrastructure;

namespace LitoPDF.Examples
{
    public class LoremPicsum : IComponent
    {
        public bool Greyscale { get; }

        public LoremPicsum(bool greyscale)
        {
            Greyscale = greyscale;
        }
        
        public void Compose(IContainer container)
        {
            var url = "https://picsum.photos/300/200";

            if (Greyscale)
                url += "?grayscale";

            using var client = new HttpClient();
            client.DefaultRequestHeaders.UserAgent.ParseAdd("LitoPDF/1.0");
            
            var response = client.GetByteArrayAsync(url).GetAwaiter().GetResult();
            container.Image(response);
        }
    }
    
    public class LoremPicsumExample
    {
        [Test]
        [Explicit("Downloads images from picsum.photos; needs network.")]
        public void LoremPicsum()
        {
            RenderingTest
                .Create()
                .PageSize(350, 280)
                .ProducePdf()
                .ShowResults()
                .Render(container =>
                {
                    container
                        .Background("#FFF")
                        .Padding(25)
                        .Column(column =>
                        {
                            column.Spacing(10);

                            column
                                .Item()
                                .Component(new LoremPicsum(true));
                    
                            column
                                .Item()
                                .AlignRight()
                                .Text("From Lorem Picsum");
                        });
                });
        }
    }
}
