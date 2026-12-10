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

        /// <summary><c>DCTDecode</c> (JPEG pass-through) or <c>FlateDecode</c>.</summary>
        public required string Filter { get; init; }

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
            throw new NotImplementedException("WI-07352 images part");
        }
    }
}
