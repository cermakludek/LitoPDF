using System;
using System.Collections.Generic;
using LitoPDF.Infrastructure;

namespace LitoPDF.Drawing
{
    public class DocumentMetadata
    {
        public int ImageQuality { get; set; } = 101;
        public int RasterDpi { get; set; } = 72;

        /// <summary>
        /// Compatibility shorthand for <see cref="PdfConformance"/>: <c>true</c> with <see cref="PdfConformance"/> left at
        /// <see cref="Drawing.PdfConformance.None"/> means <see cref="Drawing.PdfConformance.PdfA2b"/>, which is what the
        /// flag produced with the SkiaSharp writer. When <see cref="PdfConformance"/> is set, it wins.
        /// </summary>
        public bool PdfA { get; set; }

        /// <summary>
        /// The PDF/A level the document declares and conforms to (LitoPDF's own writer). Default
        /// <see cref="Drawing.PdfConformance.None"/>. With a PDF/A level the writer embeds an sRGB output intent and the
        /// PDF/A identification in the XMP metadata, and converts images it could not otherwise embed (CMYK JPEG) to RGB.
        /// The SkiaSharp writer (<see cref="LitoPDF.PdfWriter.Skia"/>) supports only <see cref="Drawing.PdfConformance.PdfA2b"/>.
        /// </summary>
        /// <remarks>Adobe Acrobat Reader opens every file that declares PDF/A in a read-only "PDF/A view": the fields cannot be filled in until the user clicks "Enable editing". A form meant to be filled in by people should therefore not declare PDF/A (leave <see cref="Drawing.PdfConformance"/> at <c>None</c>).</remarks>
        public PdfConformance PdfConformance { get; set; }

        /// <summary>
        /// The natural language of the document as a BCP 47 tag, e.g. <c>cs-CZ</c> or <c>en</c>: written to the catalog
        /// (<c>/Lang</c>) and to the XMP metadata (<c>dc:language</c>), so screen readers and text extraction know the
        /// language. Default: not set. Ignored by the SkiaSharp writer.
        /// </summary>
        public string? Language
        {
            get => _language;
            set
            {
                if (!string.IsNullOrEmpty(value) && !Pdf.Metadata.XmpPacket.IsLanguageTag(value))
                    throw new ArgumentException($"'{value}' is not a BCP 47 language tag such as 'cs-CZ' or 'en'.", nameof(value));

                _language = string.IsNullOrEmpty(value) ? null : value;
            }
        }

        private string? _language;

        /// <summary>
        /// Additional properties of the caller written into the XMP metadata of the document (LitoPDF's own writer), with
        /// their PDF/A extension schema descriptions. Ignored by the SkiaSharp writer.
        /// </summary>
        public IList<XmpProperty> XmpProperties { get; set; } = new List<XmpProperty>();

        /// <summary>
        /// Files embedded in the PDF and associated with the whole document (LitoPDF's own writer), e.g. the XML of an
        /// e-invoice (<see cref="EInvoiceExtensions"/>). File names must be unique. Needs no conformance or PDF/A-3;
        /// PDF/A-2 refuses attachments, and so does the SkiaSharp writer.
        /// </summary>
        public IList<DocumentAttachment> Attachments { get; set; } = new List<DocumentAttachment>();

        /// <summary>Adds an attachment (<see cref="Attachments"/>) and returns this metadata.</summary>
        /// <param name="fileName">The file name, e.g. <c>data.csv</c>; no path.</param>
        /// <param name="content">The bytes of the file.</param>
        /// <param name="mimeType">The media type, e.g. <c>text/csv</c>.</param>
        /// <param name="relationship">How the file relates to the document.</param>
        /// <param name="description">A description shown by viewers.</param>
        /// <param name="creationDate">When the file was created; default the creation date of the document.</param>
        /// <param name="modifiedDate">When the file was modified; default the modification date of the document.</param>
        public DocumentMetadata Attach(string fileName, byte[] content, string mimeType,
            AttachmentRelationship relationship = AttachmentRelationship.Unspecified, string? description = null,
            DateTime? creationDate = null, DateTime? modifiedDate = null)
        {
            Attachments.Add(new DocumentAttachment(fileName, content, mimeType)
            {
                Relationship = relationship,
                Description = description,
                CreationDate = creationDate,
                ModifiedDate = modifiedDate,
            });

            return this;
        }

