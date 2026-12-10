using System;
using System.Collections.Generic;
using System.Text;

namespace LitoPDF.Pdf.Objects
{
    /// <summary>
    /// A PDF object (ISO 32000-1 section 7.3) that can serialise itself. The model is small on purpose: the writer builds
    /// the document structure (catalog, pages, fonts, images, annotations) from these objects, while content streams
    /// are written as bytes directly by <see cref="Content.ContentStreamBuilder"/>.
    /// </summary>
    internal abstract class PdfObject
    {
        public abstract void WriteTo(PdfByteBuffer buffer);

        /// <summary>Whether the token needs a space before it when it follows another token (names, strings, arrays and dictionaries are self-delimiting).</summary>
        internal virtual bool StartsWithDelimiter => false;

        public override string ToString()
        {
            var buffer = new PdfByteBuffer(64);
            WriteTo(buffer);
            return buffer.ToString();
        }

        public static implicit operator PdfObject(int value) => new PdfInteger(value);
        public static implicit operator PdfObject(double value) => new PdfReal(value);
        public static implicit operator PdfObject(bool value) => value ? PdfBoolean.True : PdfBoolean.False;
    }

    internal sealed class PdfNull : PdfObject
    {
        public static readonly PdfNull Instance = new();

        private PdfNull() { }

        public override void WriteTo(PdfByteBuffer buffer) => buffer.Append("null");
    }

    internal sealed class PdfBoolean : PdfObject
    {
        public static readonly PdfBoolean True = new(true);
        public static readonly PdfBoolean False = new(false);

        public bool Value { get; }

        private PdfBoolean(bool value) => Value = value;

        public override void WriteTo(PdfByteBuffer buffer) => buffer.Append(Value ? "true" : "false");
    }

    internal sealed class PdfInteger : PdfObject
    {
        public long Value { get; }

        public PdfInteger(long value) => Value = value;

        public override void WriteTo(PdfByteBuffer buffer) => buffer.AppendInteger(Value);
    }

    /// <summary>A real number written with at most <see cref="Decimals"/> decimal places, no exponent (section 7.3.3).</summary>
    internal sealed class PdfReal : PdfObject
    {
        public double Value { get; }
        public int Decimals { get; }

        public PdfReal(double value, int decimals = 4)
        {
            Value = value;
            Decimals = decimals;
        }

        public override void WriteTo(PdfByteBuffer buffer) => buffer.AppendReal(Value, Decimals);
    }

    /// <summary>A name (section 7.3.5): UTF-8 bytes, every byte outside the regular characters written as <c>#xx</c>.</summary>
    internal sealed class PdfName : PdfObject, IEquatable<PdfName>
    {
        public string Value { get; }

        public PdfName(string value) => Value = value;

        internal override bool StartsWithDelimiter => true;

        public override void WriteTo(PdfByteBuffer buffer)
        {
            buffer.Append((byte)'/');
            var encoded = IsAscii(Value) ? null : Encoding.UTF8.GetBytes(Value);

            if (encoded == null)
            {
                foreach (var c in Value)
                    AppendNameByte(buffer, (byte)c);
            }
            else
            {
                foreach (var b in encoded)
                    AppendNameByte(buffer, b);
            }
        }

        private static bool IsAscii(string value)
        {
            foreach (var c in value)
            {
                if (c >= 0x80)
                    return false;
            }

            return true;
        }

        private static void AppendNameByte(PdfByteBuffer buffer, byte b)
        {
            if (b < 0x21 || b > 0x7E || b == '#' || IsDelimiter(b))
            {
                buffer.Append((byte)'#');
                buffer.AppendHex([b]);
            }
            else
            {
                buffer.Append(b);
            }
        }

        internal static bool IsDelimiter(byte b) => b is (byte)'(' or (byte)')' or (byte)'<' or (byte)'>' or (byte)'[' or (byte)']' or (byte)'{' or (byte)'}' or (byte)'/' or (byte)'%';

        public bool Equals(PdfName? other) => other != null && string.Equals(Value, other.Value, StringComparison.Ordinal);
        public override bool Equals(object? obj) => Equals(obj as PdfName);
        public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Value);

