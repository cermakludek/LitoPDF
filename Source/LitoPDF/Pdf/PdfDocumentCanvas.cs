using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using LitoPDF.Drawing;
using LitoPDF.Drawing.Vector;
using LitoPDF.Elements;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;
using LitoPDF.Pdf.Content;
using LitoPDF.Pdf.Fonts;
using LitoPDF.Pdf.Forms;
using LitoPDF.Pdf.Images;
using LitoPDF.Pdf.Metadata;
using LitoPDF.Pdf.Objects;
using LitoPDF.Pdf.Resources;
using LitoPDF.Pdf.Security;
using LitoPDF.Pdf.Tagging;
using SkiaSharp;

namespace LitoPDF.Pdf
{
    /// <summary>
    /// The canvas of LitoPDF's own PDF writer (docs/adr/0001-own-pdf-writer.md). It turns the drawing commands of
    /// the layout into PDF content streams and writes the document as it goes: every page (content stream, link annotations,
    /// page object) is written when it ends and not kept; images are written when first drawn; fonts, named destinations, the
    /// page tree, the catalog and the Info dictionary follow the last page.
    /// </summary>
    /// <remarks>
    /// The layout draws in a Y-down space with the origin in the top-left corner of the page (as Skia does). The canvas keeps
    /// the current transformation from that space to PDF page space (origin bottom-left) and writes final page coordinates,
    /// so the content stream needs no transformation operators for rectangles and text.
    /// </remarks>
    internal sealed class PdfDocumentCanvas : ICanvas, IRenderingCanvas, IDisposable
    {
        private readonly Stream _target;
        private readonly DocumentMetadata _metadata;
        private readonly PdfConformance _conformance;

        private PdfFileWriter? _writer;
        private PdfReference? _pagesReference;
        private readonly List<PdfReference> _pages = [];

        // the page's content stream, and the stream drawn into now: the page's, or the form XObject of the innermost layer
        // (SaveLayer, docs/adr/0006-box-appearance.md)
        private readonly ContentStreamBuilder _pageContent = new();
        private ContentStreamBuilder _content;
        private Layer? _layer;
        private int _formCount;
        private readonly List<NamedResource> _pageForms = [];

        // resources of the whole document, in order of first use (resource names follow that order)
        private readonly Dictionary<SKTypeface, FontResource> _fontsByTypeface = new(ReferenceEqualityComparer.Instance);
        private readonly List<FontResource> _fonts = [];
        private readonly Dictionary<SKImage, ImageResource> _imagesByInstance = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<string, ImageResource> _imagesByHash = new(StringComparer.Ordinal);
        private readonly Dictionary<byte, AlphaState> _alphaStates = new();
        private readonly Dictionary<string, SKColor> _colors = new(StringComparer.Ordinal);
        private readonly Dictionary<string, NamedDestination> _destinations = new(StringComparer.Ordinal);
        private readonly PdfOutline _outline = new();
        private readonly PdfForm _form = new();

        // the page being drawn
        private int _pageIndex = -1;
        private PdfReference? _pageReference;
        private Size _pageSize;
        private PdfMatrix _matrix;
        private byte _alpha;
        private readonly List<FontResource> _pageFonts = [];
        private readonly List<ImageResource> _pageImages = [];
        private readonly List<AlphaState> _pageAlphaStates = [];
        private readonly List<PdfReference> _pageWidgets = [];

        // vector drawing (docs/adr/0004-vector-drawing.md): the opacity multiplier, the saved states (Save and the canvas's
        // own q … Q around a gradient), and the patterns and soft-mask graphics states of the page
        private float _opacity;
        private readonly List<SavedState> _savedStates = [];
        private int _userSaves;
        private int _patternCount;
        private int _softMaskCount;
        private readonly List<NamedResource> _pagePatterns = [];
        private readonly List<NamedResource> _pageSoftMasks = [];
        private readonly List<(PdfDictionary Annotation, PdfReference? Reference)> _pageAnnotations = [];

        // the logical structure of a tagged PDF (Tagging/StructureTree.cs); null when the document is not tagged
        private StructureTree? _structure;
        private bool _pageHasTransparency;

        private bool _finished;

        public PdfDocumentCanvas(Stream target, DocumentMetadata metadata)
        {
            _target = target;
            _metadata = metadata;
            _content = _pageContent;

            // PDF/UA-1 (ISO 14289-1 section 7.1): the title identifies the document and is shown instead of the file name
            if (metadata.Accessibility == PdfAccessibility.PdfUA1 && string.IsNullOrWhiteSpace(metadata.Title))
                throw new InvalidOperationException("PDF/UA requires a document title: set DocumentMetadata.Title.");

            _conformance = metadata.EffectiveConformance;

            // the natural language of the content (PDF/UA-1 section 7.2, ISO 19005-2 section 6.8.4 for level A)
            if ((metadata.Accessibility == PdfAccessibility.PdfUA1 || _conformance is PdfConformance.PdfA2a or PdfConformance.PdfA3a)
                && metadata.Language == null)
            {
                throw new InvalidOperationException("PDF/UA and PDF/A level A require the language of the document: set DocumentMetadata.Language (e.g. 'cs-CZ').");
            }

            // a conflict among the caller's XMP properties fails before the first page, not after the last
            XmpPacket.GroupSchemas([.. metadata.XmpProperties ?? []]);

            // encryption: PDF/A forbids it (ISO 19005-2 section 6.1.3), so the combination fails before drawing
            if (metadata.Encryption != null && _conformance != PdfConformance.None)
                throw EncryptionWithPdfA(_conformance);

            // attachments: unique names, no PDF/A-2, PDF/A-3 for the e-invoice profiles
            EmbeddedFiles.Validate([.. metadata.Attachments ?? []], _conformance);
        }

        internal static InvalidOperationException EncryptionWithPdfA(PdfConformance conformance) => new(
            $"A PDF/A document ({conformance}) cannot be encrypted: PDF/A forbids encryption. " +
            "Set DocumentMetadata.PdfConformance to None or remove the encryption.");

        private PdfEncryptor? _encryptor;

        private PdfFileWriter Writer => _writer ?? throw new InvalidOperationException("The document has not begun.");

        /// <summary>
        /// The structure tree of a tagged document, or null. Elements open structure and artifact scopes on it while they
        /// draw (<see cref="StructureOf"/>); the canvas marks every piece of content it writes.
        /// </summary>
        internal StructureTree? Structure => _structure;

        /// <summary>The structure tree behind <paramref name="canvas"/>, when it is the own writer's canvas of a tagged document.</summary>
        internal static StructureTree? StructureOf(ICanvas canvas) => (canvas as PdfDocumentCanvas)?._structure;

        private bool PageIsOpen => _pageReference != null;

        #region IRenderingCanvas

        public void BeginDocument()
        {
            _writer?.Dispose();
            _encryptor?.Dispose();
            _encryptor = _metadata.Encryption == null ? null : new PdfEncryptor(_metadata.Encryption);
            _writer = new PdfFileWriter(_target) { Compression = _metadata.Compression, Encryptor = _encryptor };
            _writer.WriteHeader();

            // the page tree comes last, but every page names it as its parent
            _pagesReference = _writer.Reserve();

            _structure = _metadata.IsTagged
                ? new StructureTree(_writer, requireAlternativeText: _metadata.Accessibility == PdfAccessibility.PdfUA1)
                : null;
        }

        public void BeginPage(Size size)
        {
            _pageIndex++;
            _pageReference = Writer.Reserve();
            _pageSize = size;

            // the layout's Y-down space with the origin top-left → PDF page space with the origin bottom-left
            _matrix = new PdfMatrix(1, 0, 0, -1, 0, size.Height);
            _alpha = 255;
            _opacity = 1;
            _savedStates.Clear();
            _userSaves = 0;
            _pagePatterns.Clear();
            _pageSoftMasks.Clear();
            _pageForms.Clear();
            _layer = null;
            _content = _pageContent;

            _content.Reset();
            _pageFonts.Clear();
            _pageImages.Clear();
            _pageAlphaStates.Clear();
            _pageAnnotations.Clear();
            _pageWidgets.Clear();
            _structure?.BeginPage(_pageIndex, _pageReference);
            _pageHasTransparency = false;
        }

