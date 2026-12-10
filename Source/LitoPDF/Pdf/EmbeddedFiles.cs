using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using LitoPDF.Drawing;
using LitoPDF.Pdf.Objects;

namespace LitoPDF.Pdf
{
    /// <summary>
    /// Writes the document's attachments (<see cref="DocumentMetadata.Attachments"/>, WI-07357): for each file an embedded
    /// file stream (ISO 32000-1 section 7.11.4) and a file specification (7.11.3) with <c>/AFRelationship</c>
    /// (ISO 19005-3 annex E.3; ISO 32000-2 section 7.11.3); then the <c>EmbeddedFiles</c> name tree (7.7.4, 7.9.6) and
    /// the catalog's associated files <c>/AF</c> (ISO 19005-3 section 6.8). ISO 19005-3 6.8 asks for <c>/F</c> and
    /// <c>/UF</c>, the MIME type as <c>/Subtype</c> and the relationship; <c>/Params</c> carries the size, the MD5
    /// checksum and both dates (from the caller or the document, never from the clock).
    /// </summary>
    internal static class EmbeddedFiles
    {
        /// <summary>
        /// Checks the attachments against the conformance before anything is written: unique file names, no PDF/A-2
        /// (which allows only PDF/A files as attachments, ISO 19005-2 section 6.8, and LitoPDF cannot verify that), and
        /// PDF/A-3 for the e-invoice profiles.
        /// </summary>
        public static void Validate(IReadOnlyList<DocumentAttachment> attachments, PdfConformance conformance)
        {
            if (attachments.Count == 0)
                return;

            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var attachment in attachments)
            {
                if (attachment == null)
                    throw new InvalidOperationException("DocumentMetadata.Attachments contains null.");

                if (!names.Add(attachment.FileName))
                    throw new InvalidOperationException($"Two attachments have the file name '{attachment.FileName}'; file names must be unique.");
            }

            if (conformance is PdfConformance.PdfA2b or PdfConformance.PdfA2u or PdfConformance.PdfA2a)
            {
                throw new InvalidOperationException(
                    $"PDF/A-2 ({conformance}) allows only PDF/A files as attachments, which LitoPDF cannot verify. " +
                    "Use PDF/A-3 (PdfA3a, PdfA3b or PdfA3u), which allows attachments of any type, or no PDF/A conformance.");
            }

            var profile = attachments.FirstOrDefault(x => x.RequiredByProfile != null)?.RequiredByProfile;
            if (profile != null && conformance is not (PdfConformance.PdfA3a or PdfConformance.PdfA3b or PdfConformance.PdfA3u))
            {
                throw new InvalidOperationException(
                    $"A {profile} document must be PDF/A-3: set DocumentMetadata.PdfConformance to PdfA3a, PdfA3b or PdfA3u (now {conformance}).");
            }
        }

        /// <summary>
        /// Writes every attachment and returns the <c>EmbeddedFiles</c> name tree (one root node, keys sorted by the code points of
        /// the file names, i.e. by their UTF-8 bytes)
        /// and the <c>/AF</c> array of file specification references in the caller's order; null when there are none.
        /// </summary>
        public static (PdfDictionary NameTree, PdfArray AssociatedFiles)? Write(PdfFileWriter writer, IReadOnlyList<DocumentAttachment> attachments,
            DateTimeOffset documentCreated, DateTimeOffset documentModified, bool tagged)
        {
            if (attachments.Count == 0)
                return null;

            var associatedFiles = new PdfArray();
            var entries = new List<(byte[] Key, byte[] Order, PdfReference Specification)>();

            foreach (var attachment in attachments)
            {
                var content = attachment.Bytes;
                var created = attachment.CreationDate is { } c ? PdfDate.ToDateTimeOffset(c) : documentCreated;
                var modified = attachment.ModifiedDate is { } m ? PdfDate.ToDateTimeOffset(m) : documentModified;

                var parameters = new PdfDictionary()
                    .Set("Size", new PdfInteger(content.Length))
                    .Set("CreationDate", PdfString.FromText(PdfDate.Format(created)))
                    .Set("ModDate", PdfString.FromText(PdfDate.Format(modified)))
                    .Set("CheckSum", new PdfString(Md5(content), hex: true));

                // the media type as a name: "text/xml" is written /text#2Fxml (section 7.3.5)
                var stream = writer.WriteCompressedStream(new PdfDictionary()
                    .SetName("Type", "EmbeddedFile")
                    .SetName("Subtype", attachment.MimeType)
                    .Set("Params", parameters), content);

                // ISO 14289-1 (PDF/UA-1) 7.11 asks for /F and /UF and recommends /Desc: a tagged document describes every
                // file, by its file name when the caller gave no description
                var description = !string.IsNullOrEmpty(attachment.Description) ? attachment.Description : tagged ? attachment.FileName : null;
                var fileName = PdfString.FromText(attachment.FileName);
                var specification = new PdfDictionary()
                    .SetName("Type", "Filespec")
                    .Set("F", fileName)
                    .Set("UF", fileName)
                    .Set("EF", new PdfDictionary().Set("F", stream).Set("UF", stream))
                    .Set("Desc", description == null ? null : PdfString.FromText(description))
                    .SetName("AFRelationship", attachment.Relationship.ToString());

                var reference = writer.WriteObject(specification);
                associatedFiles.Add(reference);
                // sorted by the text, not by the bytes of its encoding: a UTF-16BE key starts with FE FF and would follow every
                // ASCII key; readers (qpdf) compare the decoded text, as for any text string key (7.9.6)
                entries.Add((fileName.Bytes, System.Text.Encoding.UTF8.GetBytes(attachment.FileName), reference));
            }

            var names = new PdfArray();
            foreach (var (key, _, specification) in entries.OrderBy(x => x.Order, ByteComparer.Instance))
            {
                names.Add(new PdfString(key, hex: key.Length > 0 && key[0] == 0xFE));
                names.Add(specification);
            }

            return (new PdfDictionary().Set("Names", names), associatedFiles);
        }

        /// <summary>The 16-byte MD5 digest of the file, which <c>/CheckSum</c> is defined as (section 7.11.4.2, table 46).</summary>
        private static byte[] Md5(byte[] content) => MD5.HashData(content);

        private sealed class ByteComparer : IComparer<byte[]>
        {
            public static readonly ByteComparer Instance = new();

            public int Compare(byte[]? x, byte[]? y) => x.AsSpan().SequenceCompareTo(y.AsSpan());
        }
    }
}
