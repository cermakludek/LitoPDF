using System;
using SkiaSharp;

namespace LitoPDF.Pdf.Images
{
    /// <summary>
    /// An image XObject ready to write (WI-07352, see docs/adr/0001-own-pdf-writer.md). Pure data: produced by
    /// <see cref="ImageEncoder"/>, serialised by the writer. <see cref="Data"/> is already encoded with
    /// <see cref="Filter"/>; the writer copies it into the stream unchanged.
    /// </summary>
    internal sealed class PdfImage
    {
        public required int Width { get; init; }
        public required int Height { get; init; }

        /// <summary><c>DeviceRGB</c>, <c>DeviceGray</c> or <c>DeviceCMYK</c> (CMYK only for pass-through JPEG).</summary>
        public required string ColorSpace { get; init; }

        public int BitsPerComponent { get; init; } = 8;

        /// <summary><c>DCTDecode</c> (JPEG pass-through), <c>FlateDecode</c>, or null for raw samples (no compression).</summary>
        public required string? Filter { get; init; }

        /// <summary>
        /// For an Adobe CMYK JPEG whose samples are stored inverted, the writer adds <c>/Decode [1 0 1 0 1 0 1 0]</c>.
        /// </summary>
        public bool InvertedCmyk { get; init; }

        public required byte[] Data { get; init; }

        /// <summary>The alpha channel as a DeviceGray Flate image of the same size, or null when the image is opaque.</summary>
        public PdfImage? SoftMask { get; init; }

        /// <summary>Content hash (of the source pixels or encoded bytes) used to embed identical images once.</summary>
        public required string Hash { get; init; }
    }

    /// <summary>Contract for the writer; the implementation is the images part of B1.</summary>
    internal static class ImageEncoder
    {
        /// <summary>
        /// JPEG data (<see cref="SKImage.EncodedData"/>) is passed through; any other image is decoded and compressed
        /// with Flate, its alpha channel split into <see cref="PdfImage.SoftMask"/>. Deterministic.
        /// </summary>
        public static PdfImage Encode(SKImage image)
        {
            return ImageEncoding.Encode(image);
        }

        /// <summary>
        /// As <see cref="Encode(SKImage)"/>, with the document's options: <paramref name="allowCmyk"/> false decodes a CMYK
        /// JPEG to RGB instead of passing it through (PDF/A with an RGB output intent allows no DeviceCMYK);
        /// <paramref name="compression"/> sets the Flate level of decoded images (<see cref="Drawing.PdfCompression.None"/>: no filter).
        /// </summary>
        public static PdfImage Encode(SKImage image, bool allowCmyk, Drawing.PdfCompression compression)
        {
            return ImageEncoding.Encode(image, allowCmyk, compression);
        }

        // The encoded form of every image instance drawn into a PDF, while the instance lives (WI-07358): an image shared
        // by many documents (a logo in a static field, documents generated in parallel) is decoded, compressed and hashed
        // once, and only that first encoding passes the process-wide gate around SKImage.EncodedData. PdfImage is
        // immutable, so documents on any thread share it.
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<SKImage, System.Collections.Concurrent.ConcurrentDictionary<(bool AllowCmyk, Drawing.PdfCompression Compression), PdfImage>> Encoded = new();

        /// <summary>As <see cref="Encode(SKImage, bool, Drawing.PdfCompression)"/>, remembered per image instance and options.</summary>
        public static PdfImage EncodeCached(SKImage image, bool allowCmyk, Drawing.PdfCompression compression)
        {
            var byOptions = Encoded.GetValue(image, static _ => new());
            var key = (allowCmyk, compression);

            if (byOptions.TryGetValue(key, out var known))
                return known;

            // two threads may encode the same image at once; both results are equal, one is kept
            return byOptions.GetOrAdd(key, ImageEncoding.Encode(image, allowCmyk, compression));
        }
    }
}