        public void EndPage()
        {
            var pageReference = _pageReference ?? throw new InvalidOperationException("There is no page to end.");
            var writer = Writer;

            if (_savedStates.Count > 0)
                throw new InvalidOperationException("A page ends with a graphics state saved by ICanvas.Save and not restored.");

            // closes the last marked-content sequence, so it must come before the content stream is written
            var structParents = _structure?.EndPage(_content);

            var contents = writer.WriteCompressedStream(new PdfDictionary(), _content.Data);

            PdfArray? annotations = null;
            if (_pageAnnotations.Count > 0)
            {
                annotations = new PdfArray();
                foreach (var (annotation, reference) in _pageAnnotations)
                {
                    if (reference == null)
                    {
                        annotations.Add(writer.WriteObject(annotation));
                    }
                    else
                    {
                        writer.WriteObject(reference, annotation);
                        annotations.Add(reference);
                    }
                }
            }

            // form field widgets after the links, in drawing order; their objects are written with the form
            if (_pageWidgets.Count > 0)
            {
                annotations ??= new PdfArray();
                foreach (var widget in _pageWidgets)
                    annotations.Add(widget);
            }

            var page = new PdfDictionary()
                .SetName("Type", "Page")
                .Set("Parent", _pagesReference)
                .Set("MediaBox", new PdfArray(0, 0, new PdfReal(_pageSize.Width), new PdfReal(_pageSize.Height)))
                .Set("Resources", BuildPageResources())
                .Set("Contents", contents)
                .Set("Annots", annotations)
                .Set("Group", _pageHasTransparency ? TransparencyGroup() : null);

            if (_structure != null)
            {
                // the parent tree entry of the page's marked content; the tab order of a page with annotations follows
                // the structure (PDF/UA-1 section 7.18.3)
                page.Set("StructParents", structParents is { } key ? new PdfInteger(key) : null);

                if (annotations != null)
                    page.SetName("Tabs", "S");
            }

            writer.WriteObject(pageReference, page);
            _pages.Add(pageReference);

            _pageReference = null;
            _content.Reset();
            _pageAnnotations.Clear();
            _pageWidgets.Clear();
        }

        private PdfDictionary BuildPageResources() =>
            BuildResources(_pageFonts, _pageImages, _pageForms, _pageAlphaStates, _pageSoftMasks, _pagePatterns);

        /// <summary>The resource dictionary of a content stream (the page's or a layer's form XObject), in order of first use.</summary>
        private static PdfDictionary BuildResources(List<FontResource> pageFonts, List<ImageResource> pageImages, List<NamedResource> pageForms,
            List<AlphaState> pageAlphaStates, List<NamedResource> pageSoftMasks, List<NamedResource> pagePatterns)
        {
            var resources = new PdfDictionary();

            if (pageFonts.Count > 0)
            {
                var fonts = new PdfDictionary();
                foreach (var font in pageFonts)
                    fonts.Set(font.Name, font.Reference);
                resources.Set("Font", fonts);
            }

            if (pageImages.Count > 0 || pageForms.Count > 0)
            {
                var images = new PdfDictionary();
                foreach (var image in pageImages)
                    images.Set(image.Name, image.Reference);
                foreach (var form in pageForms)
                    images.Set(form.Name, form.Reference);
                resources.Set("XObject", images);
            }

            if (pageAlphaStates.Count > 0 || pageSoftMasks.Count > 0)
            {
                var states = new PdfDictionary();
                foreach (var state in pageAlphaStates)
                    states.Set(state.Name, state.Reference);
                foreach (var state in pageSoftMasks)
                    states.Set(state.Name, state.Reference);
                resources.Set("ExtGState", states);
            }

            if (pagePatterns.Count > 0)
            {
                var patterns = new PdfDictionary();
                foreach (var pattern in pagePatterns)
                    patterns.Set(pattern.Name, pattern.Reference);
                resources.Set("Pattern", patterns);
            }

            return resources;
        }

        /// <summary>Stops a document that is cancelled or over its page limit: nothing more is written, the output is incomplete.</summary>
        internal void Abort()
        {
            _finished = true;
            _pageReference = null;
        }

        public void EndDocument()
        {
            // RenderPass ends the document also when drawing failed; the output is discarded then, so nothing more is
            // written (and no font embedding can hide the original exception)
            if (_finished || _writer == null || PageIsOpen)
            {
                _finished = true;
                return;
            }

            _finished = true;
            var writer = _writer;

            foreach (var font in _fonts)
                font.Write(writer, FontEmbedder.Embed(font.Typeface, font.GlyphText));

            var catalog = new PdfDictionary()
                .SetName("Type", "Catalog")
                .Set("Pages", _pagesReference);

            var info = InfoValues();
            AddConformanceEntries(catalog, info);

            if (_encryptor != null)
                catalog.Set("Extensions", PdfEncryptor.Extensions());

            var names = new PdfDictionary();
            if (_destinations.Count > 0)
                names.Set("Dests", writer.WriteObject(BuildDestinationNameTree()));

            // embedded files of the whole document: the name tree for viewers, /AF for PDF/A-3
            if (EmbeddedFiles.Write(writer, [.. _metadata.Attachments ?? []], info.CreationDate, info.ModifiedDate, tagged: _structure != null) is var (embeddedFiles, associatedFiles))
            {
                names.Set("EmbeddedFiles", writer.WriteObject(embeddedFiles));
                catalog.Set("AF", associatedFiles);
            }

            if (names.Count > 0)
                catalog.Set("Names", names);

            // document outline: the navigation pane opens with the bookmarks, the reason a document has them
            if (!_outline.IsEmpty)
                catalog.Set("Outlines", _outline.Write(writer)).SetName("PageMode", "UseOutlines");

            // interactive form: fields, widgets, the form font and the AcroForm dictionary
            if (!_form.IsEmpty)
                catalog.Set("AcroForm", _form.Write(writer));
            if (_structure != null)
                AddStructureEntries(catalog);

            var pages = new PdfDictionary()
                .SetName("Type", "Pages")
                .Set("Kids", new PdfArray(_pages))
                .Set("Count", new PdfInteger(_pages.Count));
            writer.WriteObject(_pagesReference!, pages);

            var catalogReference = writer.WriteObject(catalog);
            var infoReference = writer.WriteObject(BuildInfo(info));

            writer.Finish(catalogReference, infoReference);
        }

        /// <summary>
        /// Catalog entries of a tagged PDF (ISO 32000-1 sections 14.7.2 and 14.7.1, table 321; PDF/UA-1 section 7.1): the
        /// structure tree root, <c>/MarkInfo &lt;&lt;/Marked true&gt;&gt;</c>, and viewer preferences that show the
        /// document title instead of the file name.
        /// </summary>
        private void AddStructureEntries(PdfDictionary catalog)
        {
            catalog
                .Set("StructTreeRoot", _structure!.Write())
                .Set("MarkInfo", new PdfDictionary().Set("Marked", PdfBoolean.True))
                .Set("ViewerPreferences", new PdfDictionary().Set("DisplayDocTitle", PdfBoolean.True));
        }

        /// <summary>
        /// The Info dictionary (ISO 32000-1 section 14.3.3). Dates in the form of section 7.9.4 with the offset from UTC
        /// (<see cref="PdfDate"/>), so the same metadata gives the same bytes on every machine.
        /// </summary>
        private static PdfDictionary BuildInfo(XmpPacket.Values info)
        {
            return new PdfDictionary()
                .Set("Title", Text(info.Title))
                .Set("Author", Text(info.Author))
                .Set("Subject", Text(info.Subject))
                .Set("Keywords", Text(info.Keywords))
                .Set("Creator", Text(info.Creator))
                .Set("Producer", Text(info.Producer))
                .Set("CreationDate", Text(PdfDate.Format(info.CreationDate)))
                .Set("ModDate", Text(PdfDate.Format(info.ModifiedDate)));

            static PdfString? Text(string? value) => string.IsNullOrEmpty(value) ? null : PdfString.FromText(value);
        }

