#nullable enable
using System;
using System.Linq;
using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.Infrastructure;
using SkiaSharp;

namespace LitoPDF.UnitTests.SvgGraphics
{
    /// <summary>
    /// Renders SVG markup with LitoPDF (the SVG element drawn through the vector drawing contract by the Skia raster canvas,
    /// the same geometry the PDF writer writes) and with Svg.Skia, an independent SVG renderer, and compares the two rasters
    /// with a tolerance for anti-aliasing: a pixel differs when a channel lies more than <c>threshold</c> outside the range
    /// of that channel in the 3 × 3 neighbourhood of the other raster, checked both ways (as the rendering comparison of
    /// the golden documents does).
    /// </summary>
    internal static class SvgRaster
    {
        /// <summary>LitoPDF's raster of the SVG drawn over a page of <paramref name="width"/> × <paramref name="height"/> px (96 DPI).</summary>
        public static SKBitmap RenderLitoPdf(string svg, int width, int height, ImageScaling scaling = ImageScaling.Resize)
        {
            var image = Document.Create(document => document.Page(page =>
            {
                page.Size(width * 0.75f, height * 0.75f);
                page.Margin(0);
                page.Content().Svg(svg, scaling);
            })).WithMetadata(new DocumentMetadata { RasterDpi = 96 }).GenerateImages().Single();

            return OnWhite(SKBitmap.Decode(image));
        }

        /// <summary>Svg.Skia's raster of the SVG at its own size (1 user unit = 1 px), on white.</summary>
        public static SKBitmap RenderReference(string svg, int width, int height)
        {
            using var reference = new global::Svg.Skia.SKSvg();
            var picture = reference.FromSvg(svg) ?? throw new InvalidOperationException("Svg.Skia could not read the SVG.");

            var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
            using var canvas = new SKCanvas(bitmap);
            canvas.Clear(SKColors.White);
            canvas.DrawPicture(picture);
            canvas.Flush();
            return bitmap;
        }

        private static SKBitmap OnWhite(SKBitmap source)
        {
            var bitmap = new SKBitmap(new SKImageInfo(source.Width, source.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
            using (var canvas = new SKCanvas(bitmap))
            {
                canvas.Clear(SKColors.White);
                using var image = SKImage.FromBitmap(source);
                canvas.DrawImage(image, 0, 0, SKSamplingOptions.Default);
            }

            source.Dispose();
            return bitmap;
        }

        /// <summary>The share (0 … 1) of pixels that differ, the worse of both directions.</summary>
        public static double DifferingShare(SKBitmap actual, SKBitmap expected, int threshold = 48)
        {
            if (actual.Width != expected.Width || actual.Height != expected.Height)
                throw new ArgumentException($"Sizes differ: {actual.Width}×{actual.Height} vs {expected.Width}×{expected.Height}.");

            return Math.Max(OneWay(actual, expected, threshold), OneWay(expected, actual, threshold));
        }

        private static double OneWay(SKBitmap a, SKBitmap b, int threshold)
        {
            var differing = 0;

            for (var y = 0; y < a.Height; y++)
            {
                for (var x = 0; x < a.Width; x++)
                {
                    var pixel = a.GetPixel(x, y);
                    int minR = 255, minG = 255, minB = 255, maxR = 0, maxG = 0, maxB = 0;

                    for (var dy = -1; dy <= 1; dy++)
                    {
                        for (var dx = -1; dx <= 1; dx++)
                        {
                            var nx = x + dx;
                            var ny = y + dy;
                            if (nx < 0 || ny < 0 || nx >= b.Width || ny >= b.Height)
                                continue;

                            var other = b.GetPixel(nx, ny);
                            minR = Math.Min(minR, other.Red);
                            maxR = Math.Max(maxR, other.Red);
                            minG = Math.Min(minG, other.Green);
                            maxG = Math.Max(maxG, other.Green);
                            minB = Math.Min(minB, other.Blue);
                            maxB = Math.Max(maxB, other.Blue);
                        }
                    }

                    if (Outside(pixel.Red, minR, maxR) > threshold || Outside(pixel.Green, minG, maxG) > threshold || Outside(pixel.Blue, minB, maxB) > threshold)
                        differing++;
                }
            }

            return differing / (double)(a.Width * a.Height);

            static int Outside(int value, int min, int max) => value < min ? min - value : value > max ? value - max : 0;
        }

        /// <summary>Saves both rasters next to the test output for a failed comparison.</summary>
        public static string Save(string name, SKBitmap actual, SKBitmap expected)
        {
            var directory = System.IO.Path.Combine(AppContext.BaseDirectory, "svg-raster");
            System.IO.Directory.CreateDirectory(directory);

            void Write(SKBitmap bitmap, string suffix)
            {
                using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(directory, $"{name}.{suffix}.png"), data.ToArray());
            }

            Write(actual, "litopdf");
            Write(expected, "reference");
            return directory;
        }
    }
}
