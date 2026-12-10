using System;
using System.Collections.Generic;
using System.Linq;
using LitoPDF.Drawing.Exceptions;
using LitoPDF.Pdf.Objects;
using LitoPDF.Pdf.Security;

namespace LitoPDF.Pdf.Reading
{
    /// <summary>
    /// Reads the objects of an existing PDF held in memory (ISO 32000-1 section 7.5 file structure): classic
    /// cross-reference tables and cross-reference streams, hybrid files (<c>/XRefStm</c>), incremental updates
    /// (<c>/Prev</c>), object streams, and encrypted files (<see cref="PdfDecryptor"/>). Objects are parsed on first use.
    /// When the cross-reference data is missing or wrong, the file is scanned for <c>n g obj</c> headers instead (repair),
    /// as viewers do.
    /// </summary>
    /// <remarks>See docs/adr/0002-importing-existing-pdfs.md. Content streams, fonts and images are not interpreted.</remarks>
    internal sealed class PdfFileReader
    {
        private readonly struct XrefEntry(byte type, long offset, int generation)
        {
            /// <summary>1 = in the file at <see cref="Offset"/>, 2 = in the object stream <see cref="Offset"/> at index <see cref="Generation"/>.</summary>
            public byte Type { get; } = type;
            public long Offset { get; } = offset;
            public int Generation { get; } = generation;
        }

        private readonly byte[] _data;
        private Dictionary<int, XrefEntry> _xref = new();
        private readonly Dictionary<int, PdfObject> _objects = new();
        private readonly HashSet<int> _loading = [];
        private Dictionary<int, long>? _scannedOffsets;
        private PdfDecryptor? _decryptor;
        private int _encryptNumber = -1;

        public PdfDictionary Trailer { get; private set; } = new();
        public PdfDictionary Catalog { get; private set; } = new();
        public bool IsEncrypted => _decryptor != null;

        /// <summary>Opens a PDF; <paramref name="password"/> is tried as user and owner password (null: the empty user password).</summary>
        public PdfFileReader(byte[] data, string? password = null)
        {
            _data = data;

            var header = data.AsSpan(0, Math.Min(data.Length, 1024)).IndexOf("%PDF-"u8);
            if (header < 0)
                throw new PdfReadException("The data is not a PDF (no %PDF- header in the first 1024 bytes).");

            // bytes before the header (a few writers prepend junk) shift every offset
            var shift = header;

            if (!TryReadCrossReferences(shift))
                Repair();

            try
            {
                SetUpDecryption(password);
            }
            catch (FormatException exception)
            {
                throw new PdfReadException("The encryption dictionary of the PDF is damaged: " + exception.Message, exception);
            }

            Catalog = Resolve(Trailer["Root"]) as PdfDictionary ?? FindCatalog()
                ?? throw new PdfReadException("The PDF has no document catalog (/Root).");

            if (Resolve(Catalog["Pages"]) is not PdfDictionary)
            {
                // a broken root in the trailer: try the catalog a scan finds
                Repair();
                Catalog = FindCatalog() ?? throw new PdfReadException("The PDF has no page tree (/Pages).");
            }
        }

        /// <summary>The object an indirect reference names (null object when it does not exist); any other object as it is.</summary>
        public PdfObject Resolve(PdfObject? value)
        {
            if (value is PdfIndirect reference)
                return GetObject(reference.Number);

            return value ?? PdfNull.Instance;
        }

        public PdfObject? ResolveOrNull(PdfObject? value)
        {
            var resolved = Resolve(value);
            return resolved is PdfNull ? null : resolved;
        }

        /// <summary>The exceptions damaged data causes while parsing; the reader falls back (repair, null object) on them.</summary>
        private static bool IsParseError(Exception exception) =>
            exception is FormatException or IndexOutOfRangeException or ArgumentException or InvalidCastException
                or NotSupportedException or System.IO.InvalidDataException or OverflowException;

        #region Cross-reference data