        /// <summary>The metadata as written to both the Info dictionary and the XMP packet, so the two are always equal.</summary>
        private XmpPacket.Values InfoValues() => new(
            Title: XmpPacket.CleanText(_metadata.Title),
            Author: XmpPacket.CleanText(_metadata.Author),
            Subject: XmpPacket.CleanText(_metadata.Subject),
            Keywords: XmpPacket.CleanText(_metadata.Keywords),
            Creator: XmpPacket.CleanText(_metadata.Creator),
            Producer: XmpPacket.CleanText(_metadata.Producer) ?? "LitoPDF",
            CreationDate: PdfDate.ToDateTimeOffset(_metadata.CreationDate),
            ModifiedDate: PdfDate.ToDateTimeOffset(_metadata.ModifiedDate),
            Language: _metadata.Language,
            Conformance: _conformance,
            Properties: [.. _metadata.XmpProperties ?? []],
            PdfUA1: _metadata.Accessibility == PdfAccessibility.PdfUA1);

        /// <summary>
        /// Document-level entries of the catalog: the natural language (<c>/Lang</c>, 14.9.2) whenever it is given; the
        /// XMP metadata stream (section 14.3.2; not compressed, as PDF/A practice expects) only when something requires
        /// it: a PDF/A level (ISO 19005-2 6.6.2.1), PDF/UA-1 (ISO 14289-1 section 5, the <c>pdfuaid</c> identification) or
        /// XMP properties of the caller; the sRGB output intent (14.11.5; ISO 19005-2 6.2.3) only with a PDF/A level.
        /// Any other document describes itself by the Info dictionary alone, as ISO 32000-1 allows: a packet that only
        /// repeats the Info entries adds about 3 kB and nothing a reader needs.
        /// </summary>
        private void AddConformanceEntries(PdfDictionary catalog, XmpPacket.Values info)
        {
            var writer = Writer;

            if (NeedsXmp(info))
            {
                var metadata = writer.WriteStream(
                    new PdfDictionary().SetName("Type", "Metadata").SetName("Subtype", "XML"),
                    XmpPacket.Build(info));

                catalog.Set("Metadata", metadata);
            }

            if (info.Conformance != PdfConformance.None)
                catalog.Set("OutputIntents", new PdfArray(OutputIntent.Write(writer)));

            catalog.Set("Lang", info.Language == null ? null : PdfString.FromText(info.Language));
        }

        /// <summary>Whether the document gets an XMP metadata stream (see <see cref="AddConformanceEntries"/>).</summary>
        internal static bool NeedsXmp(XmpPacket.Values info) =>
            info.Conformance != PdfConformance.None || info.PdfUA1 || info.Properties.Count > 0;

        /// <summary>
        /// The page group of a page that uses transparency (constant alpha or a soft mask; ISO 32000-1 section 11.6.6 and
        /// 11.4.7): the blending colour space DeviceRGB, as ISO 19005-2 section 6.2.10 asks for.
        /// </summary>
        private static PdfDictionary TransparencyGroup() => new PdfDictionary()
            .SetName("Type", "Group")
            .SetName("S", "Transparency")
            .SetName("CS", "DeviceRGB");

        /// <summary>
        /// The name tree of named destinations (sections 7.9.6 and 12.3.2.3): one root node whose keys are sorted by their
        /// bytes, as the name tree requires.
        /// </summary>
        private PdfDictionary BuildDestinationNameTree()
        {
            var names = new PdfArray();

            foreach (var (key, destination) in _destinations
                         .Select(x => (Key: Encoding.UTF8.GetBytes(x.Key), x.Value))
                         .OrderBy(x => x.Key, ByteArrayComparer.Instance))
            {
                names.Add(new PdfString(key));
                names.Add(new PdfArray(destination.Page, new PdfName("XYZ"), new PdfReal(destination.X), new PdfReal(destination.Y), PdfNull.Instance));
            }

            return new PdfDictionary().Set("Names", names);
        }

        #endregion

        #region Transformations

        public void Translate(Position vector)
        {
            _matrix = PdfMatrix.Translation(vector.X, vector.Y).Then(_matrix);
        }

        public void Rotate(float angle)
        {
            _matrix = PdfMatrix.Rotation(angle).Then(_matrix);
        }

        public void Scale(float scaleX, float scaleY)
        {
            _matrix = PdfMatrix.Scaling(scaleX, scaleY).Then(_matrix);
        }

        #endregion

        #region Drawing

        public void DrawRectangle(Position vector, Size size, string color)
        {
            if (size.Width < Size.Epsilon || size.Height < Size.Epsilon)
                return;

            var skColor = ParseColor(color);
            var alpha = EffectiveAlpha(skColor.Alpha);

            // a fully transparent fill paints nothing
            if (alpha == 0)
                return;

            _structure?.MarkContent(_content, ContentKind.Shape);
            SetAlpha(alpha);
            _content.SetFillColor(Rgb(skColor));

            var m = _matrix;

            if (m.IsAxisAligned)
            {
                var (x1, y1) = m.Transform(vector.X, vector.Y);
                var (x2, y2) = m.Transform(vector.X + size.Width, vector.Y + size.Height);
                _content.FillRectangle(x1, y1, x2, y2);
            }
            else
            {
                _content.FillQuadrilateral(
                    m.Transform(vector.X, vector.Y),
                    m.Transform(vector.X + size.Width, vector.Y),
                    m.Transform(vector.X + size.Width, vector.Y + size.Height),
                    m.Transform(vector.X, vector.Y + size.Height));
            }
        }

        public void DrawStrokedRectangle(Position vector, Size size, float lineWidth, string color)
        {
            if (size.Width < Size.Epsilon || size.Height < Size.Epsilon || lineWidth < Size.Epsilon)
                return;

            var m = _matrix;

            // the line width is a length in page space: exact only when the transformation scales every direction alike
            // (translation, rotation, uniform scaling); otherwise the outline is drawn as the four bars it stands for
            if (!m.IsConformal)
            {
                var half = lineWidth / 2;
                DrawRectangle(new Position(vector.X - half, vector.Y - half), new Size(size.Width + lineWidth, lineWidth), color);
                DrawRectangle(new Position(vector.X - half, vector.Y - half), new Size(lineWidth, size.Height + lineWidth), color);
                DrawRectangle(new Position(vector.X - half, vector.Y + size.Height - half), new Size(size.Width + lineWidth, lineWidth), color);
                DrawRectangle(new Position(vector.X + size.Width - half, vector.Y - half), new Size(lineWidth, size.Height + lineWidth), color);
                return;
            }

            var skColor = ParseColor(color);
            var alpha = EffectiveAlpha(skColor.Alpha);

            if (alpha == 0)
                return;

            _structure?.MarkContent(_content, ContentKind.Shape);
            SetAlpha(alpha);
            _content.SetStrokeColor(Rgb(skColor));
            _content.SetLineWidth(lineWidth * m.LengthScale);

            // square corners and a solid line, whatever a vector path stroked before (no operator while they are the defaults)
            ResetStrokeStyle();

            if (m.IsAxisAligned)
            {
                var (x1, y1) = m.Transform(vector.X, vector.Y);
                var (x2, y2) = m.Transform(vector.X + size.Width, vector.Y + size.Height);
                _content.StrokeRectangle(x1, y1, x2, y2);
            }
            else
            {
                _content.StrokeQuadrilateral(
                    m.Transform(vector.X, vector.Y),
                    m.Transform(vector.X + size.Width, vector.Y),
                    m.Transform(vector.X + size.Width, vector.Y + size.Height),
                    m.Transform(vector.X, vector.Y + size.Height));
            }
        }

