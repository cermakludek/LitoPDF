# LitoPDF

LitoPDF is an MIT-licensed .NET library that generates PDF documents from C# code with a fluent layout API
(pages, columns, rows, tables, text, images). It writes PDF with its own managed writer
([ADR 0001](docs/adr/0001-own-pdf-writer.md)); SkiaSharp and HarfBuzz are used for text shaping, font data, image
decoding and the non-PDF outputs. It started as a fork of [FossPDF](https://github.com/FossPDF/FossPDF.Net), itself a fork of QuestPDF at its last
MIT-licensed release (2022.12), and is developed independently; see [History and license](#history-and-license).

This README describes version **2026.12.3**.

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

Elements inherited from QuestPDF 2022.12 and FossPDF: page with header, content and footer; column, row, grid, table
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
- A document stops with `DocumentLayoutException` above **250 pages** by default
  (`Settings.DocumentLayoutExceptionThreshold`, per document `DocumentSettings.MaxPages`); raise it for longer documents.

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
- **Missing glyphs are an error by default:** a character that neither the font nor its fallbacks
  (`TextStyle.Fallback`) contain throws `DocumentDrawingException`, naming the character and the installed fonts that
  have it. With `Settings.CheckIfAllTextGlyphsAreAvailable = false` (or
  `DocumentSettings.CheckIfAllTextGlyphsAreAvailable`) a placeholder box is drawn instead, without warning.
- **Shaping:** HarfBuzz, in the font's design units (exact advances and kerning). Standard and contextual ligatures
  (`liga`, `clig`) are turned off so that text copied or extracted from the PDF stays intact; required ligatures
  (e.g. Arabic `rlig`) stay on. There is no option to turn ligatures back on.
- **Line breaking** follows a documented subset of Unicode UAX #14: breaks after spaces (trailing spaces hang and are
  not measured), after U+200B, after a hyphen-minus (not before a digit, so `ABC-123`, dates and minus signs stay
  whole), after a soft hyphen (a hyphen is shown; left-to-right text only), after U+2010, U+2012 and U+2013, around
  U+2014, after a slash (not between digits). No break at U+00A0, U+202F, U+2007, U+2011, U+2060, U+FEFF. A word wider
  than the line is split between two characters, never inside a cluster. Not covered: CJK and Thai (they break only by
  that last rule), quotation and bracket classes. `WrapAnywhere()` breaks anywhere. Details: CONTRIBUTING.md,
  [Text layout](CONTRIBUTING.md#text-layout-line-breaking-and-alignment).
- **Right-to-left:** `ContentFromRightToLeft()` lays out from the right; left-to-right runs inside keep their order.
  This is **not** the full Unicode bidirectional algorithm.
- Alignment uses advance widths; `RemoveExtents()` measures and places a span by its ink instead.
- Tabs are drawn as spaces.

### Images and drawing

- `Image(...)` from bytes, a file, a stream or a shared `Image` instance. JPEG is embedded unchanged; other formats
  (decoded by SkiaSharp, e.g. PNG, WebP) are written as Flate-compressed RGB or grey with a soft mask for alpha.
  Identical images are embedded once per document; an image instance is encoded once per process.
- The `Canvas` element (free drawing with SkiaSharp) becomes a **raster image** in the PDF, at
  `DocumentMetadata.RasterDpi` (default 72). There is no SVG image element; SVG drawn into a `Canvas` with a library
  such as Svg.Skia (see `Source/LitoPDF.Examples/SvgImageExample.cs`) is rasterised too.

### Output

- `GeneratePdf()` to a byte array, a file or a stream; `GenerateImages()` (PNG per page), `GenerateSvg()` and
  `GenerateXps()` are rendered by SkiaSharp.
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
- Tagged PDF: no per-element language, no table row headers or `Headers`/`ID` associations, no `ActualText` for glyphs
  without characters, no `Caption`/`Sect`/`TOC` structure.
- No SVG image element; the `Canvas` element is rasterised in PDF output.
- Box appearance: no inset shadows, no shadows of text, no blend modes; dashed and dotted borders need one width on every
  side; no gradient per border side and no radial border gradient; corner radii are circular in the public API. A shadow's
  blur is a raster (the colour is vector).
- No full Unicode bidirectional algorithm and no full UAX #14 line-break table (see Text).
- Standard ligatures cannot be turned on.
- E-invoice XML is not validated against its schema or business rules by the library.
- Bookmarks, tagging, form fields, attachments, encryption, PDF/A levels other than 2b and language/XMP settings exist
  only in the default writer, not with `PdfWriter.Skia` or in image, SVG and XPS output.

## Differences from QuestPDF 2022.12 code

If you port code written for QuestPDF 2022.12 or FossPDF, change the namespaces to `LitoPDF` and note:

- `PageSizes` are exact (A4 = 595.28 × 841.89 pt, not 595.4 × 842), so pages differ by up to 0.4 pt (A0: 1.5 pt).
- `Rotate(angle)` rotates around the top-left corner; use `RotateAroundCenter(angle)` for a centred rotation.
- The default font is Lato 2.015 instead of Lato 1.104; standard ligatures are off; a missing glyph throws by
  default.
- Text is aligned by advance widths, and line breaking follows UAX #14 (above), so text can wrap and move slightly
  differently.
- Text reaches canvases as glyph runs; `DrawTextCommand` and `TextShapingResult.PositionText` were removed.
- The default PDF output comes from LitoPDF's own writer, not from SkiaSharp.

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
