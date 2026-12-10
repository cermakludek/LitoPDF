#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using AwesomeAssertions;
using LitoPDF.Helpers;
using LitoPDF.Pdf.Images;
using NUnit.Framework;
using SkiaSharp;

namespace LitoPDF.UnitTests
{
    /// <summary>Image encoding of the own PDF writer (WI-07352): JPEG pass-through, Flate + SoftMask, hashes.</summary>
    [TestFixture]
    public class PdfImageEncoderTests
    {
        #region JPEG pass-through

        [Test]
        public void RgbJpeg_IsPassedThroughUnchanged()
        {
            var jpeg = EncodeJpeg(Gradient(64, 48, opaque: true));
            using var image = SKImage.FromEncodedData(jpeg);

            var result = ImageEncoder.Encode(image);

            result.Filter.Should().Be("DCTDecode");
            result.ColorSpace.Should().Be("DeviceRGB");
            result.BitsPerComponent.Should().Be(8);
            result.Width.Should().Be(64);
            result.Height.Should().Be(48);
            result.InvertedCmyk.Should().BeFalse();
            result.SoftMask.Should().BeNull();
            result.Data.Should().Equal(jpeg);
            result.Hash.Should().Be(Convert.ToHexStringLower(SHA256.HashData(jpeg)));
        }

        [Test]
        public void GrayJpeg_IsPassedThroughAsDeviceGray()
        {
            using var bitmap = new SKBitmap(new SKImageInfo(32, 16, SKColorType.Gray8, SKAlphaType.Opaque));
            bitmap.Erase(new SKColor(90, 90, 90));
            using var source = SKImage.FromBitmap(bitmap);
            var jpeg = EncodeJpeg(source);
            JpegHeader.TryParse(jpeg)!.Components.Should().Be(1, "Skia writes a grey bitmap as a one-component JPEG");

            using var image = SKImage.FromEncodedData(jpeg);
            var result = ImageEncoder.Encode(image);

            result.Filter.Should().Be("DCTDecode");
            result.ColorSpace.Should().Be("DeviceGray");
            result.Data.Should().Equal(jpeg);
        }

        [Test]
        public void AdobeCmykJpeg_IsPassedThroughAsInvertedDeviceCmyk()
        {
            // CMYK (0, 255, 255, 0) = red, stored inverted as Photoshop writes it
            var jpeg = CmykJpeg(0, 255, 255, 0, adobe: true);
            using var image = SKImage.FromEncodedData(jpeg);
            image.Should().NotBeNull();

            // Skia reads the samples as inverted CMYK: red
            var skia = ReadUnpremulRgba(image);
            skia[0].Should().BeGreaterThan(250);
            skia[1].Should().BeLessThan(5);
            skia[2].Should().BeLessThan(5);

            var result = ImageEncoder.Encode(image);

            result.Filter.Should().Be("DCTDecode");
            result.ColorSpace.Should().Be("DeviceCMYK");
            result.InvertedCmyk.Should().BeTrue();
            result.Width.Should().Be(8);
            result.Height.Should().Be(8);
            result.Data.Should().Equal(jpeg);
        }

        [Test]
        public void CmykJpegWithoutAdobeSegment_IsTreatedAsInvertedLikeSkiaDoes()
        {
            var jpeg = CmykJpeg(0, 255, 255, 0, adobe: false);
            using var image = SKImage.FromEncodedData(jpeg);

            // Skia inverts every 4-component JPEG, with or without the Adobe segment
            var skia = ReadUnpremulRgba(image);
            skia[0].Should().BeGreaterThan(250);
            skia[1].Should().BeLessThan(5);

            var result = ImageEncoder.Encode(image);

            result.ColorSpace.Should().Be("DeviceCMYK");
            result.InvertedCmyk.Should().BeTrue();
        }

        [Test]
        public void PlaceholderImage_IsPassedThrough()
        {
            var jpeg = Placeholders.Image(120, 80);
            using var image = SKImage.FromEncodedData(jpeg);

            var result = ImageEncoder.Encode(image);

            result.Filter.Should().Be("DCTDecode");
            result.Data.Should().Equal(jpeg);
        }

        [TestCase(1, false)]
        [TestCase(1, true)]
        public void JpegWithExifOrientation1_IsPassedThrough(int orientation, bool littleEndian)
        {
            var jpeg = WithExifOrientation(EncodeJpeg(Gradient(40, 20, opaque: true)), orientation, littleEndian);
            JpegHeader.TryParse(jpeg)!.Orientation.Should().Be(1);
            using var image = SKImage.FromEncodedData(jpeg);

            var result = ImageEncoder.Encode(image);

            result.Filter.Should().Be("DCTDecode");
            result.Data.Should().Equal(jpeg);
        }

