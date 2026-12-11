using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using LitoPDF.Drawing;

namespace LitoPDF.Pdf.Objects
{
    /// <summary>
    /// Writes the file structure of a PDF (ISO 32000-1 section 7.5): header, indirect objects as soon as they are
    /// finished, the classic cross-reference table and the trailer (or, when objects were packed into object streams, a
    /// cross-reference stream). Object numbers are handed out in the order the
    /// writer asks for them, so the numbering is stable for the same drawing sequence. The document ID is the first 16
    /// bytes of the SHA-256 of every byte written before the trailer (content and Info dictionary), so the same
    /// document with the same metadata always gets the same ID.
    /// </summary>
    internal sealed class PdfFileWriter : IDisposable
    {
        private readonly Stream _target;
        private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        private readonly PdfByteBuffer _buffer = new(16 * 1024);
        private readonly MemoryStream _compressed = new();

        // offset of each object by number; -1 for a number reserved but not written yet; index 0 is the free head
        private readonly List<long> _offsets = [0];

        // objects packed into object streams (section 7.5.7): the object stream holding each object (0: a regular object,
        // whose offset is in _offsets; otherwise _offsets holds its index in that stream)
        private readonly List<int> _containers = [0];
        private readonly PdfByteBuffer _packed = new(16 * 1024);
        private readonly PdfByteBuffer _packedIndex = new(2 * 1024);
        private readonly List<int> _packedNumbers = [];
        private bool _usesObjectStreams;

        /// <summary>Objects per object stream: large enough to compress well, small enough to read one quickly.</summary>
        public const int ObjectsPerStream = 200;

        // an object number given to an object waiting in the open object stream
        private const long Pending = -2;

        private long _position;
        private bool _finished;

        // a stream not in memory (a file, a network or blob stream) gets the bytes in blocks instead of one write per object
        private readonly byte[]? _output;
        private int _outputLength;

        /// <summary>Bytes gathered before they are written to a stream that is not a <see cref="MemoryStream"/>.</summary>
        internal const int OutputBufferSize = 64 * 1024;

        public PdfFileWriter(Stream target)
        {
            _target = target;

            if (target is not MemoryStream)
                _output = System.Buffers.ArrayPool<byte>.Shared.Rent(OutputBufferSize);
        }

        /// <summary>The number of bytes written so far (offsets in the file are relative to the header).</summary>
        public long Position => _position;

        /// <summary>How <see cref="WriteCompressedStream(PdfDictionary, ReadOnlySpan{byte})"/> compresses; <see cref="PdfCompression.None"/> writes the data as it is.</summary>
        public PdfCompression Compression { get; init; } = PdfCompression.Optimal;

        /// <summary>Encrypts every string and stream written from now on (WI-07357); null writes them as they are.</summary>
        public Security.PdfEncryptor? Encryptor { get; init; }

        /// <summary>The zlib level of a compression setting other than <see cref="PdfCompression.None"/>.</summary>
        internal static CompressionLevel ToCompressionLevel(PdfCompression compression) => compression switch
        {
            PdfCompression.Fastest => CompressionLevel.Fastest,
            PdfCompression.SmallestSize => CompressionLevel.SmallestSize,
            _ => CompressionLevel.Optimal
        };

        public void WriteHeader()
        {
            // the second line: a comment of four bytes above 127, so transfer programs treat the file as binary (7.5.2)
            _buffer.Clear();
            _buffer.Append("%PDF-1.7\n%").Append([0xE2, 0xE3, 0xCF, 0xD3]).NewLine();
            Flush();
        }

        /// <summary>Hands out the next object number; the object must be written later with <see cref="WriteObject(PdfReference, PdfObject)"/>.</summary>
        public PdfReference Reserve()
        {
            _offsets.Add(-1);
            _containers.Add(0);
            return new PdfReference(_offsets.Count - 1);
        }

        public PdfReference WriteObject(PdfObject value)
        {
            var reference = Reserve();
            WriteObject(reference, value);
            return reference;
        }

