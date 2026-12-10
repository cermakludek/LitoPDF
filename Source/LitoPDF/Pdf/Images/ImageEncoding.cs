using System;
using System.Buffers;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using LitoPDF.Drawing;
using SkiaSharp;

namespace LitoPDF.Pdf.Images
{
    /// <summary>
    /// Implementation of <see cref="ImageEncoder.Encode(SKImage)"/> (WI-07352, docs/adr/0001-own-pdf-writer.md).
    /// <list type="bullet">
    /// <item>JPEG data is embedded unchanged with <c>DCTDecode</c> when a PDF reader decodes it the way Skia draws it
    /// (<see cref="CanPassThrough"/>).</item>
    /// <item>Any other image is read through Skia as unpremultiplied RGBA 8888 (the pixels Skia draws, EXIF
    /// orientation applied) and written with <c>FlateDecode</c> as 8-bit RGB, or Gray when every pixel is grey; its
    /// alpha becomes a DeviceGray <see cref="PdfImage.SoftMask"/> only when a pixel is not fully opaque.</item>
    /// </list>
    /// The output depends only on the image content: same image, same bytes and the same <see cref="PdfImage.Hash"/>.
    /// </summary>
    internal static class ImageEncoding
    {
        public const string DeviceRgb = "DeviceRGB";
        public const string DeviceGray = "DeviceGray";
        public const string DeviceCmyk = "DeviceCMYK";
        public const string DctDecode = "DCTDecode";
        public const string FlateDecode = "FlateDecode";

        public static PdfImage Encode(SKImage image) => Encode(image, allowCmyk: true, PdfCompression.Optimal);

        /// <summary>
        /// Encodes an image; <paramref name="allowCmyk"/> false decodes a CMYK JPEG instead of passing it through,
        /// <paramref name="compression"/> sets the Flate level of decoded images (<see cref="PdfCompression.None"/>: raw
        /// samples without a filter).
        /// </summary>
        public static PdfImage Encode(SKImage image, bool allowCmyk, PdfCompression compression)
        {
            ArgumentNullException.ThrowIfNull(image);

            return TryCopyPassThroughJpeg(image, allowCmyk) is { } jpeg
                ? PassThrough(jpeg.Bytes, jpeg.Header)
                : Decode(image, compression);
        }

        /// <summary>
        /// Serialises every access to <see cref="SKImage.EncodedData"/> in the process. SkiaSharp keeps one managed
        /// <see cref="SKData"/> wrapper per native object: every call for the same image returns the same wrapper, so a
        /// thread that disposes it zeroes the handle another thread is reading, and that thread's next native call
        /// dereferences a null pointer and kills the process (an image shared by documents generated in parallel).
        /// </summary>
        private static readonly System.Threading.Lock EncodedDataGate = new();

        /// <summary>
        /// The image's JPEG data, copied out of Skia, and its header when the JPEG can go into the PDF unchanged
        /// (<see cref="CanPassThrough"/>); null for any other image. The shared <see cref="SKData"/> wrapper is taken,
        /// read and disposed under <see cref="EncodedDataGate"/>; nothing of it is used after the lock is released.
        /// </summary>
        private static (byte[] Bytes, JpegHeader Header)? TryCopyPassThroughJpeg(SKImage image, bool allowCmyk)
        {
            lock (EncodedDataGate)
            {
                using var encoded = image.EncodedData;

                if (encoded == null || encoded.Handle == IntPtr.Zero)
                    return null;

                var bytes = encoded.AsSpan();

                if (JpegHeader.IsJpeg(bytes)
                    && JpegHeader.TryParse(bytes) is { } header
                    && CanPassThrough(header, image.Width, image.Height)
                    && (allowCmyk || header.Components != 4))
                {
                    return (bytes.ToArray(), header);
                }

                return null;
            }
        }

        /// <summary>
        /// True when the JPEG can go into the PDF unchanged and a reader shows what Skia draws. Otherwise the image is
        /// decoded:
        /// <list type="bullet">
        /// <item>only Huffman coding without hierarchy (baseline, extended, progressive; <c>DCTDecode</c> supports
        /// progressive JPEG since PDF 1.3); arithmetic, lossless and hierarchical processes are decoded;</item>
        /// <item>only 8-bit samples;</item>
        /// <item>no EXIF orientation other than 1: Skia draws the image rotated or flipped (and so does its own PDF
        /// backend, which writes such a JPEG with Flate), PDF readers ignore EXIF;</item>
        /// <item>the frame size equals the image size (a different size means Skia changed the image);</item>
        /// <item>3 components: the PDF filter assumes YCbCr unless an Adobe APP14 segment says otherwise, so an RGB
        /// JPEG recognised only by its component IDs (no JFIF, no Adobe segment) is decoded;</item>
        /// <item>4 components: CMYK or YCCK (Adobe transform 0 or 2).</item>
        /// </list>
        /// </summary>
        internal static bool CanPassThrough(JpegHeader header, int width, int height)
        {
            if (!header.IsHuffmanNonHierarchical || header.Precision != 8)
                return false;

            if (header.Orientation > 1)
                return false;

            if (header.Width != width || header.Height != height)
                return false;

            return header.Components switch
            {
                1 => true,
                3 => header.HasAdobe
                    ? header.AdobeTransform is 0 or 1
                    : header.HasJfif || !IsRgbComponentIds(header.ComponentIds),
                4 => !header.HasAdobe || header.AdobeTransform is 0 or 2,
                _ => false
            };
        }