        [TestCase(2, false)]
        [TestCase(3, true)]
        [TestCase(6, false)]
        [TestCase(6, true)]
        [TestCase(8, false)]
        public void JpegWithExifOrientation_IsDecodedAsSkiaDrawsIt(int orientation, bool littleEndian)
        {
            var jpeg = WithExifOrientation(EncodeJpeg(Gradient(40, 20, opaque: true)), orientation, littleEndian);
            JpegHeader.TryParse(jpeg)!.Orientation.Should().Be(orientation);
            using var image = SKImage.FromEncodedData(jpeg);

            // Skia applies the orientation: 5-8 swap the sides
            var rotated = orientation >= 5;
            image.Width.Should().Be(rotated ? 20 : 40);

            var result = ImageEncoder.Encode(image);

            result.Filter.Should().Be("FlateDecode");
            result.ColorSpace.Should().Be("DeviceRGB");
            result.Width.Should().Be(image.Width);
            result.Height.Should().Be(image.Height);
            result.SoftMask.Should().BeNull();
            Inflate(result.Data).Should().Equal(Channels(ReadUnpremulRgba(image), 0, 1, 2));
        }

        [Test]
        public void JpegHeaderParser_ReadsFrameAndMarkers()
        {
            var header = JpegHeader.TryParse(CmykJpeg(10, 20, 30, 40, adobe: true))!;

            header.Width.Should().Be(8);
            header.Height.Should().Be(8);
            header.Components.Should().Be(4);
            header.Precision.Should().Be(8);
            header.FrameMarker.Should().Be(0xC0);
            header.HasAdobe.Should().BeTrue();
            header.AdobeTransform.Should().Be(0);
            header.HasJfif.Should().BeFalse();
            header.Orientation.Should().Be(0);

            var skiaHeader = JpegHeader.TryParse(EncodeJpeg(Gradient(30, 10, opaque: true)))!;
            skiaHeader.HasJfif.Should().BeTrue();
            skiaHeader.Components.Should().Be(3);
            skiaHeader.Width.Should().Be(30);
        }

        [TestCase((byte)0xC0, true)]  // baseline
        [TestCase((byte)0xC1, true)]  // extended sequential, Huffman
        [TestCase((byte)0xC2, true)]  // progressive, Huffman (DCTDecode since PDF 1.3)
        [TestCase((byte)0xC3, false)] // lossless
        [TestCase((byte)0xC5, false)] // hierarchical
        [TestCase((byte)0xC9, false)] // arithmetic
        [TestCase((byte)0xCA, false)] // progressive, arithmetic
        public void PassThrough_DependsOnTheCodingProcess(byte frameMarker, bool expected)
        {
            var header = JpegHeader.TryParse(WithFrameMarker(EncodeJpeg(Gradient(16, 16, opaque: true)), frameMarker))!;

            header.FrameMarker.Should().Be(frameMarker);
            ImageEncoding.CanPassThrough(header, 16, 16).Should().Be(expected);
        }

        [Test]
        public void PassThrough_IsRefusedForTwelveBitSamplesAndAnotherSize()
        {
            var jpeg = EncodeJpeg(Gradient(16, 16, opaque: true));
            var header = JpegHeader.TryParse(jpeg)!;

            ImageEncoding.CanPassThrough(header, 16, 16).Should().BeTrue();
            ImageEncoding.CanPassThrough(header, 16, 17).Should().BeFalse();

            var sof = FindMarker(jpeg, 0xC0);
            jpeg[sof + 4] = 12;
            ImageEncoding.CanPassThrough(JpegHeader.TryParse(jpeg)!, 16, 16).Should().BeFalse();
        }

        [Test]
        public void PassThrough_IsRefusedForRgbJpegKnownOnlyByComponentIds()
        {
            // drop the JFIF segment and name the components R, G, B: libjpeg reads RGB, the PDF filter would assume YCbCr
            var jpeg = WithoutSegment(EncodeJpeg(Gradient(16, 16, opaque: true)), 0xE0);
            var sof = FindMarker(jpeg, 0xC0);
            jpeg[sof + 10] = (byte)'R';
            jpeg[sof + 13] = (byte)'G';
            jpeg[sof + 16] = (byte)'B';
            var header = JpegHeader.TryParse(jpeg)!;

            header.HasJfif.Should().BeFalse();
            header.ComponentIds.Should().Equal((byte)'R', (byte)'G', (byte)'B');
            ImageEncoding.CanPassThrough(header, 16, 16).Should().BeFalse();
        }