        public void WriteObject(PdfReference reference, PdfObject value)
        {
            if (Encryptor != null)
                value = Encryptor.EncryptStrings(value);

            BeginObject(reference);
            value.WriteTo(_buffer);
            _buffer.Append("\nendobj\n");
            Flush();
        }

        /// <summary>
        /// Puts an object (not a stream) into an object stream (ISO 32000-1 section 7.5.7) instead of writing it on its own:
        /// for the many small objects of a structure tree, which then cost a fraction of their size. A file with packed
        /// objects ends with a cross-reference stream (7.5.8) instead of the table; a file without them is unchanged.
        /// </summary>
        public void WritePackedObject(PdfReference reference, PdfObject value)
        {
            if (_finished)
                throw new InvalidOperationException("The PDF is already finished.");

            if (reference.Number >= _offsets.Count || _offsets[reference.Number] != -1)
                throw new InvalidOperationException($"Object {reference.Number} was not reserved or is written already.");

            _packedIndex.AppendInteger(reference.Number).Space().AppendInteger(_packed.Length).Space();
            value.WriteTo(_packed);
            _packed.NewLine();

            _offsets[reference.Number] = Pending;
            _packedNumbers.Add(reference.Number);

            if (_packedNumbers.Count == ObjectsPerStream)
                WriteObjectStream();
        }

        public PdfReference WritePackedObject(PdfObject value)
        {
            var reference = Reserve();
            WritePackedObject(reference, value);
            return reference;
        }

        /// <summary>Writes the open object stream: <c>/N</c> pairs of object number and offset, then the objects.</summary>
        private void WriteObjectStream()
        {
            if (_packedNumbers.Count == 0)
                return;

            var stream = Reserve();

            for (var i = 0; i < _packedNumbers.Count; i++)
            {
                _offsets[_packedNumbers[i]] = i;
                _containers[_packedNumbers[i]] = stream.Number;
            }

            var first = _packedIndex.Length;
            _packedIndex.Append(_packed.Span);

            WriteCompressedStream(stream, new PdfDictionary()
                .SetName("Type", "ObjStm")
                .Set("N", new PdfInteger(_packedNumbers.Count))
                .Set("First", new PdfInteger(first)), _packedIndex.Span);

            _packed.Clear();
            _packedIndex.Clear();
            _packedNumbers.Clear();
            _usesObjectStreams = true;
        }

        /// <summary>
        /// Writes a stream object, Flate-compressing <paramref name="data"/> (adds <c>/Filter /FlateDecode</c> and
        /// <c>/Length</c>), or as it is when <see cref="Compression"/> is <see cref="PdfCompression.None"/>.
        /// </summary>
        public PdfReference WriteCompressedStream(PdfDictionary dictionary, ReadOnlySpan<byte> data)
        {
            var reference = Reserve();
            WriteCompressedStream(reference, dictionary, data);
            return reference;
        }

        public void WriteCompressedStream(PdfReference reference, PdfDictionary dictionary, ReadOnlySpan<byte> data)
        {
            if (Compression == PdfCompression.None)
            {
                WriteStream(reference, dictionary, data);
                return;
            }

            Compress(data);
            dictionary.Set("Filter", new PdfName("FlateDecode"));
            WriteStream(reference, dictionary, _compressed.GetBuffer().AsSpan(0, (int)_compressed.Length));
        }

        /// <summary>Writes a stream object with data that is already encoded as the dictionary says (adds <c>/Length</c>).</summary>
        public PdfReference WriteStream(PdfDictionary dictionary, ReadOnlySpan<byte> encodedData)
        {
            var reference = Reserve();
            WriteStream(reference, dictionary, encodedData);
            return reference;
        }

        public void WriteStream(PdfReference reference, PdfDictionary dictionary, ReadOnlySpan<byte> encodedData) =>
            WriteStream(reference, dictionary, encodedData, encrypt: true);

