using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using LitoPDF.Pdf.Objects;

namespace LitoPDF.Pdf.Reading
{
    /// <summary>
    /// The few stream filters the import decodes itself (ISO 32000-1 section 7.4): <c>FlateDecode</c> with the PNG and TIFF
    /// predictors (cross-reference streams, object streams, content streams), <c>ASCIIHexDecode</c> and <c>ASCII85Decode</c>
    /// (old content streams). Everything else is copied encoded and never decoded.
    /// </summary>
    internal static class PdfFilters
    {
        /// <summary>Whether every filter of the stream is one this class decodes.</summary>
        public static bool CanDecode(PdfDictionary dictionary, Func<PdfObject?, PdfObject?> resolve)
        {
            foreach (var (filter, _) in Filters(dictionary, resolve))
            {
                if (filter is not ("FlateDecode" or "Fl" or "ASCIIHexDecode" or "AHx" or "ASCII85Decode" or "A85" or "Crypt"))
                    return false;
            }

            return true;
        }

        /// <summary>Decodes the data of a stream through all its filters; throws <see cref="NotSupportedException"/> for another filter.</summary>
        public static byte[] Decode(PdfDictionary dictionary, byte[] data, Func<PdfObject?, PdfObject?> resolve)
        {
            foreach (var (filter, parameters) in Filters(dictionary, resolve))
            {
                data = filter switch
                {
                    "FlateDecode" or "Fl" => Predict(Inflate(data), parameters, resolve),
                    "ASCIIHexDecode" or "AHx" => AsciiHex(data),
                    "ASCII85Decode" or "A85" => Ascii85(data),
                    "Crypt" => data,
                    _ => throw new NotSupportedException($"The stream filter /{filter} is not supported here.")
                };
            }

            return data;
        }

        private static IEnumerable<(string Filter, PdfDictionary? Parameters)> Filters(PdfDictionary dictionary, Func<PdfObject?, PdfObject?> resolve)
        {
            var filter = resolve(dictionary["Filter"]);
            var parameters = resolve(dictionary["DecodeParms"]);

            if (filter is PdfName name)
            {
                yield return (name.Value, resolve(parameters is PdfArray a && a.Count > 0 ? a.Items[0] : parameters) as PdfDictionary);
                yield break;
            }

            if (filter is not PdfArray filters)
                yield break;

            for (var i = 0; i < filters.Count; i++)
            {
                if (resolve(filters.Items[i]) is not PdfName item)
                    continue;

                var itemParameters = parameters is PdfArray array && i < array.Count ? resolve(array.Items[i]) as PdfDictionary : null;
                yield return (item.Value, itemParameters);
            }
        }

        /// <summary>
        /// zlib data (RFC 1950). A damaged stream (bad checksum, truncated) yields what could be inflated, as viewers do;
        /// data without a zlib header is tried as raw deflate.
        /// </summary>
        public static byte[] Inflate(byte[] data)
        {
            var result = TryInflate(data, raw: false);
            if (result != null)
                return result;

            return TryInflate(data, raw: true) ?? [];
        }

        private static byte[]? TryInflate(byte[] data, bool raw)
        {
            using var output = new MemoryStream();

            try
            {
                using var input = new MemoryStream(data, writable: false);
                using Stream inflater = raw ? new DeflateStream(input, CompressionMode.Decompress) : new ZLibStream(input, CompressionMode.Decompress);
                var buffer = new byte[16 * 1024];
                int read;
                while ((read = inflater.Read(buffer, 0, buffer.Length)) > 0)
                    output.Write(buffer, 0, read);
            }
            catch (InvalidDataException)
            {
                if (output.Length == 0)
                    return null;
            }

            return output.ToArray();
        }

