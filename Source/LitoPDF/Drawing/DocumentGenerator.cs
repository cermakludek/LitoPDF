using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using LitoPDF.Drawing.Exceptions;
using LitoPDF.Drawing.Proxy;
using LitoPDF.Elements;
using LitoPDF.Elements.Text;
using LitoPDF.Elements.Text.Items;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;
using HarfBuzzSharp;
using SkiaSharp;

namespace LitoPDF.Drawing
{
    static class DocumentGenerator
    {
        static DocumentGenerator()
        {
            NativeDependencyCompatibilityChecker.Test();
        }

        internal static int GeneratePdf(Stream stream, IDocument document, DocumentSettings? settings = null, CancellationToken cancellationToken = default)
        {
            CheckIfStreamIsWritable(stream);

            var metadata = document.GetMetadata();
            var resolved = ResolvedSettings.Resolve(settings ?? metadata.Settings);

            if (resolved.PdfWriter == PdfWriter.LitoPdf)
            {
                // the own writer only appends (it counts the offsets itself), so any writable stream will do: a network
                // or blob stream needs no seeking (PdfFileWriter gathers small writes for a stream not in memory)
                using var pdfCanvas = new Pdf.PdfDocumentCanvas(stream, metadata);
                return RenderDocument(pdfCanvas, document, metadata, resolved, cancellationToken);
            }

            CheckIfStreamIsSeekable(stream);

            if (metadata.Encryption != null)
                throw new NotSupportedException("The SkiaSharp PDF writer cannot encrypt; use Settings.PdfWriter = PdfWriter.LitoPdf.");

            var canvas = new PdfCanvas(stream, metadata);
            return RenderDocument(canvas, document, metadata, resolved, cancellationToken);
        }

        /// <summary>
        /// The document as a PDF of the own writer for a merge, whatever <see cref="Settings.PdfWriter"/> says;
        /// without its encryption, which only the merged output may have.
        /// </summary>
        internal static byte[] GeneratePdfForImport(IDocument document)
        {
            using var stream = new MemoryStream();
            var metadata = document.GetMetadata();
            using var pdfCanvas = new Pdf.PdfDocumentCanvas(stream, metadata.WithoutEncryption());
            RenderDocument(pdfCanvas, document, metadata, ResolvedSettings.Resolve(metadata.Settings));
            return stream.ToArray();
        }

        private static void CheckIfStreamIsWritable(Stream stream)
        {
            ArgumentNullException.ThrowIfNull(stream);

            if (!stream.CanWrite)
                throw new ArgumentException("The library requires a Stream object with the 'write' capability available (the CanWrite flag). Please consider using the MemoryStream class.");
        }

        // the SkiaSharp writers (PDF) may seek in their output
        private static void CheckIfStreamIsSeekable(Stream stream)
        {
            if (!stream.CanSeek)
                throw new ArgumentException("The SkiaSharp writers require a Stream object with the 'seek' capability available (the CanSeek flag). Please consider using the MemoryStream class, or LitoPDF's own PDF writer, which needs no seeking.");
        }

        internal static ICollection<byte[]> GenerateImages(IDocument document)
        {
            var metadata = document.GetMetadata();
            using var canvas = new ImageCanvas(metadata);
            RenderDocument(canvas, document, metadata);

            return canvas.Images;
        }

        internal static ICollection<string> GenerateSvg(IDocument document)
        {
            using var canvas = new SvgCanvas();
            RenderDocument(canvas, document, document.GetMetadata());

            return canvas.Images;
        }

        /// <summary>
        /// Lays the document out without writing any output and returns the positions of the elements marked with
        /// <c>CapturePosition</c>: the same layout as the PDF of the same document and settings.
        /// </summary>
        internal static IReadOnlyList<ElementPosition> GetPositions(IDocument document, DocumentSettings? settings = null)
        {
            var metadata = document.GetMetadata();
            IReadOnlyList<ElementPosition> positions = [];
            var resolved = ResolvedSettings.Resolve(settings ?? metadata.Settings) with { PositionsCaptured = x => positions = x };

            RenderDocument(new PositionCanvas(), document, metadata, resolved);
            return positions;
        }

        internal static ICollection<PreviewerPicture> GeneratePreviewerPictures(IDocument document)
        {
            using var canvas = new SkiaPictureCanvas();
            RenderDocument(canvas, document, document.GetMetadata());
            return canvas.Pictures;
        }

