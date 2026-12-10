using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using LitoPDF.Drawing;
using LitoPDF.Drawing.Exceptions;
using LitoPDF.Infrastructure;
using LitoPDF.Pdf.Merging;
using LitoPDF.Pdf.Reading;

namespace LitoPDF.Fluent
{
    /// <summary>
    /// Composes one PDF from LitoPDF documents and existing PDF files (WI-07357): whole documents or selected pages in the
    /// order they are added, layers (a letterhead, a watermark) drawn under or over the pages, form fields flattened,
    /// outlines kept, optional AES-256 encryption.
    /// </summary>
    /// <remarks>
    /// <para>What is kept: page size (media, crop, bleed, trim and art box), rotation, contents, resources (fonts, images,
    /// Form XObjects, shared once when identical across documents), annotations (links between copied pages of the same
    /// source point to the copies; named destinations become explicit ones), the document outline of every part (items
    /// whose page is copied).</para>
    /// <para>What is not kept: the logical structure (tags), form field semantics (fields are flattened into the page or
    /// dropped, see <see cref="FormFields"/>), named destinations as names, JavaScript, page labels, optional content
    /// configuration, embedded files, the metadata of the parts (the output gets <see cref="WithMetadata"/>), digital
    /// signatures (they would be invalid anyway). See docs/adr/0002-importing-existing-pdfs.md.</para>
    /// </remarks>
    /// <example>
    /// <code>
    /// var pdf = PdfMerge.Create()
    ///     .Add(invoice)                                               // a LitoPDF document
    ///     .Add(PdfSource.FromFile("terms.pdf"), PageSelection.Range(1, 2), bookmark: "Terms")
    ///     .Underlay(PdfLayer.Repeat(PdfSource.FromFile("letterhead.pdf")))
    ///     .Encrypt(new PdfEncryption { OwnerPassword = "secret", Permissions = PdfPermissions.Print })
    ///     .GeneratePdf();
    /// </code>
    /// </example>
    public sealed class PdfMerge
    {
        internal sealed record Part(PdfSource Source, PageSelection Pages, string? Bookmark);

        private readonly List<Part> _parts = [];
        private readonly List<PdfLayer> _underlays = [];
        private readonly List<PdfLayer> _overlays = [];

        private PdfMerge()
        {
        }

        /// <summary>An empty merge.</summary>
        public static PdfMerge Create() => new();

        internal IReadOnlyList<Part> Parts => _parts;
        internal IReadOnlyList<PdfLayer> UnderlaysValue => _underlays;
        internal IReadOnlyList<PdfLayer> OverlaysValue => _overlays;
        internal DocumentMetadata? MetadataValue { get; private set; }
        internal PdfEncryption? EncryptionValue { get; private set; }
        internal bool KeepAnnotationsValue { get; private set; } = true;
        internal bool KeepOutlinesValue { get; private set; } = true;
        internal PdfFormFields FormFieldsValue { get; private set; } = PdfFormFields.Flatten;

        /// <summary>Appends all pages of a LitoPDF document, optionally under a top-level bookmark of the given title.</summary>
        public PdfMerge Add(IDocument document, string? bookmark = null) => Add(PdfSource.FromDocument(document), null, bookmark);

        /// <summary>Appends the selected pages (default: all) of a PDF, optionally under a top-level bookmark of the given title.</summary>
        public PdfMerge Add(PdfSource source, PageSelection? pages = null, string? bookmark = null)
        {
            ArgumentNullException.ThrowIfNull(source);
            _parts.Add(new Part(source, pages ?? PageSelection.All, string.IsNullOrEmpty(bookmark) ? null : bookmark));
            return this;
        }

        /// <summary>Draws a layer under the content of the output pages (e.g. a letterhead); several layers are drawn in the order added.</summary>
        public PdfMerge Underlay(PdfLayer layer)
        {
            ArgumentNullException.ThrowIfNull(layer);
            _underlays.Add(layer);
            return this;
        }

        /// <summary>Draws a layer over the content of the output pages (e.g. a "COPY" stamp); several layers are drawn in the order added.</summary>
        public PdfMerge Overlay(PdfLayer layer)
        {
            ArgumentNullException.ThrowIfNull(layer);
            _overlays.Add(layer);
            return this;
        }

        /// <summary>
        /// The metadata of the output: title, author, subject, keywords, creator, producer, dates, language, compression and
        /// encryption. A PDF/A conformance is refused: imported pages are not checked for PDF/A.
        /// </summary>
        public PdfMerge WithMetadata(DocumentMetadata metadata)
        {
            MetadataValue = metadata;
            return this;
        }

        /// <summary>Encrypts the output with AES-256 (overrides <see cref="DocumentMetadata.Encryption"/>).</summary>
        public PdfMerge Encrypt(PdfEncryption encryption)
        {
            EncryptionValue = encryption;
            return this;
        }

