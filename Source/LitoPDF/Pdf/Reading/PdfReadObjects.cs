using System;
using LitoPDF.Pdf.Objects;

namespace LitoPDF.Pdf.Reading
{
    /// <summary>
    /// An indirect reference <c>n g R</c> read from an existing PDF (ISO 32000-1 section 7.3.10). It names an object of the
    /// source file, so it is never written as it is: the importer maps it to an object of the output.
    /// </summary>
    internal sealed class PdfIndirect : PdfObject, IEquatable<PdfIndirect>
    {
        public int Number { get; }
        public int Generation { get; }

        public PdfIndirect(int number, int generation)
        {
            Number = number;
            Generation = generation;
        }

        public override void WriteTo(PdfByteBuffer buffer) =>
            throw new InvalidOperationException($"The reference {Number} {Generation} R of a source PDF must be imported before it is written.");

        public bool Equals(PdfIndirect? other) => other != null && other.Number == Number && other.Generation == Generation;
        public override bool Equals(object? obj) => Equals(obj as PdfIndirect);
        public override int GetHashCode() => HashCode.Combine(Number, Generation);
        public override string ToString() => $"{Number} {Generation} R";
    }

    /// <summary>
    /// A stream object read from an existing PDF: its dictionary and its data as stored in the file (decrypted, still
    /// encoded by the filters the dictionary names).
    /// </summary>
    internal sealed class PdfStreamObject : PdfObject
    {
        public PdfDictionary Dictionary { get; }
        public byte[] Data { get; }

        public PdfStreamObject(PdfDictionary dictionary, byte[] data)
        {
            Dictionary = dictionary;
            Data = data;
        }

        public override void WriteTo(PdfByteBuffer buffer) =>
            throw new InvalidOperationException("A stream of a source PDF must be imported before it is written.");
    }

    /// <summary>A bare keyword of the PDF syntax (<c>obj</c>, <c>endobj</c>, <c>stream</c>, <c>R</c>, <c>xref</c>, <c>trailer</c> …).</summary>
    internal sealed class PdfKeyword : PdfObject
    {
        public string Value { get; }

        public PdfKeyword(string value) => Value = value;

        public override void WriteTo(PdfByteBuffer buffer) => buffer.Append(Value);
    }
}
