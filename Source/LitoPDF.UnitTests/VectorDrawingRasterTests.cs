#nullable enable
using System;
using System.Linq;
using AwesomeAssertions;
using LitoPDF.Drawing;
using LitoPDF.Drawing.Vector;
using LitoPDF.Elements;
using LitoPDF.Fluent;
using LitoPDF.Infrastructure;
using NUnit.Framework;
using SkiaSharp;

namespace LitoPDF.UnitTests
{
    /// <summary>
    /// The vector drawing contract in the Skia canvases, checked on the raster output (72 DPI, so one point is one pixel):
    /// fills and fill rules, clipping, gradients, opacity and the image rectangle. The PDF writer's drawing of the same
    /// primitives is compared with this raster by the rendering comparison (golden document <c>vector-primitives</c>).
    /// </summary>
    public class VectorDrawingRasterTests
    {
        private static SKBitmap Render(DrawVectors drawing)
        {
            var image = Document.Create(document => document.Page(page =>
            {
                page.Size(100, 100);
                page.Margin(0);
                page.Content().VectorDrawing(drawing);
            })).WithMetadata(new DocumentMetadata { RasterDpi = 72 }).GenerateImages().Single();

            return SKBitmap.Decode(image);
        }

        private static void ShouldBeNear(SKColor actual, SKColor expected, int tolerance = 3)
        {
            // the page image has a transparent background: composite over white, as a viewer shows it
            actual = new SKColor(
                (byte)Math.Round(actual.Red * actual.Alpha / 255.0 + 255 - actual.Alpha),
                (byte)Math.Round(actual.Green * actual.Alpha / 255.0 + 255 - actual.Alpha),
                (byte)Math.Round(actual.Blue * actual.Alpha / 255.0 + 255 - actual.Alpha));
            Math.Abs(actual.Red - expected.Red).Should().BeLessThanOrEqualTo(tolerance, $"red of {actual} vs {expected}");
            Math.Abs(actual.Green - expected.Green).Should().BeLessThanOrEqualTo(tolerance, $"green of {actual} vs {expected}");
            Math.Abs(actual.Blue - expected.Blue).Should().BeLessThanOrEqualTo(tolerance, $"blue of {actual} vs {expected}");
        }

        private static readonly SKColor Red = new(255, 0, 0);
        private static readonly SKColor Blue = new(0, 0, 255);

        [Test]
        public void EvenOdd_LeavesTheInnerRingEmpty_NonZeroFillsIt()
        {
            var rings = new VectorPath().AddEllipse(25, 50, 20, 20).AddEllipse(25, 50, 8, 8)
                .AddEllipse(75, 50, 20, 20).AddEllipse(75, 50, 8, 8);

            using var bitmap = Render((canvas, _) =>
            {
                canvas.Save();
                canvas.ClipPath(new VectorPath().AddRectangle(0, 0, 50, 100), FillRule.NonZero);
                canvas.FillPath(rings, new SolidPaint(Red), FillRule.EvenOdd);
                canvas.Restore();
                canvas.Save();
                canvas.ClipPath(new VectorPath().AddRectangle(50, 0, 50, 100), FillRule.NonZero);
                canvas.FillPath(rings, new SolidPaint(Red), FillRule.NonZero);
                canvas.Restore();
            });

            ShouldBeNear(bitmap.GetPixel(25, 50), SKColors.White);
            ShouldBeNear(bitmap.GetPixel(25, 36), Red);
            ShouldBeNear(bitmap.GetPixel(75, 50), Red);
        }

        [Test]
        public void Clip_CutsOffOutside_AndRestoreEndsIt()
        {
            using var bitmap = Render((canvas, _) =>
            {
                canvas.Save();
                canvas.ClipPath(new VectorPath().AddRectangle(0, 0, 50, 100), FillRule.NonZero);
                canvas.FillPath(new VectorPath().AddRectangle(0, 0, 100, 50), new SolidPaint(Red), FillRule.NonZero);
                canvas.Restore();
                canvas.FillPath(new VectorPath().AddRectangle(0, 60, 100, 40), new SolidPaint(Blue), FillRule.NonZero);
            });

            ShouldBeNear(bitmap.GetPixel(25, 25), Red);
            ShouldBeNear(bitmap.GetPixel(75, 25), SKColors.White);
            ShouldBeNear(bitmap.GetPixel(75, 80), Blue);
        }

        [Test]
        public void LinearGradient_InterpolatesBetweenStops_AndPads()
        {
            using var bitmap = Render((canvas, _) => canvas.FillPath(new VectorPath().AddRectangle(0, 0, 100, 100),
                new LinearGradientPaint(new SKPoint(25, 0), new SKPoint(75, 0), [new GradientStop(0, Red), new GradientStop(1, Blue)]),
                FillRule.NonZero));

            ShouldBeNear(bitmap.GetPixel(5, 50), Red);
            ShouldBeNear(bitmap.GetPixel(50, 50), new SKColor(128, 0, 128), 4);
            ShouldBeNear(bitmap.GetPixel(95, 50), Blue);
        }