        [Test]
        public void JpegHeaderParser_RejectsTruncatedOrForeignData()
        {
            var jpeg = EncodeJpeg(Gradient(16, 16, opaque: true));

            JpegHeader.TryParse(jpeg.AsSpan(0, 30)).Should().BeNull();
            JpegHeader.TryParse(EncodePng(Gradient(4, 4, opaque: true))).Should().BeNull();
            JpegHeader.TryParse([]).Should().BeNull();
        }

        #endregion

        #region Decoded images: Flate and SoftMask

        [Test]
        public void OpaquePng_IsWrittenAsFlateRgbWithoutSoftMask()
        {
            var png = EncodePng(Gradient(50, 30, opaque: true));
            using var image = SKImage.FromEncodedData(png);

            var result = ImageEncoder.Encode(image);

            result.Filter.Should().Be("FlateDecode");
            result.ColorSpace.Should().Be("DeviceRGB");
            result.BitsPerComponent.Should().Be(8);
            result.Width.Should().Be(50);
            result.Height.Should().Be(30);
            result.SoftMask.Should().BeNull();
            result.InvertedCmyk.Should().BeFalse();
            Inflate(result.Data).Should().Equal(Channels(ReadUnpremulRgba(image), 0, 1, 2));
        }

        [Test]
        public void FlateData_IsZlibFormat()
        {
            using var image = Gradient(8, 8, opaque: true);

            var data = ImageEncoder.Encode(image).Data;

            // RFC 1950: CM = 8 (deflate), header checksum a multiple of 31
            (data[0] & 0x0F).Should().Be(8);
            ((data[0] << 8) | data[1]).Should().Match(x => x % 31 == 0);
        }

        [Test]
        public void TransparentPng_GetsSoftMaskWithItsAlpha()
        {
            var png = EncodePng(Raster(20, 10, canvas =>
            {
                canvas.Clear(SKColors.Transparent);
                using var paint = new SKPaint { Color = new SKColor(0, 128, 255) };
                canvas.DrawRect(0, 0, 10, 10, paint);
            }));
            using var image = SKImage.FromEncodedData(png);

            var result = ImageEncoder.Encode(image);
            var skia = ReadUnpremulRgba(image);

            result.ColorSpace.Should().Be("DeviceRGB");
            Inflate(result.Data).Should().Equal(Channels(skia, 0, 1, 2));

            var mask = result.SoftMask!;
            mask.Should().NotBeNull();
            mask.Filter.Should().Be("FlateDecode");
            mask.ColorSpace.Should().Be("DeviceGray");
            mask.BitsPerComponent.Should().Be(8);
            mask.Width.Should().Be(20);
            mask.Height.Should().Be(10);
            mask.SoftMask.Should().BeNull();
            mask.Hash.Should().NotBe(result.Hash);

            var alpha = Inflate(mask.Data);
            alpha.Should().Equal(Channels(skia, 3));
            alpha[0].Should().Be(255);
            alpha[19].Should().Be(0);
        }

        [Test]
        public void SemiTransparentPixels_ComposeToWhatSkiaDraws()
        {
            // premultiplied surface with semi-transparent colours: unpremultiplying must give back what Skia draws
            using var source = Raster(16, 4, canvas =>
            {
                canvas.Clear(SKColors.Transparent);
                for (var x = 0; x < 16; x++)
                {
                    using var paint = new SKPaint { Color = new SKColor((byte)(200 - x * 9), (byte)(40 + x * 11), 90, (byte)(16 + x * 15)) };
                    canvas.DrawRect(x, 0, 1, 4, paint);
                }
            });

            foreach (var image in new[] { source, SKImage.FromEncodedData(EncodePng(source)) })
            {
                var result = ImageEncoder.Encode(image);
                var rgb = Inflate(result.Data);
                var alpha = Inflate(result.SoftMask!.Data);

                using var surface = SKSurface.Create(new SKImageInfo(16, 4, SKColorType.Rgba8888, SKAlphaType.Premul));
                surface.Canvas.Clear(SKColors.White);
                surface.Canvas.DrawImage(image, 0, 0, new SKSamplingOptions(SKFilterMode.Nearest));
                var drawn = ReadUnpremulRgba(surface.Snapshot());

                for (var pixel = 0; pixel < 16 * 4; pixel++)
                {
                    var a = alpha[pixel] / 255.0;

                    for (var channel = 0; channel < 3; channel++)
                    {
                        // what a PDF reader shows: the colour blended with the soft mask over white paper
                        var composed = rgb[pixel * 3 + channel] * a + 255 * (1 - a);
                        composed.Should().BeApproximately(drawn[pixel * 4 + channel], 2.0, $"pixel {pixel}, channel {channel}");
                    }
                }
            }
        }