        private static bool IsRgbComponentIds(byte[] ids) =>
            ids is [(byte)'R', (byte)'G', (byte)'B'];

        private static PdfImage PassThrough(byte[] bytes, JpegHeader header)
        {
            return new PdfImage
            {
                Width = header.Width,
                Height = header.Height,
                ColorSpace = header.Components switch
                {
                    1 => DeviceGray,
                    3 => DeviceRgb,
                    _ => DeviceCmyk
                },
                Filter = DctDecode,
                // Skia (like Photoshop and libjpeg-based readers) treats the samples of a 4-component JPEG as inverted
                // CMYK; the PDF filter does not invert, so the writer adds the Decode array
                InvertedCmyk = header.Components == 4,
                Data = bytes,
                Hash = Convert.ToHexStringLower(SHA256.HashData(bytes))
            };
        }

        private static PdfImage Decode(SKImage image, PdfCompression compression)
        {
            var width = image.Width;
            var height = image.Height;

            // no colour space: the pixels as stored, like on the raster canvases (no colour conversion)
            var info = new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
            var rowBytes = info.RowBytes;
            var size = (long)rowBytes * height;

            if (size > Array.MaxLength)
                throw new NotSupportedException($"The image of {width}×{height} pixels is too large to embed.");

            // one RGBA copy of the image (4 bytes per pixel), the same Skia itself needs to draw it;
            // uninitialised because ReadPixels overwrites all of it
            var pixels = GC.AllocateUninitializedArray<byte>((int)size);

            if (!ReadPixels(image, info, pixels))
                throw new InvalidOperationException("Cannot read the pixels of the image.");

            Analyse(pixels, image.AlphaType == SKAlphaType.Opaque, out var opaque, out var grey);

            var hash = PixelHash(width, height, pixels);

            return new PdfImage
            {
                Width = width,
                Height = height,
                ColorSpace = grey ? DeviceGray : DeviceRgb,
                Filter = compression == PdfCompression.None ? null : FlateDecode,
                Data = Deflate(pixels, width, height, grey ? Channels.Gray : Channels.Rgb, compression),
                Hash = hash,
                SoftMask = opaque
                    ? null
                    : new PdfImage
                    {
                        Width = width,
                        Height = height,
                        ColorSpace = DeviceGray,
                        Filter = compression == PdfCompression.None ? null : FlateDecode,
                        Data = Deflate(pixels, width, height, Channels.Alpha, compression),
                        Hash = hash + "-smask"
                    }
            };
        }

        private static unsafe bool ReadPixels(SKImage image, SKImageInfo info, byte[] pixels)
        {
            fixed (byte* pointer = pixels)
                return image.ReadPixels(info, (IntPtr)pointer, info.RowBytes, 0, 0);
        }

        /// <summary>One pass over RGBA pixels: is every alpha 255, is every pixel grey (R = G = B)?</summary>
        private static void Analyse(ReadOnlySpan<byte> pixels, bool knownOpaque, out bool opaque, out bool grey)
        {
            opaque = true;
            grey = true;

            for (var i = 0; i < pixels.Length; i += 4)
            {
                var r = pixels[i];

                if (grey && (r != pixels[i + 1] || r != pixels[i + 2]))
                {
                    grey = false;

                    if (knownOpaque || !opaque)
                        break;
                }

                if (opaque && !knownOpaque && pixels[i + 3] != 255)
                {
                    opaque = false;

                    if (!grey)
                        break;
                }
            }
        }

        /// <summary>SHA-256 over the size and the unpremultiplied RGBA pixels.</summary>
        private static string PixelHash(int width, int height, ReadOnlySpan<byte> pixels)
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

            Span<byte> size = stackalloc byte[8];
            BinaryPrimitives.WriteInt32BigEndian(size, width);
            BinaryPrimitives.WriteInt32BigEndian(size[4..], height);
            hash.AppendData(size);
            hash.AppendData(pixels);

            return Convert.ToHexStringLower(hash.GetHashAndReset());
        }

        private enum Channels
        {
            Rgb,
            Gray,
            Alpha
        }

        /// <summary>The chosen channels of RGBA pixels, row by row, as a zlib stream (the format of <c>FlateDecode</c>).</summary>
        private static byte[] Deflate(byte[] pixels, int width, int height, Channels channels, PdfCompression compression)
        {
            var components = channels == Channels.Rgb ? 3 : 1;
            var rowLength = width * components;
            var row = ArrayPool<byte>.Shared.Rent(rowLength);

            try
            {
                using var output = new MemoryStream();

                using (Stream zlib = compression == PdfCompression.None
                           ? output
                           : new ZLibStream(output, Objects.PdfFileWriter.ToCompressionLevel(compression), leaveOpen: true))
                {
                    var source = 0;

                    for (var y = 0; y < height; y++)
                    {
                        switch (channels)
                        {
                            case Channels.Rgb:
                                for (var x = 0; x < rowLength; x += 3, source += 4)
                                {
                                    row[x] = pixels[source];
                                    row[x + 1] = pixels[source + 1];
                                    row[x + 2] = pixels[source + 2];
                                }
                                break;

                            case Channels.Gray:
                                for (var x = 0; x < rowLength; x++, source += 4)
                                    row[x] = pixels[source];
                                break;

                            default:
                                for (var x = 0; x < rowLength; x++, source += 4)
                                    row[x] = pixels[source + 3];
                                break;
                        }

                        zlib.Write(row, 0, rowLength);
                    }
                }

                return output.ToArray();
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(row);
            }
        }
    }
}