        private void WriteStream(PdfReference reference, PdfDictionary dictionary, ReadOnlySpan<byte> encodedData, bool encrypt)
        {
            var written = dictionary;

            if (Encryptor != null && encrypt)
            {
                if (Encryptor.EncryptsStream(dictionary))
                    encodedData = Encryptor.Encrypt(encodedData);

                written = (PdfDictionary)Encryptor.EncryptStrings(dictionary);
            }

            written.Set("Length", new PdfInteger(encodedData.Length));

            BeginObject(reference);
            written.WriteTo(_buffer);
            _buffer.Append("\nstream\n");
            Flush();

            WriteBytes(encodedData);

            _buffer.Append("\nendstream\nendobj\n");
            Flush();
        }

        private void Compress(ReadOnlySpan<byte> data)
        {
            _compressed.SetLength(0);

            // ZLibStream writes the zlib format of RFC 1950 (header, deflate data, Adler-32), which is exactly what
            // the FlateDecode filter expects (ISO 32000-1 section 7.4.4)
            using (var zlib = new ZLibStream(_compressed, ToCompressionLevel(Compression), leaveOpen: true))
                zlib.Write(data);
        }

        private void BeginObject(PdfReference reference)
        {
            if (_finished)
                throw new InvalidOperationException("The PDF is already finished.");

            if (reference.Number >= _offsets.Count || _offsets[reference.Number] != -1)
                throw new InvalidOperationException($"Object {reference.Number} was not reserved or is written already.");

            _offsets[reference.Number] = _position;

            _buffer.Clear();
            _buffer.AppendInteger(reference.Number).Append(" 0 obj\n");
        }

        /// <summary>
        /// Writes the cross-reference table and the trailer (sections 7.5.4 and 7.5.5). Every reserved object must have
        /// been written by now.
        /// </summary>
        public void Finish(PdfReference root, PdfReference? info)
        {
            // the last open object stream first: it is a stream, so it is encrypted as a whole (section 7.5.7); the objects
            // in it were written plain
            WriteObjectStream();

            // the encryption dictionary is written unencrypted and never into an object stream (ISO 32000-1 section 7.6.1)
            PdfReference? encrypt = null;
            if (Encryptor != null)
            {
                encrypt = Reserve();
                BeginObject(encrypt);
                Encryptor.Dictionary.WriteTo(_buffer);
                _buffer.Append("\nendobj\n");
                Flush();
            }

            if (_usesObjectStreams)
            {
                FinishWithCrossReferenceStream(root, info, encrypt);
                return;
            }

            for (var number = 1; number < _offsets.Count; number++)
            {
                if (_offsets[number] < 0)
                    throw new InvalidOperationException($"Object {number} was reserved but never written.");
            }

            var documentId = _hash.GetHashAndReset().AsSpan(0, 16).ToArray();
            var xrefOffset = _position;

            _buffer.Clear();
            _buffer.Append("xref\n0 ").AppendInteger(_offsets.Count).NewLine();

            // each entry is exactly 20 bytes: 10-digit offset, 5-digit generation, type, two-byte end of line
            _buffer.Append("0000000000 65535 f \n");
            Span<byte> entry = stackalloc byte[20];

            for (var number = 1; number < _offsets.Count; number++)
            {
                var offset = _offsets[number];
                for (var i = 9; i >= 0; i--)
                {
                    entry[i] = (byte)('0' + offset % 10);
                    offset /= 10;
                }

                " 00000 n \n"u8.CopyTo(entry[10..]);
                _buffer.Append(entry);
            }

            var trailer = new PdfDictionary()
                .Set("Size", new PdfInteger(_offsets.Count))
                .Set("Root", root)
                .Set("Info", info)
                .Set("Encrypt", encrypt)
                .Set("ID", new PdfArray(new PdfString(documentId, hex: true), new PdfString(documentId, hex: true)));

            _buffer.Append("trailer\n");
            trailer.WriteTo(_buffer);
            _buffer.Append("\nstartxref\n").AppendInteger(xrefOffset).Append("\n%%EOF\n");

            Output(_buffer.Span);
            _position += _buffer.Length;
            _buffer.Clear();
            FlushOutput();
            _target.Flush();

            _finished = true;
        }