        private bool TryReadCrossReferences(int shift)
        {
            try
            {
                var startxref = _data.AsSpan().LastIndexOf("startxref"u8);
                if (startxref < 0)
                    return false;

                var lexer = new PdfLexer(_data, startxref + 9);
                var offset = lexer.TryReadInteger();
                if (offset == null)
                    return false;

                var trailers = new List<PdfDictionary>();
                var visited = new HashSet<long>();
                long? next = offset.Value + shift;

                while (next is { } position && visited.Add(position))
                {
                    if (position < 0 || position >= _data.Length)
                        return false;

                    var trailer = ReadSection(position, shift);
                    if (trailer == null)
                        return false;

                    trailers.Add(trailer);
                    next = Resolve(trailer["Prev"]) is PdfInteger prev ? prev.Value + shift : null;
                }

                // the newest trailer wins; older ones fill missing keys (an update may omit /Info or /ID)
                var merged = new PdfDictionary();
                foreach (var trailer in trailers)
                {
                    foreach (var (key, value) in trailer.Entries)
                    {
                        if (merged[key] == null)
                            merged.Set(key, value);
                    }
                }

                Trailer = merged;

                if (Trailer["Root"] == null)
                    return false;

                // every in-file offset must point at its object header; one wrong offset means the table is not trusted
                foreach (var (number, entry) in _xref)
                {
                    if (entry.Type == 1 && !HeaderAt(entry.Offset, number))
                        return false;
                }

                return true;
            }
            catch (Exception exception) when (IsParseError(exception))
            {
                return false;
            }
        }

        /// <summary>Reads one cross-reference section (table or stream) at the offset; returns its trailer dictionary.</summary>
        private PdfDictionary? ReadSection(long offset, int shift)
        {
            var lexer = new PdfLexer(_data, (int)offset);
            lexer.SkipWhitespace();

            if (_data.AsSpan(lexer.Position).StartsWith("xref"u8))
            {
                lexer.Position += 4;
                ReadTable(lexer, shift);

                if (lexer.TryReadKeyword() != "trailer" || lexer.ReadObject() is not PdfDictionary trailer)
                    return null;

                // a hybrid file: the cross-reference stream holds the compressed objects the table leaves out
                if (Resolve(trailer["XRefStm"]) is PdfInteger xrefStream)
                    ReadSection(xrefStream.Value + shift, shift);

                return trailer;
            }

            // a cross-reference stream: "n g obj << /Type /XRef … >> stream"
            var (number, value) = ReadIndirectObjectAt((int)offset, decrypt: false);
            if (value is not PdfStreamObject stream || number < 0)
                return null;

            ReadXrefStream(stream, shift);
            return stream.Dictionary;
        }

        private void ReadTable(PdfLexer lexer, int shift)
        {
            while (true)
            {
                var start = lexer.TryReadInteger();
                if (start == null)
                    return;

                var count = lexer.TryReadInteger() ?? throw new FormatException("A cross-reference subsection has no count.");

                for (var i = 0; i < count; i++)
                {
                    var offset = lexer.TryReadInteger() ?? throw new FormatException("A cross-reference entry has no offset.");
                    var generation = lexer.TryReadInteger() ?? throw new FormatException("A cross-reference entry has no generation.");
                    var type = lexer.TryReadKeyword();
                    var number = (int)(start.Value + i);

                    // older sections are read later, so an entry already known is newer
                    if (type == "n" && offset > 0 && !_xref.ContainsKey(number))
                        _xref[number] = new XrefEntry(1, offset + shift, (int)generation);
                    else if (type == "f" && !_xref.ContainsKey(number))
                        _xref[number] = new XrefEntry(0, 0, 0);
                }
            }
        }

        /// <summary>A cross-reference stream (section 7.5.8): binary rows with the field widths of <c>/W</c> for the ranges of <c>/Index</c>.</summary>
        private void ReadXrefStream(PdfStreamObject stream, int shift)
        {
            var dictionary = stream.Dictionary;
            var data = PdfFilters.Decode(dictionary, stream.Data, value => Resolve(value));

            if (Resolve(dictionary["W"]) is not PdfArray { Count: >= 3 } widthsArray)
                throw new FormatException("The cross-reference stream has no /W.");

            var widths = new int[3];
            for (var i = 0; i < 3; i++)
                widths[i] = PdfFilters.Integer(Resolve(widthsArray.Items[i]), 0);

            var rowLength = widths[0] + widths[1] + widths[2];
            if (rowLength <= 0)
                throw new FormatException("The cross-reference stream has empty rows.");

            var ranges = new List<(long Start, long Count)>();
            if (Resolve(dictionary["Index"]) is PdfArray index)
            {
                for (var i = 0; i + 1 < index.Count; i += 2)
                    ranges.Add((PdfFilters.Integer(Resolve(index.Items[i]), 0), PdfFilters.Integer(Resolve(index.Items[i + 1]), 0)));
            }
            else
            {
                ranges.Add((0, PdfFilters.Integer(Resolve(dictionary["Size"]), 0)));
            }

            var position = 0;
            foreach (var (start, count) in ranges)
            {
                for (var i = 0; i < count && position + rowLength <= data.Length; i++, position += rowLength)
                {
                    // a missing type field means type 1 (table 17)
                    var type = widths[0] == 0 ? 1 : Field(data, position, widths[0]);
                    var second = Field(data, position + widths[0], widths[1]);
                    var third = Field(data, position + widths[0] + widths[1], widths[2]);
                    var number = (int)(start + i);

                    if (_xref.ContainsKey(number))
                        continue;

                    _xref[number] = type switch
                    {
                        1 => new XrefEntry(1, second + shift, (int)third),
                        2 => new XrefEntry(2, second, (int)third),
                        _ => new XrefEntry(0, 0, 0)
                    };
                }
            }

            static long Field(byte[] data, int start, int width)
            {
                long value = 0;
                for (var i = 0; i < width; i++)
                    value = value << 8 | data[start + i];
                return value;
            }
        }

