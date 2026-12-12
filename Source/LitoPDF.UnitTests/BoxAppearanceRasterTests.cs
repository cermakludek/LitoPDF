#nullable enable
using System;
using System.Linq;
using AwesomeAssertions;
using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.Infrastructure;
using NUnit.Framework;
using SkiaSharp;

namespace LitoPDF.UnitTests
{
    /// <summary>
    /// The box appearance (docs/adr/0006-box-appearance.md) in the Skia canvases, checked on the raster output (72 DPI, one
    /// point is one pixel): rounded corners, border alignment, gradients, shadows, clipping and group opacity. The own PDF
    /// writer's drawing of the same document is compared with this raster by the rendering comparison (golden document
    /// <c>box-appearance</c>).
    /// </summary>
    public class BoxAppearanceRasterTests
    {
        /// <summary>A 200 × 200 white page whose content is a 100 × 60 box at (50, 50).</summary>
        private static SKBitmap Render(Action<IContainer> box)
        {
            var image = Document.Create(document => document.Page(page =>
            {
                page.Size(200, 200);
                page.Margin(0);
                page.PageColor("#FFFFFF");
                page.Content().Padding(50).Width(100).Height(60).Element(box);
            })).WithMetadata(new DocumentMetadata { RasterDpi = 72 }).GenerateImages().Single();

            return SKBitmap.Decode(image);
        }

        private static void ShouldBeNear(SKColor actual, SKColor expected, int tolerance = 3)
        {
            Math.Abs(actual.Red - expected.Red).Should().BeLessThanOrEqualTo(tolerance, $"red of {actual} vs {expected}");
            Math.Abs(actual.Green - expected.Green).Should().BeLessThanOrEqualTo(tolerance, $"green of {actual} vs {expected}");
            Math.Abs(actual.Blue - expected.Blue).Should().BeLessThanOrEqualTo(tolerance, $"blue of {actual} vs {expected}");
        }

        private static readonly SKColor White = SKColors.White;
        private static readonly SKColor Red = new(255, 0, 0);
        private static readonly SKColor Blue = new(0, 0, 255);

        [Test]
        public void CornerRadius_LeavesTheCornersEmpty()
        {
            using var bitmap = Render(x => x.CornerRadius(20).Background("#FF0000"));

            ShouldBeNear(bitmap.GetPixel(51, 51), White);
            ShouldBeNear(bitmap.GetPixel(148, 108), White);
            ShouldBeNear(bitmap.GetPixel(100, 51), Red);
            ShouldBeNear(bitmap.GetPixel(51, 80), Red);
        }

        [TestCase("Inside", 51, 45)]
        [TestCase("Center", 47, 43)]
        [TestCase("Outside", 44, 51)]
        public void BorderAlignment_MovesTheBorderAcrossTheEdge(string alignment, int insideBorder, int outsideBorder)
        {
            using var bitmap = Render(x =>
            {
                var box = x.Border(8).BorderColor("#0000FF").ClipContent();
                _ = alignment switch
                {
                    "Inside" => box.BorderAlignmentInside(),
                    "Outside" => box.BorderAlignmentOutside(),
                    _ => box.BorderAlignmentCenter()
                };
            });

            ShouldBeNear(bitmap.GetPixel(insideBorder, 80), Blue);
            ShouldBeNear(bitmap.GetPixel(outsideBorder, 80), White);
        }

        [Test]
        public void LinearGradient_RunsAlongTheAngle()
        {
            using var bitmap = Render(x => x.BackgroundLinearGradient(90, "#FF0000", "#0000FF"));

            // 90°: top to bottom
            ShouldBeNear(bitmap.GetPixel(100, 50), Red, 8);
            ShouldBeNear(bitmap.GetPixel(100, 80), new SKColor(128, 0, 128), 8);
            ShouldBeNear(bitmap.GetPixel(100, 109), Blue, 8);
        }

        [Test]
        public void Shadow_FallsBelowTheBox_ButNotUnderIt()
        {
            using var bitmap = Render(x => x.Shadow("#FF000000", 0, 10, 4).Background("#80FF0000"));

            // below the box the shadow is dark, far away there is none, under the translucent background no shadow shows
            bitmap.GetPixel(100, 114).Red.Should().BeLessThan(100);
            ShouldBeNear(bitmap.GetPixel(100, 150), White);
            ShouldBeNear(bitmap.GetPixel(100, 80), new SKColor(255, 127, 127), 3);
        }

        [Test]
        public void ClipContent_CutsTheContentAtTheRoundedCorners()
        {
            using var bitmap = Render(x => x.CornerRadius(20).ClipContent().Padding(0).Background("#0000FF"));

            // the inner background is a box of its own (no radius), clipped by the outer one
            ShouldBeNear(bitmap.GetPixel(51, 51), White);
            ShouldBeNear(bitmap.GetPixel(100, 80), Blue);
        }

        [Test]
        public void Opacity_BlendsTheContentAsOneLayer()
        {
            using var bitmap = Render(x => x.Opacity(0.5f).Layers(layers =>
            {
                layers.PrimaryLayer().Background("#FF0000");
                layers.Layer().PaddingLeft(50).Background("#0000FF");
            }));

            // red alone at 50 %; where blue covers red, only blue at 50 % (no red shows through)
            ShouldBeNear(bitmap.GetPixel(70, 80), new SKColor(255, 127, 127), 2);
            ShouldBeNear(bitmap.GetPixel(130, 80), new SKColor(127, 127, 255), 2);
        }

        [Test]
        public void TranslucentColours_WithoutAGroup_ShowThroughEachOther()
        {
            using var bitmap = Render(x => x.Layers(layers =>
            {
                layers.PrimaryLayer().Background("#80FF0000");
                layers.Layer().PaddingLeft(50).Background("#800000FF");
            }));

            // the overlap mixes both colours
            var overlap = bitmap.GetPixel(130, 80);
            overlap.Red.Should().BeGreaterThan(40);
            overlap.Blue.Should().BeGreaterThan(100);
        }
    }
}