        /// <summary>
        /// Ends a file with object streams: a cross-reference stream (section 7.5.8, table 17 and 18) holding the trailer
        /// entries, with entries of type 1 (offset) for regular objects and type 2 (object stream, index) for packed ones.
        /// The offset field is as wide as the largest offset needs, so the output depends only on the content.
        /// </summary>
        private void FinishWithCrossReferenceStream(PdfReference root, PdfReference? info, PdfReference? encrypt)
        {
            var documentId = _hash.GetHashAndReset().AsSpan(0, 16).ToArray();
            var xref = Reserve();
            var xrefOffset = _position;
            _offsets[xref.Number] = xrefOffset;

            for (var number = 1; number < _offsets.Count; number++)
            {
                if (_offsets[number] < 0)
                    throw new InvalidOperationException($"Object {number} was reserved but never written.");
            }

            var width = 1;
            for (var max = Math.Max(xrefOffset, _offsets.Count); max > 0xFF; max >>= 8)
                width++;

            var entries = new byte[_offsets.Count * (1 + width + 2)];
            var position = 0;

            for (var number = 0; number < _offsets.Count; number++)
            {
                // entry 0: the head of the free list, generation 65535
                var (type, field2, field3) = number == 0 ? (0, 0L, 0xFFFF)
                    : _containers[number] == 0 ? (1, _offsets[number], 0)
                    : (2, (long)_containers[number], (int)_offsets[number]);

                entries[position++] = (byte)type;
                for (var i = width - 1; i >= 0; i--)
                    entries[position++] = (byte)(field2 >> (8 * i));
                entries[position++] = (byte)(field3 >> 8);
                entries[position++] = (byte)field3;
            }

            var dictionary = new PdfDictionary()
                .SetName("Type", "XRef")
                .Set("Size", new PdfInteger(_offsets.Count))
                .Set("W", new PdfArray(1, width, 2))
                .Set("Root", root)
                .Set("Info", info)
                .Set("Encrypt", encrypt)
                .Set("ID", new PdfArray(new PdfString(documentId, hex: true), new PdfString(documentId, hex: true)));

            // the cross-reference stream is never encrypted, nor are its strings (/ID; section 7.5.8.2)
            _offsets[xref.Number] = -1;
            if (Compression == PdfCompression.None)
                WriteStream(xref, dictionary, entries, encrypt: false);
            else
            {
                Compress(entries);
                dictionary.Set("Filter", new PdfName("FlateDecode"));
                WriteStream(xref, dictionary, _compressed.GetBuffer().AsSpan(0, (int)_compressed.Length), encrypt: false);
            }

            _buffer.Clear();
            _buffer.Append("startxref\n").AppendInteger(xrefOffset).Append("\n%%EOF\n");
            Output(_buffer.Span);
            _position += _buffer.Length;
            _buffer.Clear();
            FlushOutput();
            _target.Flush();

            _finished = true;
        }

        private void Flush()
        {
            WriteBytes(_buffer.Span);
            _buffer.Clear();
        }

        private void WriteBytes(ReadOnlySpan<byte> bytes)
        {
            Output(bytes);
            _hash.AppendData(bytes);
            _position += bytes.Length;
        }

        private void Output(ReadOnlySpan<byte> bytes)
        {
            if (_output == null)
            {
                _target.Write(bytes);
                return;
            }

            if (_outputLength + bytes.Length > _output.Length)
            {
                FlushOutput();

                // a large block (a content stream, an image) goes on directly
                if (bytes.Length >= _output.Length)
                {
                    _target.Write(bytes);
                    return;
                }
            }

            bytes.CopyTo(_output.AsSpan(_outputLength));
            _outputLength += bytes.Length;
        }

        private void FlushOutput()
        {
            if (_output == null || _outputLength == 0)
                return;

            _target.Write(_output, 0, _outputLength);
            _outputLength = 0;
        }

        public void Dispose()
        {
            _hash.Dispose();
            _compressed.Dispose();

            // an unfinished document (cancelled, failed) does not write what is still gathered
            if (_output != null && !_disposed)
                System.Buffers.ArrayPool<byte>.Shared.Return(_output);

            _disposed = true;
        }

        private bool _disposed;
    }
}
