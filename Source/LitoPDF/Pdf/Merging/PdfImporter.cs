using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using LitoPDF.Drawing;
using LitoPDF.Pdf.Objects;
using LitoPDF.Pdf.Reading;

namespace LitoPDF.Pdf.Merging
{
    /// <summary>
    /// Copies objects of one source PDF into the output (deep copy of everything an object reaches), writing each copied
    /// indirect object once. Identical objects are written once across all sources (<see cref="ObjectPool"/>): two
    /// documents with the same font subset or the same logo share it in the output. Page objects are never reached by the
    /// copy: a reference to a page becomes the page's reference in the output when the page is copied, otherwise null; the
    /// page tree and the catalog of the source are never copied.
    /// </summary>
    internal sealed class PdfImporter
    {
        private readonly PdfFileReader _reader;
        private readonly ObjectPool _pool;
        private readonly Dictionary<int, PdfReference> _copied = new();
        private readonly Dictionary<int, PdfReference> _pending = new();
        private readonly HashSet<int> _inProgress = [];
        private readonly HashSet<int> _sourcePages = [];

        private const int MaxReferenceDepth = 500;

        public PdfImporter(PdfFileReader reader, ObjectPool pool)
        {
            _reader = reader;
            _pool = pool;

            foreach (var page in reader.Pages)
            {
                if (page.Reference != null)
                    _sourcePages.Add(page.Reference.Number);
            }
        }

        public PdfFileReader Reader => _reader;

        /// <summary>The output reference of each copied source page, by the source object number (the first copy of a page).</summary>
        public Dictionary<int, PdfReference> PageMap { get; } = new();

        public PdfFileWriter Writer => _pool.Writer;

        public ObjectPool Pool => _pool;

        /// <summary>A copy of the value for the output: references are mapped, dictionaries and arrays copied deeply.</summary>
        public PdfObject Copy(PdfObject? value)
        {
            switch (value)
            {
                case null:
                    return PdfNull.Instance;
                case PdfIndirect reference:
                    return CopyIndirect(reference.Number);
                case PdfDictionary dictionary:
                    var copy = new PdfDictionary();
                    foreach (var (key, item) in dictionary.Entries)
                    {
                        var copied = Copy(item);
                        if (copied is not PdfNull)
                            copy.Set(key, copied);
                    }
                    return copy;
                case PdfArray array:
                    var items = new PdfArray();
                    foreach (var item in array.Items)
                        items.Add(Copy(item));
                    return items;
                case PdfStreamObject or PdfKeyword:
                    // a stream is always an indirect object; a keyword is damaged data
                    return PdfNull.Instance;
                default:
                    // names, strings, numbers, booleans and null are immutable and shared
                    return value;
            }
        }

        private PdfObject CopyIndirect(int number)
        {
            if (PageMap.TryGetValue(number, out var page))
                return page;

            if (_copied.TryGetValue(number, out var known))
                return known;

            // a cycle (an annotation and its popup, a font and its descendant pointing back): the object gets its number
            // now and is written when its copy is complete
            if (_inProgress.Contains(number))
            {
                if (!_pending.TryGetValue(number, out var pending))
                {
                    pending = Writer.Reserve();
                    _pending[number] = pending;
                }

                return pending;
            }

            if (_sourcePages.Contains(number))
                return PdfNull.Instance;

            var target = _reader.GetObject(number);

            if (target is PdfNull || IsDocumentStructure(target))
                return PdfNull.Instance;

            // a hostile or broken file can chain references deeper than the stack allows (a stack overflow cannot be caught)
            if (_inProgress.Count > MaxReferenceDepth)
                throw new Drawing.Exceptions.PdfReadException($"The PDF has objects nested more than {MaxReferenceDepth} references deep.");

            _inProgress.Add(number);
            PdfReference result;

            try
            {
                if (target is PdfStreamObject stream)
                    result = Write(number, CopyStreamDictionary(stream.Dictionary), stream.Data);
                else
                    result = Write(number, Copy(target), null);
            }
            finally
            {
                _inProgress.Remove(number);
            }

            _copied[number] = result;
            return result;
        }

