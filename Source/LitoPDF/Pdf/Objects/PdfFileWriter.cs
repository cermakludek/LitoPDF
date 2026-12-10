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
    /// finished, the classic cross-reference table and the trailer. Object numbers are handed out in the order the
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

        private long _position;
        private bool _finished;

        public PdfFileWriter(Stream target)
        {
            _target = target;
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

        public void WriteStream(PdfReference reference, PdfDictionary dictionary, ReadOnlySpan<byte> encodedData)
        {
            var written = dictionary;

            if (Encryptor != null)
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
            // the encryption dictionary is the one object written unencrypted (ISO 32000-1 section 7.6.1)
            PdfReference? encrypt = null;
            if (Encryptor != null)
            {
                encrypt = Reserve();
                BeginObject(encrypt);
                Encryptor.Dictionary.WriteTo(_buffer);
                _buffer.Append("\nendobj\n");
                Flush();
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

            _target.Write(_buffer.Span);
            _position += _buffer.Length;
            _buffer.Clear();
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
            _target.Write(bytes);
            _hash.AppendData(bytes);
            _position += bytes.Length;
        }

        public void Dispose()
        {
            _hash.Dispose();
            _compressed.Dispose();
        }
    }
}
