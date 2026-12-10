using LitoPDF.Drawing;
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;
using SkiaSharp;

namespace LitoPDF.GoldenDocuments.Documents;

/// <summary>
/// Images and free drawing, as in a document with a company logo, photos and a chart: a PNG logo with transparency over a
/// coloured box and on white (the same image twice), a JPEG photo (embedded unchanged by the own writer), the same JPEG with
/// the EXIF orientation 6 (must appear turned 90° clockwise), a greyscale PNG, a photo in a rotated container and a bar chart
/// drawn on the <c>Canvas</c> element on page 2 (rasterised by the own writer at <see cref="DocumentMetadata.RasterDpi"/>,
/// 300 here).
/// Every image is generated here, deterministically, and is asymmetric, so a wrong orientation or flip is visible.
/// </summary>
public sealed class ImagesDocument : IDocument
{
    public DocumentMetadata GetMetadata()
    {
        var metadata = Fixed.Metadata("Obrázky a kreslení IMG-00007");
        metadata.RasterDpi = 300;
        return metadata;
    }

    public void Compose(IDocumentContainer container) => container.Page(page =>
    {
        var logo = Logo();
        var photo = Photo();

        page.Size(PageSizes.A4);
        page.Margin(40);
        page.DefaultTextStyle(x => x.FontSize(10));

        page.Header().Element(c => Parts.Header(c, "Obrázky a kreslení", "IMG-00007", "Logo, fotografie a graf"));

        page.Content().PaddingVertical(14).Column(column =>
        {
            column.Spacing(12);

            column.Item().Row(row =>
            {
                row.Spacing(16);
                row.RelativeItem().Element(c => Figure(c, "Logo s průhledností na barevném podkladu",
                    box => box.Background(Colors.LightBlue.Lighten3).Padding(10).Height(80).Image(logo, ImageScaling.FitArea)));
                row.RelativeItem().Element(c => Figure(c, "Totéž logo na bílém podkladu",
                    box => box.Padding(10).Height(80).Image(logo, ImageScaling.FitArea)));
            });

            column.Item().Row(row =>
            {
                row.Spacing(16);
                row.RelativeItem().Element(c => Figure(c, "Fotografie JPEG",
                    box => box.Height(130).Image(photo, ImageScaling.FitArea)));
                row.RelativeItem().Element(c => Figure(c, "JPEG s orientací EXIF 6 (otočeno o 90° doprava)",
                    box => box.Height(130).Image(WithExifOrientation(photo, 6), ImageScaling.FitArea)));
            });

            column.Item().Row(row =>
            {
                row.Spacing(16);
                row.RelativeItem().Element(c => Figure(c, "Odstíny šedi PNG",
                    box => box.Height(100).Image(Greyscale(), ImageScaling.FitArea)));
                row.RelativeItem().Element(c => Figure(c, "Fotografie v otočeném kontejneru",
                    box => box.Height(100).AlignCenter().RotateLeft().Image(photo, ImageScaling.FitArea)));
            });

            // on a page of its own: the rendering comparison treats the Canvas element (an image in the own writer, vector
            // paths in the Skia writer) separately from the images of page 1 (CONTRIBUTING.md, Rendering comparison)
            column.Item().PageBreak();
            column.Item().Element(c => Figure(c, "Graf nakreslený na plátno (Canvas)", box => box.Height(160).Canvas(DrawChart)));
        });

        page.Footer().Element(Parts.PageFooter);
    });

    private static void Figure(IContainer container, string caption, Action<IContainer> content) =>
        container.Border(1).BorderColor(Colors.Grey.Lighten1).Padding(8).Column(column =>
        {
            column.Spacing(6);
            column.Item().Text(caption).FontSize(8).FontColor(Colors.Grey.Darken2);
            column.Item().Element(content);
        });

    /// <summary>240 × 160 PNG: a semi-transparent orange disc, an opaque dark-blue square in the top left, transparent background.</summary>
    private static byte[] Logo()
    {
        using var bitmap = new SKBitmap(new SKImageInfo(240, 160, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Transparent);
            using var disc = new SKPaint { IsAntialias = true, Color = new SKColor(0xF5, 0x7C, 0x00, 0xA0) };
            canvas.DrawCircle(150, 85, 65, disc);
            using var square = new SKPaint { IsAntialias = true, Color = new SKColor(0x0D, 0x47, 0xA1) };
            canvas.DrawRect(12, 12, 70, 70, square);
        }
        return Encode(bitmap, SKEncodedImageFormat.Png, 100);
    }