        private static int RenderDocument<TCanvas>(TCanvas canvas, IDocument document, DocumentMetadata metadata)
            where TCanvas : ICanvas, IRenderingCanvas
        {
            return RenderDocument(canvas, document, metadata, ResolvedSettings.Resolve(metadata.Settings));
        }

        /// <summary>
        /// Lays the document out and draws it on <paramref name="canvas"/>. One pass when nothing on a page depends on later
        /// pages; otherwise (the total number of pages, page numbers of sections, dynamic components, which see the total) a
        /// first pass on a <see cref="FreeCanvas"/> counts the pages, and the second draws. A font subset callback adds a
        /// pass that collects the glyphs.
        /// </summary>
        internal static int RenderDocument<TCanvas>(TCanvas canvas, IDocument document, DocumentMetadata metadata, ResolvedSettings settings,
            CancellationToken cancellationToken = default)
            where TCanvas : ICanvas, IRenderingCanvas
        {
            cancellationToken.ThrowIfCancellationRequested();

            using var timeout = settings.Timeout is { } limit ? new CancellationTokenSource(limit) : null;
            using var linked = timeout != null && cancellationToken.CanBeCanceled
                ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token)
                : null;
            var generation = new GenerationControl(
                linked?.Token ?? timeout?.Token ?? cancellationToken, cancellationToken, timeout?.Token ?? default, settings);

            var container = new DocumentContainer();
            document.Compose(container);
            var content = container.Compose();
            ApplyInheritedAndGlobalTexStyle(content, TextStyle.Default);
            ApplyContentDirection(content, ContentDirection.LeftToRight);

            var debuggingState = settings.EnableDebugging ? ApplyDebugging(content) : null;

            if (settings.EnableCaching)
                ApplyCaching(content);

            var documentSpecificFontManager = FontManager.MakeDocumentSpecific(settings.SubsetCallback);
            documentSpecificFontManager.Tag = metadata.Title ?? string.Empty;

            try
            {
                foreach (var font in settings.Fonts)
                {
                    using var fontStream = new MemoryStream(font, writable: false);
                    documentSpecificFontManager.RegisterFont(fontStream);
                }

                var pageContext = new PageContext
                {
                    FontManager = documentSpecificFontManager,
                    Settings = settings
                };

                pageContext.CountsPagesFirst = DependsOnLaterPages(content);
                var layoutPasses = documentSpecificFontManager.HasSubsetCallback || pageContext.CountsPagesFirst;

                if (layoutPasses)
                    RenderPass(pageContext, new FreeCanvas(), content, debuggingState, generation);

                // without a subset callback the fonts stay as they are, so the layout of the first pass is final
                if (documentSpecificFontManager.HasSubsetCallback)
                {
                    SubsetFonts(content, documentSpecificFontManager);

                    // re-layout with the subset fonts (glyph IDs have changed)
                    RenderPass(pageContext, new FreeCanvas(), content, debuggingState, generation);
                }

                RenderPass(pageContext, canvas, content, debuggingState, generation);
                settings.PositionsCaptured?.Invoke(pageContext.Positions.ToArray());
                return pageContext.GetPageNumbers();
            }
            finally
            {
                documentSpecificFontManager.DisposeDocumentSpecificObjects();
            }
        }

        /// <summary>
        /// Whether the content shows something only known after later pages are laid out: a page number other than the
        /// current one (the total, the pages of a section), a dynamic component, which is told the total number of pages,
        /// or a page condition that may read the total (ShowIf with a PageInfo condition).
        /// Such a document needs a first layout pass that counts the pages; any other is laid out and drawn in one pass.
        /// </summary>
        internal static bool DependsOnLaterPages(Element content)
        {
            var depends = false;

            content.VisitChildren(element =>
            {
                if (depends)
                    return;

                if (element is DynamicHost or ShowIfPage { UsesTotalPages: true })
                {
                    depends = true;
                    return;
                }

                if (element is TextBlock textBlock)
                    depends = TextDependsOnLaterPages(textBlock);
            });

            return depends;

            static bool TextDependsOnLaterPages(TextBlock textBlock)
            {
                foreach (var item in textBlock.Items)
                {
                    if (item is TextBlockPageNumber { DependsOnLaterPages: true })
                        return true;

                    // an element inside the text (a text block inside it may show a page number)
                    if (item is TextBlockElement { Element: var inner } && DependsOnLaterPages(inner))
                        return true;
                }

                return false;
            }
        }

