using System;
using System.Text;

namespace LitoPDF.Pdf.Objects
{
    /// <summary>
    /// A growable byte buffer with the PDF token writers the serializer and the content stream builder share:
    /// ASCII text, integers and reals in the compact invariant form of ISO 32000-1 section 7.3.3.
    /// Reused between pages, so a document allocates it a few times only.
    /// </summary>
    internal sealed class PdfByteBuffer
    {
        private byte[] _data;

        public PdfByteBuffer(int capacity = 4096)
        {
            _data = new byte[Math.Max(capacity, 16)];
        }

        public int Length { get; private set; }

        public ReadOnlySpan<byte> Span => _data.AsSpan(0, Length);

        public ReadOnlyMemory<byte> Memory => _data.AsMemory(0, Length);

        public void Clear() => Length = 0;

        public byte[] ToArray() => Span.ToArray();

        private void Ensure(int additional)
        {
            if (Length + additional <= _data.Length)
                return;

            var size = Math.Max(_data.Length * 2, Length + additional);
            Array.Resize(ref _data, size);
        }

        public PdfByteBuffer Append(byte value)
        {
            Ensure(1);
            _data[Length++] = value;
            return this;
        }

        public PdfByteBuffer Append(ReadOnlySpan<byte> bytes)
        {
            Ensure(bytes.Length);
            bytes.CopyTo(_data.AsSpan(Length));
            Length += bytes.Length;
            return this;
        }

        /// <summary>Appends 7-bit ASCII text (operators, keys, keywords); every char must be below 128.</summary>
        public PdfByteBuffer Append(string ascii)
        {
            Ensure(ascii.Length);

            foreach (var c in ascii)
                _data[Length++] = (byte)c;

            return this;
        }

        public PdfByteBuffer Space() => Append((byte)' ');

        public PdfByteBuffer NewLine() => Append((byte)'\n');

        public PdfByteBuffer AppendInteger(long value)
        {
            Ensure(20);

            if (!value.TryFormat(_data.AsSpan(Length), out var written, default, System.Globalization.CultureInfo.InvariantCulture))
                throw new InvalidOperationException("Cannot format an integer.");

            Length += written;
            return this;
        }

        /// <summary>
        /// Appends a real number rounded to <paramref name="decimals"/> places with trailing zeros removed
        /// (<c>1.5</c>, <c>-0.25</c>, <c>3</c>; never an exponent, never <c>-0</c>). Deterministic and culture independent.
        /// </summary>
        public PdfByteBuffer AppendReal(double value, int decimals = 4)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
                value = 0;

            if (decimals < 0 || decimals > 9)
                throw new ArgumentOutOfRangeException(nameof(decimals));

            var factor = Pow10[decimals];
            var scaledValue = Math.Round(value * factor, MidpointRounding.AwayFromZero);

            // PDF readers handle reals of about ±3.4e38 but the page coordinates never come close to 1e15
            if (Math.Abs(scaledValue) >= 9e17)
                return AppendInteger((long)Math.Clamp(Math.Round(value), -9e17, 9e17));

            var scaled = (long)scaledValue;

            if (scaled == 0)
                return Append((byte)'0');

            if (scaled < 0)
            {
                Append((byte)'-');
                scaled = -scaled;
            }

            var integerPart = scaled / factor;
            var fraction = scaled % factor;
            AppendInteger(integerPart);

            if (fraction == 0)
                return this;

            // the fraction has 'decimals' digits with leading zeros; drop the trailing zeros
            var digits = decimals;
            while (fraction % 10 == 0)
            {
                fraction /= 10;
                digits--;
            }

            Ensure(digits + 1);
            _data[Length++] = (byte)'.';

            for (var i = digits - 1; i >= 0; i--)
            {
                _data[Length + i] = (byte)('0' + fraction % 10);
                fraction /= 10;
            }

            Length += digits;
            return this;
        }

        /// <summary>Appends bytes as uppercase hexadecimal digits (no angle brackets).</summary>
        public PdfByteBuffer AppendHex(ReadOnlySpan<byte> bytes)
        {
            Ensure(bytes.Length * 2);

            foreach (var b in bytes)
            {
                _data[Length++] = HexDigits[b >> 4];
                _data[Length++] = HexDigits[b & 0xF];
            }

            return this;
        }

        /// <summary>Appends a glyph ID as four uppercase hexadecimal digits (a two-byte code of Identity-H).</summary>
        public PdfByteBuffer AppendHex(ushort value)
        {
            Ensure(4);
            _data[Length++] = HexDigits[(value >> 12) & 0xF];
            _data[Length++] = HexDigits[(value >> 8) & 0xF];
            _data[Length++] = HexDigits[(value >> 4) & 0xF];
            _data[Length++] = HexDigits[value & 0xF];
            return this;
        }

        public override string ToString() => Encoding.Latin1.GetString(Span);

        internal static ReadOnlySpan<byte> HexDigits => "0123456789ABCDEF"u8;

        private static readonly long[] Pow10 = [1, 10, 100, 1_000, 10_000, 100_000, 1_000_000, 10_000_000, 100_000_000, 1_000_000_000];
    }
}