        /// <summary>The predictors of <c>FlateDecode</c> (table 8): 2 = TIFF horizontal differencing, 10–15 = PNG row filters.</summary>
        private static byte[] Predict(byte[] data, PdfDictionary? parameters, Func<PdfObject?, PdfObject?> resolve)
        {
            if (parameters == null)
                return data;

            var predictor = Integer(resolve(parameters["Predictor"]), 1);
            if (predictor < 2)
                return data;

            var colors = Math.Max(1, Integer(resolve(parameters["Colors"]), 1));
            var bits = Math.Max(1, Integer(resolve(parameters["BitsPerComponent"]), 8));
            var columns = Math.Max(1, Integer(resolve(parameters["Columns"]), 1));
            var bytesPerPixel = Math.Max(1, (colors * bits + 7) / 8);
            var rowLength = (colors * bits * columns + 7) / 8;

            if (predictor == 2)
            {
                if (bits != 8)
                    return data;

                var result = (byte[])data.Clone();
                for (var row = 0; row + rowLength <= result.Length; row += rowLength)
                {
                    for (var i = bytesPerPixel; i < rowLength; i++)
                        result[row + i] = (byte)(result[row + i] + result[row + i - bytesPerPixel]);
                }

                return result;
            }

            // PNG: every row starts with its filter type byte
            var output = new List<byte>(data.Length);
            var previous = new byte[rowLength];
            var current = new byte[rowLength];

            for (var position = 0; position < data.Length; position += rowLength + 1)
            {
                var filterType = data[position];
                var available = Math.Min(rowLength, data.Length - position - 1);
                Array.Clear(current);
                Array.Copy(data, position + 1, current, 0, Math.Max(0, available));

                for (var i = 0; i < rowLength; i++)
                {
                    var left = i >= bytesPerPixel ? current[i - bytesPerPixel] : 0;
                    var up = previous[i];
                    var upLeft = i >= bytesPerPixel ? previous[i - bytesPerPixel] : 0;

                    current[i] = filterType switch
                    {
                        1 => (byte)(current[i] + left),
                        2 => (byte)(current[i] + up),
                        3 => (byte)(current[i] + (left + up) / 2),
                        4 => (byte)(current[i] + Paeth(left, up, upLeft)),
                        _ => current[i]
                    };
                }

                output.AddRange(current.AsSpan(0, Math.Max(0, available)).ToArray());
                (previous, current) = (current, previous);
            }

            return output.ToArray();
        }

        private static int Paeth(int a, int b, int c)
        {
            var p = a + b - c;
            var pa = Math.Abs(p - a);
            var pb = Math.Abs(p - b);
            var pc = Math.Abs(p - c);
            return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
        }

        private static byte[] AsciiHex(byte[] data)
        {
            var output = new List<byte>(data.Length / 2);
            var high = -1;

            foreach (var b in data)
            {
                if (b == '>')
                    break;

                if (!PdfLexer.IsHex(b))
                    continue;

                if (high < 0)
                {
                    high = PdfLexer.HexValue(b);
                }
                else
                {
                    output.Add((byte)(high << 4 | PdfLexer.HexValue(b)));
                    high = -1;
                }
            }

            if (high >= 0)
                output.Add((byte)(high << 4));

            return output.ToArray();
        }

        /// <summary>ASCII base-85 (section 7.4.3): groups of five characters '!'..'u' to four bytes, 'z' for four zeros, '~>' ends.</summary>
        private static byte[] Ascii85(byte[] data)
        {
            var output = new List<byte>(data.Length * 4 / 5);
            Span<int> group = stackalloc int[5];
            var count = 0;

            for (var i = 0; i < data.Length; i++)
            {
                var b = data[i];

                if (b == '~')
                    break;

                if (PdfLexer.IsWhitespace(b))
                    continue;

                if (b == 'z' && count == 0)
                {
                    output.AddRange([0, 0, 0, 0]);
                    continue;
                }

                if (b is < (byte)'!' or > (byte)'u')
                    continue;

                group[count++] = b - '!';

                if (count == 5)
                {
                    AppendGroup(output, group, 4);
                    count = 0;
                }
            }

            if (count > 1)
            {
                for (var i = count; i < 5; i++)
                    group[i] = 84;
                AppendGroup(output, group, count - 1);
            }

            return output.ToArray();

            static void AppendGroup(List<byte> output, Span<int> group, int bytes)
            {
                uint value = 0;
                foreach (var digit in group)
                    value = unchecked(value * 85 + (uint)digit);

                for (var i = 0; i < bytes; i++)
                    output.Add((byte)(value >> (24 - 8 * i)));
            }
        }

        internal static int Integer(PdfObject? value, int fallback) => value switch
        {
            PdfInteger integer => (int)Math.Clamp(integer.Value, int.MinValue, int.MaxValue),
            PdfReal real => (int)real.Value,
            _ => fallback
        };
    }
}
