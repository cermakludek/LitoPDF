using System;
using LitoPDF.Drawing.Vector;
using SkiaSharp;

namespace LitoPDF.Pdf.Content
{
    /// <summary>
    /// The blurred coverage of a path as an 8-bit grey raster in page space, for the soft shadows of the own PDF writer
    /// (<c>ICanvas.FillBlurredPath</c>, docs/adr/0006-box-appearance.md). Skia draws the path with the same blur mask filter
    /// the Skia canvases use, so the PDF and the Skia raster agree up to the raster's resolution.
    /// </summary>
    /// <param name="Alpha">Coverage, one byte per pixel, rows from the top (as a PDF image's first row is its top).</param>
    /// <param name="Width">Width in pixels.</param>
    /// <param name="Height">Height in pixels.</param>
    /// <param name="Left">Left edge of the raster on the page (PDF coordinates, points).</param>
    /// <param name="Bottom">Bottom edge.</param>
    /// <param name="Right">Right edge.</param>
    /// <param name="Top">Top edge.</param>
    internal sealed record BlurMask(byte[] Alpha, int Width, int Height, double Left, double Bottom, double Right, double Top)
    {
        /// <summary>
        /// Pixels per point: at least 150 DPI (the blur's ramp shows no steps even where a viewer does not smooth the image),
        /// four pixels per standard deviation for small blurs, at most 300 DPI.
        /// </summary>
        internal const double MinimumScale = 150 / 72.0, MaximumScale = 300 / 72.0, PixelsPerSigma = 4;

        /// <summary>A larger blurred area gets a coarser raster (its ramp is wide anyway): at most 4 megapixels per shadow.</summary>
        internal const double MaximumPixels = 4_000_000;

        /// <summary>
        /// Rasterises the path, mapped to the page by <paramref name="toPage"/>, blurred by <paramref name="sigma"/> of the
        /// current space, over its bounding box widened by <see cref="BlurredFill.Extent"/> standard deviations; null when the
        /// area is empty.
        /// </summary>
        public static BlurMask? Rasterize(VectorPath path, PdfMatrix toPage, float sigma)
        {
            var pageSigma = sigma * toPage.LengthScale;
            if (!(pageSigma > 0) || !double.IsFinite(pageSigma))
                return null;

            var bounds = path.ControlBounds;
            var (left, bottom, right, top) = toPage.TransformBounds(bounds.Left, bounds.Top, bounds.Width, bounds.Height);
            var reach = pageSigma * BlurredFill.Extent;
            left -= reach;
            bottom -= reach;
            right += reach;
            top += reach;

            var scale = Math.Clamp(PixelsPerSigma / pageSigma, MinimumScale, MaximumScale);
            var area = (right - left) * (top - bottom);
            if (area * scale * scale > MaximumPixels)
                scale = Math.Sqrt(MaximumPixels / area);

            // the raster's top-left corner on whole thousandths of a point, as the content stream writes it, and whole pixels
            left = Math.Round(left, ContentStreamBuilder.CoordinateDecimals);
            top = Math.Round(top, ContentStreamBuilder.CoordinateDecimals);
            var width = (int)Math.Ceiling((right - left) * scale);
            var height = (int)Math.Ceiling((top - bottom) * scale);

            if (width <= 0 || height <= 0)
                return null;

            right = left + width / scale;
            bottom = top - height / scale;

            // layout space → page (toPage) → raster pixels: x' = s (x − left), y' = s (top − y)
            var matrix = new SKMatrix(
                (float)(scale * toPage.A), (float)(scale * toPage.C), (float)(scale * (toPage.E - left)),
                (float)(-scale * toPage.B), (float)(-scale * toPage.D), (float)(scale * (top - toPage.F)),
                0, 0, 1);

            var info = new SKImageInfo(width, height, SKColorType.Alpha8, SKAlphaType.Premul);
            using var surface = SKSurface.Create(info)
                ?? throw new InvalidOperationException($"Cannot create a raster surface of {width} × {height} pixels for a shadow.");

            var canvas = surface.Canvas;
            canvas.Clear(SKColors.Transparent);
            canvas.SetMatrix(in matrix);

            using (var blur = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, sigma, respectCTM: true))
            using (var paint = new SKPaint { Color = SKColors.Black, IsAntialias = true, MaskFilter = blur })
            using (var skPath = path.ToSkPath())
            {
                canvas.DrawPath(skPath, paint);
            }

            canvas.Flush();

            var alpha = new byte[width * height];
            using var pixmap = surface.PeekPixels()
                ?? throw new InvalidOperationException("Cannot read the pixels of a shadow raster.");

            var source = pixmap.GetPixelSpan();
            for (var row = 0; row < height; row++)
                source.Slice(row * pixmap.RowBytes, width).CopyTo(alpha.AsSpan(row * width, width));

            return new BlurMask(alpha, width, height, left, bottom, right, top);
        }

        /// <summary>
        /// The raster with the PNG Paeth predictor on every row (ISO 32000-1 section 7.4.4.4, <c>/Predictor 15</c>): a row
        /// begins with the filter type 4, each byte is stored as its difference from the Paeth prediction of its left, upper
        /// and upper-left neighbours. A blur is smooth in both directions, so the differences are mostly 0 or ±1 and Flate
        /// compresses them far better than the raw ramp (the shadow of a card with a 12 pt blur: 5.5 kB instead of 11 kB).
        /// </summary>
        public byte[] WithPngPredictor()
        {
            var result = new byte[(Width + 1) * Height];

            for (var row = 0; row < Height; row++)
            {
                var target = row * (Width + 1);
                result[target] = 4;

                for (var x = 0; x < Width; x++)
                {
                    int left = x > 0 ? Alpha[row * Width + x - 1] : 0;
                    int up = row > 0 ? Alpha[(row - 1) * Width + x] : 0;
                    int upLeft = x > 0 && row > 0 ? Alpha[(row - 1) * Width + x - 1] : 0;

                    // Paeth: the neighbour closest to left + up − upper left, ties in the order left, up, upper left
                    var estimate = left + up - upLeft;
                    var (distanceLeft, distanceUp, distanceUpLeft) = (Math.Abs(estimate - left), Math.Abs(estimate - up), Math.Abs(estimate - upLeft));
                    var prediction = distanceLeft <= distanceUp && distanceLeft <= distanceUpLeft ? left
                        : distanceUp <= distanceUpLeft ? up
                        : upLeft;

                    result[target + 1 + x] = (byte)(Alpha[row * Width + x] - prediction);
                }
            }

            return result;
        }
    }
}