        private bool HeaderAt(long offset, int number)
        {
            if (offset < 0 || offset >= _data.Length)
                return false;

            var lexer = new PdfLexer(_data, (int)offset);
            return lexer.TryReadInteger() == number && lexer.TryReadInteger() != null && lexer.TryReadKeyword() == "obj";
        }

        /// <summary>
        /// Rebuilds the cross-reference data by scanning the whole file for object headers (the last definition of a number
        /// wins, as in an incremental update) and for the trailer; objects in object streams are found through the streams.
        /// </summary>
        private void Repair()
        {
            var offsets = ScanObjectHeaders();
            var xref = new Dictionary<int, XrefEntry>();

            foreach (var (number, offset) in offsets)
                xref[number] = new XrefEntry(1, offset, 0);

            _xref = xref;
            _objects.Clear();

            // objects inside object streams that have no direct definition
            foreach (var (number, offset) in offsets)
            {
                try
                {
                    // only the dictionary first: reading every stream of a large scan would copy the whole file
                    var header = new PdfLexer(_data, (int)offset);
                    header.TryReadInteger();
                    header.TryReadInteger();
                    header.TryReadKeyword();
                    if (header.ReadObject() is not PdfDictionary { } candidate || candidate["Type"] is not PdfName { Value: "ObjStm" or "XRef" })
                        continue;

                    var (_, value) = ReadIndirectObjectAt((int)offset, decrypt: false);
                    if (value is PdfStreamObject { Dictionary: var dictionary } && (dictionary["Type"] as PdfName)?.Value == "ObjStm")
                    {
                        foreach (var contained in ObjectStreamNumbers((PdfStreamObject)value))
                            _xref.TryAdd(contained.Number, new XrefEntry(2, number, contained.Index));
                    }
                    else if (value is PdfStreamObject { Dictionary: var xrefDictionary } && (xrefDictionary["Type"] as PdfName)?.Value == "XRef" && Trailer["Root"] == null)
                    {
                        Trailer = xrefDictionary;
                    }
                }
                catch (Exception exception) when (IsParseError(exception) || exception is PdfReadException)
                {
                    // a damaged object stays damaged; the rest of the file is still usable
                }
            }

            // the last trailer dictionary with a /Root
            var search = _data.AsSpan();
            while (true)
            {
                var index = search.LastIndexOf("trailer"u8);
                if (index < 0)
                    break;

                var lexer = new PdfLexer(_data, index + 7);
                if (lexer.ReadObject() is PdfDictionary trailer && trailer["Root"] != null)
                {
                    Trailer = trailer;
                    break;
                }

                search = search[..index];
            }
        }