        [Test]
        public void GradientSpreadNone_PaintsNothingOutside_RepeatStartsAgain()
        {
            var stops = new[] { new GradientStop(0, Red), new GradientStop(1, Blue) };

            using var bitmap = Render((canvas, _) =>
            {
                canvas.FillPath(new VectorPath().AddRectangle(0, 0, 100, 50),
                    new LinearGradientPaint(new SKPoint(40, 0), new SKPoint(60, 0), stops, GradientSpread.None), FillRule.NonZero);
                canvas.FillPath(new VectorPath().AddRectangle(0, 50, 100, 50),
                    new LinearGradientPaint(new SKPoint(40, 0), new SKPoint(60, 0), stops, GradientSpread.Repeat), FillRule.NonZero);
            });

            ShouldBeNear(bitmap.GetPixel(10, 25), SKColors.White);
            ShouldBeNear(bitmap.GetPixel(90, 25), SKColors.White);

            // t = 0.05 one period before and after: near red
            ShouldBeNear(bitmap.GetPixel(21, 75), new SKColor(242, 0, 13), 16);
            ShouldBeNear(bitmap.GetPixel(81, 75), new SKColor(242, 0, 13), 16);
        }

        [Test]
        public void RadialGradient_IsCentred()
        {
            using var bitmap = Render((canvas, _) => canvas.FillPath(new VectorPath().AddRectangle(0, 0, 100, 100),
                RadialGradientPaint.Circle(new SKPoint(50, 50), 40, [new GradientStop(0, Red), new GradientStop(1, Blue)]), FillRule.NonZero));

            ShouldBeNear(bitmap.GetPixel(50, 50), Red, 8);
            ShouldBeNear(bitmap.GetPixel(70, 50), new SKColor(128, 0, 128), 8);
            ShouldBeNear(bitmap.GetPixel(2, 2), Blue);
        }

        [Test]
        public void TranslucentStops_BlendWithTheBackground()
        {
            using var bitmap = Render((canvas, _) => canvas.FillPath(new VectorPath().AddRectangle(0, 0, 100, 100),
                new LinearGradientPaint(new SKPoint(0, 0), new SKPoint(100, 0), [new GradientStop(0, Red), new GradientStop(1, Red.WithAlpha(0))]),
                FillRule.NonZero));

            ShouldBeNear(bitmap.GetPixel(1, 50), Red, 6);
            ShouldBeNear(bitmap.GetPixel(50, 50), new SKColor(255, 127, 127), 6);
            ShouldBeNear(bitmap.GetPixel(99, 50), SKColors.White, 6);
        }

        [Test]
        public void Opacity_MultipliesFillsAndImages_UntilRestore()
        {
            using var green = new SKBitmap(4, 4);
            green.Erase(new SKColor(0, 255, 0));
            using var image = SKImage.FromBitmap(green);

            using var bitmap = Render((canvas, _) =>
            {
                canvas.Save();
                canvas.MultiplyOpacity(0.5f);
                canvas.FillPath(new VectorPath().AddRectangle(0, 0, 50, 50), new SolidPaint(Red), FillRule.NonZero);
                canvas.DrawImage(image, new Position(50, 0), new Size(50, 50));
                canvas.Restore();
                canvas.FillPath(new VectorPath().AddRectangle(0, 50, 50, 50), new SolidPaint(Red), FillRule.NonZero);
            });

            ShouldBeNear(bitmap.GetPixel(25, 25), new SKColor(255, 127, 127), 2);
            ShouldBeNear(bitmap.GetPixel(75, 25), new SKColor(127, 255, 127), 2);
            ShouldBeNear(bitmap.GetPixel(25, 75), Red);

            // the image is drawn in its own rectangle (at 50, 0), not from the origin
            ShouldBeNear(bitmap.GetPixel(25, 10), new SKColor(255, 127, 127), 2);
        }

        [Test]
        public void Stroke_DrawsTheOutlineOnly_WithItsWidth()
        {
            using var bitmap = Render((canvas, _) => canvas.StrokePath(new VectorPath().AddRectangle(20, 20, 60, 60),
                new SolidPaint(Blue), new StrokeStyle(10)));

            ShouldBeNear(bitmap.GetPixel(17, 50), Blue);
            ShouldBeNear(bitmap.GetPixel(23, 50), Blue);
            ShouldBeNear(bitmap.GetPixel(13, 50), SKColors.White);
            ShouldBeNear(bitmap.GetPixel(50, 50), SKColors.White);
        }

        [Test]
        public void Transform_MovesThePath()
        {
            using var bitmap = Render((canvas, _) =>
            {
                canvas.Transform(SKMatrix.CreateTranslation(50, 50));
                canvas.FillPath(new VectorPath().AddRectangle(0, 0, 20, 20), new SolidPaint(Red), FillRule.NonZero);
            });

            ShouldBeNear(bitmap.GetPixel(10, 10), SKColors.White);
            ShouldBeNear(bitmap.GetPixel(60, 60), Red);
        }
    }
}