        [Test]
        public void GrayPng_IsWrittenAsDeviceGray()
        {
            var png = EncodePng(Raster(10, 10, canvas =>
            {
                canvas.Clear(new SKColor(30, 30, 30));
                using var paint = new SKPaint { Color = new SKColor(200, 200, 200) };
                canvas.DrawRect(0, 0, 5, 10, paint);
            }));
            using var image = SKImage.FromEncodedData(png);

            var result = ImageEncoder.Encode(image);

            result.ColorSpace.Should().Be("DeviceGray");
            result.SoftMask.Should().BeNull();
            var gray = Inflate(result.Data);
            gray.Should().HaveCount(100);
            gray.Should().Equal(Channels(ReadUnpremulRgba(image), 0));
            gray[0].Should().Be(200);
            gray[9].Should().Be(30);
        }

        [Test]
        public void GrayWithTransparency_IsDeviceGrayWithSoftMask()
        {
            using var image = Raster(4, 4, canvas =>
            {
                canvas.Clear(SKColors.Transparent);
                using var paint = new SKPaint { Color = new SKColor(128, 128, 128, 255) };
                canvas.DrawRect(0, 0, 2, 4, paint);
            });

            var result = ImageEncoder.Encode(image);

            result.ColorSpace.Should().Be("DeviceGray");
            Inflate(result.SoftMask!.Data).Should().Equal(Channels(ReadUnpremulRgba(image), 3));
        }

        [Test]
        public void RasterImageWithoutEncodedData_IsWrittenWithFlate()
        {
            using var image = Gradient(33, 21, opaque: true);
            using (var encoded = image.EncodedData)
                encoded.Should().BeNull();

            var result = ImageEncoder.Encode(image);

            result.Filter.Should().Be("FlateDecode");
            Inflate(result.Data).Should().Equal(Channels(ReadUnpremulRgba(image), 0, 1, 2));
        }

        [Test]
        public void WebpAndBmpLikeFormats_AreDecoded()
        {
            using var source = Gradient(12, 12, opaque: false);
            using var webpData = source.Encode(SKEncodedImageFormat.Webp, 100);
            using var image = SKImage.FromEncodedData(webpData);

            var result = ImageEncoder.Encode(image);

            result.Filter.Should().Be("FlateDecode");
            result.SoftMask.Should().NotBeNull();
            Inflate(result.Data).Should().Equal(Channels(ReadUnpremulRgba(image), 0, 1, 2));
        }

        #endregion

        #region Determinism and hashes

        [Test]
        public void Encoding_IsDeterministic()
        {
            var png = EncodePng(Gradient(64, 64, opaque: false));
            using var image = SKImage.FromEncodedData(png);

            var first = ImageEncoder.Encode(image);
            var second = ImageEncoder.Encode(image);

            second.Data.Should().Equal(first.Data);
            second.SoftMask!.Data.Should().Equal(first.SoftMask!.Data);
            second.Hash.Should().Be(first.Hash);
            second.SoftMask.Hash.Should().Be(first.SoftMask.Hash);
        }

        [Test]
        public void SameFileLoadedTwice_HasTheSameHash()
        {
            var png = EncodePng(Gradient(20, 20, opaque: false));
            var jpeg = EncodeJpeg(Gradient(20, 20, opaque: true));

            using var png1 = SKImage.FromEncodedData(png);
            using var png2 = SKImage.FromEncodedData(png.ToArray());
            using var jpeg1 = SKImage.FromEncodedData(jpeg);
            using var jpeg2 = SKImage.FromEncodedData(jpeg.ToArray());

            ImageEncoder.Encode(png2).Hash.Should().Be(ImageEncoder.Encode(png1).Hash);
            ImageEncoder.Encode(jpeg2).Hash.Should().Be(ImageEncoder.Encode(jpeg1).Hash);
            ImageEncoder.Encode(jpeg1).Hash.Should().NotBe(ImageEncoder.Encode(png1).Hash);
        }