        private Dictionary<int, long> ScanObjectHeaders()
        {
            if (_scannedOffsets != null)
                return _scannedOffsets;

            var offsets = new Dictionary<int, long>();
            var span = _data.AsSpan();
            var position = 0;

            while (true)
            {
                var found = span[position..].IndexOf("obj"u8);
                if (found < 0)
                    break;

                var objAt = position + found;
                position = objAt + 3;

                // "obj" must end a token: "endobj" and "objstm" do not count
                if (objAt + 3 < span.Length && !PdfLexer.IsWhitespace(span[objAt + 3]) && !PdfLexer.IsDelimiter(span[objAt + 3]))
                    continue;

                // backwards: white-space, generation digits, white-space, number digits
                var i = objAt - 1;
                if (i < 0 || !PdfLexer.IsWhitespace(span[i]))
                    continue;
                while (i >= 0 && PdfLexer.IsWhitespace(span[i])) i--;
                var generationEnd = i;
                while (i >= 0 && span[i] is >= (byte)'0' and <= (byte)'9') i--;
                if (i == generationEnd || i < 0 || !PdfLexer.IsWhitespace(span[i]))
                    continue;
                while (i >= 0 && PdfLexer.IsWhitespace(span[i])) i--;
                var numberEnd = i;
                while (i >= 0 && span[i] is >= (byte)'0' and <= (byte)'9') i--;
                if (i == numberEnd || numberEnd - i > 9)
                    continue;
                if (i >= 0 && !PdfLexer.IsWhitespace(span[i]) && !PdfLexer.IsDelimiter(span[i]))
                    continue;

                var number = 0;
                for (var j = i + 1; j <= numberEnd; j++)
                    number = number * 10 + (span[j] - '0');

                if (number > 0)
                    offsets[number] = i + 1;
            }

            _scannedOffsets = offsets;
            return offsets;
        }

        private PdfDictionary? FindCatalog()
        {
            foreach (var (number, _) in ScanObjectHeaders())
            {
                try
                {
                    if (GetObject(number) is PdfDictionary dictionary && (dictionary["Type"] as PdfName)?.Value == "Catalog" && dictionary["Pages"] != null)
                        return dictionary;
                }
                catch (Exception exception) when (IsParseError(exception))
                {
                    // keep looking
                }
            }

            return null;
        }

        #endregion

        #region Objects

        /// <summary>The object with the number (null object when it is missing or cannot be parsed).</summary>
        public PdfObject GetObject(int number)
        {
            if (_objects.TryGetValue(number, out var known))
                return known;

            // a reference cycle while loading (e.g. a /Length that points back): the object is not available yet
            if (!_loading.Add(number))
                return PdfNull.Instance;

            try
            {
                var value = LoadObject(number);
                _objects[number] = value;
                return value;
            }
            finally
            {
                _loading.Remove(number);
            }
        }

        private PdfObject LoadObject(int number)
        {
            if (!_xref.TryGetValue(number, out var entry))
            {
                // not in the table: maybe the table is incomplete
                if (ScanObjectHeaders().TryGetValue(number, out var scanned))
                    entry = new XrefEntry(1, scanned, 0);
                else
                    return PdfNull.Instance;
            }

            try
            {
                switch (entry.Type)
                {
                    case 1:
                    {
                        var offset = entry.Offset;
                        if (!HeaderAt(offset, number) && ScanObjectHeaders().TryGetValue(number, out var scanned))
                            offset = scanned;

                        var (read, value) = ReadIndirectObjectAt((int)offset, decrypt: true);
                        return read == number ? value : PdfNull.Instance;
                    }
                    case 2:
                        return LoadFromObjectStream((int)entry.Offset, entry.Generation, number);
                    default:
                        return PdfNull.Instance;
                }
            }
            catch (Exception exception) when (IsParseError(exception))
            {
                return PdfNull.Instance;
            }
        }

        /// <summary>Parses "n g obj value [stream … endstream] endobj" at the offset; strings and streams are decrypted when asked.</summary>
        private (int Number, PdfObject Value) ReadIndirectObjectAt(int offset, bool decrypt)
        {
            var lexer = new PdfLexer(_data, offset);
            var number = lexer.TryReadInteger() ?? throw new FormatException("An object number was expected.");
            var generation = lexer.TryReadInteger() ?? throw new FormatException("A generation number was expected.");

            if (lexer.TryReadKeyword() != "obj")
                throw new FormatException("The keyword obj was expected.");

            var value = lexer.ReadObject() ?? PdfNull.Instance;

            if (value is PdfKeyword { Value: "endobj" })
                value = PdfNull.Instance;

            var applyDecryption = decrypt && _decryptor != null && number != _encryptNumber;

            // a cross-reference stream is not encrypted at all, its strings (/ID) included (section 7.5.8.2)
            if (value is PdfDictionary { } xrefCandidate && xrefCandidate["Type"] is PdfName { Value: "XRef" })
                applyDecryption = false;

            if (value is PdfDictionary dictionary)
            {
                var afterDictionary = lexer.Position;

                if (lexer.TryReadKeyword() == "stream")
                {
                    var data = ReadStreamData(lexer.Position, dictionary);

                    if (applyDecryption && NeedsStreamDecryption(dictionary))
                        data = _decryptor!.DecryptStream(data, (int)number, (int)generation);

                    if (applyDecryption)
                        DecryptStrings(dictionary, (int)number, (int)generation);

                    return ((int)number, new PdfStreamObject(dictionary, data));
                }

                lexer.Position = afterDictionary;
            }

            if (applyDecryption)
                value = DecryptStrings(value, (int)number, (int)generation);

            return ((int)number, value);
        }

