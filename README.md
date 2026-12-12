# LitoPDF

LitoPDF is an MIT-licensed .NET library that generates PDF documents from C# code with a fluent layout API
(pages, columns, rows, tables, text, images). It writes PDF with its own managed writer
([ADR 0001](docs/adr/0001-own-pdf-writer.md)); SkiaSharp and HarfBuzz are used for text shaping, font data, image
decoding and the non-PDF outputs. It started as a fork of [FossPDF](https://github.com/FossPDF/FossPDF.Net), itself a fork of QuestPDF at its last
MIT-licensed release (2022.12), and is developed independently; see [History and license](#history-and-license).

This README describes version **2026.12.5**.

## Packages and requirements

| Package | Purpose |
|---|---|
| `LitoPDF` | The library (namespace `LitoPDF`). This is the only package you need. |
| `LitoPDF.FontSubset` | C# bindings to the HarfBuzz subsetter (`FontSubsetBuilder`). |
| `LitoPDF.FontSubset.Glue` | A ready subset callback: `FontManager.RegisterSubsetCallback(BuiltInFontSubsetting.Callback)`. |

The two `FontSubset` packages come from FossPDF, where PDF was written by SkiaSharp. The default writer always embeds
only the glyphs a document uses, so with it a subset callback is not needed and costs one more layout pass.

- **Target framework:** `net10.0` only.
- **Dependencies:** SkiaSharp 4.159.0, SkiaSharp.HarfBuzz 4.159.0, HarfBuzzSharp 15.0.0.100, and on Linux
  `SkiaSharp.NativeAssets.Linux.NoDependencies` and `HarfBuzzSharp.NativeAssets.Linux` (no fontconfig needed; on
  Linux fonts come from LitoPDF or from fonts you register, not from the system). There is one native Skia per
  process: an application that uses SkiaSharp itself should use the same version.
- **Operating systems tested in CI:** Windows and Linux (GitHub `windows-latest` and `ubuntu-latest`). macOS is not
  tested.
- **No licence key or licence setting** is needed.

```shell
dotnet add package LitoPDF
```

## Quick start

This program was compiled and run against the `LitoPDF` 2026.12.3 package from nuget.org (.NET 10, Windows); it writes
a one-page `hello.pdf` (PDF 1.7, 21 kB, three Lato subsets embedded).

```csharp
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;

Document
    .Create(container =>
    {
        container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(2, Unit.Centimetre);
            page.DefaultTextStyle(x => x.FontSize(11));

            page.Header()
                .Text("Hello PDF")
                .SemiBold().FontSize(24).FontColor(Colors.Blue.Darken2);

            page.Content()
                .PaddingVertical(1, Unit.Centimetre)
                .Column(column =>
                {
                    column.Spacing(10);
                    column.Item().Text(Placeholders.LoremIpsum());
                    column.Item().Table(table =>
                    {
                        table.ColumnsDefinition(columns =>
                        {
                            columns.RelativeColumn(3);
                            columns.RelativeColumn();
                        });

                        table.Cell().BorderBottom(1).Padding(4).Text("Item").Bold();
                        table.Cell().BorderBottom(1).Padding(4).AlignRight().Text("Price").Bold();
                        table.Cell().Padding(4).Text("Žluťoučký kůň");
                        table.Cell().Padding(4).AlignRight().Text("1 250,00 Kč");
                    });
                });

            page.Footer()
                .AlignCenter()
                .Text(text =>
                {
                    text.Span("Page ");
                    text.CurrentPageNumber();
                    text.Span(" of ");
                    text.TotalPages();
                });
        });
    })
    .GeneratePdf("hello.pdf");
```

Document properties, PDF/A level, accessibility, attachments and encryption are set on a `DocumentMetadata` passed with
`Document.Create(...).WithMetadata(metadata)`.

## Features

### Layout

Elements inherited from QuestPDF 2022.12 and FossPDF: page with header, content and footer; column, row, table
(column definitions, row and column spans, header and footer repeated on every page), layers, decoration, padding,
alignment, borders, background, lines, scaling and scale-to-fit, translation, rotation, aspect ratio, constraints,
page break, `ShowOnce`, `SkipOnce`, `ShowEntire`, `EnsureSpace`, `StopPaging`, inlined content, sections, hyperlinks
and section links, components and dynamic components, and the debug elements.

Added by LitoPDF:

- `RotateAroundCenter(angle)` rotates content around the centre of its space; `Rotate(angle)` rotates around the
  top-left corner.
- Document outline (bookmarks): `Bookmark(title, level)` and `Heading(level)`, whose text becomes a bookmark
  (`DocumentMetadata.BookmarksFromHeadings`, default `true`).
- `PageSizes` are exact: ISO A and B series and C4/DL envelopes are their millimetres converted to points
  (A4 = 595.28 × 841.89 pt), North American sizes are whole inches.
- **Paging:**
  - `PreventPageBreak()` keeps content on one page when it fits on an empty page (the content area of the current
    page): content that does not fit into the rest of the page moves to the next one whole; content taller than that
    is split where it starts, so no page is left half empty for nothing. (`ShowEntire()` always moves to the next page
    first and splits there.)
  - `ShowOnOddPages()` and `ShowOnEvenPages()` show content only on odd or even pages, e.g. different headers of
    right-hand and left-hand pages; `ShowIf(page => …)` decides by `PageInfo` (`Number`, `TotalPages`, `IsFirst`,
    `IsLast`, `IsEven`, `IsOdd`), e.g. a note on the last page. Hidden content takes no space (an item of a `Column`
    with `Spacing` keeps the spacing after it). These are meant for
    content laid out on every page (header, footer, background, foreground); `ShowIf` with `PageInfo` makes the document
    laid out twice, as the total page count in text does.
  - `Shrink()`, `ShrinkHorizontal()`, `ShrinkVertical()`: the content takes only the size it needs in that direction
    (`Shrink()` is `MinimalBox()`), e.g. a badge background as wide as its text.
  - Tables: a cell spanning several rows that does not end on a page continues at the top of the next page (under the
    repeated header) beside its remaining rows; `ExtendLastCellsToTableBottom()` extends the last cell of each column
    to the bottom of the body on every page, `ExtendLastCellsToPageBottom()` to the bottom of the space left on the page
    (content after the table then starts on the next page).
- `MultiColumn(columns => …)` flows content through several columns per page and continues on the next page:
  `Columns(n)`, `Spacing`, `Divider(thickness, color)` (a line between columns with content), `Balanced()` (the
  columns of the page where the content ends get about the same height; default: each column filled to the bottom),
  `Content()`. Tables repeat their header in every column, a page break moves to the next column, right-to-left
  content starts in the right column, and a tagged PDF reads the content column by column. The handler is called
  twice (a second copy of the content measures the columns), so it must build the same content both times.
- `Lazy(content => …)` composes its content only when the layout reaches it and releases it once it is drawn, so a
  long document split into lazy chunks does not hold the elements of all its pages; the output is byte-identical to
  the same content composed up front. The handler runs at least once per layout pass (again for a repeated header). A
  total page count inside lazy content needs the document to count its pages anyway (e.g. "page X of Y" in the
  footer), otherwise the generation stops with `DocumentLayoutException`.
- `ZIndex(n)` sets the paint order among the items of a column, a row, layers or a table (higher on top, equal values
  in their order); the layout does not change and a tagged PDF keeps the logical reading order. Other containers
  (inlined, decoration) paint in their order.
- Stateless dynamic components: `IDynamicComponent` (no state; `DynamicContext.ComponentPageIndex` says which page of
  its content is composed), `Dynamic(context => result)` and `Dynamic((context, container) => …)` for content that
  depends on the page number or the total; the stateful `IDynamicComponent<TState>` works as before.
- `CapturePosition(id)` records where content is drawn (page, position and size in points from the top-left corner,
  page size; one entry per page); `document.GetPositions()` lays the document out without output and returns them,
  `DocumentSettings.PositionsCaptured` receives them after a generation. Use it for a table of contents (lay out,
  then generate with the page numbers) or to place fields or stamps afterwards.
- A document stops with `DocumentLayoutException` above **250 pages** by default
  (`Settings.DocumentLayoutExceptionThreshold`, per document `DocumentSettings.MaxPages`); raise it for longer documents.
- Content that can never fit (an element larger than the page content area, `EnsureSpace` higher than a page) fails at
  once with `DocumentLayoutException` on the page where it occurs, not at the page limit: the message names the element
  (the chain of elements from the page slot, e.g. `"Page content" > Column > Constrained`), the space it needs, the
  space it has, the content area of the page and the element's settings; `ElementTrace` holds the layout of the page
  even without `EnableDebugging`.

### Box appearance

Box calls that follow each other directly style one box, in any order
([ADR 0006](docs/adr/0006-box-appearance.md)):

```csharp
container
    .Shadow("#40000000", offsetY: 4, blur: 12)
    .CornerRadius(10)
    .Background(Colors.White)
    .Border(1).BorderColor(Colors.Grey.Lighten2).BorderAlignmentInside()
    .Padding(12)
    .Text("Card");
```

- **Rounded corners:** `CornerRadius(radius)`, per corner `CornerRadius(topLeft, topRight, bottomRight, bottomLeft)` or
  `CornerRadiusTopLeft(…)` etc. Background, border, shadow and (with `ClipContent()`) the content follow the shape;
  radii that do not fit are reduced proportionally, as in CSS.
- **Borders:** `BorderAlignmentInside()`, `BorderAlignmentCenter()` (default, the behaviour of earlier versions) and
  `BorderAlignmentOutside()`; widths per side (`BorderTop` …) and colours per side (`BorderTopColor` …, meeting along the
  corner diagonals); `BorderDashed()` and `BorderDotted()` for a border of one width on every side;
  `BorderLinearGradient(angle, colors)`.
- **Gradients:** `BackgroundLinearGradient(angle, colors)` (0° = left to right, 90° = top to bottom; the first and last
  colour meet opposite corners) and `BackgroundRadialGradient(colors)` (centre to farthest corner, or a given centre), with
  evenly spread colours or `ColorStop(offset, color)`; colours may be translucent (`#AARRGGBB`). Vector shadings in the PDF.
- **Shadows:** `Shadow(color, offsetX, offsetY, blur, spread)`, several per box, as CSS `box-shadow` (outside the box,
  following its corners). The blur is a 150–300 DPI grey raster used as a soft mask under a vector colour (a card's shadow
  is about 4–6 kB); a shadow without blur is a plain vector fill.
- **`ClipContent()`** clips the content to the inside of the box (rounded corners, inner edge of the border).
- **`Opacity(opacity)`** draws the content as one layer (group opacity: overlapping parts do not show through each other).
  In the PDF a transparency group; text stays text and keeps its tags.

All of it keeps PDF/A-2/3 and PDF/UA-1 (veraPDF-checked); shadows, backgrounds and borders are artifacts in tagged PDF.
A box without these features produces the same output as in earlier versions.

### Text

- **Default font:** Lato 2.015 (18 styles), embedded in `LitoPDF.dll`. It covers Latin (including Czech, Polish,
  Slovak, Vietnamese), Greek and Cyrillic. It does not cover Hebrew, Arabic, Thai, Devanagari or CJK: those need a
  font you register (`FontManager.RegisterFont(stream)`, or `DocumentSettings.Fonts` for one document).
- **Automatic font fallback:** a character that the font of the text and its `TextStyle.Fallback` chain lack is drawn
  with the first **registered** font that has it: the fonts of the document (`DocumentSettings.Fonts`) in their order,
  then the fonts registered with `FontManager` in the order of registration (Lato first). Fonts installed in the
  operating system are never used for this. The font is chosen per grapheme cluster (a letter keeps its combining
  marks), and spaces, digits and punctuation between two characters of the same fallback font stay in it, so a phrase
  of Arabic or Hebrew is shaped as one run (Arabic joining forms). `Settings.AutomaticFontFallback = false` (or
  `DocumentSettings.AutomaticFontFallback`) turns it off.
- **Missing glyphs are an error by default:** a character that no font of the text (its font, its fallbacks and, with
  the automatic fallback, every registered font) contains throws `DocumentDrawingException`, naming the character and
  the installed fonts that have it. With `Settings.CheckIfAllTextGlyphsAreAvailable = false` (or
  `DocumentSettings.CheckIfAllTextGlyphsAreAvailable`) a placeholder box is drawn instead, without warning.
- **Shaping:** HarfBuzz, in the font's design units (exact advances and kerning). By default standard and contextual
  ligatures (`liga`, `clig`) are off and every other feature is as HarfBuzz applies it (kerning, contextual alternates
  and mark positioning on); required ligatures (e.g. Arabic `rlig`) stay on.
- **OpenType features** per text style or span: `FontFeature(tag, enabled)` / `FontFeature(tag, value)` (constants in
  `FontFeatures`) and the shortcuts `Ligatures()`, `DiscretionaryLigatures()`, `Kerning(false)`, `SmallCaps()`,
  `AllSmallCaps()`, `TabularNumbers()`, `ProportionalNumbers()`, `OldstyleNumbers()`, `LiningNumbers()`,
  `CaseSensitiveForms()`. A span keeps the features of its parent style it does not set itself
  (`page.DefaultTextStyle(x => x.TabularNumbers())`). A feature the font lacks does nothing; nothing is synthesised
  (Lato has `liga`, `dlig`, `tnum`, `pnum`, `onum`, `lnum`, `case`, `frac`, `sups`, but no small capitals). Extraction
  stays lossless: a ligature glyph maps to all its letters in the ToUnicode CMap, and a run whose glyph stands for other
  characters elsewhere in the document (`AllSmallCaps()` draws "a" and "A" with one glyph) carries its text as
  `/ActualText`. Features work in every run of a text, also in the pieces drawn with a fallback font and in
  right-to-left runs.
- **Paragraphs** (`Text(text => …)`): `AlignJustify()` spreads every line but the last of a paragraph over the full
  width by widening the spaces between words (in the line's visual order: in a bidirectional line after the runs are
  reordered, so right-to-left and mixed Hebrew, Arabic and Latin lines too; spans of different styles form one line;
  hyphenated lines are justified like the others); the last line, a line before a line break and a line without a
  space keep the start alignment, unless `AlignJustify(letterSpacingForSingleWords: true)` spreads such a line by
  letter spacing. The spaces stay space glyphs, only moved, so copied text has one space between words.
  `FirstLineIndent(value)` indents the first line of every paragraph (at the right edge of a right-to-left paragraph),
  `ParagraphSpacing(value)` adds space between paragraphs (parts separated by `\n`), `ClampLines(n, ellipsis = "…")`
  shows at most `n` lines of the whole text and ends the last one with the ellipsis at the logical end of the line (the
  left end of a right-to-left line), in the style of that line's last span; "..." when its font has no U+2026, and the
  first registered font with the ellipsis when its font has neither (a Hebrew or Arabic font).
- **Line height:** `LineHeight(factor)` (default 1.2) multiplies the font's own line height, its ascent plus descent
  (not the font size as in CSS): a line is as high as its largest `factor × (ascent + descent)`, and the extra space
  is split equally above and below the text (half-leading), so the baselines of a block are
  `factor × (ascent + descent)` apart. The ascent and descent are the font's typographic metrics as Skia reports them
  (Lato 2.015: 0.987 and 0.213 em, so 1.2 gives 1.44 em per line).
- **Line breaking** implements the full Unicode Line Breaking Algorithm (UAX #14, revision 57, Unicode 18.0) with the
  default rules, driven by tables generated from the Unicode Character Database and checked by the official
  `LineBreakTest.txt` (all cases pass). Spaces at the end of a line hang and are not measured; a soft hyphen shows a
  hyphen where the line breaks (left-to-right text only); no break at U+00A0, U+202F, U+2007, U+2011, U+2060, U+FEFF;
  no break inside `ABC-123`, dates, minus signs, `100%` or `osoba(y)`, after an opening bracket or before a closing one,
  next to quotation marks (outside East Asian text); ideographs (CJK) and Hangul syllables break between characters.
  Thai, Lao, Khmer and Myanmar (class SA) are resolved by the rule's default (as letters): they break only at spaces,
  there is no dictionary segmentation. The text of each span is one unit of the algorithm (a span split by the font
  fallback or the bidi algorithm breaks as one text: "15/12/2026" in two fonts stays whole); the boundary between two
  spans is an opportunity.
  A word wider than the line is split between two characters, never inside a cluster. `WrapAnywhere()` breaks
  anywhere. Details: CONTRIBUTING.md, [Text layout](CONTRIBUTING.md#text-layout-line-breaking-and-alignment).
- **Hyphenation** (opt-in): `Hyphenate("sk")` on a text style or span breaks words at hyphenation points (Liang's
  algorithm, TeX patterns) and shows a hyphen there, left-to-right text only; the hyphen is not text: a line that ends
  with it (or with the hyphen of a soft hyphen) carries its text without the hyphen as `/ActualText`, so copied text
  reads the word whole also where the document draws a real hyphen-minus with the same glyph. Built in: Polish and
  Slovak (hyph-utf8 patterns, MIT).
  No Czech patterns are shipped (the hyph-utf8 Czech patterns are GPL 2): register any patterns with
  `Hyphenation.RegisterPatterns(language, patterns, exceptions, leftMin, rightMin)`.
- **Bidirectional text:** the Unicode Bidirectional Algorithm (UAX #9, Unicode 18.0.0; the official conformance files
  `BidiTest.txt` and `BidiCharacterTest.txt` pass in full) lays out Hebrew, Arabic and other right-to-left text,
  including Hebrew or Arabic inside a Czech sentence and Latin text and numbers inside a right-to-left paragraph. A text
  block is one paragraph; its direction is the content direction (`ContentFromRightToLeft()`), or with
  `text.ParagraphDirectionFromText()` its first strong character (rules P2, P3; without one the content direction).
  Explicit embeddings, overrides and isolates (U+202A–U+202E, U+2066–U+2069) and the marks LRM, RLM and ALM work and
  are not drawn; a span with `DirectionFromLeftToRight()` / `DirectionFromRightToLeft()` is an isolated override.
  Brackets are paired (rule N0) and mirrored in right-to-left runs; each run is shaped by HarfBuzz in its direction
  and script. Lines are broken first and then reordered (rules L1, L2; spaces at the end of a line hang).
- **Copy and search of right-to-left text:** the content stream keeps the logical order (runs in reading order, the
  glyphs of a right-to-left run in the order of their characters), and every right-to-left run carries `/ActualText`
  with its characters in logical order, so extracted text reads as it was written. A mirrored bracket keeps the
  ToUnicode text of its glyph. A run has at most one `/ActualText`, whatever asks for it (right to left, a glyph shared
  by other characters, a hyphen at the line end); they are never nested. The space where a line of bidirectional text
  breaks is drawn (invisible, beyond the end of the line), so extracted and copied text keeps the words of two lines
  apart even in extractors that read the content stream without detecting lines.
- **Fast path:** a text without right-to-left characters (bidi classes R, AL, AN) and without bidi controls is laid out
  exactly as before (byte-identical output). This includes Latin text in a right-to-left block: its spans keep their
  order and punctuation stays with its span (the earlier run-level layout); add an RLM (U+200F) to get the full
  algorithm.
- Alignment uses advance widths; `RemoveExtents()` measures and places a span by its ink instead.
- Tabs are drawn as spaces.

### Images and drawing

- `Image(...)` from bytes, a file, a stream or a shared `Image` instance. JPEG is embedded unchanged; other formats
  (decoded by SkiaSharp, e.g. PNG, WebP) are written as Flate-compressed RGB or grey with a soft mask for alpha.
  Identical images are embedded once per document; an image instance is encoded once per process.
- **SVG as vector graphics:** `Svg(markup)`, `Svg(stream)` or `Svg(svgImage)` with a shared `SvgImage`
  (`SvgImage.FromText`, `FromFile`, `FromStream`; parsed once, immutable, thread-safe), sized like images (`FitWidth`,
  `FitHeight`, `FitArea`, `Resize` with the root's `preserveAspectRatio`; intrinsic size from width/height or viewBox,
  1 px = 0.75 pt). Paths, shapes, gradients and clips stay vectors in the PDF; SVG text is drawn with the document's
  fonts and stays searchable text. Supported: path data with every command, basic shapes, groups and transforms, nested
  `svg`, viewBox and preserveAspectRatio, `use`/`symbol`/`defs`, fill and stroke with every stroke property, fill rules,
  opacity (group opacity, as in a browser), linear and radial gradients (units, transform, spread, href), `clipPath`,
  presentation attributes, `style` attributes and `<style>` rules with type, class and id selectors, `currentColor`,
  `text`/`tspan` (first x/y/dx/dy, font family, size, weight, style, text-anchor, baselines), raster images as `data:`
  URIs. Ignored: masks, filters, patterns, markers, `foreignObject`, animation, scripts and every external reference
  (nothing is loaded from files or the network; no DTD processing). An SVG is a figure in tagged PDF (alternative text
  or `Decorative()`) and keeps PDF/A-2/3. Details and limits: [ADR 0005](docs/adr/0005-svg.md).
- The `Canvas` element (free drawing with SkiaSharp) becomes a **raster image** in the PDF, at
  `DocumentMetadata.RasterDpi` (default 72).

### Output

- `GeneratePdf()` to a byte array, a file or a stream; `GenerateImages()` (PNG per page) and `GenerateSvg()`
  are rendered by SkiaSharp.
- PDF writer: `PdfWriter.LitoPdf` (default, PDF 1.7) or `PdfWriter.Skia` (SkiaSharp's `SKDocument`, the output before
  2026.12.1, kept for comparison; it supports none of the features below except PDF/A-2b), chosen by
  `Settings.PdfWriter`, `DocumentSettings.PdfWriter` or the environment variable `LITOPDF_PDF_WRITER`.
- **Streaming:** `GeneratePdf(stream)` writes pages as they are finished; the stream does not need to be seekable.
  `GeneratePdf(filePath)` replaces the target file only when the document is complete.
- **Compression:** `DocumentMetadata.Compression` (`Optimal` default, `Fastest`, `SmallestSize`, `None` for debugging).
- **Determinism:** the same input gives byte-identical output. `CreationDate` and `ModifiedDate` default to the
  current time, so set both for reproducible files. Encryption uses random keys (see below).

### PDF/A, tagged PDF and PDF/UA

- **PDF/A** (`DocumentMetadata.PdfConformance`): PDF/A-2b, 2u, 2a, 3b, 3u, 3a. `PdfA = true` still means PDF/A-2b.
  A PDF/A level adds the sRGB output intent and XMP identification, converts CMYK JPEG to RGB and refuses fonts whose
  licence forbids embedding. Level "a" is tagged and needs `DocumentMetadata.Language`.
- **Tagged PDF and PDF/UA-1** (`DocumentMetadata.Accessibility`: `Tagged` or `PdfUA1`; combinable with any PDF/A
  level). The structure tree is inferred from the layout: paragraphs, headings H1–H6, tables (header, body, footer,
  spans) across pages, figures, links; headers, footers, backgrounds, borders and repeated table headers are
  artifacts. Explicit calls: `AlternativeText`, `Decorative`, `List`, `ListItem`, `ListLabel`, `ListBody`,
  `Paragraph`. `PdfUA1` requires a title, a language, alternative texts and tooltips of form fields. Untagged output is
  unaffected by these calls.
- **Metadata:** title, author, subject, keywords, creator, producer and dates go to the Info dictionary; empty values
  are left out. XMP metadata is written only when a PDF/A level, PDF/UA-1 or your own `XmpProperties` require it
  (custom properties get a PDF/A extension schema).

### Forms, attachments and e-invoices

- **AcroForm fields:** `TextField` (single- or multi-line, default value, read-only, max length, font size, tooltip),
  `CheckBox`, `RadioButton` and `SignatureField` (an empty field for signing in a viewer). Every widget has its own
  appearance; no JavaScript, no `NeedAppearances`. Text fields use an embedded Lato subset with Latin-1 and Latin
  Extended-A. Fields keep PDF/A, but Adobe Acrobat Reader opens any PDF/A file read-only until the user enables
  editing, so a form meant to be filled in is better without a PDF/A level.
- **Attachments:** `DocumentMetadata.Attach(...)` / `Attachments` with an `AttachmentRelationship`. Allowed without
  PDF/A and with PDF/A-3; refused with PDF/A-2.
- **E-invoices** (PDF/A-3 required): `AttachFacturX(xml, FacturXProfile)` for Factur-X / ZUGFeRD 2 (Factur-X 1.0.07;
  profiles MINIMUM, BASIC WL, BASIC, EN 16931, EXTENDED, XRECHNUNG) and `AttachIsdoc(xml)` for ISDOC.PDF (ISDOC 6.0.2;
  use PDF/A-3a). LitoPDF checks that the XML is well-formed and of the right kind, **not** its schema or business
  rules.

### Merging and encryption

- **`PdfMerge` / `Document.Merge(...)`** combines LitoPDF documents and existing PDF files (whole or selected pages,
  optionally each under a bookmark); `Underlay` / `Overlay` draw a page of a PDF (letterhead, stamp) under or over the
  pages. Existing PDFs are read by LitoPDF's own parser ([ADR 0002](docs/adr/0002-importing-existing-pdfs.md)),
  including encrypted sources (standard security handler R2–R6). Form fields are flattened. Not kept from merged
  parts: tags, field semantics, named destinations as names (they become explicit destinations), page labels, embedded
  files, optional content configuration, JavaScript, metadata, signatures. A
  merged document never declares PDF/A.
- **Encryption** (`DocumentMetadata.Encryption` or `PdfMerge.Encrypt`, class `PdfEncryption`): AES-256, standard
  security handler revision 6, user and owner password, `PdfPermissions`, optional unencrypted XMP. Refused together
  with PDF/A. Keys come from a secure random generator, so encrypted output differs between runs.

### Generation settings, cancellation and threads

- `DocumentSettings` (per document via `DocumentMetadata.Settings`, or per `GeneratePdf` call): page limit, time limit
  (`TimeoutException`), glyph check, caching, debugging, PDF writer, font subsetting and fonts of this document only.
  Values left `null` take the static defaults of `Settings`, read once when generation starts.
- Cancellation: `GeneratePdf(..., cancellationToken)` throws `OperationCanceledException`; the token and the time limit
  are checked once per page.
- Documents can be generated in parallel; shared state (font registrations, text style caches, encoded images) is
  immutable or concurrent. Register fonts before generating, and prefer `DocumentSettings` to changing `Settings`
  while documents are being generated.

### Performance

CI benchmarks the golden documents on one core (5 000-row grid export, acceptance protocol, a small document) and eight
acceptance protocols in parallel on four cores. The committed baseline ([benchmarks/baseline.json](benchmarks/baseline.json))
was measured on commit `880ab14` (2026-12-11, before 2026.12.3) on a GitHub runner (AMD EPYC 9V74, Ubuntu 26.04.1,
.NET 10.0.16, BenchmarkDotNet CI mode):

| Scenario | Mean time | Allocated | Peak working set (gen0 budget 6 MB) |
|---|---:|---:|---:|
| 5 000-row grid export | 976 ms | 125 MiB | 115 MiB |
| 5 000-row grid export, PDF/UA-1 | 1 439 ms | 183 MiB | 138 MiB |
| acceptance protocol (form with fields) | 9.3 ms | 1.4 MiB | 71 MiB |
| small document | 3.7 ms | 0.8 MiB | 63 MiB |

Version 2026.12.5 (shaping cache) allocates less: a Linux run in `mcr.microsoft.com/dotnet/sdk:10.0`
(`scripts/benchmarks-linux.ps1`, CI mode) measured 113 MiB allocated and a 110 MiB peak for the grid export and
173 MiB allocated for its PDF/UA-1 variant; the other scenarios are unchanged.

Times depend on the machine and are informative. Peak memory is measured in a fresh process with the GC gen0 budget
pinned to 6 MB (`DOTNET_GCgen0size=0x600000`). With default GC settings .NET sizes the gen0 budget from the CPU cache,
so on servers with a large L3 cache the peak is higher. Measured on the same runner type, the grid export peaked at
115 / 121 / 137 / 160 MB with a gen0 budget of 6 / 16 / 32 / 80 MB at about the same speed (80 MB is the default on a
Xeon with 260 MB L3). An application can bound it with the environment variable `DOTNET_GCgen0size`, e.g. `0x1000000`
(16 MB); the runtimeconfig keys are not honoured by .NET 10. Measurements: CONTRIBUTING.md,
[Benchmarks](CONTRIBUTING.md#benchmarks).

## Not supported and known limitations

- No previewer application (the FossPDF previewer tool was removed in 2026.12.0).
- No linearization (fast web view); see [ADR 0002](docs/adr/0002-importing-existing-pdfs.md).
- No digital signatures: `SignatureField` creates an empty field only. PAdES signing is a design, not implemented
  ([ADR 0003](docs/adr/0003-digital-signatures.md)).
- Tagged PDF: no per-element language (a Hebrew or Arabic phrase in a Czech document is not marked with its own
  `/Lang`), no table row headers or `Headers`/`ID` associations, no `ActualText` for glyphs without characters, no
  `Caption`/`Sect`/`TOC` structure.
- The `Canvas` element is rasterised in PDF output.
- SVG: a documented subset ([ADR 0005](docs/adr/0005-svg.md)); no masks, filters, patterns, markers, text on paths or
  per-glyph text positions; SVG text uses one font per run (no fallback fonts).
- Box appearance: no inset shadows, no shadows of text, no blend modes; dashed and dotted borders need one width on every
  side; no gradient per border side and no radial border gradient; corner radii are circular in the public API. A shadow's
  blur is a raster (the colour is vector).
- Line breaking has no dictionary segmentation of Thai, Lao, Khmer and Myanmar (they break at spaces only);
  hyphenation ships Polish and Slovak patterns only (no Czech patterns: register your own) and hyphenates
  left-to-right runs only.
- Justification widens only the spaces between words (letter spacing for one-word lines on request), no glyph
  stretching. OpenType features a font lacks are not synthesised (no fake small capitals or figure styles).
- Bidirectional text: a text block is one paragraph (a paragraph separator U+2029 inside it starts a new bidi
  paragraph, but every line is reordered with the level of the first one); no vertical text; combining marks are
  placed by HarfBuzz (rule L3 is not applied separately); SVG text is not reordered (one run per text element, no
  fallback fonts); a right-to-left block of Latin text only keeps the run-level layout (Text, fast path). Line breaking
  works on the runs in logical order, as for left-to-right text.
- E-invoice XML is not validated against its schema or business rules by the library.
- Paging: `PreventPageBreak()` judges "an empty page" by the content area of the current page, so content that fits
  there but not into the space it gets on the next page (a parent's padding, a repeated table header) moves once and is
  split there. A page condition (`ShowIf`, `ShowOnEvenPages` …) on content in the flow is asked on the page where the
  content is placed; content hidden there counts as done and does not continue on the next page. When `ShowIf` with
  `TotalPages` changes the number of pages, the final layout still uses the count of the first pass. A table cell
  spanning rows that is drawn completely on a page while its later rows move to the next page does not continue its
  border or background there.
- Bookmarks, tagging, form fields, attachments, encryption, PDF/A levels other than 2b and language/XMP settings exist
  only in the default writer, not with `PdfWriter.Skia` or in image and SVG output.

## Differences from QuestPDF 2022.12 code

If you port code written for QuestPDF 2022.12 or FossPDF, change the namespaces to `LitoPDF` and note:

- `PageSizes` are exact (A4 = 595.28 × 841.89 pt, not 595.4 × 842), so pages differ by up to 0.4 pt (A0: 1.5 pt).
- `Rotate(angle)` rotates around the top-left corner; use `RotateAroundCenter(angle)` for a centred rotation.
- The default font is Lato 2.015 instead of Lato 1.104; standard ligatures are off by default (`Ligatures()` turns
  them on); a missing glyph throws by default.
- Text is aligned by advance widths, and line breaking follows UAX #14 (above), so text can wrap and move slightly
  differently.
- Right-to-left text follows the Unicode bidirectional algorithm, and a character missing in the fonts of a text is
  drawn with another registered font (automatic font fallback) instead of failing.
- Text reaches canvases as glyph runs; `DrawTextCommand` and `TextShapingResult.PositionText` were removed.
- The default PDF output comes from LitoPDF's own writer, not from SkiaSharp.
- `GenerateXps()` and the obsolete `Grid` element (`Grid(...)`, `GridDescriptor`) were removed; use `GeneratePdf`,
  `GenerateImages` or `GenerateSvg`, and `Table` or `Row`/`Column`.
- Box calls that follow each other directly style one box (Box appearance, above):
  `Border(1).Background(color).Border(2)` draws one border of width 2, not two borders.

The full list of changes is in the release notes.

## Quality checks

CI ([.github/workflows](.github/workflows)) runs on every push to `main`:

- **build-and-test** on `ubuntu-latest` and `windows-latest`: locked restore, Release build (the shipped libraries
  build with warnings as errors), a vulnerable-package check, unit, regression and example tests, and a minimum
  executed-test count per assembly ([scripts/test-counts.json](scripts/test-counts.json)).
- **validate-pdf**: the golden documents (`Source/LitoPDF.GoldenDocuments`) are checked by `qpdf --check`,
  pdfcpu (relaxed and strict), veraPDF (PDF/A-2b, 2u, 2a, 3b, 3u, 3a and PDF/UA-1), Mustang (Factur-X / ZUGFeRD) and
  the ISDOC 6.0.2 XSD. The ISDOC Schematron is not run.
- **render-compare**: every golden document is rendered by poppler, PDFium and pdf.js and compared with LitoPDF's own
  raster and with the SkiaSharp writer's output, including a self-test that deliberately broken PDFs fail.
- **benchmarks**: allocations more than 10 % over the baseline fail, and so do allocations or peak memory of the
  grid export over the absolute goal of 150 MB; time and peak memory over the baseline only warn.
- **CodeQL** (C#) on every push and weekly.

Adobe Acrobat Reader and macOS Preview are checked by hand ([docs/manual-viewer-check.md](docs/manual-viewer-check.md)).

## Versions and releases

- Version `YYYY.M.patch` (e.g. `2026.12.3`); the patch number restarts every month.
- A release is a signed tag `vYYYY.M.patch` on `main`; the release workflow builds, tests, packs and publishes all
  three packages to nuget.org with Trusted Publishing.
- Release notes: [Source/LitoPDF/Resources/ReleaseNotes.txt](Source/LitoPDF/Resources/ReleaseNotes.txt) (also shown on
  nuget.org).
- Only the latest release receives fixes; report vulnerabilities as described in [SECURITY.md](SECURITY.md).

## Contributing

Build, test, validation and release rules, including the **clean-room rule** (no QuestPDF source code of 2023 or
later may be read or used), are in [CONTRIBUTING.md](CONTRIBUTING.md). See also the
[Code of Conduct](CODE_OF_CONDUCT.md).

## History and license

LitoPDF descends from [QuestPDF](https://github.com/QuestPDF/QuestPDF) at its last MIT-licensed release (2022.12) by
way of [FossPDF](https://github.com/FossPDF/FossPDF.Net), a fork of that state. LitoPDF started from FossPDF's
code (first LitoPDF release 2026.12.0) and develops it independently; nothing is sent back to FossPDF. LitoPDF contains no code from
QuestPDF releases of 2023 or later, which are published under a different, non-open-source licence.

The code is under the [MIT licence](LICENSE.md), with the original copyright notices of QuestPDF and FossPDF kept.
Third-party components (Lato font under the SIL Open Font License 1.1, SkiaSharp, Skia, HarfBuzzSharp, HarfBuzz, the
CC0 sRGB ICC profile) are listed in [NOTICE.md](NOTICE.md).
