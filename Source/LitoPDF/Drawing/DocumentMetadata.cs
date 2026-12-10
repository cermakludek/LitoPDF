using System;
using LitoPDF.Infrastructure;

namespace LitoPDF.Drawing
{
    public class DocumentMetadata
    {
        public int ImageQuality { get; set; } = 101;
        public int RasterDpi { get; set; } = 72;
        public bool PdfA { get; set; }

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
        internal bool IsTagged => Accessibility != PdfAccessibility.None;

        [Obsolete("This API has been moved since version 2022.9. Please use the LitoPDF.Settings.DocumentLayoutExceptionThreshold static property.")]
        public int DocumentLayoutExceptionThreshold
        {
            get => Settings.DocumentLayoutExceptionThreshold;
            set => Settings.DocumentLayoutExceptionThreshold = value;
        }

        [Obsolete("This API has been moved since version 2022.9. Please use the LitoPDF.Settings.EnableCaching static property.")]
        public bool ApplyCaching
        {
            get => Settings.EnableCaching;
            set => Settings.EnableCaching = value;
        }

        [Obsolete("This API has been moved since version 2022.9. Please use the LitoPDF.Settings.EnableDebugging static property.")]
        public bool ApplyDebugging
        {
            get => Settings.EnableDebugging;
            set => Settings.EnableDebugging = value;
        }

        public static DocumentMetadata Default => new DocumentMetadata();
    }
}
