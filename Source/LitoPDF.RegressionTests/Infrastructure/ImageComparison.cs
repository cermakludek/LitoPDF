using SkiaSharp;

namespace LitoPDF.RegressionTests.Infrastructure;

/// <summary>
/// Pixel comparison of a rendered page with its baseline.
/// <para>
/// A pixel <em>differs</em> when one of its channels (A, R, G, B) differs by more than <see cref="ChannelThreshold"/>
/// (of 255). The page matches when the differing pixels are at most <see cref="MaxDifferingShare"/> of all pixels.
/// </para>
/// <para>
/// Calibration (December 2026, 96 DPI, A4 = 891 662 px): one changed letter of 10 pt text ("Novotný" → "Novotná")
/// gives 33 differing pixels at the threshold 64; the same page rendered on Windows and on Linux differs in 750–1 100
/// pixels (glyph hinting and anti-aliasing), which is why every platform has its own baselines. On the same platform
/// the output is pixel-identical, so the limit is set just under one changed letter: 0.002 % ≈ 18 pixels of an A4
/// page. The threshold 64 ignores faint anti-aliasing changes of glyph edges (a newer rasterizer of the same platform).
/// A tolerance by neighbouring pixels was tried and dropped: at 96 DPI glyph strokes are 1–2 px wide, so it also
/// absorbed a changed letter.
/// </para>
/// </summary>
internal static class ImageComparison
{
    public const int ChannelThreshold = 64;

    public const double MaxDifferingShare = 0.00002;

    /// <summary>Differences up to this value are invisible noise; between it and the threshold they are shown in the diff image.</summary>
    private const int NoiseLevel = 8;

    public sealed record Result(int Width, int Height, int DifferingPixels, int BelowThresholdPixels, string? SizeMismatch)
    {
        public int TotalPixels => Width * Height;
        public double DifferingShare => TotalPixels == 0 ? 0 : (double)DifferingPixels / TotalPixels;
        public bool Matches => SizeMismatch == null && DifferingShare <= MaxDifferingShare;

        public override string ToString() => SizeMismatch ??
            $"{DifferingPixels} differing pixels ({DifferingShare:P4}, limit {MaxDifferingShare:P4} = {(int)(MaxDifferingShare * TotalPixels)} px), " +
            $"{BelowThresholdPixels} pixels with a difference under the threshold {ChannelThreshold}";
    }

    public static Result Compare(byte[] actualPng, byte[] expectedPng, out byte[]? diffPng)
    {
        using var actual = Decode(actualPng);
        using var expected = Decode(expectedPng);
        diffPng = null;

        if (actual.Width != expected.Width || actual.Height != expected.Height)
            return new Result(actual.Width, actual.Height, actual.Width * actual.Height, 0,
                $"page size {actual.Width}×{actual.Height} px, baseline {expected.Width}×{expected.Height} px");

        var a = actual.Pixels;
        var e = expected.Pixels;
        var marks = new byte[a.Length]; // 0 same, 1 under the threshold, 2 differing
        int differing = 0, belowThreshold = 0;

        for (var i = 0; i < a.Length; i++)
        {
            var distance = Distance(a[i], e[i]);
            if (distance > ChannelThreshold)
            {
                marks[i] = 2;
                differing++;
            }
            else if (distance > NoiseLevel)
            {
                marks[i] = 1;
                belowThreshold++;
            }
        }

        if (differing > 0 || belowThreshold > 0)
            diffPng = DrawDiff(e, marks, actual.Width, actual.Height);

        return new Result(actual.Width, actual.Height, differing, belowThreshold, null);
    }

    private static SKBitmap Decode(byte[] png) =>
        SKBitmap.Decode(png) ?? throw new InvalidDataException("The PNG cannot be decoded.");

    private static int Distance(SKColor first, SKColor second) => Math.Max(
        Math.Max(Math.Abs(first.Alpha - second.Alpha), Math.Abs(first.Red - second.Red)),
        Math.Max(Math.Abs(first.Green - second.Green), Math.Abs(first.Blue - second.Blue)));

    /// <summary>The baseline faded to light grey on white, differing pixels in red, differences under the threshold in orange.</summary>
    private static byte[] DrawDiff(SKColor[] expected, byte[] marks, int width, int height)
    {
        var pixels = new SKColor[expected.Length];
        for (var i = 0; i < pixels.Length; i++)
        {
            pixels[i] = marks[i] switch
            {
                2 => new SKColor(230, 0, 0),
                1 => new SKColor(255, 170, 60),
                _ => Faded(expected[i]),
            };
        }

        using var bitmap = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        bitmap.Pixels = pixels;
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static SKColor Faded(SKColor color)
    {
        // composite on white, then keep a quarter of the darkness
        var luminance = (0.299 * color.Red + 0.587 * color.Green + 0.114 * color.Blue) * color.Alpha / 255 + (255 - color.Alpha);
        var value = (byte)(255 - (255 - luminance) / 4);
        return new SKColor(value, value, value);
    }
}
