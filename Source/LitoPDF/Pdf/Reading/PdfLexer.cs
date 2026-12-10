using System;
using System.Collections.Generic;
using System.Text;
using LitoPDF.Pdf.Objects;

namespace LitoPDF.Pdf.Reading
{
    /// <summary>
    /// Reads PDF objects from bytes (ISO 32000-1 sections 7.2 lexical conventions and 7.3 objects). Lenient where real files
    /// are sloppy: a missing value in a dictionary becomes null, an odd hexadecimal string gets a trailing zero, unknown
    /// tokens come back as <see cref="PdfKeyword"/> for the caller to judge. Indirect references (<c>n g R</c>) become
    /// <see cref="PdfIndirect"/>; streams are not handled here (see <see cref="PdfFileReader"/>).
    /// </summary>
    internal sealed class PdfLexer
    {
        private const int MaxDepth = 256;

        private readonly byte[] _data;
        private readonly int _end;

        public PdfLexer(byte[] data, int start = 0, int end = -1)
        {
            _data = data;
            _end = end < 0 ? data.Length : end;
            Position = start;
        }

        public int Position { get; set; }

        public bool AtEnd
        {
            get
            {
                SkipWhitespace();
                return Position >= _end;
            }
        }

        internal static bool IsWhitespace(byte b) => b is 0 or 9 or 10 or 12 or 13 or 32;

        internal static bool IsDelimiter(byte b) => PdfName.IsDelimiter(b);

        private static bool IsRegular(byte b) => !IsWhitespace(b) && !IsDelimiter(b);

        /// <summary>Skips white-space and comments.</summary>
        public void SkipWhitespace()
        {
            while (Position < _end)
            {
                var b = _data[Position];

                if (IsWhitespace(b))
                {
                    Position++;
                }
                else if (b == '%')
                {
                    while (Position < _end && _data[Position] != '\n' && _data[Position] != '\r')
                        Position++;
                }
                else
                {
                    return;
                }
            }
        }

        /// <summary>Reads the next object or keyword; null at the end of the data.</summary>
        public PdfObject? ReadObject() => ReadObject(0);

        private PdfObject? ReadObject(int depth)
        {
            if (depth > MaxDepth)
                throw new FormatException("Objects are nested too deeply.");

            SkipWhitespace();

            if (Position >= _end)
                return null;

            var b = _data[Position];

            switch (b)
            {
                case (byte)'/':
                    return ReadName();
                case (byte)'(':
                    return ReadLiteralString();
                case (byte)'<':
                    if (Position + 1 < _end && _data[Position + 1] == '<')
                        return ReadDictionary(depth);
                    return ReadHexString();
                case (byte)'[':
                    return ReadArray(depth);
                case (byte)']':
                case (byte)'>':
                case (byte)')':
                case (byte)'{':
                case (byte)'}':
                    Position++;
                    return new PdfKeyword(((char)b).ToString());
            }

            if (b is >= (byte)'0' and <= (byte)'9' or (byte)'+' or (byte)'-' or (byte)'.')
                return ReadNumberOrReference();

            var keyword = ReadRegularToken();

            return keyword switch
            {
                "true" => PdfBoolean.True,
                "false" => PdfBoolean.False,
                "null" => PdfNull.Instance,
                _ => new PdfKeyword(keyword)
            };
        }

        /// <summary>Reads a run of regular characters (a keyword or a number) as ASCII text.</summary>
        private string ReadRegularToken()
        {
            var start = Position;

            while (Position < _end && IsRegular(_data[Position]))
                Position++;

            if (Position == start)
            {
                // a lone delimiter that starts nothing valid; consume it so the caller makes progress
                Position++;
            }

            return Encoding.Latin1.GetString(_data, start, Position - start);
        }

        /// <summary>Reads a keyword at the position (after white-space); null when the next token is not a keyword.</summary>
        public string? TryReadKeyword()
        {
            SkipWhitespace();

            if (Position >= _end || !IsRegular(_data[Position]))
                return null;

            var b = _data[Position];
            if (b is >= (byte)'0' and <= (byte)'9' or (byte)'+' or (byte)'-' or (byte)'.')
                return null;

            return ReadRegularToken();
        }

        /// <summary>Reads a non-negative integer token; null (position unchanged) when the next token is not one.</summary>
        public long? TryReadInteger()
        {
            SkipWhitespace();
            var start = Position;
            long value = 0;
            var digits = 0;

            while (Position < _end && _data[Position] is >= (byte)'0' and <= (byte)'9')
            {
                if (digits < 18)
                    value = value * 10 + (_data[Position] - '0');
                digits++;
                Position++;
            }

            if (digits == 0 || (Position < _end && IsRegular(_data[Position])))
            {
                Position = start;
                return null;
            }

            return value;
        }