        private static void SubsetFonts(Container content, DocumentSpecificFontManager fontManager)
        {
            var typefaceToGlyphs = new Dictionary<SKTypeface, HashSet<uint>>();
            var typefaceToShaperFont = new Dictionary<SKTypeface, Font>();
            var typefaceToFamily = new Dictionary<SKTypeface, string>();

            content.VisitChildren(element => CollectGlyphsForSubsetting(element, typefaceToGlyphs, typefaceToShaperFont, typefaceToFamily, fontManager));

            var requests = typefaceToGlyphs
                .Select(entry => new FontToBeSubset
                {
                    Glyphs = entry.Value,
                    Typeface = entry.Key,
                    ShaperFont = typefaceToShaperFont[entry.Key],
                    FontFamily = typefaceToFamily[entry.Key],
                    FontWeight = entry.Key.FontStyle.Weight,
                    FontWidth = entry.Key.FontStyle.Width,
                    FontSlant = entry.Key.FontStyle.Slant
                })
                .ToList();

            fontManager.FireSubsetCallback(requests);
        }

        private static void CollectGlyphsForSubsetting(Element? element,
            IDictionary<SKTypeface, HashSet<uint>> typefaceToGlyphs,
            IDictionary<SKTypeface, Font> typefaceToShaperFont,
            IDictionary<SKTypeface, string> typefaceToFamily,
            DocumentSpecificFontManager fontManager)
        {
            if (element is LazyElement lazy)
            {
                // lazy content is composed during layout and released when drawn: lay it out once more for its glyphs
                lazy.ComposeForGlyphs().VisitChildren(x => CollectGlyphsForSubsetting(x, typefaceToGlyphs, typefaceToShaperFont, typefaceToFamily, fontManager));
                return;
            }

            if (element is DynamicHost dynamicHost)
            {
                // dynamic components are "black boxes", but the host keeps the text blocks it generated
                foreach (var hostedTextBlock in dynamicHost.GetTextBlocks())
                    CollectGlyphsForSubsetting(hostedTextBlock, typefaceToGlyphs, typefaceToShaperFont, typefaceToFamily, fontManager);
            }

            if (element is SvgDrawing { Image: { } svg } svgDrawing)
            {
                // SVG text is shaped when it is drawn: shape it here with the full fonts to learn its glyphs
                foreach (var text in svg.Compiled.Texts)
                {
                    foreach (var run in text.Runs)
                    {
                        var style = Svg.SvgText.StyleOf(run, fontManager, svgDrawing.TextStyle);
                        var result = fontManager.ToTextShaper(style).Shape(run.Text);
                        var glyphs = new HashSet<uint>();

                        for (var i = 0; i < result.Length; i++)
                            glyphs.Add(result[i].Codepoint);

                        result.Release();
                        AddGlyphs(style, glyphs);
                    }
                }

                return;
            }

            if (element is not TextBlock textBlock)
                return;

            // the lines were broken with the glyph widths of the full fonts
            textBlock.ClearLineCache();

            foreach (var textBlockItem in textBlock.Items)
            {
                if (textBlockItem is not TextBlockSpan span)
                    continue;

                var glyphs = span.GetGlyphCodepoints(fontManager);

                if (glyphs != null)
                    AddGlyphs(span.Style, glyphs);

                // only after copying the glyphs: this also empties the span's glyph set
                span.ClearTextShapingResult();
            }

            // the ellipsis that ends a clamped text is not an item of the text
            if (textBlock.Paragraph?.Clamp is { } clamp)
            {
                foreach (var span in clamp.EllipsisSpans)
                {
                    if (span.GetGlyphCodepoints(fontManager) is { } glyphs)
                        AddGlyphs(span.Style, glyphs);

                    span.ClearTextShapingResult();
                }
            }

            void AddGlyphs(TextStyle style, IEnumerable<uint> glyphs)
            {
                var typeface = fontManager.ToFont(style).Typeface;
                typefaceToShaperFont[typeface] = fontManager.ToShaperFont(style);
                typefaceToFamily.TryAdd(typeface, style.FontFamily ?? typeface.FamilyName);

                if (!typefaceToGlyphs.TryGetValue(typeface, out var glyphSet))
                {
                    glyphSet = new HashSet<uint>();
                    typefaceToGlyphs[typeface] = glyphSet;
                }

                glyphSet.UnionWith(glyphs);
            }
        }

