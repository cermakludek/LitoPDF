using LitoPDF.GoldenDocuments.Documents;

namespace LitoPDF.GoldenDocuments;

/// <summary>
/// Every golden document. Tests, validators and benchmarks iterate this list, so a document added here is
/// covered everywhere. Names are stable (see <see cref="GoldenDocument.Name"/>).
/// </summary>
public static class GoldenCatalog
{
    public static readonly GoldenDocument GridExport5000 = new(
        "grid-export-5000", "Grid export, 5 000 rows, A4 landscape, repeated header, page X of Y",
        GoldenDocumentKind.Business, () => new GridExport(5000), Heavy: true);

    public static readonly GoldenDocument AcceptanceProtocol = new(
        "acceptance-protocol", "Client acceptance protocol with form fields for the remarks and the signatures",
        GoldenDocumentKind.Business, () => new AcceptanceProtocol());

    public static readonly GoldenDocument Small = new(
        "small", "One page, heading and two paragraphs",
        GoldenDocumentKind.Business, () => new SmallDocument());

    public static readonly GoldenDocument InvoiceRequest = new(
        "invoice-request", "Invoice request: parties, invoiced lines with two VAT rates, VAT recapitulation",
        GoldenDocumentKind.Business, () => new InvoiceRequest());

    public static readonly GoldenDocument Timesheet = new(
        "timesheet", "Monthly timesheet over two pages with a repeated header, project summary and signatures",
        GoldenDocumentKind.Business, () => new Timesheet());

    public static readonly GoldenDocument PurchaseOrder = new(
        "purchase-order", "Purchase order: buyer, supplier, delivery address, items, totals with VAT, approval",
        GoldenDocumentKind.Business, () => new PurchaseOrder());

    public static readonly GoldenDocument LeaveRequest = new(
        "leave-request", "Leave request draft with a diagonal semi-transparent NÁVRH watermark in the page foreground",
        GoldenDocumentKind.Business, () => new LeaveRequest());

    public static readonly GoldenDocument TravelOrder = new(
        "travel-order", "Travel order to Kraków with legs, allowances and a diagonal KOPIE watermark",
        GoldenDocumentKind.Business, () => new TravelOrder());

    public static readonly GoldenDocument Multilingual = new(
        "multilingual-cs-pl-sk", "Czech, Polish and Slovak: every letter with a diacritic, pangrams, mixed paragraph",
        GoldenDocumentKind.Business, () => new MultilingualDocument());

    public static readonly GoldenDocument ReportWithOutline = new(
        "report-with-outline", "Multi-page report with a document outline: headings H1–H3 and explicit bookmarks, repeated header",
        GoldenDocumentKind.Business, () => new ReportWithOutline());

    public static readonly GoldenDocument Images = new(
        "images", "Logo PNG with transparency, JPEG photo, JPEG with EXIF orientation, greyscale PNG, rotated image; Canvas chart on page 2",
        GoldenDocumentKind.Business, () => new ImagesDocument());

    public static readonly GoldenDocument VectorPrimitives = new(
        "vector-primitives", "Vector drawing: paths, fill rules, strokes, rounded rectangles, clip, linear and radial gradients, opacity",
        GoldenDocumentKind.EdgeCase, () => new VectorPrimitives());

    public static readonly GoldenDocument BoxAppearance = new(
        "box-appearance", "Box appearance: rounded cards with gradient headers and shadows, border alignment, side colours, dashes, opacity groups",
        GoldenDocumentKind.EdgeCase, () => new BoxAppearance());

    public static readonly GoldenDocument SvgGraphics = new(
        "svg-graphics", "SVG as vector graphics: logo with text, line icons, a chart with CSS and labels, gradients, clip paths, use and symbol",
        GoldenDocumentKind.EdgeCase, () => new SvgGraphics());

    public static readonly GoldenDocument LongWordNarrowColumn = new(
        "long-word-narrow-column", "Words, identifiers and URLs longer than their narrow table column or row item",
        GoldenDocumentKind.EdgeCase, () => new LongWordNarrowColumn());

    public static readonly GoldenDocument RightToLeft = new(
        "right-to-left", "Right-to-left content direction with Latin text (right-to-left scripts: bidi-text)",
        GoldenDocumentKind.EdgeCase, () => new RightToLeftLayout());