        private PdfObject ReadNumberOrReference()
        {
            var number = ReadNumber();

            // "n g R": two non-negative integers and the keyword R
            if (number is PdfInteger { Value: >= 0 and <= int.MaxValue } first)
            {
                var afterFirst = Position;
                var generation = TryReadInteger();

                if (generation is >= 0 and <= 65535)
                {
                    SkipWhitespace();

                    if (Position < _end && _data[Position] == 'R' && (Position + 1 >= _end || !IsRegular(_data[Position + 1])))
                    {
                        Position++;
                        return new PdfIndirect((int)first.Value, (int)generation.Value);
                    }
                }

                Position = afterFirst;
            }

            return number;
        }

        /// <summary>
        /// A number (section 7.3.3). An integer that does not fit 64 bits and every number with a decimal point become a
        /// <see cref="PdfReal"/> that keeps the source's decimal places (up to 9), so a copied number is written as it was read.
        /// </summary>
        private PdfObject ReadNumber()
        {
            var start = Position;
            var negative = false;

            // sloppy writers produce "--5" or "+-5"; take the last sign
            while (Position < _end && _data[Position] is (byte)'+' or (byte)'-')
            {
                negative = _data[Position] == '-';
                Position++;
            }

            long integer = 0;
            double value = 0;
            var integerDigits = 0;
            var overflow = false;

            while (Position < _end && _data[Position] is >= (byte)'0' and <= (byte)'9')
            {
                var digit = _data[Position] - '0';
                if (integer > (long.MaxValue - digit) / 10)
                    overflow = true;
                else
                    integer = integer * 10 + digit;

                value = value * 10 + digit;
                integerDigits++;
                Position++;
            }

            var hasPoint = false;
            var decimals = 0;

            if (Position < _end && _data[Position] == '.')
            {
                hasPoint = true;
                Position++;
                var scale = 0.1;

                while (Position < _end && _data[Position] is >= (byte)'0' and <= (byte)'9')
                {
                    value += (_data[Position] - '0') * scale;
                    scale /= 10;
                    decimals++;
                    Position++;
                }
            }

            // garbage glued to a number ("12.5.3", "5-"): skip it, the number stands
            while (Position < _end && IsRegular(_data[Position]))
                Position++;

            if (integerDigits == 0 && decimals == 0)
            {
                // "-", "." or "+" alone: zero, as most readers do
                return Position > start ? new PdfInteger(0) : throw new FormatException("A number was expected.");
            }

            if (!hasPoint && !overflow)
                return new PdfInteger(negative ? -integer : integer);

            return new PdfReal(negative ? -value : value, Math.Clamp(decimals, 0, 9));
        }

        private PdfName ReadName()
        {
            Position++; // '/'
            var bytes = new List<byte>(16);

            while (Position < _end && IsRegular(_data[Position]))
            {
                var b = _data[Position];

                if (b == '#' && Position + 2 < _end && IsHex(_data[Position + 1]) && IsHex(_data[Position + 2]))
                {
                    bytes.Add((byte)(HexValue(_data[Position + 1]) << 4 | HexValue(_data[Position + 2])));
                    Position += 3;
                }
                else
                {
                    bytes.Add(b);
                    Position++;
                }
            }

            return new PdfName(DecodeName(bytes.ToArray()));
        }

        /// <summary>
        /// Name bytes as text: UTF-8 when they are valid UTF-8 (the writer writes names as UTF-8 again), otherwise Latin-1.
        /// </summary>
        private static string DecodeName(byte[] bytes)
        {
            try
            {
                return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
            }
            catch (DecoderFallbackException)
            {
                return Encoding.Latin1.GetString(bytes);
            }
        }

        private PdfString ReadLiteralString()
        {
            Position++; // '('
            var bytes = new List<byte>(32);
            var depth = 1;

            while (Position < _end)
            {
                var b = _data[Position++];

                switch (b)
                {
                    case (byte)'(':
                        depth++;
                        bytes.Add(b);
                        break;
                    case (byte)')':
                        if (--depth == 0)
                            return new PdfString(bytes.ToArray());
                        bytes.Add(b);
                        break;
                    case (byte)'\r':
                        // an end of line in a string is read as a single line feed (section 7.3.4.2)
                        if (Position < _end && _data[Position] == '\n')
                            Position++;
                        bytes.Add((byte)'\n');
                        break;
                    case (byte)'\\':
                        ReadEscape(bytes);
                        break;
                    default:
                        bytes.Add(b);
                        break;
                }
            }

            // an unterminated string ends at the end of the data
            return new PdfString(bytes.ToArray());
        }