        internal static void RenderPass<TCanvas>(PageContext pageContext, TCanvas canvas, Container content, DebuggingState? debuggingState,
            GenerationControl generation)
            where TCanvas : ICanvas, IRenderingCanvas
        {
            PrepareForPass(content, pageContext, canvas);
            pageContext.Positions.Clear();

            canvas.BeginDocument();

            var currentPage = 1;
            var maxPages = generation.Settings.MaxPages;

            while(true)
            {
                // cancellation and the time limit are checked once per page: a page is laid out and drawn as a whole
                if (generation.IsStopRequested)
                {
                    Abort(canvas);
                    generation.ThrowStopped(currentPage);
                }

                pageContext.SetPageNumber(currentPage);
                debuggingState?.Reset();

                var spacePlan = content.Measure(Size.Max);

                // nothing fits on the page because content kept together (ShowEntire) is taller than the page: split it
                // rather than fail (the loop ends when no such content is left)
                while (spacePlan.Type == SpacePlanType.Wrap && pageContext.AllowSplittingWrappedContent())
                {
                    ClearCaches(content);
                    spacePlan = content.Measure(Size.Max);
                }

                if (spacePlan.Type == SpacePlanType.Wrap)
                {
                    // nothing fits on this page, and the next one would give no more space: fail at once, naming the element
                    var finding = LayoutDiagnostics.Diagnose(content, pageContext, debuggingState);
                    canvas.EndDocument();

                    throw new DocumentLayoutException(
                        LayoutDiagnostics.Message(currentPage, finding, pageContext.ContentAreaSize),
                        finding?.Trace ?? debuggingState?.BuildTrace());
                }

                try
                {
                    pageContext.PageSize = spacePlan;
                    canvas.BeginPage(spacePlan);
                    content.Draw(spacePlan);
                }
                catch (Exception exception)
                {
                    canvas.EndDocument();
                    throw new DocumentDrawingException("An exception occured during document drawing.", exception);
                }

                canvas.EndPage();

                if (spacePlan.Type == SpacePlanType.FullRender)
                    break;

                if (currentPage >= maxPages)
                {
                    Abort(canvas);
                    ThrowLayoutException();
                }

                currentPage++;
            }

            canvas.EndDocument();

            void ThrowLayoutException()
            {
                var message = $"Composed layout generates infinite document. This may happen in two cases. " +
                              $"1) Your document and its layout configuration is correct but the content takes more than {maxPages} pages. " +
                              $"In this case, please increase the page limit: DocumentSettings.MaxPages of the document, or the " +
                              $"{nameof(LitoPDF)}.{nameof(Settings)}.{nameof(Settings.DocumentLayoutExceptionThreshold)} static property, the default of every document. " +
                              $"2) The layout configuration of your document is invalid. Some of the elements require more space than is provided." +
                              $"Please analyze your documents structure to detect this element and fix its size constraints.";

                var elementTrace = debuggingState?.BuildTrace() ?? "Debug trace is available only in the DEBUG mode.";

                throw new DocumentLayoutException(message, elementTrace);
            }
        }

        /// <summary>Ends a document that will not be finished: the own writer writes nothing more, the others close.</summary>
        private static void Abort<TCanvas>(TCanvas canvas) where TCanvas : ICanvas, IRenderingCanvas
        {
            if (canvas is Pdf.PdfDocumentCanvas pdfCanvas)
                pdfCanvas.Abort();
            else
                canvas.EndDocument();
        }

        /// <summary>
        /// Before a pass: gives every element the page context and the canvas, and resets the state of the elements that
        /// have one, in one walk over the tree (children before parents).
        /// </summary>
        private static void PrepareForPass(Element content, PageContext pageContext, ICanvas canvas)
        {
            // an element is reset right after it gets its context (its font fallback needs the font manager), and after
            // its children, which a reset may touch
            content.VisitChildren(x =>
            {
                x.PageContext = pageContext;
                x.Canvas = canvas;
                (x as IStateResettable)?.ResetState();

                if (x is ZIndexElement)
                    pageContext.UsesZIndex = true;
            });
        }

        internal static void InjectDependencies(this Element content, IPageContext pageContext, ICanvas canvas)
        {
            content.VisitChildren(x =>
            {
                if (x == null)
                    return;

                x.PageContext = pageContext;
                x.Canvas = canvas;
            });
        }