        [Test]
        public void SamePixelsInADifferentShape_HaveDifferentHashes()
        {
            using var wide = Raster(4, 2, canvas => canvas.Clear(SKColors.Teal));
            using var tall = Raster(2, 4, canvas => canvas.Clear(SKColors.Teal));
            using var other = Raster(4, 2, canvas => canvas.Clear(SKColors.Olive));

            var hash = ImageEncoder.Encode(wide).Hash;

            ImageEncoder.Encode(tall).Hash.Should().NotBe(hash);
            ImageEncoder.Encode(other).Hash.Should().NotBe(hash);
            hash.Should().MatchRegex("^[0-9a-f]{64}$");
        }

        #endregion

        #region Helpers

        private static SKImage Raster(int width, int height, Action<SKCanvas> draw)
        {
            using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
            draw(surface.Canvas);
            return surface.Snapshot();
        }

        private static SKImage Gradient(int width, int height, bool opaque)
        {
            return Raster(width, height, canvas =>
            {
                canvas.Clear(SKColors.Transparent);

                for (var y = 0; y < height; y++)
                {
                    for (var x = 0; x < width; x++)
                    {
                        var alpha = opaque ? (byte)255 : (byte)(x * 255 / Math.Max(1, width - 1));
                        using var paint = new SKPaint { Color = new SKColor((byte)(x * 7), (byte)(y * 13), (byte)((x + y) * 5), alpha) };
                        canvas.DrawPoint(x, y, paint);
                    }
                }
            });
        }

        private static byte[] EncodeJpeg(SKImage image)
        {
            using (image)
            using (var data = image.Encode(SKEncodedImageFormat.Jpeg, 90))
                return data.ToArray();
        }

        private static byte[] EncodePng(SKImage image)
        {
            using var data = image.Encode(SKEncodedImageFormat.Png, 100);
            return data.ToArray();
        }

        private static byte[] ReadUnpremulRgba(SKImage image)
        {
            var info = new SKImageInfo(image.Width, image.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
            var pixels = new byte[info.BytesSize];
            var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);

            try
            {
                image.ReadPixels(info, handle.AddrOfPinnedObject(), info.RowBytes, 0, 0).Should().BeTrue();
            }
            finally
            {
                handle.Free();
            }

            return pixels;
        }

        private static byte[] Channels(byte[] rgba, params int[] channels)
        {
            var result = new byte[rgba.Length / 4 * channels.Length];
            var target = 0;

            for (var i = 0; i < rgba.Length; i += 4)
                foreach (var channel in channels)
                    result[target++] = rgba[i + channel];

            return result;
        }

        private static byte[] Inflate(byte[] data)
        {
            using var input = new MemoryStream(data);
            using var zlib = new ZLibStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            zlib.CopyTo(output);
            return output.ToArray();
        }

        /// <summary>Offset of the first marker of the given kind (the 0xFF byte), walking the segments.</summary>
        private static int FindMarker(byte[] jpeg, byte marker)
        {
            var position = 2;

            while (position + 4 <= jpeg.Length)
            {
                if (jpeg[position + 1] == marker)
                    return position;

                position += 2 + ((jpeg[position + 2] << 8) | jpeg[position + 3]);
            }

            throw new InvalidOperationException($"Marker {marker:X2} not found.");
        }

        private static byte[] WithFrameMarker(byte[] jpeg, byte marker)
        {
            var copy = jpeg.ToArray();
            copy[FindMarker(copy, 0xC0) + 1] = marker;
            return copy;
        }

        private static byte[] WithoutSegment(byte[] jpeg, byte marker)
        {
            var start = FindMarker(jpeg, marker);
            var length = 2 + ((jpeg[start + 2] << 8) | jpeg[start + 3]);
            return jpeg.Take(start).Concat(jpeg.Skip(start + length)).ToArray();
        }