        /// <summary>
        /// The data of a stream: after the end of line that follows <c>stream</c>, <c>/Length</c> bytes when they are followed
        /// by <c>endstream</c>, otherwise everything up to <c>endstream</c> (without the end of line before it).
        /// </summary>
        private byte[] ReadStreamData(int afterKeyword, PdfDictionary dictionary)
        {
            var start = afterKeyword;
            if (start < _data.Length && _data[start] == '\r')
                start++;
            if (start < _data.Length && _data[start] == '\n')
                start++;

            var length = Resolve(dictionary["Length"]) is PdfInteger integer ? integer.Value : -1;

            if (length >= 0 && start + length <= _data.Length)
            {
                var after = new PdfLexer(_data, (int)(start + length));
                if (after.TryReadKeyword() is "endstream" or "endobj")
                    return _data.AsSpan(start, (int)length).ToArray();
            }

            var end = _data.AsSpan(start).IndexOf("endstream"u8);
            if (end < 0)
                throw new FormatException("A stream has no endstream.");

            var stop = start + end;
            if (stop > start && _data[stop - 1] == '\n')
                stop--;
            if (stop > start && _data[stop - 1] == '\r')
                stop--;

            return _data.AsSpan(start, stop - start).ToArray();
        }

        /// <summary>
        /// Whether a stream of an encrypted file is encrypted: not a cross-reference stream (section 7.5.8.2), not the metadata
        /// stream when <c>/EncryptMetadata</c> is false, and not one whose own crypt filter is <c>/Identity</c> (7.6.5).
        /// </summary>
        private bool NeedsStreamDecryption(PdfDictionary dictionary)
        {
            var type = (dictionary["Type"] as PdfName)?.Value;

            if (type == "XRef")
                return false;

            if (type == "Metadata" && !_decryptor!.EncryptMetadata)
                return false;

            var filter = dictionary["Filter"];
            if (filter is PdfName { Value: "Crypt" } || filter is PdfArray array && array.Items.Exists(x => x is PdfName { Value: "Crypt" }))
                return false;

            return true;
        }

        private PdfObject DecryptStrings(PdfObject value, int number, int generation)
        {
            switch (value)
            {
                case PdfString text:
                    return new PdfString(_decryptor!.DecryptString(text.Bytes, number, generation), text.Hex);
                case PdfArray array:
                    for (var i = 0; i < array.Count; i++)
                        array.Items[i] = DecryptStrings(array.Items[i], number, generation);
                    return array;
                case PdfDictionary dictionary:
                    foreach (var (key, item) in dictionary.Entries.ToArray())
                    {
                        if (item is PdfString or PdfArray or PdfDictionary)
                            dictionary.Set(key, DecryptStrings(item, number, generation));
                    }
                    return dictionary;
                default:
                    return value;
            }
        }

        private readonly Dictionary<int, (byte[] Data, int First, List<(int Number, int Offset)> Entries)> _objectStreams = new();

        /// <summary>An object of an object stream (section 7.5.7); its strings are not encrypted on their own.</summary>
        private PdfObject LoadFromObjectStream(int streamNumber, int index, int number)
        {
            if (!_objectStreams.TryGetValue(streamNumber, out var objectStream))
            {
                if (GetObject(streamNumber) is not PdfStreamObject stream)
                    return PdfNull.Instance;

                var data = PdfFilters.Decode(stream.Dictionary, stream.Data, value => Resolve(value));
                var first = PdfFilters.Integer(Resolve(stream.Dictionary["First"]), 0);
                var count = PdfFilters.Integer(Resolve(stream.Dictionary["N"]), 0);
                var entries = new List<(int, int)>(count);
                var lexer = new PdfLexer(data);

                for (var i = 0; i < count; i++)
                {
                    var objectNumber = lexer.TryReadInteger();
                    var offset = lexer.TryReadInteger();
                    if (objectNumber == null || offset == null)
                        break;
                    entries.Add(((int)objectNumber.Value, (int)offset.Value));
                }

                objectStream = (data, first, entries);
                _objectStreams[streamNumber] = objectStream;
            }

            // the index of the cross-reference entry, or a search by number when the index is off
            var position = -1;
            if (index >= 0 && index < objectStream.Entries.Count && objectStream.Entries[index].Number == number)
                position = objectStream.Entries[index].Offset;
            else
            {
                foreach (var (entryNumber, offset) in objectStream.Entries)
                {
                    if (entryNumber == number)
                        position = offset;
                }
            }

            if (position < 0)
                return PdfNull.Instance;

            var reader = new PdfLexer(objectStream.Data, objectStream.First + position);
            var value = reader.ReadObject() ?? PdfNull.Instance;
            return value is PdfKeyword ? PdfNull.Instance : value;
        }