        /// <summary>Whether annotations of the pages (links, comments, stamps …) are copied (default true). Form fields follow <see cref="FormFields"/>.</summary>
        public PdfMerge KeepAnnotations(bool keep = true)
        {
            KeepAnnotationsValue = keep;
            return this;
        }

        /// <summary>Whether the outlines (bookmarks) of the parts are copied (default true).</summary>
        public PdfMerge KeepOutlines(bool keep = true)
        {
            KeepOutlinesValue = keep;
            return this;
        }

        /// <summary>What happens to form fields (widget annotations) of the parts; default <see cref="PdfFormFields.Flatten"/>.</summary>
        public PdfMerge FormFields(PdfFormFields handling)
        {
            FormFieldsValue = handling;
            return this;
        }

        /// <summary>Writes the merged PDF and returns its bytes.</summary>
        public byte[] GeneratePdf()
        {
            using var stream = new MemoryStream();
            GeneratePdf(stream);
            return stream.ToArray();
        }

        /// <summary>Writes the merged PDF to a stream; returns nothing, the page count is in <see cref="GeneratePdf(Stream, out int)"/>.</summary>
        public void GeneratePdf(Stream stream) => GeneratePdf(stream, out _);

        /// <summary>Writes the merged PDF to a stream and tells the number of pages.</summary>
        public void GeneratePdf(Stream stream, out int totalPages)
        {
            ArgumentNullException.ThrowIfNull(stream);
            totalPages = PdfMergeOutput.Write(this, stream);
        }

        /// <summary>Writes the merged PDF to a file (replaced when it exists).</summary>
        public void GeneratePdf(string filePath)
        {
            var data = GeneratePdf();
            File.WriteAllBytes(filePath, data);
        }
    }

    /// <summary>What a merge does with the form fields (widget annotations) of a part.</summary>
    public enum PdfFormFields
    {
        /// <summary>Each field's current appearance is drawn into the page; the field itself is gone (default).</summary>
        Flatten,

        /// <summary>Fields and their appearance are left out.</summary>
        Drop
    }

    /// <summary>An existing PDF (file, bytes or stream) or a LitoPDF document as an input of <see cref="PdfMerge"/>.</summary>
    public sealed class PdfSource
    {
        private readonly Func<byte[]> _load;

        private PdfSource(string name, Func<byte[]> load, string? password)
        {
            Name = name;
            _load = load;
            Password = password;
        }

        /// <summary>A short name of the source for error messages (the file name, or "bytes", "stream", "document").</summary>
        public string Name { get; }

        internal string? Password { get; }

        /// <summary>A PDF file, read when the merge is generated. An encrypted file opens with the password (user or owner) or, without one, with the empty user password.</summary>
        public static PdfSource FromFile(string path, string? password = null)
        {
            ArgumentException.ThrowIfNullOrEmpty(path);
            return new PdfSource(Path.GetFileName(path), () => File.ReadAllBytes(path), password);
        }

        /// <summary>A PDF in memory.</summary>
        public static PdfSource FromBytes(byte[] data, string? password = null)
        {
            ArgumentNullException.ThrowIfNull(data);
            return new PdfSource("bytes", () => data, password);
        }

        /// <summary>A PDF read from a stream now (from its current position to the end).</summary>
        public static PdfSource FromStream(Stream stream, string? password = null)
        {
            ArgumentNullException.ThrowIfNull(stream);
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            var data = copy.ToArray();
            return new PdfSource("stream", () => data, password);
        }

        /// <summary>
        /// A LitoPDF document, generated with LitoPDF's own writer when the merge is generated (its own encryption is
        /// ignored: the merge decides about the output's protection).
        /// </summary>
        public static PdfSource FromDocument(IDocument document)
        {
            ArgumentNullException.ThrowIfNull(document);
            var title = document.GetMetadata().Title;
            return new PdfSource(string.IsNullOrEmpty(title) ? "document" : title, () => DocumentGenerator.GeneratePdfForImport(document), null);
        }

        internal PdfFileReader Open()
        {
            byte[] data;

            try
            {
                data = _load();
            }
            catch (IOException exception)
            {
                throw new PdfReadException($"The PDF '{Name}' cannot be read: {exception.Message}", exception);
            }

            try
            {
                return new PdfFileReader(data, Password);
            }
            catch (PdfReadException exception)
            {
                throw new PdfReadException($"'{Name}': {exception.Message}", exception);
            }
        }
    }

    /// <summary>Which pages (1-based) of a source a merge takes, in which order.</summary>
    public sealed class PageSelection
    {
        private readonly List<(int First, int? Last)> _ranges;

        private PageSelection(List<(int, int?)> ranges) => _ranges = ranges;

        /// <summary>Every page in order.</summary>
        public static PageSelection All { get; } = new([(1, null)]);