    /// <summary>
    /// 320 × 200 JPEG: a vertical gradient sky, a green hill, a red arrow pointing up in the left third and a yellow sun in
    /// the top right, so a rotation or a mirror image is obvious.
    /// </summary>
    private static byte[] Photo()
    {
        using var bitmap = new SKBitmap(new SKImageInfo(320, 200, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap))
        {
            using var sky = new SKPaint
            {
                Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(0, 200),
                    [new SKColor(0x42, 0x8B, 0xCA), new SKColor(0xE3, 0xF2, 0xFD)], SKShaderTileMode.Clamp),
            };
            canvas.DrawRect(0, 0, 320, 200, sky);
            using var hill = new SKPaint { IsAntialias = true, Color = new SKColor(0x38, 0x8E, 0x3C) };
            canvas.DrawOval(200, 230, 220, 90, hill);
            using var sun = new SKPaint { IsAntialias = true, Color = new SKColor(0xFF, 0xD5, 0x4F) };
            canvas.DrawCircle(270, 45, 28, sun);
            using var arrow = new SKPaint { IsAntialias = true, Color = new SKColor(0xC6, 0x28, 0x28) };
            using var path = new SKPath();
            path.MoveTo(60, 20);
            path.LineTo(100, 75);
            path.LineTo(75, 75);
            path.LineTo(75, 175);
            path.LineTo(45, 175);
            path.LineTo(45, 75);
            path.LineTo(20, 75);
            path.Close();
            canvas.DrawPath(path, arrow);
        }
        return Encode(bitmap, SKEncodedImageFormat.Jpeg, 90);
    }

    /// <summary>256 × 96 greyscale PNG (R = G = B): a horizontal gradient with a dark bar on the left and a light one on the right.</summary>
    private static byte[] Greyscale()
    {
        using var bitmap = new SKBitmap(new SKImageInfo(256, 96, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        for (var y = 0; y < 96; y++)
        {
            for (var x = 0; x < 256; x++)
            {
                var value = (byte)(y < 24 && x < 64 ? 20 : y >= 72 && x >= 192 ? 235 : x);
                bitmap.SetPixel(x, y, new SKColor(value, value, value));
            }
        }
        return Encode(bitmap, SKEncodedImageFormat.Png, 100);
    }

    private static void DrawChart(SKCanvas canvas, Size size)
    {
        using var axis = new SKPaint { IsAntialias = true, Color = new SKColor(0x42, 0x42, 0x42), StrokeWidth = 1.5f, Style = SKPaintStyle.Stroke };
        using var bar = new SKPaint { IsAntialias = true, Color = new SKColor(0x1E, 0x88, 0xE5) };
        using var line = new SKPaint { IsAntialias = true, Color = new SKColor(0xD8, 0x1B, 0x60), StrokeWidth = 2.5f, Style = SKPaintStyle.Stroke };

        var values = new[] { 0.35f, 0.6f, 0.45f, 0.9f, 0.7f, 0.25f };
        var left = 10f;
        var bottom = size.Height - 10;
        var width = (size.Width - 20) / values.Length;
        using var trend = new SKPath();
        for (var i = 0; i < values.Length; i++)
        {
            var height = values[i] * (size.Height - 20);
            var x = left + i * width;
            canvas.DrawRect(x + width * 0.2f, bottom - height, width * 0.6f, height, bar);
            var point = new SKPoint(x + width / 2, bottom - height - 6);
            if (i == 0)
                trend.MoveTo(point);
            else
                trend.LineTo(point);
        }
        canvas.DrawPath(trend, line);
        canvas.DrawLine(left, 5, left, bottom, axis);
        canvas.DrawLine(left, bottom, size.Width - 5, bottom, axis);
    }

    private static byte[] Encode(SKBitmap bitmap, SKEncodedImageFormat format, int quality)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, quality);
        return data.ToArray();
    }

    /// <summary>
    /// The JPEG with an Exif APP1 segment whose IFD0 holds only the Orientation tag (0x0112, SHORT) set to
    /// <paramref name="orientation"/> (Exif 2.3, TIFF 6.0). The segment goes after the JFIF APP0 segment, if any.
    /// </summary>
    private static byte[] WithExifOrientation(byte[] jpeg, ushort orientation)
    {
        byte[] tiff =
        [
            (byte)'I', (byte)'I', 42, 0, 8, 0, 0, 0, // little-endian TIFF header, IFD0 at offset 8
            1, 0,                                    // one entry
            0x12, 0x01, 3, 0, 1, 0, 0, 0,            // tag 0x0112 Orientation, type SHORT, count 1
            (byte)orientation, (byte)(orientation >> 8), 0, 0,
            0, 0, 0, 0,                              // no next IFD
        ];
        var payload = "Exif\0\0"u8.ToArray().Concat(tiff).ToArray();
        var length = payload.Length + 2;
        byte[] segment = [0xFF, 0xE1, (byte)(length >> 8), (byte)length, .. payload];

        var insertAt = 2;
        if (jpeg[2] == 0xFF && jpeg[3] == 0xE0)
            insertAt = 4 + (jpeg[4] << 8 | jpeg[5]);

        return [.. jpeg.AsSpan(0, insertAt), .. segment, .. jpeg.AsSpan(insertAt)];
    }
}
