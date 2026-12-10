using System;
using System.Buffers.Binary;

namespace LitoPDF.Pdf.Images
{
    /// <summary>
    /// The parts of a JPEG header that decide whether the file can be embedded unchanged with the PDF
    /// <c>DCTDecode</c> filter (WI-07352). Parsed from the marker segments before the first scan
    /// (ITU-T T.81 annex B, JFIF 1.02, Adobe technical note 5116 for APP14, Exif 2.3 / TIFF 6.0 for the orientation).
    /// </summary>
    internal sealed class JpegHeader
    {
        public int Width { get; private init; }
        public int Height { get; private init; }

        /// <summary>Number of colour components (1, 3 or 4 in practice).</summary>
        public int Components { get; private init; }

        /// <summary>Sample precision in bits (8 or 12).</summary>
        public int Precision { get; private init; }

        /// <summary>The start-of-frame marker (<c>0xC0</c>–<c>0xCF</c>): it tells the coding process.</summary>
        public byte FrameMarker { get; private init; }

        /// <summary>Component identifiers in frame order.</summary>
        public byte[] ComponentIds { get; private init; } = [];

        public bool HasJfif { get; private init; }

        /// <summary>True when an Adobe APP14 segment is present; <see cref="AdobeTransform"/> is then its transform code.</summary>
        public bool HasAdobe { get; private init; }

        /// <summary>Adobe APP14 transform: 0 none (RGB or CMYK), 1 YCbCr, 2 YCCK.</summary>
        public int AdobeTransform { get; private init; }

        /// <summary>Exif orientation (TIFF tag 0x0112): 1 = as stored, 2–8 = flipped or rotated, 0 = not present.</summary>
        public int Orientation { get; private init; }

        /// <summary>Baseline, extended sequential or progressive Huffman coding (SOF0, SOF1, SOF2).</summary>
        public bool IsHuffmanNonHierarchical => FrameMarker is 0xC0 or 0xC1 or 0xC2;

        public static bool IsJpeg(ReadOnlySpan<byte> data) => data.Length >= 3 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF;

        /// <summary>Reads the header up to the first scan; null when the data is not a JPEG this parser understands.</summary>
        public static JpegHeader? TryParse(ReadOnlySpan<byte> data)
        {
            if (!IsJpeg(data))
                return null;

            var position = 2;
            var hasJfif = false;
            var hasAdobe = false;
            var adobeTransform = 0;
            var orientation = 0;
            JpegHeader? frame = null;

            while (position < data.Length)
            {
                if (data[position] != 0xFF)
                    return null;

                // any number of 0xFF fill bytes may precede a marker (T.81 B.1.1.2)
                while (position < data.Length && data[position] == 0xFF)
                    position++;

                if (position >= data.Length)
                    return null;

                var marker = data[position++];

                // markers without a segment: TEM and RST0-7; SOI or EOI here mean a broken header
                if (marker == 0x01 || marker is >= 0xD0 and <= 0xD7)
                    continue;

                if (marker is 0xD8 or 0xD9 or 0x00)
                    return null;

                if (position + 2 > data.Length)
                    return null;

                var length = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(position, 2));

                if (length < 2 || position + length > data.Length)
                    return null;

                var payload = data.Slice(position + 2, length - 2);
                position += length;

                switch (marker)
                {
                    case 0xDA: // SOS: the header ends here
                        if (frame == null)
                            return null;

                        return new JpegHeader
                        {
                            Width = frame.Width,
                            Height = frame.Height,
                            Components = frame.Components,
                            Precision = frame.Precision,
                            FrameMarker = frame.FrameMarker,
                            ComponentIds = frame.ComponentIds,
                            HasJfif = hasJfif,
                            HasAdobe = hasAdobe,
                            AdobeTransform = adobeTransform,
                            Orientation = orientation
                        };

                    case 0xE0:
                        if (payload.StartsWith("JFIF\0"u8))
                            hasJfif = true;
                        break;

                    case 0xE1:
                        if (payload.StartsWith("Exif\0\0"u8))
                            orientation = ReadExifOrientation(payload[6..]);
                        break;

                    case 0xEE:
                        // "Adobe", version (2), flags0 (2), flags1 (2), transform (1)
                        if (payload.Length >= 12 && payload.StartsWith("Adobe"u8))
                        {
                            hasAdobe = true;
                            adobeTransform = payload[11];
                        }
                        break;

                    // SOF0-SOF15 except DHT (C4), JPG (C8) and DAC (CC)
                    case >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC:
                        if (frame != null || payload.Length < 6)
                            return null;

                        var componentCount = payload[5];

                        if (payload.Length < 6 + 3 * componentCount)
                            return null;

                        var ids = new byte[componentCount];

                        for (var i = 0; i < componentCount; i++)
                            ids[i] = payload[6 + 3 * i];

                        frame = new JpegHeader
                        {
                            Precision = payload[0],
                            Height = BinaryPrimitives.ReadUInt16BigEndian(payload.Slice(1, 2)),
                            Width = BinaryPrimitives.ReadUInt16BigEndian(payload.Slice(3, 2)),
                            Components = componentCount,
                            FrameMarker = marker,
                            ComponentIds = ids
                        };
                        break;
                }
            }

            return null;
        }

        /// <summary>The orientation tag of IFD0 of an Exif TIFF structure, 0 when absent or unreadable.</summary>
        private static int ReadExifOrientation(ReadOnlySpan<byte> tiff)
        {
            if (tiff.Length < 8)
                return 0;

            bool littleEndian;

            if (tiff[0] == (byte)'I' && tiff[1] == (byte)'I')
                littleEndian = true;
            else if (tiff[0] == (byte)'M' && tiff[1] == (byte)'M')
                littleEndian = false;
            else
                return 0;

            if (ReadUInt16(tiff[2..], littleEndian) != 42)
                return 0;

            var ifdOffset = ReadUInt32(tiff[4..], littleEndian);

            if (ifdOffset > (uint)tiff.Length - 2)
                return 0;

            var ifd = tiff[(int)ifdOffset..];
            var entryCount = ReadUInt16(ifd, littleEndian);

            for (var i = 0; i < entryCount; i++)
            {
                var entryStart = 2 + 12 * i;

                if (entryStart + 12 > ifd.Length)
                    return 0;

                var entry = ifd.Slice(entryStart, 12);

                if (ReadUInt16(entry, littleEndian) != 0x0112)
                    continue;

                // type SHORT (3), count 1: the value sits in the first two bytes of the value field
                if (ReadUInt16(entry[2..], littleEndian) != 3 || ReadUInt32(entry[4..], littleEndian) != 1)
                    return 0;

                var value = ReadUInt16(entry[8..], littleEndian);
                return value is >= 1 and <= 8 ? value : 0;
            }

            return 0;
        }

        private static ushort ReadUInt16(ReadOnlySpan<byte> data, bool littleEndian) =>
            littleEndian ? BinaryPrimitives.ReadUInt16LittleEndian(data) : BinaryPrimitives.ReadUInt16BigEndian(data);

        private static uint ReadUInt32(ReadOnlySpan<byte> data, bool littleEndian) =>
            littleEndian ? BinaryPrimitives.ReadUInt32LittleEndian(data) : BinaryPrimitives.ReadUInt32BigEndian(data);
    }
}