        /// <summary>The pages from <paramref name="first"/> to <paramref name="last"/> (both included).</summary>
        public static PageSelection Range(int first, int last)
        {
            if (first < 1 || last < first)
                throw new ArgumentOutOfRangeException(nameof(first), $"The range {first}–{last} is not valid: pages count from 1 and the last is not before the first.");

            return new PageSelection([(first, last)]);
        }

        /// <summary>The pages from <paramref name="first"/> to the end.</summary>
        public static PageSelection From(int first)
        {
            if (first < 1)
                throw new ArgumentOutOfRangeException(nameof(first), "Pages count from 1.");

            return new PageSelection([(first, null)]);
        }

        /// <summary>The listed pages in the listed order (a page may repeat).</summary>
        public static PageSelection Pages(params int[] pages)
        {
            var ranges = new List<(int, int?)>();
            foreach (var page in pages)
            {
                if (page < 1)
                    throw new ArgumentOutOfRangeException(nameof(pages), "Pages count from 1.");
                ranges.Add((page, page));
            }

            return new PageSelection(ranges);
        }

        /// <summary>A list like <c>"1-3, 5, 8-"</c>: single pages, ranges and open ranges to the end, in order.</summary>
        public static PageSelection Parse(string text)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(text);
            var ranges = new List<(int, int?)>();

            foreach (var item in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var dash = item.IndexOf('-');
                if (dash < 0)
                {
                    var page = ParsePage(item, text);
                    ranges.Add((page, page));
                    continue;
                }

                var first = ParsePage(item[..dash].Trim(), text);
                var lastText = item[(dash + 1)..].Trim();
                int? last = lastText.Length == 0 ? null : ParsePage(lastText, text);

                if (last < first)
                    throw new FormatException($"The page range '{item}' in '{text}' ends before it starts.");

                ranges.Add((first, last));
            }

            return new PageSelection(ranges);

            static int ParsePage(string value, string text) =>
                int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var page) && page >= 1
                    ? page
                    : throw new FormatException($"'{value}' in the page list '{text}' is not a page number (pages count from 1).");
        }

        /// <summary>The selected page numbers for a document of <paramref name="pageCount"/> pages; a page beyond the end is an error.</summary>
        internal List<int> Resolve(int pageCount, string sourceName)
        {
            var pages = new List<int>();

            foreach (var (first, last) in _ranges)
            {
                var end = last ?? pageCount;

                if (first > pageCount && last == null && ReferenceEquals(this, All))
                    continue;

                if (first > pageCount || end > pageCount)
                    throw new ArgumentException($"'{sourceName}' has {pageCount} page(s); the selection asks for page {Math.Max(first, end)}.");

                for (var page = first; page <= end; page++)
                    pages.Add(page);
            }

            return pages;
        }

        /// <summary>Whether the 1-based output page number is selected (open ranges have no end).</summary>
        internal bool Contains(int page)
        {
            foreach (var (first, last) in _ranges)
            {
                if (page >= first && (last == null || page <= last))
                    return true;
            }

            return false;
        }
    }

    /// <summary>Pages of a PDF drawn under (<see cref="PdfMerge.Underlay"/>) or over (<see cref="PdfMerge.Overlay"/>) the output pages.</summary>
    /// <remarks>
    /// A layer page is drawn as a Form XObject with the lower-left corner of its crop box (or media box) on the lower-left
    /// corner of the target page's box, unscaled; page rotation is not compensated, so layer and target should have the same
    /// size and orientation. An underlay is hidden where the page paints an opaque background.
    /// </remarks>
    public sealed class PdfLayer
    {
        internal enum LayerMode { Repeat, PerPage }

        private PdfLayer(PdfSource source, LayerMode mode, int page, PageSelection? pages)
        {
            Source = source;
            Mode = mode;
            Page = page;
            Pages = pages;
        }

        internal PdfSource Source { get; }
        internal LayerMode Mode { get; }
        internal int Page { get; }
        internal PageSelection? Pages { get; }

        /// <summary>The same page of the source (default the first) on every output page.</summary>
        public static PdfLayer Repeat(PdfSource source, int page = 1)
        {
            ArgumentNullException.ThrowIfNull(source);
            if (page < 1)
                throw new ArgumentOutOfRangeException(nameof(page), "Pages count from 1.");

            return new PdfLayer(source, LayerMode.Repeat, page, null);
        }

        /// <summary>Page n of the source on output page n; output pages beyond the source's last page get nothing.</summary>
        public static PdfLayer PerPage(PdfSource source)
        {
            ArgumentNullException.ThrowIfNull(source);
            return new PdfLayer(source, LayerMode.PerPage, 0, null);
        }

        /// <summary>Restricts the layer to these output pages (1-based), e.g. a letterhead on the first page only.</summary>
        public PdfLayer OnPages(PageSelection pages)
        {
            ArgumentNullException.ThrowIfNull(pages);
            return new PdfLayer(Source, Mode, Page, pages);
        }
    }
}