        // The properties of the Skia font of the last glyph run: each is a native call, and consecutive runs mostly share
        // their font (a table column, a paragraph).
        private SKFont? _lastRunFont;
        private double _lastRunSize, _lastRunScaleX, _lastRunSkew;
        private bool _lastRunEmbolden;
        private SKTypeface? _lastRunTypeface;

        public void DrawText(GlyphRun glyphRun, Position position, TextStyle style, DocumentSpecificFontManager fontManager)
        {
            var skFont = glyphRun.Font;

            if (!ReferenceEquals(skFont, _lastRunFont))
            {
                var typeface = skFont.Typeface ?? throw new InvalidOperationException("The glyph run has no typeface.");
                _lastRunSize = skFont.Size;
                _lastRunScaleX = skFont.ScaleX;
                _lastRunSkew = skFont.SkewX;
                _lastRunEmbolden = skFont.Embolden;
                _lastRunTypeface = typeface;
                _lastRunFont = skFont;
            }

            var size = _lastRunSize;

            if (glyphRun.Count == 0 || size <= 0)
                return;

            // the global text style, applied before rendering, always sets the colour (as in DocumentSpecificFontManager.ToPaint)
            var color = ParseColor(style.Color ?? Colors.Black);
            var font = GetFont(_lastRunTypeface!);

            // only text with its own OpenType features asks whether every glyph keeps its characters (see below)
            var checkMapping = style.FontFeatures != null;
            var unmapped = false;

            for (var i = 0; i < glyphRun.Count; i++)
                unmapped |= !font.Use(glyphRun.Glyphs[i], glyphRun.ShownCharactersOf(i), checkMapping);

            var alpha = EffectiveAlpha(color.Alpha);

            if (alpha == 0)
                return;

            _structure?.MarkContent(_content, ContentKind.Text);

            // One replacement text (/ActualText, ISO 32000-1 section 14.9.4) per run, which text extraction reads instead of
            // the glyphs, for these reasons (never nested: one marked-content span covers all of them):
            // - a right-to-left run: its characters in logical order, so copied and searched text reads as stored in every
            //   extractor (by position or by content order, also when a mirrored glyph, e.g. ')' drawn for '(', has the
            //   ToUnicode text of another use);
            // - a glyph that stands for other characters elsewhere in the document has the wrong ToUnicode entry here. Only
            //   text with its own OpenType features can produce such a glyph (small capitals of both cases, say);
            // - a line that ends with the hyphen of a soft hyphen or a hyphenation point: the hyphen is not text, but its
            //   glyph has the ToUnicode text "-" wherever the document also draws a real hyphen-minus.
            // Other text keeps its bytes.
            var actualText = glyphRun.IsRightToLeft || unmapped || glyphRun.EndsWithBreakHyphen ? glyphRun.LogicalText() : null;

            if (actualText != null)
                _content.BeginActualText(actualText);

            SetAlpha(alpha);
            var rgb = Rgb(color);
            _content.SetFillColor(rgb);

            if (_lastRunEmbolden)
            {
                // Skia's fake bold strokes the outline together with filling it, with a stroke width of the text size times a
                // factor interpolated between 1/24 (9 pt and below) and 1/32 (36 pt and above); PDF does the same with
                // rendering mode 2 (fill, then stroke). The line width is in page space, so the current scale applies.
                _content.SetStrokeColor(rgb);
                _content.SetLineWidth(FakeBoldStrokeWidth(size) * _matrix.LengthScale);
                ResetStrokeStyle();
                _content.SetTextRenderMode(2);
            }
            else
            {
                _content.SetTextRenderMode(0);
            }

            var scaleX = _lastRunScaleX;
            var skew = _lastRunSkew;

            _content.BeginText();
            _content.SetFont(font.NameBytes, size);
            _content.SetHorizontalScaling(scaleX * 100);

            // text space units per 1/1000 of the advance: Tfs × Th / 1000
            var unit = size * scaleX / 1000;
            var advances = font.Advances;

            double pen = 0;
            double baseline = double.NaN;

            for (var i = 0; i < glyphRun.Count; i++)
            {
                var glyph = glyphRun.Glyphs[i];
                var x = position.X + (double)glyphRun.Positions[i].X;
                var y = position.Y + (double)glyphRun.Positions[i].Y;

                if (y != baseline)
                {
                    // a new line matrix: the glyph space of Skia (size, horizontal scale and skew, Y down) at the glyph
                    // origin, flipped to text space (Y up) and followed by the current transformation
                    _content.SetTextMatrix(new PdfMatrix(1, 0, -skew, -1, x, y).Then(_matrix));
                    baseline = y;
                    pen = x;
                }
                else
                {
                    var adjustment = Math.Round((pen - x) / unit, ContentStreamBuilder.AdjustmentDecimals);

                    if (adjustment != 0)
                    {
                        _content.Adjust(adjustment);
                        pen -= adjustment * unit;
                    }
                }

                _content.ShowGlyph(glyph);
                pen += advances[glyph] * unit;
            }

            _content.EndText();

            if (actualText != null)
                _content.EndMarkedContent();
        }

        /// <summary>Stroke width of Skia's fake bold for a text size (SkScalerContext: 1/24 at 9 and below, 1/32 at 36 and above).</summary>
        internal static double FakeBoldStrokeWidth(double textSize)
        {
            const double smallSize = 9, largeSize = 36, smallRatio = 1.0 / 24, largeRatio = 1.0 / 32;

            var ratio = textSize <= smallSize ? smallRatio
                : textSize >= largeSize ? largeRatio
                : smallRatio + (largeRatio - smallRatio) * (textSize - smallSize) / (largeSize - smallSize);

            return textSize * ratio;
        }

        public void DrawImage(SKImage image, Position position, Size size)
        {
            DrawImage(image, position, size, rememberInstance: true);
        }

        private void DrawImage(SKImage image, Position position, Size size, bool rememberInstance)
        {
            if (size.Width < Size.Epsilon || size.Height < Size.Epsilon)
                return;

            // an image under opacity 0 paints nothing
            var alpha = EffectiveAlpha(255);
            if (alpha == 0)
                return;

            var resource = GetImage(image, rememberInstance);

            if (_layer != null)
            {
                _layer.Resources.Use(resource);
            }
            else if (resource.LastPage != _pageIndex)
            {
                resource.LastPage = _pageIndex;
                _pageImages.Add(resource);
            }

            _pageHasTransparency |= resource.HasSoftMask;

            // the image space unit square with its first row at the top → the rectangle in the layout's Y-down space
            var placement = new PdfMatrix(size.Width, 0, 0, -size.Height, position.X, position.Y + size.Height);

            _structure?.MarkContent(_content, ContentKind.Image);
            SetAlpha(alpha);
            _content.DrawXObject(resource.NameBytes, placement.Then(_matrix));
        }

        /// <summary>
        /// Draws the free drawing of a <see cref="Elements.Canvas"/> element: the handler draws with SkiaSharp into a raster
        /// surface of the available space at <see cref="DocumentMetadata.RasterDpi"/>, which is embedded as an image.
        /// </summary>
        internal void DrawRasterized(DrawOnCanvas handler, Size availableSpace)
        {
            var scale = _metadata.RasterDpi / (double)PageSizes.PointsPerInch;
            var width = (int)Math.Ceiling(availableSpace.Width * scale);
            var height = (int)Math.Ceiling(availableSpace.Height * scale);

            if (width <= 0 || height <= 0)
                return;

            using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul))
                ?? throw new InvalidOperationException($"Cannot create a raster surface of {width} × {height} pixels.");

            surface.Canvas.Clear(SKColors.Transparent);
            surface.Canvas.Scale((float)scale);
            handler(surface.Canvas, availableSpace);
            surface.Canvas.Flush();