        /// <summary>The page tree, a page and the catalog are never reached through a reference.</summary>
        private static bool IsDocumentStructure(PdfObject value) =>
            value is PdfDictionary dictionary && dictionary["Type"] is PdfName { Value: "Page" or "Pages" or "Catalog" };

        /// <summary>
        /// A stream dictionary for the output: <c>/Length</c> is written anew, a <c>/Crypt</c> filter of the encrypted source
        /// (and its parameters) is left out, since the data is already decrypted.
        /// </summary>
        public PdfDictionary CopyStreamDictionary(PdfDictionary dictionary)
        {
            var copy = (PdfDictionary)Copy(dictionary);
            copy.Set("Length", null);

            if (copy["Filter"] is PdfName { Value: "Crypt" })
            {
                copy.Set("Filter", null);
                copy.Set("DecodeParms", null);
            }
            else if (copy["Filter"] is PdfArray filters && filters.Items.Exists(x => x is PdfName { Value: "Crypt" }))
            {
                var parameters = copy["DecodeParms"] as PdfArray;
                var keptFilters = new PdfArray();
                var keptParameters = new PdfArray();

                for (var i = 0; i < filters.Count; i++)
                {
                    if (filters.Items[i] is PdfName { Value: "Crypt" })
                        continue;

                    keptFilters.Add(filters.Items[i]);
                    keptParameters.Add(parameters != null && i < parameters.Count ? parameters.Items[i] : PdfNull.Instance);
                }

                copy.Set("Filter", keptFilters.Count == 0 ? null : keptFilters);
                copy.Set("DecodeParms", parameters == null || keptFilters.Count == 0 ? null : keptParameters);
            }

            return copy;
        }

        private PdfReference Write(int number, PdfObject value, byte[]? data)
        {
            // a reference handed out during a cycle: the object is written under it, not shared
            if (_pending.Remove(number, out var pending))
            {
                if (data == null)
                    Writer.WriteObject(pending, value);
                else
                    Writer.WriteStream(pending, (PdfDictionary)value, data);

                return pending;
            }

            return _pool.Write(value, data);
        }
    }

    /// <summary>
    /// Writes new objects of the output once per content: an object whose serialised form (and stream data) equals an
    /// object written before gets that object's reference (SHA-256 of the bytes). Shared by all sources of a merge.
    /// </summary>
    internal sealed class ObjectPool : IDisposable
    {
        private readonly Dictionary<string, PdfReference> _written = new(StringComparer.Ordinal);
        private readonly PdfByteBuffer _buffer = new(4096);
        private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        public ObjectPool(PdfFileWriter writer, PdfCompression compression)
        {
            Writer = writer;
            Compression = compression;
        }

        public PdfFileWriter Writer { get; }

        public PdfCompression Compression { get; }

        /// <summary>The number of objects that were not written again because an equal object existed (for tests).</summary>
        public int SharedCount { get; private set; }

        public PdfReference Write(PdfObject value, byte[]? data)
        {
            _buffer.Clear();
            value.WriteTo(_buffer);
            _hash.AppendData(_buffer.Span);

            if (data != null)
            {
                _hash.AppendData("\nstream\n"u8);
                _hash.AppendData(data);
            }

            var key = Convert.ToBase64String(_hash.GetHashAndReset());

            if (_written.TryGetValue(key, out var existing))
            {
                SharedCount++;
                return existing;
            }

            var reference = data == null ? Writer.WriteObject(value) : Writer.WriteStream((PdfDictionary)value, data);
            _written[key] = reference;
            return reference;
        }

        /// <summary>Writes a new stream, Flate-compressed unless the compression is <see cref="PdfCompression.None"/>.</summary>
        public PdfReference WriteCompressed(PdfDictionary dictionary, byte[] data)
        {
            if (Compression != PdfCompression.None)
            {
                using var output = new MemoryStream();
                using (var zlib = new ZLibStream(output, PdfFileWriter.ToCompressionLevel(Compression), leaveOpen: true))
                    zlib.Write(data);

                dictionary.SetName("Filter", "FlateDecode");
                data = output.ToArray();
            }

            return Write(dictionary, data);
        }

        public void Dispose() => _hash.Dispose();
    }
}