        public static implicit operator PdfName(string value) => new(value);
    }

    /// <summary>A string object (section 7.3.4) holding bytes, written as a literal string or in hexadecimal form.</summary>
    internal sealed class PdfString : PdfObject
    {
        public byte[] Bytes { get; }
        public bool Hex { get; }

        public PdfString(byte[] bytes, bool hex = false)
        {
            Bytes = bytes;
            Hex = hex;
        }

        internal override bool StartsWithDelimiter => true;

        /// <summary>
        /// A text string (section 7.9.2.2): ASCII text as it is, any other text as UTF-16BE with the byte order mark
        /// (written in hexadecimal form).
        /// </summary>
        public static PdfString FromText(string text)
        {
            foreach (var c in text)
            {
                if (c >= 0x80)
                {
                    var bytes = new byte[2 + text.Length * 2];
                    bytes[0] = 0xFE;
                    bytes[1] = 0xFF;
                    Encoding.BigEndianUnicode.GetBytes(text, 0, text.Length, bytes, 2);
                    return new PdfString(bytes, hex: true);
                }
            }

            return new PdfString(Encoding.ASCII.GetBytes(text));
        }

        /// <summary>A byte string of the UTF-8 bytes of <paramref name="text"/> (URIs, destination names).</summary>
        public static PdfString FromUtf8(string text) => new(Encoding.UTF8.GetBytes(text));

        public override void WriteTo(PdfByteBuffer buffer)
        {
            if (Hex)
            {
                buffer.Append((byte)'<').AppendHex(Bytes).Append((byte)'>');
                return;
            }

            WriteLiteral(buffer, Bytes);
        }

        /// <summary>
        /// Literal string: backslash and both parentheses escaped, carriage return and line feed as <c>\r</c> and <c>\n</c>
        /// (an unescaped end of line would be normalised by the reader), other control bytes as octal escapes.
        /// </summary>
        public static void WriteLiteral(PdfByteBuffer buffer, ReadOnlySpan<byte> bytes)
        {
            buffer.Append((byte)'(');

            foreach (var b in bytes)
            {
                switch (b)
                {
                    case (byte)'\\': buffer.Append("\\\\"); break;
                    case (byte)'(': buffer.Append("\\("); break;
                    case (byte)')': buffer.Append("\\)"); break;
                    case (byte)'\r': buffer.Append("\\r"); break;
                    case (byte)'\n': buffer.Append("\\n"); break;
                    case < 0x20:
                        buffer.Append((byte)'\\')
                            .Append((byte)('0' + ((b >> 6) & 7)))
                            .Append((byte)('0' + ((b >> 3) & 7)))
                            .Append((byte)('0' + (b & 7)));
                        break;
                    default: buffer.Append(b); break;
                }
            }

            buffer.Append((byte)')');
        }
    }

    /// <summary>An indirect reference <c>n 0 R</c> (section 7.3.10); generation numbers are always 0.</summary>
    internal sealed class PdfReference : PdfObject, IEquatable<PdfReference>
    {
        public int Number { get; }

        public PdfReference(int number)
        {
            if (number <= 0)
                throw new ArgumentOutOfRangeException(nameof(number));

            Number = number;
        }

        public override void WriteTo(PdfByteBuffer buffer) => buffer.AppendInteger(Number).Append(" 0 R");

        public bool Equals(PdfReference? other) => other != null && other.Number == Number;
        public override bool Equals(object? obj) => Equals(obj as PdfReference);
        public override int GetHashCode() => Number;
    }

    internal sealed class PdfArray : PdfObject
    {
        public List<PdfObject> Items { get; }

        public PdfArray() => Items = [];

        public PdfArray(IEnumerable<PdfObject> items) => Items = [.. items];

        public PdfArray(params PdfObject[] items) => Items = [.. items];

        public int Count => Items.Count;

        public PdfArray Add(PdfObject item)
        {
            Items.Add(item);
            return this;
        }

        internal override bool StartsWithDelimiter => true;

        public override void WriteTo(PdfByteBuffer buffer)
        {
            buffer.Append((byte)'[');

            for (var i = 0; i < Items.Count; i++)
            {
                if (i > 0)
                    buffer.Space();

                Items[i].WriteTo(buffer);
            }

            buffer.Append((byte)']');
        }

        public static PdfArray Reals(params double[] values)
        {
            var array = new PdfArray();
            foreach (var value in values)
                array.Add(new PdfReal(value));
            return array;
        }
    }

    /// <summary>
    /// A dictionary (section 7.3.7) whose keys are written in the order they were added, so the output never depends
    /// on hashing. Setting a key again replaces its value in place.
    /// </summary>
    internal sealed class PdfDictionary : PdfObject
    {
        private readonly List<KeyValuePair<string, PdfObject>> _entries = [];

        public int Count => _entries.Count;

        public IReadOnlyList<KeyValuePair<string, PdfObject>> Entries => _entries;

        internal override bool StartsWithDelimiter => true;

        public PdfObject? this[string key]
        {
            get
            {
                foreach (var entry in _entries)
                {
                    if (entry.Key == key)
                        return entry.Value;
                }

                return null;
            }
            set
            {
                for (var i = 0; i < _entries.Count; i++)
                {
                    if (_entries[i].Key != key)
                        continue;

                    if (value == null)
                        _entries.RemoveAt(i);
                    else
                        _entries[i] = new KeyValuePair<string, PdfObject>(key, value);

                    return;
                }

                if (value != null)
                    _entries.Add(new KeyValuePair<string, PdfObject>(key, value));
            }
        }

        /// <summary>Adds (or replaces) an entry; a null value is skipped, which keeps optional entries short to write.</summary>
        public PdfDictionary Set(string key, PdfObject? value)
        {
            this[key] = value;
            return this;
        }

        public PdfDictionary SetName(string key, string name) => Set(key, new PdfName(name));

        public override void WriteTo(PdfByteBuffer buffer)
        {
            // a space between every key and value, as most writers do: readers that search the raw bytes
            // (e.g. for "/URI (" or "/Rect [") keep working
            buffer.Append("<<");

            for (var i = 0; i < _entries.Count; i++)
            {
                if (i > 0)
                    buffer.Space();

                new PdfName(_entries[i].Key).WriteTo(buffer);
                buffer.Space();
                _entries[i].Value.WriteTo(buffer);
            }

            buffer.Append(">>");
        }
    }
}