            using var image = surface.Snapshot();
            DrawImage(image, Position.Zero, availableSpace, rememberInstance: false);
        }

        #endregion

        #region Vector drawing

        /// <summary>
        /// Saves the graphics state (<c>q</c>) with the transformation, the opacity and the constant alpha in use. In a tagged
        /// document the open marked-content sequence ends first, so sequences never cross a <c>q</c> or <c>Q</c>.
        /// </summary>
        public void Save()
        {
            _structure?.EndSequence(_content);
            PushState();
            _userSaves++;
        }

        public void Restore()
        {
            if (_userSaves == 0)
                throw new InvalidOperationException("ICanvas.Restore without a matching Save.");

            _structure?.EndSequence(_content);

            if (_savedStates[^1].Layer is { } layer)
                EndLayer(layer);
            else
                PopState();

            _userSaves--;
        }

        private void PushState()
        {
            _savedStates.Add(new SavedState(_matrix, _alpha, _opacity, null));
            _content.SaveState();
        }

        /// <summary>
        /// Starts a layer (docs/adr/0006-box-appearance.md): the following content goes into the content stream of a form
        /// XObject that is an isolated transparency group (ISO 32000-1 sections 8.10 and 11.6.6), painted by the matching
        /// <see cref="Restore"/> with the layer's opacity as the constant alpha. The form keeps the page's coordinates (identity
        /// matrix, bounding box = the page), so everything inside is written exactly as on the page; alpha, soft mask and blend
        /// mode start at their initial values in a group, so inside it the opacity is 1 again. In a tagged document the form's
        /// marked content keeps its structure (<see cref="StructureTree.BeginStream"/>).
        /// </summary>
        public void SaveLayer(float opacity)
        {
            _structure?.EndSequence(_content);

            var alpha = (byte)Math.Round(255 * (float.IsNaN(opacity) ? 0 : Math.Clamp(opacity, 0, 1)) * _opacity);
            var layer = new Layer(_layer, _content, Writer.Reserve(), alpha);

            _savedStates.Add(new SavedState(_matrix, _alpha, _opacity, layer));
            _userSaves++;

            layer.Content.ResetForForm();
            _content = layer.Content;
            _layer = layer;
            _alpha = 255;
            _opacity = 1;

            _structure?.BeginStream(layer.Reference);
        }

        /// <summary>Writes the form XObject of a layer and paints it in the stream it was started from: <c>q /Gn gs /Fmn Do Q</c>.</summary>
        private void EndLayer(Layer layer)
        {
            var state = _savedStates[^1];
            _savedStates.RemoveAt(_savedStates.Count - 1);

            var structParents = _structure?.EndStream(layer.Content);
            var resources = layer.Resources;

            Writer.WriteCompressedStream(layer.Reference, new PdfDictionary()
                .SetName("Type", "XObject")
                .SetName("Subtype", "Form")
                .Set("BBox", PdfArray.Reals(0, 0, _pageSize.Width, _pageSize.Height))
                .Set("Group", new PdfDictionary()
                    .SetName("Type", "Group")
                    .SetName("S", "Transparency")
                    .Set("I", PdfBoolean.True)
                    .SetName("CS", "DeviceRGB"))
                .Set("Resources", BuildResources(resources.Fonts, resources.Images, resources.Forms, resources.AlphaStates,
                    resources.SoftMasks, resources.Patterns))
                .Set("StructParents", structParents is { } key ? new PdfInteger(key) : null), layer.Content.Data);

            _content = layer.OuterContent;
            _layer = layer.Outer;
            (_matrix, _alpha, _opacity) = (state.Matrix, state.Alpha, state.Opacity);

            var form = new NamedResource(layer.Reference, "Fm" + (++_formCount).ToString(System.Globalization.CultureInfo.InvariantCulture));
            (_layer?.Resources.Forms ?? _pageForms).Add(form);

            // the group is composited by the transparency rules even at full opacity: the page gets its group (PDF/A)
            _pageHasTransparency = true;

            PushState();
            SetAlpha(layer.Alpha);
            _content.PaintXObject(form.NameBytes);
            PopState();
        }

        private void PopState()
        {
            var state = _savedStates[^1];
            _savedStates.RemoveAt(_savedStates.Count - 1);
            _content.RestoreState();
            (_matrix, _alpha, _opacity) = (state.Matrix, state.Alpha, state.Opacity);
        }

        public void Transform(SKMatrix matrix)
        {
            if (matrix.Persp0 != 0 || matrix.Persp1 != 0 || matrix.Persp2 != 1)
                throw new ArgumentException("A perspective transformation cannot be drawn in PDF.", nameof(matrix));

            _matrix = PdfMatrix.FromSkia(matrix).Then(_matrix);
        }

        public void MultiplyOpacity(float opacity)
        {
            _opacity *= float.IsNaN(opacity) ? 0 : Math.Clamp(opacity, 0, 1);
        }

        /// <summary>The alpha of a colour under the current opacity; unchanged at full opacity, so plain documents keep their bytes.</summary>
        private byte EffectiveAlpha(byte alpha) => _opacity >= 1 ? alpha : (byte)Math.Round(alpha * _opacity);

        /// <summary>
        /// Clips by a path written in page coordinates (<c>W n</c> / <c>W* n</c>). In a tagged document the clip is marked like a
        /// shape (an artifact, or part of the figure it belongs to), so no operator stands outside marked content. An empty path
        /// clips everything away.
        /// </summary>
        public void ClipPath(VectorPath path, FillRule rule)
        {
            _structure?.MarkContent(_content, ContentKind.Shape);
            _content.AppendPath(path.IsEmpty ? new VectorPath().AddRectangle(0, 0, 0, 0) : path, _matrix);
            _content.ClipPath(rule == FillRule.EvenOdd);
        }

        public void FillPath(VectorPath path, VectorPaint paint, FillRule rule)
        {
            if (path.IsEmpty)
                return;

            var evenOdd = rule == FillRule.EvenOdd;

            switch (paint)
            {
                case SolidPaint solid:
                {
                    var alpha = EffectiveAlpha(solid.Color.Alpha);
                    if (alpha == 0)
                        return;

                    _structure?.MarkContent(_content, ContentKind.Shape);
                    SetAlpha(alpha);
                    _content.SetFillColor(Rgb(solid.Color));
                    _content.AppendPath(path, _matrix);
                    _content.FillPath(evenOdd);
                    return;
                }

                case GradientPaint gradient:
                    DrawGradient(path, gradient, stroke: null, evenOdd);
                    return;

                default:
                    throw new NotSupportedException($"Unknown paint {paint.GetType().Name}.");
            }
        }

        public void StrokePath(VectorPath path, VectorPaint paint, StrokeStyle stroke)
        {
            if (path.IsEmpty || !(stroke.Width > 0))
                return;

            switch (paint)
            {
                case SolidPaint solid:
                {
                    var alpha = EffectiveAlpha(solid.Color.Alpha);
                    if (alpha == 0)
                        return;

                    _structure?.MarkContent(_content, ContentKind.Shape);
                    SetAlpha(alpha);
                    _content.SetStrokeColor(Rgb(solid.Color));
                    WriteStroke(path, stroke);
                    return;
                }

                case GradientPaint gradient:
                    DrawGradient(path, gradient, stroke, evenOdd: false);
                    return;

                default:
                    throw new NotSupportedException($"Unknown paint {paint.GetType().Name}.");
            }
        }

        /// <summary>
        /// Sets the stroke parameters and strokes the path. The parameters are lengths of the current space: when the
        /// transformation scales every direction alike, the path is written in page coordinates with the lengths scaled;
        /// otherwise (unequal scaling, skew) the transformation goes into the stream (<c>q … cm … S Q</c>), so the line is
        /// distorted as the space is.
        /// </summary>
        private void WriteStroke(VectorPath path, StrokeStyle stroke)
        {
            var m = _matrix;

            if (m.IsConformal)
            {
                ApplyStrokeStyle(stroke, m.LengthScale);
                _content.AppendPath(path, m);
                _content.StrokePath();
                return;
            }

            PushState();
            _content.ConcatMatrix(m);
            ApplyStrokeStyle(stroke, 1);
            _content.AppendPath(path, PdfMatrix.Identity);
            _content.StrokePath();
            PopState();
        }

        private void ApplyStrokeStyle(StrokeStyle stroke, double scale)
        {
            _content.SetLineWidth(stroke.Width * scale);
            _content.SetLineCap((int)stroke.Cap);
            _content.SetLineJoin((int)stroke.Join);
            _content.SetMiterLimit(Math.Max(1, stroke.MiterLimit));

            if (stroke.HasDash)
            {
                var dash = new double[stroke.Dash!.Count];
                for (var i = 0; i < dash.Length; i++)
                    dash[i] = stroke.Dash[i] * scale;
                _content.SetDash(dash, stroke.DashOffset * scale);
            }
            else
            {
                _content.SetDash(null, 0);
            }
        }

        /// <summary>
        /// The stroke parameters the layout's own strokes (borders, fake bold) rely on: the initial values of a content stream
        /// (butt caps, miter joins, miter limit 10, solid). No operator is written while they are in effect.
        /// </summary>
        private void ResetStrokeStyle()
        {
            _content.SetLineCap(0);
            _content.SetLineJoin(0);
            _content.SetMiterLimit(10);
            _content.SetDash(null, 0);
        }

        /// <summary>
        /// Fills or strokes a path with a gradient: a shading pattern (section 8.7.3.3) as the colour, whose pattern matrix maps
        /// the gradient's space to the page; a gradient with translucent stops adds a luminosity soft mask (section 11.6.5.2)
        /// that paints the alpha of the stops as a DeviceGray shading of the same geometry; the opacity is the constant alpha of
        /// the same graphics state. Everything happens inside <c>q … Q</c>, so the colour space, the pattern and the soft mask
        /// end with the path.
        /// </summary>
        private void DrawGradient(VectorPath path, GradientPaint gradient, StrokeStyle? stroke, bool evenOdd)
        {
            var stops = gradient.NormalizedStops();
            var alpha = EffectiveAlpha(255);

            if (stops.Length == 0 || alpha == 0)
                return;

            var gradientToPage = (gradient.Transform is { } transform ? PdfMatrix.FromSkia(transform) : PdfMatrix.Identity).Then(_matrix);

            if (!gradientToPage.TryInvert(out var pageToGradient))
                return;

            // a gradient without extent (equal points, or equal circles) paints its last colour, as SVG specifies
            if (IsDegenerate(gradient))
            {
                if (gradient.Spread == GradientSpread.None)
                    return;

                var last = stops[^1].Color;
                if (stroke == null)
                    FillPath(path, new SolidPaint(last), evenOdd ? FillRule.EvenOdd : FillRule.NonZero);
                else
                    StrokePath(path, new SolidPaint(last), stroke);
                return;
            }

            // the painted area in page coordinates (control-point hull, widened by the stroke) and in the gradient's space
            var bounds = path.ControlBounds;
            if (stroke != null)
            {
                var margin = stroke.Width * Math.Max(1, stroke.MiterLimit);
                bounds.Inflate(margin, margin);
            }

            var (left, bottom, right, top) = _matrix.TransformBounds(bounds.Left, bounds.Top, bounds.Width, bounds.Height);
            ReadOnlySpan<(double X, double Y)> corners =
            [
                pageToGradient.Transform(left, bottom), pageToGradient.Transform(right, bottom),
                pageToGradient.Transform(right, top), pageToGradient.Transform(left, top)
            ];

            var writer = Writer;
            var colorShading = GradientShading.Build(writer, gradient, stops, alpha: false, corners);
            if (colorShading == null)
                return;

            var pattern = AddPagePattern(writer.WriteObject(new PdfDictionary()
                .SetName("Type", "Pattern")
                .Set("PatternType", new PdfInteger(2))
                .Set("Shading", colorShading)
                .Set("Matrix", MatrixArray(gradientToPage))));

            _structure?.MarkContent(_content, ContentKind.Shape);
            PushState();

            if (gradient.IsOpaque)
            {
                SetAlpha(alpha);
            }
            else
            {
                var alphaShading = GradientShading.Build(writer, gradient, stops, alpha: true, corners)!;
                _content.SetGraphicsState(AddSoftMask(alphaShading, gradientToPage, alpha, (left, bottom, right, top)));
            }

            if (stroke == null)
            {
                _content.SetFillPattern(pattern);
                _content.AppendPath(path, _matrix);
                _content.FillPath(evenOdd);
            }
            else
            {
                _content.SetStrokePattern(pattern);
                WriteStroke(path, stroke);
            }

            PopState();
        }

        /// <summary>
        /// A soft shadow (docs/adr/0006-box-appearance.md): the blurred coverage of the path is rasterised by Skia in page space
        /// (<see cref="BlurMask"/>) and written as a DeviceGray image; a luminosity soft mask paints that image, and a rectangle
        /// over the image's area is filled with the colour through it, inside <c>q … Q</c>. The colour stays a vector colour; only
        /// the blur's falloff is a raster, which has no sharp edges to lose. The image is never interpolated (PDF/A forbids
        /// <c>/Interpolate</c>), so it is fine enough for the smooth ramp to show no steps.
        /// </summary>
        public void FillBlurredPath(VectorPath path, SKColor color, float sigma)
        {
            if (path.IsEmpty)
                return;

            if (!(sigma > BlurredFill.MinimumSigma))
            {
                FillPath(path, new SolidPaint(color), FillRule.NonZero);
                return;
            }

            var alpha = EffectiveAlpha(color.Alpha);
            if (alpha == 0)
                return;

            if (BlurMask.Rasterize(path, _matrix, sigma) is not { } mask)
                return;

            // compressed, the rows go through the PNG Paeth predictor first (the smooth ramp then takes about half the bytes)
            var writer = Writer;
            var predicted = writer.Compression != PdfCompression.None;
            var image = writer.WriteCompressedStream(new PdfDictionary()
                .SetName("Type", "XObject")
                .SetName("Subtype", "Image")
                .Set("Width", new PdfInteger(mask.Width))
                .Set("Height", new PdfInteger(mask.Height))
                .SetName("ColorSpace", "DeviceGray")
                .Set("BitsPerComponent", new PdfInteger(8))
                .Set("DecodeParms", predicted
                    ? new PdfDictionary()
                        .Set("Predictor", new PdfInteger(15))
                        .Set("Colors", new PdfInteger(1))
                        .Set("BitsPerComponent", new PdfInteger(8))
                        .Set("Columns", new PdfInteger(mask.Width))
                    : null), predicted ? mask.WithPngPredictor() : mask.Alpha);

            var content = new PdfByteBuffer(128);
            content.Append("q ");
            AppendMatrix(content, new PdfMatrix(mask.Right - mask.Left, 0, 0, mask.Top - mask.Bottom, mask.Left, mask.Bottom));
            content.Append(" cm /Im1 Do Q\n");

            var state = AddSoftMask(content.Span, new PdfDictionary().Set("XObject", new PdfDictionary().Set("Im1", image)), alpha,
                (mask.Left, mask.Bottom, mask.Right, mask.Top));

            _structure?.MarkContent(_content, ContentKind.Shape);
            PushState();
            _content.SetGraphicsState(state);
            _content.SetFillColor(Rgb(color));
            _content.FillRectangle(mask.Left, mask.Bottom, mask.Right, mask.Top);
            PopState();
        }

        private static bool IsDegenerate(GradientPaint gradient) => gradient switch
        {
            LinearGradientPaint linear => linear.Start == linear.End,
            RadialGradientPaint radial => radial.StartCenter == radial.EndCenter && radial.StartRadius == radial.EndRadius,
            _ => false
        };

        private byte[] AddPagePattern(PdfReference reference)
        {
            var resource = new NamedResource(reference, "P" + (++_patternCount).ToString(System.Globalization.CultureInfo.InvariantCulture));
            (_layer?.Resources.Patterns ?? _pagePatterns).Add(resource);
            return resource.NameBytes;
        }

        /// <summary>
        /// A graphics state with a luminosity soft mask (ISO 32000-1 section 11.6.5.2, table 144) and the constant alpha: the
        /// mask is a transparency group (DeviceGray) over the painted area that paints the alpha shading; outside the area and
        /// where the shading does not extend, the group's black backdrop makes the mask 0. The mask's space is the page, the
        /// space in effect when the state is set. The page gets its transparency group.
        /// </summary>
        private byte[] AddSoftMask(PdfDictionary alphaShading, PdfMatrix gradientToPage, byte alpha,
            (double Left, double Bottom, double Right, double Top) area)
        {
            var content = new PdfByteBuffer(128);
            content.Append("q ");
            AppendMatrix(content, gradientToPage);
            content.Append(" cm /Sh1 sh Q\n");

            return AddSoftMask(content.Span, new PdfDictionary().Set("Shading", new PdfDictionary().Set("Sh1", alphaShading)), alpha, area);
        }

        /// <summary>
        /// A graphics state with a luminosity soft mask whose group (DeviceGray, over <paramref name="area"/> in page space)
        /// paints <paramref name="maskContent"/> with <paramref name="maskResources"/>, and the constant alpha.
        /// </summary>
        private byte[] AddSoftMask(ReadOnlySpan<byte> maskContent, PdfDictionary maskResources, byte alpha,
            (double Left, double Bottom, double Right, double Top) area)
        {
            var writer = Writer;

            var group = writer.WriteCompressedStream(new PdfDictionary()
                .SetName("Type", "XObject")
                .SetName("Subtype", "Form")
                .Set("BBox", PdfArray.Reals(area.Left, area.Bottom, area.Right, area.Top))
                .Set("Group", new PdfDictionary()
                    .SetName("Type", "Group")
                    .SetName("S", "Transparency")
                    .SetName("CS", "DeviceGray"))
                .Set("Resources", maskResources), maskContent);

            var value = new PdfReal(alpha / 255.0, 4);
            var state = writer.WriteObject(new PdfDictionary()
                .SetName("Type", "ExtGState")
                .Set("SMask", new PdfDictionary()
                    .SetName("Type", "Mask")
                    .SetName("S", "Luminosity")
                    .Set("G", group))
                .Set("ca", value)
                .Set("CA", value));

            var resource = new NamedResource(state, "M" + (++_softMaskCount).ToString(System.Globalization.CultureInfo.InvariantCulture));
            (_layer?.Resources.SoftMasks ?? _pageSoftMasks).Add(resource);
            _pageHasTransparency = true;
            return resource.NameBytes;
        }

        private static PdfArray MatrixArray(PdfMatrix m) => new(
            new PdfReal(m.A, ContentStreamBuilder.MatrixDecimals), new PdfReal(m.B, ContentStreamBuilder.MatrixDecimals),
            new PdfReal(m.C, ContentStreamBuilder.MatrixDecimals), new PdfReal(m.D, ContentStreamBuilder.MatrixDecimals),
            new PdfReal(m.E, ContentStreamBuilder.CoordinateDecimals), new PdfReal(m.F, ContentStreamBuilder.CoordinateDecimals));

        private static void AppendMatrix(PdfByteBuffer buffer, PdfMatrix m) => buffer
            .AppendReal(m.A, ContentStreamBuilder.MatrixDecimals).Space()
            .AppendReal(m.B, ContentStreamBuilder.MatrixDecimals).Space()
            .AppendReal(m.C, ContentStreamBuilder.MatrixDecimals).Space()
            .AppendReal(m.D, ContentStreamBuilder.MatrixDecimals).Space()
            .AppendReal(m.E, ContentStreamBuilder.CoordinateDecimals).Space()
            .AppendReal(m.F, ContentStreamBuilder.CoordinateDecimals);

        /// <summary>A state saved by <see cref="Save"/>, <see cref="SaveLayer"/> (with its <paramref name="Layer"/>) or the canvas itself.</summary>
        private readonly record struct SavedState(PdfMatrix Matrix, byte Alpha, float Opacity, Layer? Layer);

        /// <summary>An open layer: its form XObject (reserved), its content stream and resources, the stream it is painted in.</summary>
        private sealed class Layer(Layer? outer, ContentStreamBuilder outerContent, PdfReference reference, byte alpha)
        {
            public Layer? Outer { get; } = outer;
            public ContentStreamBuilder OuterContent { get; } = outerContent;
            public PdfReference Reference { get; } = reference;
            public byte Alpha { get; } = alpha;
            public ContentStreamBuilder Content { get; } = new();
            public LayerResources Resources { get; } = new();
        }

        /// <summary>The resources a layer's content stream uses, each once, in order of first use.</summary>
        private sealed class LayerResources
        {
            private readonly HashSet<object> _used = new(ReferenceEqualityComparer.Instance);

            public List<FontResource> Fonts { get; } = [];
            public List<ImageResource> Images { get; } = [];
            public List<NamedResource> Forms { get; } = [];
            public List<AlphaState> AlphaStates { get; } = [];
            public List<NamedResource> SoftMasks { get; } = [];
            public List<NamedResource> Patterns { get; } = [];

            public void Use(FontResource font)
            {
                if (_used.Add(font))
                    Fonts.Add(font);
            }

            public void Use(ImageResource image)
            {
                if (_used.Add(image))
                    Images.Add(image);
            }

            public void Use(AlphaState state)
            {
                if (_used.Add(state))
                    AlphaStates.Add(state);
            }
        }

        private sealed class NamedResource(PdfReference reference, string name)
        {
            public PdfReference Reference { get; } = reference;
            public string Name { get; } = name;
            public byte[] NameBytes { get; } = Encoding.ASCII.GetBytes(name);
        }

        #endregion

        #region Links and destinations

        public void DrawHyperlink(string url, Size size)
        {
            var annotation = LinkAnnotation(size)
                .Set("A", new PdfDictionary()
                    .SetName("S", "URI")
                    .Set("URI", PdfString.FromUtf8(url)));

            AddAnnotation(annotation, url);
        }

        public void DrawSectionLink(string sectionName, Size size)
        {
            var annotation = LinkAnnotation(size)
                .Set("A", new PdfDictionary()
                    .SetName("S", "GoTo")
                    .Set("D", PdfString.FromUtf8(sectionName)));

            AddAnnotation(annotation, sectionName);
        }

        /// <summary>
        /// Adds a link annotation to the page. In a tagged document the annotation gets its object number now, because its
        /// <c>Link</c> structure element refers to it, a <c>/StructParent</c> entry, and a description in <c>/Contents</c>
        /// (PDF/UA-1 section 7.18.5): the link's text, or else <paramref name="target"/>.
        /// </summary>
        private void AddAnnotation(PdfDictionary annotation, string target)
        {
            if (_structure == null)
            {
                _pageAnnotations.Add((annotation, null));
                return;
            }

            var reference = Writer.Reserve();
            var key = _structure.AddLinkAnnotation(reference, out var description);

            annotation
                .Set("Contents", PdfString.FromText(string.IsNullOrWhiteSpace(description) ? target : description))
                .Set("StructParent", new PdfInteger(key));

            _pageAnnotations.Add((annotation, reference));
        }

        /// <summary>
        /// A link annotation (ISO 32000-1 section 12.5.6.5) over the element's rectangle at the current position, as the Skia
        /// PDF wrote it: the bounding box of the transformed rectangle and no border.
        /// </summary>
        private PdfDictionary LinkAnnotation(Size size)
        {
            var (left, bottom, right, top) = _matrix.TransformBounds(0, 0, size.Width, size.Height);

            return new PdfDictionary()
                .SetName("Type", "Annot")
                .SetName("Subtype", "Link")
                .Set("F", new PdfInteger(4))
                .Set("Rect", PdfArray.Reals(left, bottom, right, top))
                .Set("Border", new PdfArray(0, 0, 0));
        }

        public bool TryGetPageBounds(Size size, out Position topLeft, out Size boundsSize)
        {
            // PDF space (Y up) back to the layout's page space (Y down)
            var (left, bottom, right, top) = _matrix.TransformBounds(0, 0, size.Width, size.Height);
            topLeft = new Position((float)left, (float)(_pageSize.Height - top));
            boundsSize = new Size((float)(right - left), (float)(top - bottom));
            return true;
        }

        public void DrawSection(string sectionName)
        {
            var pageReference = _pageReference ?? throw new InvalidOperationException("There is no page to draw on.");

            // the first place a section is drawn is where its links lead (a section may continue on further pages)
            if (_destinations.ContainsKey(sectionName))
                return;

            var (x, y) = _matrix.Transform(0, 0);
            _destinations[sectionName] = new NamedDestination(pageReference, x, y);
        }

        /// <summary>
        /// Records an outline item at the current position (the top-left corner of the element) on the current page; headings
        /// only with <see cref="DocumentMetadata.BookmarksFromHeadings"/>. The outline is written after the last page
        /// (<see cref="PdfOutline"/>).
        /// </summary>
        public void DrawBookmark(string title, int level, bool isHeading)
        {
            if (isHeading && !_metadata.BookmarksFromHeadings)
                return;

            var pageReference = _pageReference ?? throw new InvalidOperationException("There is no page to draw on.");
            var (x, y) = _matrix.Transform(0, 0);
            _outline.Add(title, level, pageReference, x, y);
        }

        #endregion

        #region Form fields

        /// <summary>
        /// Adds a widget of a form field over the element's rectangle at the current position (the bounding box of the
        /// transformed rectangle, like a link) on the current page (<see cref="PdfForm"/>). The widget is listed in the page's
        /// <c>/Annots</c>; its dictionary is written with the form after the last page.
        /// </summary>
        public void DrawFormField(FormFieldDefinition field, Size size)
        {
            var pageReference = _pageReference ?? throw new InvalidOperationException("There is no page to draw on.");
            var (left, bottom, right, top) = _matrix.TransformBounds(0, 0, size.Width, size.Height);

            if (_structure != null && _structure.RequiresAlternativeText && string.IsNullOrWhiteSpace(field.Tooltip))
            {
                throw new InvalidOperationException(
                    $"PDF/UA requires an accessible name for every form field: give the field '{field.Name}' a tooltip " +
                    "(TextFieldOptions.Tooltip or the tooltip argument), which is written as its /TU.");
            }

            var widget = _form.AddWidget(Writer, field, pageReference, left, bottom, right, top);
            _pageWidgets.Add(widget.Reference);

            // tagged PDF: a Form structure element with the widget as its object reference; the page gets
            // /Tabs /S in EndPage, as for every page with annotations
            if (_structure != null)
                widget.Dictionary.Set("StructParent", new PdfInteger(_structure.AddWidgetAnnotation(widget.Reference)));
        }

        #endregion

        #region Resources

        private FontResource GetFont(SKTypeface typeface)
        {
            if (!_fontsByTypeface.TryGetValue(typeface, out var font))
            {
                if (_conformance != PdfConformance.None && FontLicensing.IsEmbeddingRestricted(typeface))
                {
                    throw new InvalidOperationException(
                        $"The font '{typeface.FamilyName}' does not allow embedding (OS/2 fsType: restricted licence), " +
                        "and PDF/A requires every font to be embedded. Use another font or no PDF/A conformance.");
                }

                font = new FontResource(typeface, Writer.Reserve(), "F" + (_fonts.Count + 1).ToString(System.Globalization.CultureInfo.InvariantCulture));
                _fontsByTypeface[typeface] = font;
                _fonts.Add(font);
            }

            return UseFont(font);
        }

        /// <summary>Lists a font in the resources of the current page or layer.</summary>
        private FontResource UseFont(FontResource font)
        {
            if (_layer != null)
            {
                _layer.Resources.Use(font);
            }
            else if (font.LastPage != _pageIndex)
            {
                font.LastPage = _pageIndex;
                _pageFonts.Add(font);
            }

            return font;
        }

        private ImageResource GetImage(SKImage image, bool rememberInstance)
        {
            if (_imagesByInstance.TryGetValue(image, out var known))
                return known;

            // PDF/A with the sRGB output intent allows no DeviceCMYK: a CMYK JPEG is decoded to RGB then
            // an image kept by the caller is encoded once per process; a rasterised Canvas drawing exists only now
            var encoded = rememberInstance
                ? ImageEncoder.EncodeCached(image, allowCmyk: _conformance == PdfConformance.None, _metadata.Compression)
                : ImageEncoder.Encode(image, allowCmyk: _conformance == PdfConformance.None, _metadata.Compression);

            if (!_imagesByHash.TryGetValue(encoded.Hash, out var resource))
            {
                var reference = ImageResource.Write(Writer, encoded);
                resource = new ImageResource(reference, "Im" + (_imagesByHash.Count + 1).ToString(System.Globalization.CultureInfo.InvariantCulture))
                {
                    HasSoftMask = encoded.SoftMask != null
                };
                _imagesByHash[encoded.Hash] = resource;
            }

            // an image drawn again (a logo on every page) is not encoded again
            if (rememberInstance)
                _imagesByInstance[image] = resource;

            return resource;
        }

        /// <summary>Selects the graphics state with the given constant alpha for fill and stroke (<c>/ca</c>, <c>/CA</c>, section 11.6.4.4).</summary>
        private void SetAlpha(byte alpha)
        {
            if (alpha == _alpha)
                return;

            if (!_alphaStates.TryGetValue(alpha, out var state))
            {
                var value = new PdfReal(alpha / 255.0, 4);
                var reference = Writer.WriteObject(new PdfDictionary()
                    .SetName("Type", "ExtGState")
                    .Set("ca", value)
                    .Set("CA", value));

                state = new AlphaState(reference, "G" + (_alphaStates.Count + 1).ToString(System.Globalization.CultureInfo.InvariantCulture));
                _alphaStates[alpha] = state;
            }

            if (_layer != null)
            {
                _layer.Resources.Use(state);
            }
            else if (state.LastPage != _pageIndex)
            {
                state.LastPage = _pageIndex;
                _pageAlphaStates.Add(state);
            }

            _content.SetGraphicsState(state.NameBytes);
            _alpha = alpha;
            _pageHasTransparency |= alpha < 255;
        }

        private SKColor ParseColor(string color)
        {
            if (!_colors.TryGetValue(color, out var parsed))
            {
                parsed = SKColor.Parse(color);
                _colors[color] = parsed;
            }

            return parsed;
        }

        private static uint Rgb(SKColor color) => (uint)(color.Red << 16 | color.Green << 8 | color.Blue);

        private sealed class AlphaState(PdfReference reference, string name)
        {
            public PdfReference Reference { get; } = reference;
            public string Name { get; } = name;
            public byte[] NameBytes { get; } = Encoding.ASCII.GetBytes(name);
            public int LastPage { get; set; } = -1;
        }

        private sealed record NamedDestination(PdfReference Page, double X, double Y);

        private sealed class ByteArrayComparer : IComparer<byte[]>
        {
            public static readonly ByteArrayComparer Instance = new();

            public int Compare(byte[]? x, byte[]? y) => x.AsSpan().SequenceCompareTo(y.AsSpan());
        }

        #endregion

        public void Dispose()
        {
            _writer?.Dispose();
            _writer = null;
            _encryptor?.Dispose();
            _encryptor = null;
        }
    }
}