        private static void ApplyCaching(Container content)
        {
            content.VisitChildren(x =>
            {
                if (x is ICacheable)
                    x.CreateProxy(y => new CacheProxy(y));
            });
        }

        /// <summary>Forgets every cached measurement, so the page is laid out anew.</summary>
        internal static void ClearCaches(Element content)
        {
            content.VisitChildren(x => (x as CacheProxy)?.Clear());
        }

        internal static DebuggingState ApplyDebugging(Container content)
        {
            var debuggingState = new DebuggingState();

            content.VisitChildren(x =>
            {
                x.CreateProxy(y => new DebuggingProxy(debuggingState, y));
            });

            return debuggingState;
        }

        internal static void ApplyContentDirection(this Element? content, ContentDirection direction)
        {
            if (content == null)
                return;

            if (content is ContentDirectionSetter contentDirectionSetter)
            {
                ApplyContentDirection(contentDirectionSetter.Child, contentDirectionSetter.ContentDirection);
                return;
            }

            if (content is IContentDirectionAware contentDirectionAware)
                contentDirectionAware.ContentDirection = direction;

            // a container's only child directly: GetChildren would allocate an enumerator for each of them
            if (content is ContainerElement container)
            {
                ApplyContentDirection(container.Child, direction);
                return;
            }

            foreach (var child in content.GetChildren())
                ApplyContentDirection(child, direction);
        }

        internal static void ApplyInheritedAndGlobalTexStyle(this Element? content, TextStyle documentDefaultTextStyle)
        {
            if (content == null)
                return;

            // SVG text falls back to the font family of the surrounding text style
            if (content is SvgDrawing svgDrawing)
            {
                svgDrawing.TextStyle = documentDefaultTextStyle.ApplyGlobalStyle();
                return;
            }

            if (content is TextBlock textBlock)
            {
                foreach (var textBlockItem in textBlock.Items)
                {
                    if (textBlockItem is TextBlockSpan textSpan)
                        textSpan.Style = textSpan.Style.ApplyInheritedStyle(documentDefaultTextStyle).ApplyGlobalStyle();

                    if (textBlockItem is TextBlockElement textElement)
                        ApplyInheritedAndGlobalTexStyle(textElement.Element, documentDefaultTextStyle);
                }

                return;
            }

            if (content is DynamicHost dynamicHost)
                dynamicHost.TextStyle = dynamicHost.TextStyle.ApplyInheritedStyle(documentDefaultTextStyle);

            // lazy content gets the style when it is composed
            if (content is LazyElement lazy)
                lazy.TextStyle = documentDefaultTextStyle;

            if (content is DefaultTextStyle defaultTextStyleElement)
               documentDefaultTextStyle = defaultTextStyleElement.TextStyle.ApplyInheritedStyle(documentDefaultTextStyle);

            if (content is ContainerElement container)
            {
                ApplyInheritedAndGlobalTexStyle(container.Child, documentDefaultTextStyle);
                return;
            }

            foreach (var child in content.GetChildren())
                ApplyInheritedAndGlobalTexStyle(child, documentDefaultTextStyle);
        }
    }

    /// <summary>
    /// Cancellation and limits of one generation: the caller's token, the time limit of the settings, and the
    /// resolved settings themselves. Checked once per page.
    /// </summary>
    internal sealed class GenerationControl(CancellationToken stop, CancellationToken caller, CancellationToken timeout, ResolvedSettings settings)
    {
        public ResolvedSettings Settings { get; } = settings;

        public bool IsStopRequested => stop.IsCancellationRequested;

        /// <summary>The caller's cancellation as <see cref="OperationCanceledException"/>, the time limit as <see cref="TimeoutException"/>.</summary>
        public void ThrowStopped(int page)
        {
            caller.ThrowIfCancellationRequested();

            if (timeout.IsCancellationRequested)
            {
                throw new TimeoutException(
                    $"The document was not generated within its time limit of {Settings.Timeout} (DocumentSettings.Timeout); " +
                    $"it stopped before page {page}.");
            }

            stop.ThrowIfCancellationRequested();
        }

        /// <summary>No cancellation, the process-wide settings.</summary>
        public static GenerationControl Default(ResolvedSettings settings) => new(default, default, default, settings);
    }
}
