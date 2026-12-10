using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using LitoPDF.Fluent;
using LitoPDF.Infrastructure;
using LitoPDF.Pdf.Images;
using NUnit.Framework;
using SkiaSharp;

namespace LitoPDF.UnitTests
{
    /// <summary>
    /// One image shared by documents generated on several threads at once: its encoded data and pixels are read
    /// concurrently. These tests hammer that path for a bounded time; a race in the native access crashes the test host.
    /// </summary>
    [TestFixture]
    public class ConcurrentImageEncodingTests
    {
        private static readonly TimeSpan Duration = TimeSpan.FromSeconds(1);

        private static int Threads => Math.Clamp(Environment.ProcessorCount * 2, 4, 16);

        private static byte[] Encode(SKEncodedImageFormat format, bool opaque)
        {
            using var bitmap = new SKBitmap(new SKImageInfo(64, 48, SKColorType.Rgba8888, opaque ? SKAlphaType.Opaque : SKAlphaType.Unpremul));

            for (var y = 0; y < bitmap.Height; y++)
            for (var x = 0; x < bitmap.Width; x++)
                bitmap.SetPixel(x, y, new SKColor((byte)(x * 4), (byte)(y * 5), 128, opaque ? (byte)255 : (byte)(x * 3)));

            using var image = SKImage.FromBitmap(bitmap);
            using var data = image.Encode(format, 90);
            return data.ToArray();
        }

        /// <summary>Runs <paramref name="action"/> on <see cref="Threads"/> threads started together until the time is up.</summary>
        private static int Hammer(Action action)
        {
            var count = 0;
            var stopwatch = Stopwatch.StartNew();
            using var start = new Barrier(Threads);

            var tasks = Enumerable.Range(0, Threads).Select(_ => Task.Factory.StartNew(() =>
            {
                start.SignalAndWait();

                while (stopwatch.Elapsed < Duration)
                {
                    action();
                    Interlocked.Increment(ref count);
                }
            }, TaskCreationOptions.LongRunning)).ToArray();

            Task.WaitAll(tasks);
            return count;
        }

        [TestCase(SKEncodedImageFormat.Jpeg, true, "DCTDecode")]
        [TestCase(SKEncodedImageFormat.Png, true, "FlateDecode")]
        [TestCase(SKEncodedImageFormat.Png, false, "FlateDecode")]
        public void OneImage_EncodedOnManyThreadsAtOnce_GivesTheSameResultEveryTime(SKEncodedImageFormat format, bool opaque, string filter)
        {
            using var image = SKImage.FromEncodedData(Encode(format, opaque));
            var expected = ImageEncoder.Encode(image);
            expected.Filter.Should().Be(filter);

            var mismatches = 0;

            var count = Hammer(() =>
            {
                var result = ImageEncoder.Encode(image);

                if (result.Hash != expected.Hash || !result.Data.AsSpan().SequenceEqual(expected.Data))
                    Interlocked.Increment(ref mismatches);
            });

            mismatches.Should().Be(0);
            count.Should().BeGreaterThan(Threads);
        }

        [Test]
        public void OneImage_InDocumentsGeneratedOnManyThreadsAtOnce_IsEmbeddedInEach()
        {
            using var jpeg = Infrastructure.Image.FromBinaryData(Encode(SKEncodedImageFormat.Jpeg, opaque: true));
            using var png = Infrastructure.Image.FromBinaryData(Encode(SKEncodedImageFormat.Png, opaque: false));

            var document = Document.Create(container => container.Page(page =>
            {
                page.Size(200, 200);
                page.Content().Column(column =>
                {
                    column.Item().Height(40).Image(jpeg, ImageScaling.Resize);
                    column.Item().Height(40).Image(png, ImageScaling.Resize);
                    column.Item().Height(40).Canvas((canvas, size) =>
                    {
                        using var paint = new SKPaint { Color = SKColors.Teal };
                        canvas.DrawCircle(size.Width / 2, size.Height / 2, size.Height / 2, paint);
                    });
                });
            }));

            var expected = document.GeneratePdf();
            var mismatches = 0;

            var count = Hammer(() =>
            {
                if (!document.GeneratePdf().AsSpan().SequenceEqual(expected))
                    Interlocked.Increment(ref mismatches);
            });

            mismatches.Should().Be(0, "the output is deterministic");
            count.Should().BeGreaterThan(Threads);
        }
    }
}
