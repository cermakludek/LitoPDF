using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using LitoPDF.Fluent;
using LitoPDF.Infrastructure;
using LitoPDF.UnitTests.TestEngine;
using NUnit.Framework;
using SkiaSharp;

namespace LitoPDF.UnitTests
{
    [TestFixture]
    public class SharedImageRenderingTests
    {
        private static byte[] CreatePng(SKColor color)
        {
            using var bitmap = new SKBitmap(40, 30);
            bitmap.Erase(color);
            using var image = SKImage.FromBitmap(bitmap);
            using var data = image.Encode(SKEncodedImageFormat.Png, 100);
            return data.ToArray();
        }

        private static IDocument Compose(Image image, int pages = 3, int perPage = 2)
        {
            return Document.Create(document =>
            {
                for (var p = 0; p < pages; p++)
                {
                    document.Page(page =>
                    {
                        page.Size(200, 200);
                        page.Margin(10);
                        page.Content().Column(column =>
                        {
                            for (var i = 0; i < perPage; i++)
                                column.Item().Height(40).Image(image, ImageScaling.Resize);
                        });
                    });
                }
            });
        }

        [Test]
        public void OneImageUsedManyTimes_IsDrawnEveryTime()
        {
            using var image = Image.FromBinaryData(CreatePng(SKColors.Red));

            var pdf = RenderedPdf.Render(Compose(image, pages: 3, perPage: 2));

            pdf.PageCount.Should().Be(3);
            pdf.Pages.Select(x => x.ImageCount).Should().Equal(2, 2, 2);
        }

        [Test]
        public void OneImageUsedManyTimes_IsEmbeddedOnce()
        {
            using var image = Image.FromBinaryData(CreatePng(SKColors.Red));

            var shared = RenderedPdf.Render(Compose(image, pages: 3, perPage: 4));
            var single = RenderedPdf.Render(Compose(image, pages: 1, perPage: 1));

            // Twelve uses must not grow the file twelve-fold: the image data is stored once.
            shared.Bytes.Length.Should().BeLessThan(single.Bytes.Length * 3);
        }

        [Test]
        public void OneImage_InSeveralDocuments_GivesTheSameResult()
        {
            using var image = Image.FromBinaryData(CreatePng(SKColors.Green));

            var first = RenderedPdf.Render(Compose(image));
            var second = RenderedPdf.Render(Compose(image));

            second.Pages.Select(x => x.ImageCount).Should().Equal(first.Pages.Select(x => x.ImageCount));
        }

        [Test]
        public void OneImage_InSeveralDocumentsGeneratedInParallel_IsDrawnInAll()
        {
            using var image = Image.FromBinaryData(CreatePng(SKColors.Blue));

            var results = Enumerable.Range(0, 8).AsParallel()
                .Select(_ => RenderedPdf.Render(Compose(image, pages: 2, perPage: 2)))
                .ToList();

            results.Should().OnlyContain(x => x.PageCount == 2 && x.Pages.All(p => p.ImageCount == 2));
        }

        [Test]
        public void DisposingTheOwningImageAfterGeneration_DoesNotAffectTheGeneratedPdf()
        {
            var image = Image.FromBinaryData(CreatePng(SKColors.Red));
            var pdf = RenderedPdf.Render(Compose(image, pages: 1, perPage: 2));

            image.Dispose();

            pdf.Pages.Single().ImageCount.Should().Be(2);
        }

        [Test]
        public void DisposingTheOwningImageAfterGeneration_ThenGeneratingAnotherDocument_Works()
        {
            var image = Image.FromBinaryData(CreatePng(SKColors.Red));
            RenderedPdf.Render(Compose(image, pages: 1, perPage: 1));
            image.Dispose();

            using var other = Image.FromBinaryData(CreatePng(SKColors.Yellow));

            RenderedPdf.Render(Compose(other, pages: 1, perPage: 1)).Pages.Single().ImageCount.Should().Be(1);
        }

        [Test]
        public void GeneratingTwice_WithTheSameImageObject_Works()
        {
            using var image = Image.FromBinaryData(CreatePng(SKColors.Red));
            var document = Compose(image, pages: 1, perPage: 1);

            document.GeneratePdf().Length.Should().BeGreaterThan(0);
            document.GeneratePdf().Length.Should().BeGreaterThan(0);
        }

        [Test]
        public void DifferentImages_AreAllDrawn()
        {
            var images = new List<Image>
            {
                Image.FromBinaryData(CreatePng(SKColors.Red)),
                Image.FromBinaryData(CreatePng(SKColors.Green)),
                Image.FromBinaryData(CreatePng(SKColors.Blue))
            };

            try
            {
                var pdf = RenderedPdf.Render(document => document.Page(page =>
                {
                    page.Size(200, 200);
                    page.Content().Column(column =>
                    {
                        foreach (var image in images)
                            column.Item().Height(40).Image(image, ImageScaling.Resize);
                    });
                }));

                pdf.Pages.Single().ImageCount.Should().Be(3);
            }
            finally
            {
                images.ForEach(x => x.Dispose());
            }
        }

        [Test]
        public void ImageFromBytes_IsDrawn()
        {
            var bytes = CreatePng(SKColors.Red);

            var pdf = RenderedPdf.Render(document => document.Page(page =>
            {
                page.Size(200, 200);
                page.Content().Image(bytes);
            }));

            pdf.Pages.Single().ImageCount.Should().Be(1);
        }
    }
}