        /// <summary>Inserts an Exif APP1 segment with only the orientation tag right after SOI (Exif 2.3, TIFF 6.0).</summary>
        private static byte[] WithExifOrientation(byte[] jpeg, int orientation, bool littleEndian)
        {
            var tiff = new List<byte>();

            void U16(int value)
            {
                if (littleEndian) { tiff.Add((byte)value); tiff.Add((byte)(value >> 8)); }
                else { tiff.Add((byte)(value >> 8)); tiff.Add((byte)value); }
            }

            void U32(int value)
            {
                if (littleEndian) { U16(value & 0xFFFF); U16(value >> 16); }
                else { U16(value >> 16); U16(value & 0xFFFF); }
            }

            tiff.AddRange(littleEndian ? "II"u8.ToArray() : "MM"u8.ToArray());
            U16(42);
            U32(8);      // IFD0 right after the header
            U16(1);      // one entry
            U16(0x0112); // Orientation
            U16(3);      // SHORT
            U32(1);      // count
            U16(orientation);
            U16(0);
            U32(0);      // no next IFD

            var payload = "Exif\0\0"u8.ToArray().Concat(tiff).ToArray();
            var length = payload.Length + 2;
            var segment = new byte[] { 0xFF, 0xE1, (byte)(length >> 8), (byte)length }.Concat(payload);

            return jpeg.Take(2).Concat(segment).Concat(jpeg.Skip(2)).ToArray();
        }

        /// <summary>
        /// A baseline 8×8 four-component JPEG of one flat colour (ITU-T T.81): all quantisers 1, only DC coefficients,
        /// the DC Huffman table of T.81 annex K.3 and an AC table holding only end-of-block. With <paramref name="adobe"/>
        /// it carries an Adobe APP14 segment (transform 0) and stores the samples inverted, as Photoshop does; without it
        /// the samples are inverted too (Skia reads every 4-component JPEG as inverted CMYK).
        /// </summary>
        internal static byte[] CmykJpeg(byte c, byte m, byte y, byte k, bool adobe)
        {
            var output = new List<byte> { 0xFF, 0xD8 };

            void Segment(byte marker, IEnumerable<byte> payload)
            {
                var body = payload.ToArray();
                output.AddRange(new byte[] { 0xFF, marker, (byte)((body.Length + 2) >> 8), (byte)(body.Length + 2) });
                output.AddRange(body);
            }

            if (adobe)
                Segment(0xEE, "Adobe"u8.ToArray().Concat(new byte[] { 0, 100, 0, 0, 0, 0, 0 }));

            Segment(0xDB, new byte[] { 0 }.Concat(Enumerable.Repeat((byte)1, 64)));
            Segment(0xC0, new byte[] { 8, 0, 8, 0, 8, 4, 1, 0x11, 0, 2, 0x11, 0, 3, 0x11, 0, 4, 0x11, 0 });

            byte[] dcCounts = [0, 1, 5, 1, 1, 1, 1, 1, 1, 0, 0, 0, 0, 0, 0, 0];
            Segment(0xC4, new byte[] { 0x00 }.Concat(dcCounts).Concat(Enumerable.Range(0, 12).Select(v => (byte)v)));
            Segment(0xC4, new byte[] { 0x10, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0x00 });
            Segment(0xDA, new byte[] { 4, 1, 0x00, 2, 0x00, 3, 0x00, 4, 0x00, 0, 63, 0 });

            // canonical Huffman codes of the DC table (T.81 annex C)
            var dcCodes = new (int Code, int Length)[12];
            var code = 0;
            var symbol = 0;

            for (var length = 1; length <= 16; length++)
            {
                for (var i = 0; i < dcCounts[length - 1]; i++)
                    dcCodes[symbol++] = (code++, length);

                code <<= 1;
            }

            var bits = new List<bool>();

            void Bits(int value, int count)
            {
                for (var i = count - 1; i >= 0; i--)
                    bits.Add(((value >> i) & 1) == 1);
            }

            foreach (var sample in new[] { c, m, y, k })
            {
                var stored = 255 - sample;
                var dc = 8 * (stored - 128); // forward DCT of a flat block, quantiser 1
                var magnitude = Math.Abs(dc);
                var category = magnitude == 0 ? 0 : (int)Math.Floor(Math.Log2(magnitude)) + 1;

                Bits(dcCodes[category].Code, dcCodes[category].Length);
                Bits(dc >= 0 ? dc : dc + (1 << category) - 1, category);
                Bits(0, 1); // end of block
            }

            while (bits.Count % 8 != 0)
                bits.Add(true);

            for (var i = 0; i < bits.Count; i += 8)
            {
                var value = 0;

                for (var j = 0; j < 8; j++)
                    value = (value << 1) | (bits[i + j] ? 1 : 0);

                output.Add((byte)value);

                if (value == 0xFF)
                    output.Add(0x00);
            }

            output.AddRange(new byte[] { 0xFF, 0xD9 });
            return output.ToArray();
        }

        #endregion
    }
}