        private IEnumerable<(int Number, int Index)> ObjectStreamNumbers(PdfStreamObject stream)
        {
            var data = PdfFilters.Decode(stream.Dictionary, stream.Data, value => Resolve(value));
            var count = PdfFilters.Integer(stream.Dictionary["N"], 0);
            var lexer = new PdfLexer(data);
            var result = new List<(int, int)>();

            for (var i = 0; i < count; i++)
            {
                var objectNumber = lexer.TryReadInteger();
                var offset = lexer.TryReadInteger();
                if (objectNumber == null || offset == null)
                    break;
                result.Add(((int)objectNumber.Value, i));
            }

            return result;
        }

        private void SetUpDecryption(string? password)
        {
            var encrypt = Trailer["Encrypt"];
            if (encrypt == null)
                return;

            if (encrypt is PdfIndirect reference)
            {
                _encryptNumber = reference.Number;
                _objects.Remove(reference.Number);
            }

            if (Resolve(encrypt) is not PdfDictionary dictionary)
                throw new PdfReadException("The PDF names an encryption dictionary that cannot be read.");

            var ids = Resolve(Trailer["ID"]) as PdfArray;
            var firstId = ids is { Count: > 0 } && Resolve(ids.Items[0]) is PdfString id ? id.Bytes : [];

            _decryptor = PdfDecryptor.Create(dictionary, firstId, password, value => Resolve(value));

            // objects parsed before decryption was known (the cross-reference streams) are parsed again when used
            var keep = new Dictionary<int, PdfObject>();
            if (_encryptNumber > 0 && _objects.TryGetValue(_encryptNumber, out var encryptObject))
                keep[_encryptNumber] = encryptObject;

            _objects.Clear();
            _objectStreams.Clear();
            foreach (var (number, value) in keep)
                _objects[number] = value;
        }

        #endregion

        #region Pages

        /// <summary>A page of the source with the attributes it inherits from the page tree (section 7.7.3.4) resolved.</summary>
        internal sealed record SourcePage(PdfIndirect? Reference, PdfDictionary Dictionary, PdfObject? Resources, PdfArray MediaBox, PdfArray? CropBox, int Rotate);

        private List<SourcePage>? _pages;

        public IReadOnlyList<SourcePage> Pages => _pages ??= CollectPages();

        private List<SourcePage> CollectPages()
        {
            var pages = new List<SourcePage>();
            var visited = new HashSet<int>();
            var defaultMediaBox = new PdfArray(0, 0, 612, 792);

            Walk(Catalog["Pages"], null, null, null, null, 0);
            return pages;

            void Walk(PdfObject? node, PdfObject? resources, PdfArray? mediaBox, PdfArray? cropBox, int? rotate, int depth)
            {
                if (depth > 64)
                    return;

                if (node is PdfIndirect reference && !visited.Add(reference.Number))
                    return;

                if (Resolve(node) is not PdfDictionary dictionary)
                    return;

                resources = dictionary["Resources"] ?? resources;
                mediaBox = Resolve(dictionary["MediaBox"]) as PdfArray ?? mediaBox;
                cropBox = Resolve(dictionary["CropBox"]) as PdfArray ?? cropBox;
                rotate = Resolve(dictionary["Rotate"]) is PdfInteger r ? (int)r.Value : rotate;

                var type = (Resolve(dictionary["Type"]) as PdfName)?.Value;

                if (Resolve(dictionary["Kids"]) is PdfArray kids && type != "Page")
                {
                    foreach (var kid in kids.Items)
                        Walk(kid, resources, mediaBox, cropBox, rotate, depth + 1);
                    return;
                }

                var normalizedRotate = ((rotate ?? 0) % 360 + 360) % 360 / 90 * 90;
                pages.Add(new SourcePage(node as PdfIndirect, dictionary, resources, mediaBox ?? defaultMediaBox, cropBox, normalizedRotate));
            }
        }

        #endregion
    }
}
