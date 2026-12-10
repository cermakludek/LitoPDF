using System;
using System.Text.RegularExpressions;

namespace LitoPDF.Drawing
{
    /// <summary>
    /// How an attached file relates to the document (the <c>/AFRelationship</c> of its file specification, ISO 32000-2
    /// section 7.11.3 and ISO 19005-3 annex E). PDF/A-3 requires a relationship for every embedded file.
    /// </summary>
    public enum AttachmentRelationship
    {
        /// <summary>The relationship is not known or none of the other values fits (the default).</summary>
        Unspecified = 0,

        /// <summary>The original source the document was created from (e.g. the XML an invoice was rendered from).</summary>
        Source = 1,

        /// <summary>Data the document's content is based on or visualises (e.g. the values behind a table or chart).</summary>
        Data = 2,

        /// <summary>An alternative representation of the document's content (e.g. a structured invoice created alongside the PDF).</summary>
        Alternative = 3,

        /// <summary>A supplement to the content, neither its source nor an alternative representation.</summary>
        Supplement = 4,
    }

    /// <summary>
    /// A file embedded in the PDF and associated with the whole document (<see cref="DocumentMetadata.Attachments"/>):
    /// an embedded file stream (ISO 32000-1 section 7.11.4) with its file specification (7.11.3), listed in the
    /// document's <c>EmbeddedFiles</c> name tree (so viewers show it as an attachment) and in the catalog's
    /// associated files (<c>/AF</c>, ISO 19005-3). Written by LitoPDF's own writer only.
    /// </summary>
    /// <remarks>
    /// PDF/A-3 (<see cref="PdfConformance.PdfA3a"/>, <see cref="PdfConformance.PdfA3b"/>, <see cref="PdfConformance.PdfA3u"/>) allows attachments of any type;
    /// PDF/A-2 allows only PDF/A files, which the writer cannot verify, so a PDF/A-2 document with attachments is refused.
    /// The dates of the attachment default to the dates of the document, never to the clock, so the output stays
    /// deterministic.
    /// </remarks>
    public sealed class DocumentAttachment
    {
        // RFC 6838 section 4.2: type "/" subtype, restricted names of letters, digits and !#$&-^_.+
        private static readonly Regex MediaType = new(@"^[A-Za-z0-9][A-Za-z0-9!#$&\-^_.+]{0,126}/[A-Za-z0-9][A-Za-z0-9!#$&\-^_.+]{0,126}$", RegexOptions.CultureInvariant);

        private readonly byte[] _content;

        /// <param name="fileName">The file name shown by viewers and used to find the file, e.g. <c>invoice.xml</c>; no path.</param>
        /// <param name="content">The bytes of the file (copied).</param>
        /// <param name="mimeType">The media type (RFC 6838), e.g. <c>text/xml</c> or <c>application/pdf</c>.</param>
        public DocumentAttachment(string fileName, byte[] content, string mimeType)
        {
            if (string.IsNullOrWhiteSpace(fileName))
                throw new ArgumentException("The file name of an attachment must not be empty.", nameof(fileName));

            foreach (var c in fileName)
            {
                if (c is '/' or '\\' || char.IsControl(c))
                    throw new ArgumentException($"The attachment file name '{fileName}' must be a plain file name without a path or control characters.", nameof(fileName));
            }

            ArgumentNullException.ThrowIfNull(content);

            if (mimeType == null || !MediaType.IsMatch(mimeType))
                throw new ArgumentException($"'{mimeType}' is not a media type such as 'text/xml' or 'application/pdf'.", nameof(mimeType));

            FileName = fileName;
            _content = (byte[])content.Clone();
            MimeType = mimeType;
        }

        /// <summary>The file name (<c>/F</c> and <c>/UF</c> of the file specification, the key in the name tree).</summary>
        public string FileName { get; }

        /// <summary>The bytes of the file.</summary>
        public ReadOnlyMemory<byte> Content => _content;

        /// <summary>The media type (<c>/Subtype</c> of the embedded file stream).</summary>
        public string MimeType { get; }

        /// <summary>How the file relates to the document (<c>/AFRelationship</c>). Default <see cref="AttachmentRelationship.Unspecified"/>.</summary>
        public AttachmentRelationship Relationship { get; init; }

        /// <summary>A description shown by viewers (<c>/Desc</c>). Default: none.</summary>
        public string? Description { get; init; }

        /// <summary>
        /// When the file was created (<c>/Params /CreationDate</c>); same rules as <see cref="DocumentMetadata.CreationDate"/>.
        /// Default: the creation date of the document.
        /// </summary>
        public DateTime? CreationDate { get; init; }

        /// <summary>
        /// When the file was last modified (<c>/Params /ModDate</c>); same rules as <see cref="DocumentMetadata.ModifiedDate"/>.
        /// Default: the modification date of the document.
        /// </summary>
        public DateTime? ModifiedDate { get; init; }

        /// <summary>The name of an e-invoice profile that needs PDF/A-3 (Factur-X, ISDOC.PDF), or null for a plain attachment.</summary>
        internal string? RequiredByProfile { get; init; }

        internal byte[] Bytes => _content;
    }
}