    public static readonly GoldenDocument BidiText = new(
        "bidi-text", "Bidirectional text (UAX #9): Hebrew and Arabic in Czech and Polish sentences, right-to-left paragraphs with Latin and numbers, mirrored brackets, an isolate, a table with mixed-direction cells; registered Noto fonts through the automatic font fallback",
        GoldenDocumentKind.EdgeCase, () => new BidiText());

    public static readonly GoldenDocument EmptyTable = new(
        "empty-table", "Tables with a header (and footer) but no body rows",
        GoldenDocumentKind.EdgeCase, () => new EmptyTable());

    public static readonly GoldenDocument ThousandPages = new(
        "pages-1000", "1 000 A5 pages with explicit page breaks and page X of Y",
        GoldenDocumentKind.EdgeCase, () => new ThousandPages(), Heavy: true);

    public static readonly GoldenDocument PagingFeatures = new(
        "paging-features", "Paging: odd/even page headers, a last-page footer note, cards kept on one page, a record taller than a page, a row-spanning cell across a page break, last cells to the page bottom",
        GoldenDocumentKind.EdgeCase, () => new PagingFeatures());

    public static readonly GoldenDocument IsdocInvoice = new(
        "isdoc-invoice", "ISDOC.PDF tax invoice: PDF/A-3 with the ISDOC 6.0.2 invoice embedded as invoice.isdoc",
        GoldenDocumentKind.Business, () => new EInvoice(EInvoiceFormat.Isdoc), PdfA3Only: true);

    public static readonly GoldenDocument FacturXInvoice = new(
        "factur-x-invoice", "Factur-X / ZUGFeRD tax invoice, profile EN 16931: PDF/A-3 with factur-x.xml and the fx: XMP schema",
        GoldenDocumentKind.Business, () => new EInvoice(EInvoiceFormat.FacturX), PdfA3Only: true);

    public static readonly GoldenDocument StructureFeatures = new(
        "structure-features", "Newsletter: text in two columns with a divider, a price list in three balanced columns, overlapping cards ordered by z-index, a table in lazy chunks, a stateless dynamic footer note",
        GoldenDocumentKind.Business, () => new StructureFeatures());

    public static readonly GoldenDocument ProjectOverview = new(
        "project-overview", "Two-page project report: SVG logo and charts, KPI cards with gradient headers and shadows, a clipped rounded table, a translucent overlay note, a rotated DRAFT watermark, two columns, odd/even page headers",
        GoldenDocumentKind.Business, () => new ProjectOverview());

    public static readonly GoldenDocument ParagraphFeatures = new(
        "paragraph-features", "Paragraph typography: justified Czech and Polish paragraphs with first-line indents and paragraph spacing, a small-caps heading, descriptions clamped to two lines with an ellipsis, ligatures and tabular figures",
        GoldenDocumentKind.Business, () => new ParagraphFeatures());

    public static readonly GoldenDocument TextEngine = new(
        "text-engine", "Text engine features together: justified Czech (soft hyphens) and Polish (automatic hyphenation) columns, a justified paragraph with Hebrew and Arabic phrases, a justified right-to-left paragraph with Latin, Arabic clamped to two lines, ligatures and small capitals",
        GoldenDocumentKind.Business, () => new TextEngine());

    public static IReadOnlyList<GoldenDocument> All { get; } =
    [
        GridExport5000,
        AcceptanceProtocol,
        Small,
        InvoiceRequest,
        Timesheet,
        PurchaseOrder,
        LeaveRequest,
        TravelOrder,
        Multilingual,
        ReportWithOutline,
        StructureFeatures,
        Images,
        IsdocInvoice,
        FacturXInvoice,
        LongWordNarrowColumn,
        RightToLeft,
        BidiText,
        EmptyTable,
        VectorPrimitives,
        BoxAppearance,
        SvgGraphics,
        ThousandPages,
        PagingFeatures,
        ProjectOverview,
        ParagraphFeatures,
        TextEngine,
    ];

    public static GoldenDocument Get(string name) =>
        All.FirstOrDefault(d => d.Name == name) ?? throw new ArgumentException($"Unknown golden document '{name}'.", nameof(name));
}