        /// <summary>
        /// Stream compression of LitoPDF's own writer. Default <see cref="PdfCompression.Optimal"/>;
        /// <see cref="PdfCompression.None"/> writes readable content streams for debugging. Ignored by the SkiaSharp writer.
        /// </summary>
        public PdfCompression Compression { get; set; }

        /// <summary>
        /// Password protection of the PDF (LitoPDF's own writer): AES-256 with a user and an owner password and permissions.
        /// Default: none. PDF/A forbids encryption, so a PDF/A conformance together with an encryption is refused; the
        /// SkiaSharp writer refuses it too.
        /// </summary>
        public PdfEncryption? Encryption { get; set; }

        /// <summary>The conformance the writer produces: <see cref="PdfConformance"/>, or PDF/A-2b when only <see cref="PdfA"/> is set.</summary>
        internal PdfConformance EffectiveConformance =>
            PdfConformance != PdfConformance.None ? PdfConformance : PdfA ? PdfConformance.PdfA2b : PdfConformance.None;

        /// <summary>A shallow copy without <see cref="Encryption"/> (a merge part).</summary>
        internal DocumentMetadata WithoutEncryption()
        {
            var copy = (DocumentMetadata)MemberwiseClone();
            copy.Encryption = null;
            return copy;
        }

        public string? Title { get; set; }
        public string? Author { get; set; }
        public string? Subject { get; set; }
        public string? Keywords { get; set; }
        public string? Creator { get; set; }
        public string? Producer { get; set; }

        /// <summary>
        /// Creation date written to the PDF. A Utc or Unspecified value is taken as UTC, a Local value
        /// is converted with the offset of the process time zone. The default is the moment the
        /// metadata object is created, in UTC; set it explicitly (together with <see cref="ModifiedDate"/>)
        /// for a byte-identical output of the same document.
        /// </summary>
        public DateTime CreationDate { get; set; } = DateTime.UtcNow;

        /// <summary>Modification date written to the PDF; same rules as <see cref="CreationDate"/>.</summary>
        public DateTime ModifiedDate { get; set; } = DateTime.UtcNow;

        /// <summary>
        /// Whether every heading (<c>container.Heading(level)</c>) becomes an item of the document outline (bookmarks).
        /// The default is true: headings are the document's own structure, and a document without headings is not
        /// affected. Set it to false to keep only the explicit bookmarks (<c>container.Bookmark(title)</c>).
        /// </summary>
        public bool BookmarksFromHeadings { get; set; } = true;

        /// <summary>
        /// Tagged PDF and PDF/UA-1 (LitoPDF's own writer). Default <see cref="PdfAccessibility.None"/>: no structure tree,
        /// the output is unchanged by the semantic calls (<see cref="Fluent.SemanticExtensions"/>).
        /// </summary>
        public PdfAccessibility Accessibility { get; set; }

        /// <summary>Whether the own writer writes a tagged PDF (structure tree, marked content, artifacts).</summary>
        internal bool IsTagged => Accessibility != PdfAccessibility.None
                                  || EffectiveConformance is PdfConformance.PdfA2a or PdfConformance.PdfA3a;

        [Obsolete("This API has been moved since version 2022.9. Please use the LitoPDF.Settings.DocumentLayoutExceptionThreshold static property.")]
        public int DocumentLayoutExceptionThreshold
        {
            get => LitoPDF.Settings.DocumentLayoutExceptionThreshold;
            set => LitoPDF.Settings.DocumentLayoutExceptionThreshold = value;
        }

        [Obsolete("This API has been moved since version 2022.9. Please use the LitoPDF.Settings.EnableCaching static property.")]
        public bool ApplyCaching
        {
            get => LitoPDF.Settings.EnableCaching;
            set => LitoPDF.Settings.EnableCaching = value;
        }

        [Obsolete("This API has been moved since version 2022.9. Please use the LitoPDF.Settings.EnableDebugging static property.")]
        public bool ApplyDebugging
        {
            get => LitoPDF.Settings.EnableDebugging;
            set => LitoPDF.Settings.EnableDebugging = value;
        }

        /// <summary>
        /// How this document is generated (WI-07358): page and time limits, glyph check, caching, PDF writer, font subsetting
        /// and fonts of its own. Null (default) or a property left at null takes the process-wide default of
        /// <see cref="LitoPDF.Settings"/>. Settings given to a <c>GeneratePdf</c> call replace these.
        /// </summary>
        public DocumentSettings? Settings { get; set; }

        public static DocumentMetadata Default => new DocumentMetadata();
    }
}