        private void ReadEscape(List<byte> bytes)
        {
            if (Position >= _end)
                return;

            var b = _data[Position++];

            switch (b)
            {
                case (byte)'n': bytes.Add((byte)'\n'); break;
                case (byte)'r': bytes.Add((byte)'\r'); break;
                case (byte)'t': bytes.Add((byte)'\t'); break;
                case (byte)'b': bytes.Add((byte)'\b'); break;
                case (byte)'f': bytes.Add((byte)'\f'); break;
                case (byte)'\r':
                    // a backslash at the end of a line continues the string
                    if (Position < _end && _data[Position] == '\n')
                        Position++;
                    break;
                case (byte)'\n':
                    break;
                case >= (byte)'0' and <= (byte)'7':
                    var value = b - '0';
                    for (var i = 0; i < 2 && Position < _end && _data[Position] is >= (byte)'0' and <= (byte)'7'; i++)
                        value = value * 8 + (_data[Position++] - '0');
                    bytes.Add((byte)value);
                    break;
                default:
                    // "\(", "\)", "\\" and any other character: the character itself
                    bytes.Add(b);
                    break;
            }
        }

        private PdfString ReadHexString()
        {
            Position++; // '<'
            var bytes = new List<byte>(32);
            var high = -1;

            while (Position < _end)
            {
                var b = _data[Position++];

                if (b == '>')
                    break;

                if (!IsHex(b))
                    continue;

                if (high < 0)
                {
                    high = HexValue(b);
                }
                else
                {
                    bytes.Add((byte)(high << 4 | HexValue(b)));
                    high = -1;
                }
            }

            // an odd final digit is followed by an assumed 0 (section 7.3.4.3)
            if (high >= 0)
                bytes.Add((byte)(high << 4));

            return new PdfString(bytes.ToArray(), hex: true);
        }

        private PdfArray ReadArray(int depth)
        {
            Position++; // '['
            var array = new PdfArray();

            while (true)
            {
                SkipWhitespace();

                if (Position >= _end)
                    return array;

                if (_data[Position] == ']')
                {
                    Position++;
                    return array;
                }

                var item = ReadObject(depth + 1);

                if (item == null)
                    return array;

                // a stray keyword inside an array (damaged file): leave it out
                if (item is PdfKeyword keyword)
                {
                    if (keyword.Value is "endobj" or "stream" or ">")
                    {
                        Position -= keyword.Value.Length;
                        return array;
                    }

                    continue;
                }

                array.Add(item);
            }
        }

        private PdfDictionary ReadDictionary(int depth)
        {
            Position += 2; // "<<"
            var dictionary = new PdfDictionary();

            while (true)
            {
                SkipWhitespace();

                if (Position >= _end)
                    return dictionary;

                if (_data[Position] == '>')
                {
                    Position += Position + 1 < _end && _data[Position + 1] == '>' ? 2 : 1;
                    return dictionary;
                }

                var key = ReadObject(depth + 1);

                if (key is not PdfName name)
                {
                    if (key is PdfKeyword { Value: "endobj" or "stream" })
                    {
                        Position -= ((PdfKeyword)key).Value.Length;
                        return dictionary;
                    }

                    // not a key (damaged file): skip the token
                    if (key == null)
                        return dictionary;

                    continue;
                }

                SkipWhitespace();

                // a key without a value right before the end of the dictionary
                if (Position < _end && _data[Position] == '>')
                {
                    continue;
                }

                var value = ReadObject(depth + 1);

                if (value is PdfKeyword)
                    value = PdfNull.Instance;

                // a null value is the same as a missing entry (section 7.3.7); keep it out
                if (value != null && value is not PdfNull)
                    dictionary.Set(name.Value, value);
            }
        }

        internal static bool IsHex(byte b) => b is >= (byte)'0' and <= (byte)'9' or >= (byte)'a' and <= (byte)'f' or >= (byte)'A' and <= (byte)'F';

        internal static int HexValue(byte b) => b switch
        {
            >= (byte)'0' and <= (byte)'9' => b - '0',
            >= (byte)'a' and <= (byte)'f' => b - 'a' + 10,
            _ => b - 'A' + 10
        };
    }
}
