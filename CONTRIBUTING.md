# Contributing to LitoPDF

LitoPDF is an open-source (MIT) .NET library for PDF generation, developed as the PDF
engine of business applications (invoices, protocols, orders). It grew out of FossPDF, a fork of QuestPDF at its last
MIT-licensed commit (2022.12). LitoPDF is developed on its own: nothing is sent back to FossPDF;
FossPDF is only a source we may read and take MIT-licensed fixes from.
## Clean-room rule (mandatory, people and AI agents alike)

QuestPDF was MIT-licensed up to release 2022.12. Since 2023 it is source-available under a
licence that forbids copying its code, reverse engineering it and building a competing library.
LitoPDF must stay free of that code, so:

**Allowed sources**

- this repository's code, which descends from the MIT-licensed QuestPDF up to 2022.12 and from FossPDF;
- FossPDF (MIT) code from its repository, under its licence;
- the public documentation and release notes of QuestPDF, **only as a list of features**
  (what exists, not how it is built), and the observable behaviour of the published package
  (rendered output);
- standards and specifications: ISO 32000 (PDF), ISO 19005 (PDF/A), ISO 14289 (PDF/UA),
  Unicode (UAX #9, #14, #29 …), OpenType;
- third-party libraries under their own licences (Skia BSD-3, HarfBuzz MIT, qpdf Apache-2.0 …)
  and their documentation.

**Forbidden**

- reading, searching, quoting or recalling the **source code of QuestPDF 2023 or later**
  (any branch, tag, decompiled package or code snippet from it) while working on LitoPDF;
- decompiling or reverse engineering QuestPDF binaries;
- copying QuestPDF documentation texts (describe features in your own words).

**Names:** existing API names may be kept or mirrored for source compatibility with code written
for QuestPDF. Prefer our own names for new features.

**Sources log:** every non-trivial feature records where its knowledge came from in
`docs/sources-log.md` (standard and section, library docs, observed behaviour). An AI agent
records the sources it used in the same file.

If you are unsure whether a source is allowed, do not use it and ask the maintainers.

## Branches and commits

Work is trunk-based: commits go straight to `main`, no pull requests.
Before a push the build and the tests pass locally; CI runs on every push to `main` and a red
run is fixed at once. No force push. Short local branches are fine as scratch space; they are
fast-forwarded into `main` and not pushed.

## Taking fixes from FossPDF

The FossPDF repository is the git remote `upstream` (read only, nothing is pushed there). When it
changes, a maintainer reads the changes and ports the useful ones into `main` (cherry-pick or by
hand, adapted to the LitoPDF names), with the build and the tests passing before the push.
## Build and test

Requirements: .NET SDK 10 (`Source/global.json`). Everything runs from `Source/`:

```shell
dotnet build LitoPDF.sln -c Release
dotnet test LitoPDF.sln -c Release
```

- Package versions live only in `Source/Directory.Packages.props`; shared build settings in
  `Source/Directory.Build.props` and `.targets`. Restore is locked (`packages.lock.json` files
  are committed; after a version change run `dotnet restore LitoPDF.sln --force-evaluate`).
- The shipped libraries (`LitoPDF`, `LitoPDF.FontSubset`, `LitoPDF.FontSubset.Glue`) build with
  warnings as errors. Fix a warning, do not suppress it; a suppression needs a justification.
- FluentAssertions 8 or later must not be used (commercial licence); tests use AwesomeAssertions.
- Example tests do not open their output. Set `LITOPDF_OPEN_RESULTS=1` to open generated files
  in the default viewer. Benchmarks and tests that need network are `[Explicit]`.
- Example tests that use Windows fonts (Calibri, Consolas, Segoe UI …) have the category
  `WindowsFonts`; on Linux run `dotnet test LitoPDF.sln --filter "TestCategory!=WindowsFonts"`.
- **Test counts in CI.** A crashing test host ends a run early; `dotnet test` then exits non-zero, and in addition
  `scripts/check-test-counts.ps1` reads the trx files and fails when an assembly executed fewer tests than its minimum
  in `scripts/test-counts.json` (profiles `linux`, with the WindowsFonts filter, and `windows`; `[Explicit]` tests do
  not count). When you add tests, raise the numbers in the same commit (the script prints the actual counts; locally:
  `dotnet test LitoPDF.sln -c Release --logger trx --results-directory ../TestResults`, then
  `pwsh scripts/check-test-counts.ps1 -ResultsDirectory TestResults -TestProfile windows`). Lower a number only when
  tests are removed on purpose.
- Code that a document generation runs may run on several threads at once with the same image or font (documents
  generated in parallel share them). `ConcurrentImageEncodingTests` hammers that path; SkiaSharp returns one shared
  managed wrapper per native object (e.g. `SKImage.EncodedData`), so never dispose such a wrapper while another thread
  may use it (see `ImageEncoding.EncodedDataGate`).

## PDF validation

The golden documents (`Source/LitoPDF.GoldenDocuments`) are checked by external validators in the CI
job `validate-pdf`. Run the same checks locally (PowerShell 7 and Docker, on Windows, Linux or macOS):

```shell
pwsh scripts/validate-pdfs.ps1                     # export all golden documents and validate them
pwsh scripts/validate-pdfs.ps1 -Document small     # only the named documents
pwsh scripts/validate-pdfs.ps1 -PdfDir <dir>       # validate existing PDF files instead
```

- `qpdf --check` (structure) and `pdfcpu validate` in relaxed and strict mode gate the build
  (`-PdfcpuStrictGating:$false` reports strict mode only, e.g. for SkiaSharp output, which writes a `%PDF-1.4`
  header but uses the PDF 1.5 key `/Tabs`).
- veraPDF gates PDF/A-2b, 2u, 2a, 3b, 3u, 3a and PDF/UA-1 (the "u" profiles include ToUnicode coverage): the golden
  documents are exported once without a PDF/A declaration (`pdf/`) and once per level (`pdf-a/2b` … `pdf-a/3a`, export
  option `--conformance pdfa3u`), and each level is checked by its own profile, since a file declares exactly one level.
  The level A exports are tagged and declare PDF/UA-1 too (`--conformance pdfa3a,pdfua1`); the PDF/UA-1 profile checks
  `pdf-a/3a`. qpdf and pdfcpu check `pdf/`, `pdf-a/3u` and `pdf-a/3a`. With `-PdfDir` every profile checks that one
  directory.
- E-invoices (gating, over the PDF/A-3a export, where the golden e-invoices are PDF/A-3a + PDF/UA-1, and again over the
  PDF/A-3u export as `mustang-pdfa3u` / `isdoc-xsd-pdfa3u`): every PDF with an embedded `factur-x.xml` / `xrechnung.xml`
  is checked by **Mustang** 2.27.0 (`--action validate --fail-on-warnings`: PDF/A-3, the XML against the Factur-X XSD and
  the EN 16931 / Factur-X Schematron, the `fx:` XMP metadata), every PDF with an `invoice.isdoc` gets the embedded XML
  extracted by qpdf and validated against the **ISDOC 6.0.2 XSD**. The ISDOC Schematron (`isdoc-6.0.2.sch`, XSLT 2) is not
  run: no free validator for it is pinned yet. A golden e-invoice without its XML fails.
- The ISDOC XSDs are **vendored** in `scripts/validators/isdoc/` (their licence allows copying and redistribution with
  the copyright notice, kept in `NOTICE.md` there; SHA-256 checked by the script), so CI never depends on isdoc.cz. The
  Mustang jar comes from Maven Central (pinned SHA-256); CI keeps `artifacts/validator-tools` (qpdf, pdfcpu, Mustang) in
  `actions/cache` keyed by the hash of `scripts/validate-pdfs.ps1`, which holds every pin; a cache miss downloads again.
- pdfcpu strict mode reports `/AFRelationship` as a PDF 2.0 key, but ISO 19005-3 annex E adds it to PDF 1.7 (a PDF/A-3
  file must declare `%PDF-1.n`). For that complaint strict mode checks a copy with the key renamed (same length, offsets
  unchanged), so the rest of the file still gates.
- veraPDF validates each profile's documents in one batch. Any exception while it processes one file (it logs
  `WARNING: <file> doesn't appear to be a valid PDF.` and exits 9) leaves only that file's job without a validation
  report; the script reads the report whatever the exit code, validates such a file once more on its own (logged as a
  warning, noted in `results.md`, report `verapdf/verapdf-<profile>.retry-<document>.xml`) and fails it as an error if
  there is still no report. Files with a report, compliant or not, are never re-run, so rule failures always gate.
- Reports go to `artifacts/pdf-validation` (in CI the artifact `pdf-validation`): `results.md` (document ×
  check matrix, also the job summary), `junit.xml`, `verapdf-rules.md` and the raw output of every tool.
- Tool versions are pinned in the script: Docker images by digest (veraPDF, Debian, Eclipse Temurin 21 JRE), the qpdf
  and pdfcpu release binaries, the Mustang CLI jar (Maven Central) and the vendored ISDOC schemas by SHA-256 (verified
  after download, cached in `artifacts/validator-tools`); every validator runs without network. Update a version together
  with its checksum or digest.

### PDF/A

LitoPDF's own writer produces PDF/A-2b, 2u, 3b and 3u (ISO 19005-2/-3), chosen per document with
`DocumentMetadata.PdfConformance`; the older `DocumentMetadata.PdfA = true` still means PDF/A-2b. The SkiaSharp writer
supports only PDF/A-2b and refuses the other levels.

- **Every document** has the Info dictionary (title, author, subject, keywords, creator, producer, dates). Text that is
  empty or only whitespace is written nowhere (no empty `/Title`, no empty `dc:title`).
- **The XMP metadata stream** (uncompressed, equal to the Info dictionary: `dc:title`, `dc:creator`, `dc:description`,
  `pdf:Keywords`, `pdf:Producer`, `xmp:CreatorTool`, `xmp:CreateDate`, `xmp:ModifyDate`, `xmp:MetadataDate`, the dates
  with the same offset as the Info dates) is written only when something requires it: a PDF/A level, PDF/UA-1 (the
  `pdfuaid` identification) or `XmpProperties` of the caller (before 2026.12.3 every document had it). A plain
  document is about 3 kB smaller and is described by its Info dictionary alone, as ISO 32000-1 allows.
- **A PDF/A level adds** the sRGB output intent (`GTS_PDFA1`, the CC0 profile
  `Source/LitoPDF/Resources/ColorProfiles/sRGB-v2-magic.icc`, 736 bytes), the identification (`pdfaid:part`,
  `pdfaid:conformance`), decodes CMYK JPEG to RGB (no DeviceCMYK under an RGB output intent) and refuses fonts whose
  licence forbids embedding (OS/2 `fsType` 2).
- A page that uses transparency (constant alpha, an image with alpha) gets a page group with `/CS /DeviceRGB`.
- Every glyph code has a ToUnicode entry; a glyph without characters of its own (a combining mark drawn as a further
  glyph of its cluster) maps to an empty string, so the "u" levels hold and the text is extracted once.
- `DocumentMetadata.Language` writes `/Lang` and `dc:language`; `DocumentMetadata.XmpProperties` adds own text
  properties, each namespace described by a PDF/A extension schema (veraPDF rejects undescribed properties).
- Level "a" (`PdfA2a`, `PdfA3a`) is a tagged PDF and needs `Language`; see Tagged PDF and PDF/UA below.
- The writer's PDF/A tests are in `LitoPDF.UnitTests/Pdf/PdfAConformanceTests.cs` and
  `LitoPDF.RegressionTests/PdfAConformanceTests.cs`; conformance itself is proven by veraPDF over the golden documents.

### Tagged PDF and PDF/UA

`DocumentMetadata.Accessibility` (`None` default, `Tagged`, `PdfUA1`) makes the own writer write a tagged PDF
(ISO 32000-1 14.6–14.8): a structure tree, marked content with MCIDs and a parent tree, artifacts, `/MarkInfo`,
`/ViewerPreferences /DisplayDocTitle`, `/Tabs /S` on pages with links. `PdfUA1` adds `pdfuaid:part 1` to the XMP
(with its extension schema in a PDF/A file) and enforces a title, a language and alternative texts. `PdfA2a`/`PdfA3a`
imply tagging; PDF/UA-1 combines with any PDF/A level (e.g. `PdfA3a` + `PdfUA1`). Untagged output is byte-identical
whatever semantic calls the document makes.

- **Inferred from the layout** (`Elements`): a text block is `P` (no `P` inside an element that holds text: a
  heading, cell, label, link, figure); `Heading(level)` is `H1`–`H6` with levels made consecutive like the outline
  (a document never skips a level or starts below `H1`); a table is one `Table` over all its pages with `THead`
  (`TH`, `/Scope /Column`), `TBody` and `TFoot` (`TD`), `TR` per row, `RowSpan`/`ColSpan` attributes (a table
  with header rows but no body has its rows directly in `Table`); images and `Canvas` drawings are `Figure`;
  hyperlinks and section links are `Link` with an `OBJR` to the annotation, `/StructParent` and `/Contents` (the
  link text, else its target).
- **Artifacts**: page header and footer (`/Pagination` `/Header` or `/Footer`), non-primary layers (page background
  and foreground, watermarks), every filled shape outside a figure (backgrounds, borders, lines, underlines), the
  before-content of a decoration (a table header) on the pages after its first and its after-content (a table footer)
  on every page but the last (`/Pagination`), and `Decorative()`. Links inside an artifact get a `Link` element of
  their own.
- **Semantic calls** (`Fluent/SemanticExtensions.cs`): `AlternativeText(text)` (a `Figure` with `/Alt`; its content
  is the figure), `Decorative()`, `List()`, `ListItem()`, `ListLabel()`, `ListBody()` (content of a list item
  outside its label goes into a body), `Paragraph()`.
- **Code**: `Pdf/Tagging/StructureTree.cs` (scopes keyed by the layout element, lazy creation of elements, marked
  content, parent tree, writing), `ContentStreamBuilder` (`BDC`/`BMC`/`EMC`), `PdfFileWriter.WritePackedObject` (structure objects go into compressed object streams, and the file then ends with a cross-reference stream: the tagged 5 000-row export is 1.8 MB instead of 7 MB; untagged files keep the classic table), `PdfDocumentCanvas.StructureOf(canvas)`
  for elements. Tests: `LitoPDF.UnitTests/Pdf/TaggingTests.cs` with `TaggedPdfReader` (reads the tree of an
  uncompressed PDF); manual screen-reader check in `docs/manual-viewer-check.md`.
- **Not yet**: per-element language, table row headers and `Headers`/`ID` associations, form fields (B3),
  `ActualText`/`Alt` for glyphs without characters, `Caption`/`Sect`/`TOC` structure.

### Attachments and e-invoices

LitoPDF's own writer embeds files associated with the whole document (`Source/LitoPDF/Pdf/EmbeddedFiles.cs`):
`DocumentMetadata.Attachments`, or `metadata.Attach(fileName, bytes, mimeType, relationship, description, creationDate,
modifiedDate)`; `AttachmentRelationship` is `Source`, `Data`, `Alternative`, `Supplement` or `Unspecified`.

- Each file is an embedded file stream (`/Type /EmbeddedFile`, `/Subtype` the media type, Flate as the other streams,
  `/Params` with `/Size`, the MD5 `/CheckSum`, `/CreationDate` and `/ModDate`) with a file specification (`/F` = `/UF` =
  the file name, `/EF`, `/Desc`, `/AFRelationship`). The catalog lists them in the `EmbeddedFiles` name tree (keys sorted
  by bytes, so viewers show them as attachments) and in `/AF` (ISO 19005-3 associated files), in the caller's order.
- Attachment dates default to the document's dates, never to the clock; the output stays deterministic.
- With `DocumentMetadata.Encryption` (no PDF/A) the embedded file streams and every string of the file specifications and
  the name tree (names, descriptions, dates, checksums) are encrypted like the rest of the document; test
  `AttachmentTests.EncryptedDocument_EncryptsTheEmbeddedFiles_AndOpensWithTheUserPassword`.
- Rules (checked before the first page): unique file names; PDF/A-2 (2a, 2b, 2u) refuses attachments (it allows only PDF/A files,
  which LitoPDF cannot verify); PDF/A-3 and no conformance allow any file; the SkiaSharp writer refuses attachments.
- **Factur-X / ZUGFeRD 2** (`metadata.AttachFacturX(xml, FacturXProfile.En16931)`, Factur-X 1.0.07 chapter 6): the CII
  XML as `factur-x.xml` (`xrechnung.xml` for XRECHNUNG), `text/xml`, relationship Data for MINIMUM and BASIC WL and
  Alternative otherwise (Source and Data allowed for BASIC, EN 16931, EXTENDED); the XMP extension schema
  `urn:factur-x:pdfa:CrossIndustryDocument:invoice:1p0#` (prefix `fx`: `DocumentType` INVOICE, `DocumentFileName`,
  `Version` 1.0, `ConformanceLevel`) through `XmpProperties`. The XML's guideline (BT-24) must match the profile.
- **ISDOC.PDF** (`metadata.AttachIsdoc(xml)`, ISDOC 6.0.2 section 3.2): the ISDOC document as `invoice.isdoc`,
  `text/xml`, relationship Alternative (default) or Source; the root element `Invoice` or `CommonDocument` of version 6,
  UTF-8. `AttachIsdocPublicAdministrationMetadata` adds `metadata-invoice-nsessl.xml` (Supplement); further supplements
  (`#ef=name` in the ISDOC) are plain attachments with `Supplement`. ISDOC 6.0.2 asks for PDF/A-3**a**: use `PdfA3a`
  (best with `Accessibility = PdfUA1`).
- Both e-invoice profiles require PDF/A-3 (`PdfA3a`, `PdfA3b` or `PdfA3u`). LitoPDF checks that the XML is well-formed
  and of the right kind, not its schema or business rules: the caller validates the XML where it creates it.
- Tagged documents (PDF/UA-1, level "a"): ISO 14289-1 7.11 requires `/F` and `/UF` in the file specification (always
  written) and recommends `/Desc`; a tagged document gets the file name as `/Desc` when the caller gives no description.
  Embedded files are not part of the structure tree (they are document-level associated files, not page content).
- Golden documents `isdoc-invoice` and `factur-x-invoice` (`Documents/EInvoice.cs`): one invoice model renders the page
  and writes both XML forms, so they agree. They exist only as PDF/A-3 (`GoldenDocument.PdfA3Only`: PDF/A-3a + PDF/UA-1
  unless the export asks for 3b or 3u; the PDF/A-2 exports skip them); with the Skia writer (render parity only) they
  carry no attachment.
- Tests: `LitoPDF.UnitTests/Pdf/AttachmentTests.cs` (structure read back, rules, profiles, XMP, determinism); the golden
  e-invoices are validated by veraPDF, Mustang and the ISDOC XSD (PDF validation above).

### PDF writer

`Settings.PdfWriter` chooses the writer of `GeneratePdf`: `LitoPdf` (the default, the own managed writer,
`Source/LitoPDF/Pdf`, see `docs/adr/0001-own-pdf-writer.md`) or `Skia` (SkiaSharp's `SKDocument`, the former output,
kept for comparison). The environment variable
`LITOPDF_PDF_WRITER=litopdf` (or `skia`) sets the default for a whole process, e.g. a test run. The golden documents
are exported with a chosen writer by `LitoPDF.GoldenDocuments export <dir> --writer litopdf`; validate them with
`pwsh scripts/validate-pdfs.ps1 -PdfDir <dir>` (the own writer writes `%PDF-1.7`, so pdfcpu strict mode passes too).
The writer's unit tests (`LitoPDF.UnitTests/Pdf`) keep their PDFs in `bin/<configuration>/net10.0/litopdf-writer`.
`DocumentMetadata.Compression = PdfCompression.None` writes the streams uncompressed, to read a PDF's content while
debugging (`Fastest` and `SmallestSize` trade size for speed; the default is `Optimal`).

Features beyond what Skia can write go to `ICanvas` as calls the Skia canvases ignore, e.g. the document outline
(`Bookmark`, `Heading`, `DrawBookmark`, `Pdf/PdfOutline.cs`; tests in `LitoPDF.UnitTests/Pdf/OutlineTests.cs`).

**Vector drawing** (`docs/adr/0004-vector-drawing.md`): `ICanvas.Save`, `Restore`, `Transform`, `MultiplyOpacity`,
`ClipPath`, `FillPath` and `StrokePath` with the internal types of `Drawing/Vector` (`VectorPath` of lines and cubic
curves, quadratic curves and arcs converted; rounded rectangles; `SolidPaint`, `LinearGradientPaint`,
`RadialGradientPaint` with stops, spread and transform; `StrokeStyle`) are implemented by every canvas with the same
geometry. The own writer writes paths in page coordinates, gradients as shading patterns (types 2 and 3, functions of
types 2 and 3, repeat and reflect as stitched periods) and translucent stops as a luminosity soft mask; opacity is the
constant alpha of the graphics state. The internal element `VectorDrawing` (`container.VectorDrawing(...)`) draws
through it (a `Figure` when tagged); public elements build on it. Documents that do not use it keep their bytes.
Tests: `LitoPDF.UnitTests/Pdf/VectorDrawingTests.cs`, `VectorPathTests.cs`, `VectorDrawingRasterTests.cs`; golden
document `vector-primitives`.

**Box appearance** (`docs/adr/0006-box-appearance.md`): one internal element `Elements/StyledBox` (the former `Background`
and `Border` are subclasses of it) draws shadows, background, the content (optionally clipped) and the border with rounded
corners, three border alignments, colours per side, dashes, dots and gradients through the vector contract; a box without
the new features draws exactly as before (all golden documents byte-identical). Two calls joined the contract: `SaveLayer`
(group opacity: in the own writer a transparency group form XObject `/I true /CS /DeviceRGB` with its own resources,
painted by `q /Gn gs /Fmn Do Q`; its content stream writes every inherited state parameter at first use; tagged content
inside it is referenced by marked-content references with `/Stm` and the form's own `/StructParents`; Skia: `SaveLayer`)
and `FillBlurredPath` (soft shadows: Skia's blur mask filter; the own writer rasterises the same blur into a DeviceGray
image, 150–300 DPI, PNG Paeth predictor, painted by a luminosity soft mask under a vector colour fill; no `/Interpolate`,
which PDF/A forbids). Tests: `LitoPDF.UnitTests/Pdf/BoxAppearanceTests.cs`, `BoxAppearanceRasterTests.cs`; golden document
`box-appearance`.

**SVG** (`docs/adr/0005-svg.md`): `container.Svg(...)` and `SvgImage` draw a documented SVG subset through the vector
drawing contract with an own parser (`Source/LitoPDF/Drawing/Svg`; no SVG library in the shipped package: the Svg.Skia
family depends on the MS-PL Svg.Custom and on HarfBuzzSharp 14). The XML reader processes no DTD and resolves nothing,
references stay inside the document, and the compiled drawing is limited in nodes, path segments, depth and size; keep
it that way when adding features (never load a file or URL named by an SVG). SVG text goes through the text engine with
the document's fonts (registered families only, else the surrounding default text style). Tests:
`LitoPDF.UnitTests/SvgGraphics` — `SvgReferenceRasterTests` compares LitoPDF's raster with Svg.Skia's (a test-only
reference renderer) per feature, `SvgPdfTests` the own writer's output, `SvgParsingTests` the parsers and the model,
`SvgSecurityTests` hostile input; golden document `svg-graphics`. A feature added to the parser gets a sheet in
`SvgReferenceRasterTests` when Svg.Skia supports it.

### Form fields

Interactive form fields (AcroForm, ISO 32000-1 section 12.7) are elements of the fluent API
(`Fluent/FormFieldExtensions.cs`): `TextField(name, TextFieldOptions)` (single-line or multi-line, default value, read-only,
max length, font size, tooltip), `CheckBox(name, isChecked)`, `RadioButton(group, value, selected)` and
`SignatureField(name)`. The field covers the space the parent gives the element; borders and labels are ordinary content.
The element calls `ICanvas.DrawFormField`, which the Skia canvases ignore (images, SVG and the Skia PDF show the
content only); the own writer collects the widgets in `Pdf/Forms/PdfForm.cs` and writes fields, widgets and the
`/AcroForm` dictionary after the last page.

- **Structure**: one dictionary that is field and widget for a field drawn once; a parent with `/Kids` for a field drawn
  several times (same name = same field, same kind required) and for every radio group. Widgets: `/F 4` (print), `/P`,
  `/Rect` (bounding box of the element), `/AP` with only `/N`; check boxes and radio buttons `/MK /CA (4)` (check style), a
  stroked check mark as the on state and an empty `/Off` state. No `NeedAppearances`, no actions, no JavaScript.
- **Values and flags** follow the former post-processor of the host application (`docs/forms-compatibility.md`): text `/V ()` when empty,
  single-line DoNotScroll (`/Ff 8388608`), multi-line `/Ff 4096`; radio groups `/Ff 32768` with `/V /Off` until chosen;
  check boxes `/Yes` / `/Off`; signature fields `/FT /Sig` without a value. A default value is written as `/V` and `/DV`.
- **Form font**: text fields use `/DA (/Lato <size> Tf 0 g)` with `/DR` holding an embedded subset of Lato Regular
  (`Pdf/Forms/FormFont.cs`): Basic Latin, Latin-1, Latin Extended-A and common punctuation (328 glyphs, about 28 kB), so
  a value typed later in Czech, Slovak, Polish or German has its letters in the file; plus the glyphs of default values.
  The full Lato (657 kB) would make a one-page protocol ten times larger. Default values are drawn into the appearance
  stream with this font (one glyph per character, no shaping, lines broken at spaces); a character the font lacks fails the
  document instead of writing `.notdef`.
- **PDF/A**: fields keep PDF/A-2/3 (appearance for every widget, only embedded fonts, no forbidden keys); veraPDF checks
  the golden `acceptance-protocol` at every level. A viewer that fills a PDF/A form may break the conformance with its
  own appearance, and Acrobat opens PDF/A files read-only until the user enables editing: a document meant to be filled is
  usually better without a PDF/A level.
- **Rendering comparison**: PDFium without a form environment and pdf.js in canvas mode (`AnnotationMode.ENABLE_FORMS`)
  leave widgets out, poppler draws their appearance, and the Skia-writer reference has no fields at all. The golden
  documents therefore keep their fields empty (appearance without marks), and the parity check passes unchanged. A golden
  document with a filled field would need either `annotationMode: ENABLE` in pdf.js plus `init_forms()` in PDFium, or a
  `KNOWN_DIFFERENCES` entry for its page.
- **Tagged PDF**: every widget gets a `Form` structure element of its own in the current scope, whose only kid is an OBJR to the widget, and `/StructParent` on the widget (`StructureTree.AddWidgetAnnotation`); pages with widgets get `/Tabs /S`; the field's `/TU` (tooltip) is its accessible name, and PDF/UA-1 refuses a field without one. Labels next to fields stay ordinary tagged text. The golden `acceptance-protocol` passes veraPDF PDF/UA-1, 2a and 3a.
- **Encryption** (`DocumentMetadata.Encryption`): fields, widgets, the AcroForm and the appearance streams are written through the`n  writer like every object, so their strings (`/T`, `/TU`, `/V`, `/DV`, `/DA`) and streams are encrypted; the form font's`n  program, compressed once per process, is encrypted per document.`n- Tests: `LitoPDF.UnitTests/Pdf/FormFieldTests.cs` (fields read back with PdfPig, appearances, form font, PDF/A, tagging, encryption,
  determinism) and the compatibility harness `ReferenceAcceptanceForm.cs` (faithful copies of the host application's reader of the signed
  protocol and of its form filler).

### Merging, layers and encryption

`PdfMerge` composes one PDF from LitoPDF documents and existing PDFs: whole documents or selected pages
(`PageSelection`), optionally each part under a top-level bookmark; `Underlay`/`Overlay` draw pages of a PDF (a
letterhead, a stamp) under or over the output pages as Form XObjects (`PdfLayer.Repeat` the same page, `PdfLayer.PerPage`
page n on page n, `OnPages` to restrict). `Document.Merge(...)` is the short form.

- **Reading existing PDFs**: the own reader `Source/LitoPDF/Pdf/Reading` (docs/adr/0002-importing-existing-pdfs.md, why
  not PdfPig or qpdf): classic and stream cross-references, object streams, incremental updates, repair by scanning,
  encrypted sources (standard security handler R2–R6, opened with the given or the empty user password).
- **Kept**: page boxes, rotation (also inherited), resources and contents (copied as they are, identical objects written
  once across all parts), annotations (links between copied pages of the same source remapped, named destinations made
  explicit, links to pages not copied and JavaScript/Launch actions left out), the outlines of the parts (items whose
  page is copied). **Form fields** are flattened into the page (their current appearance; `FormFields(PdfFormFields.Drop)`
  leaves them out). **Not kept**: tags, field semantics, named destinations as names, page labels, embedded files,
  optional content configuration, JavaScript, the parts' metadata and signatures. A merge never declares PDF/A.
- **Encryption**: `DocumentMetadata.Encryption` or `PdfMerge.Encrypt` (`PdfEncryption`): AES-256, standard security handler
  revision 6 (`/V 5 /R 6`, crypt filter `AESV3`, catalog extension ADBE level 3), user and owner password, `PdfPermissions`
  (the bits of `/P`), `EncryptMetadata` (false keeps the XMP readable). PDF/A plus encryption is refused, the Skia writer
  refuses encryption. A tagged document (PDF/UA allows encryption) packs its structure into object streams: the objects in an object stream are written plain and the stream is encrypted as a whole, the cross-reference stream and the encryption dictionary are never encrypted (ISO 32000-1 sections 7.5.7, 7.5.8.2, 7.6.1). The file key, salts and IVs come from a secure generator; tests inject a deterministic
  `RandomNumberGenerator` for byte-identical output.
- **Linearization** (fast web view) is not implemented; why and the estimate are in ADR 0002. Digital signatures (PAdES)
  are designed in `docs/adr/0003-digital-signatures.md`.
- Tests: `LitoPDF.UnitTests/Pdf/Merging` over the fixtures in `LitoPDF.UnitTests/Resources/Pdf` (a LitoPDF document and
  its qpdf variants with object streams, linearized and encrypted R3/R4/R6; strings at every nesting level, encrypted;
  PDF/A-2b from LibreOffice), read back with PdfPig. Their outputs land in `bin/<configuration>/net10.0/litopdf-writer`
  (`merge-*.pdf`, `encrypted-*.pdf`); validate them with `pwsh scripts/validate-pdfs.ps1 -PdfDir <dir> -VeraPdfGatingProfiles ''`.
  A file named `<name>.password-<user password>.pdf` is opened with that password by qpdf and pdfcpu, and every encrypted
  file must show AES-256 revision 6 in `qpdf --show-encryption` (check `qpdf-encryption`).

## Rendering comparison

The CI job `render-compare` checks that the golden documents of the own PDF writer look right in real viewers. Run it
locally the same way (PowerShell 7 and Docker):

```shell
pwsh scripts/render-compare.ps1                                  # all golden documents, all three renderers
pwsh scripts/render-compare.ps1 -Document small,leave-request    # only the named documents
pwsh scripts/render-compare.ps1 -Renderer pdfium -SkipSelfTest   # one renderer, no self-test
pwsh scripts/render-compare.ps1 -PdfDir <dir>                    # existing PDFs named <golden document>.pdf
```

- Every page (heavy documents: the first 3) is rendered at 150 DPI by **poppler** (`pdftoppm`), **PDFium** (`pypdfium2`,
  the engine of Chrome and Edge) and **pdf.js** (`pdfjs-dist` in Node with `@napi-rs/canvas`, the engine of Firefox),
  each in a container without network. PDFium draws at exactly 150/72 pixels per point (`render.py`,
  `FPDF_RenderPageBitmapWithMatrix`), as the other two do: `PdfPage.render` stretches the page onto a bitmap of whole
  pixels, and the Skia-writer reference rounds its MediaBox to whole points (842 × 595 for an exact A4 landscape page of
  841.89 × 595.28), so the same content was drawn at two slightly different scales and drifted by up to a pixel. Versions are pinned in `scripts/render-compare/` (base images by digest, the
  Debian poppler packages by exact version, Python packages by SHA-256 in `requirements.txt`, npm packages by
  `package-lock.json`); the script tags the images by a hash of those folders. Update a pin together with its lock or
  hash file, as the comments in the two `Dockerfile`s describe, and record it in `docs/sources-log.md`.
- Checks per renderer and document, all gating:
  - **pages**: page count, page size in points (within one reference pixel) and no renderer error or warning;
  - **raster**: each page against LitoPDF's own Skia raster (`LitoPDF.GoldenDocuments images <dir> --dpi 150`);
  - **parity**: each page against the same renderer's drawing of the Skia-writer PDF (`export --writer skia`). Same
    rasterizer, so only the PDF content can differ. This check lives as long as the Skia writer (until the Skia writer is removed).
- Comparison (`scripts/render-compare/python/compare.py`): a pixel matches when every channel lies within the range of
  that channel in the (2r+1)² neighbourhood of the other image, checked both ways; it differs when it lies more than T
  outside. A differing pixel whose 2 × 2 block differs completely is a core pixel; the **blob** is the largest number of
  core pixels in a 12 × 12 window (5.8 pt, about one glyph). Cross-renderer noise is one pixel wide (glyph edges, stems
  snapped to the next pixel column), a defect is an area. A page fails when the blob or the share of differing pixels is
  over the limit:

  | Check | r | T | Blob limit | Share limit | Golden maximum (Windows / Linux reference) |
  |---|---|---|---|---|---|
  | raster | 2 px | 48 | 24 | 0.5 % | blob 12, share 0.14 % |
  | parity | 1 px | 24 | 2 | 0.05 % | blob 0, share 0.028 % |

  The raster check cannot tell one changed letter from the hinting of another rasterizer (DirectWrite and FreeType
  move a heading by up to 2 px at 150 DPI, PDFium snaps a 1 pt rule to two full pixel rows), so it is calibrated to catch
  what is visible at a glance; the parity check catches the single-glyph and 1 pt defects (smallest self-test blob: 5,
  one glyph replaced in `invoice-request`).
- **Self-test** (part of every run, `-SkipSelfTest` to leave it out): `mutate.py` breaks copies of `leave-request`,
  `invoice-request` and `images` on page 1 like writer bugs would: last glyph of a text run removed or replaced, one line
  of text moved 1 pt, a 1 pt rule removed, a fill colour swapped (BGR), the watermark transparency dropped, the largest
  text removed, the largest image not painted or mirrored. Every mutation must fail the parity check in every renderer,
  the visible ones (transparency, largest text, image) also the raster check; a mutation that passes fails the run (the
  tolerance has become too loose).
- **Known differences** (`KNOWN_DIFFERENCES` in `compare.py`) relax one check on one page of one document in one
  renderer, each with the investigated reason. PDFium snaps an image to whole device pixels, so the
  `Canvas` element (an image in the own writer, vector paths in the Skia writer) can move by 1 px against the parity
  reference; the chart is therefore alone on page 2 of `images`. Page 2 of `vector-primitives` (repeated and reflected
  gradients, a gradient under opacity) has no parity check worth the name in any renderer: the Skia writer encodes
  periodic gradients as PostScript calculator functions that pdf.js draws in other colours and every renderer samples
  differently at the period edges, and poppler ignores the paint alpha of the Skia writer's gradient under opacity. The
  raster check, against Skia's own raster, gates that page with the full tolerance. In `box-appearance` PDFium alone
  places the dots of the dotted borders (a dash pattern of zero-length dashes with round caps, which the Skia writer bakes
  into geometry instead) up to half a gap apart from SKPDF's dots; its parity limit on that page is raised just above that
  (blob 64, share 0.15 %), poppler and pdf.js keep the full tolerance and PDFium's raster check passes unchanged.
- Reports go to `artifacts/render-compare` (in CI the artifact `render-compare`): `results.md` (document × renderer
  matrix with the worst share and blob of both checks, failures, self-test table; also the job summary), `junit.xml`,
  `compare/<renderer>/` with the expected, actual and diff PNG of every failed page (diff: reference in light grey,
  differing pixels orange, core pixels red), the PDFs, the reference and the renderings.
- A failure: open the diff PNG. If all three renderers fail the same way, it is the writer (fix it in
  `Source/LitoPDF/Pdf` with a unit test); if one renderer fails alone, compare its rendering with the other two before
  calling it a renderer limitation, and document such a limitation here.
- Adobe Acrobat Reader and macOS Preview are checked by hand: `docs/manual-viewer-check.md`.

## Text layout: line breaking and alignment

Line breaking (code: `Drawing/LineBreaking.cs`, `Drawing/LineBreakData.g.cs`, `Drawing/Hyphenation.cs`,
`Elements/Text/Items/TextBlockSpan.cs`, `Elements/Text/TextBlock.cs`):

- **Line breaking** is the full Unicode Line Breaking Algorithm, UAX #14 revision 57 (Unicode 18.0), with the default
  rules LB2–LB31 and no tailoring. Unicode 18.0 rather than the 16.0 of .NET 10's `CharUnicodeInfo`: the line-break data
  does not depend on .NET, and 18.0 is the latest released UCD (it makes U+00AD class HH, U+2012/U+2013 class BA and
  forbids a break between BA and GL, LB12a). `LineBreaking.FindBreaks` computes, for a span's text, the break before
  every UTF-16 index in one pass: code points are classified with the generated table, LB9/LB10 merge combining marks
  and ZWJ into the unit before them, then each rule is evaluated between neighbouring units with the look-behind and
  look-ahead the rules need. LB1 uses the default resolution: AI, SG, XX → AL; SA → CM for Mn/Mc, else AL (Thai, Lao,
  Khmer and Myanmar break only at spaces: no dictionary segmentation); CJ → NS. A span's text is one unit of the
  algorithm (`sot`…`eot`); the text block allows a break between two spans, as before. A span split into pieces by the
  font fallback or the bidi algorithm breaks as one text: `TextBlock.ResetState` computes the opportunities of the whole
  span text once and gives each piece its slice (`TextBlockSpan.ContextBreaks`), which the piece's line breaking and the
  boundary between two pieces use (a date "15/12/2026" drawn as "15" in an Arabic font and "/12/2026" in Lato does not
  break after "15/"); hyphenation points stay per piece. Mandatory breaks (BK, CR, LF, NL) are ordinary opportunities
  inside a span (the fluent API splits the text at line feeds).
- **Data.** `Drawing/LineBreakData.g.cs` is generated by `dotnet run --file scripts/unicode/GenerateLineBreakData.cs`
  (from the repository root; it downloads `LineBreak.txt`, `EastAsianWidth.txt`, `emoji-data.txt` and
  `DerivedGeneralCategory.txt` of the pinned version into `artifacts/`, checks their SHA-256 and writes the file
  deterministically). One byte per code point (class after LB1, QU split into Pi/Pf/other for LB15a/LB15b/LB19,
  East_Asian_Width F/W/H for LB19a/LB30, Extended_Pictographic unassigned for LB30b) in a two-stage table of 44 kB.
  For a new Unicode version: change the version and hashes, run the generator, replace
  `Source/LitoPDF.UnitTests/Resources/Unicode/LineBreakTest.txt`, and check the rules against the new UAX #14
  revision ("Modifications" section).
- **Conformance.** `LineBreakConformanceTests` runs every case of the official `LineBreakTest.txt` (19 346 cases); all
  must pass, none is excluded.
- **Use in the layout.** The break array is computed lazily, when a line of the span is broken for the first time (a
  text that fits its line never classifies anything), rented from the shared array pool and returned with the shaping
  result. The last opportunity that fits wins; a break is used only at a glyph cluster boundary. A run of spaces that
  begins where the line is full hangs at the end of the line when UAX #14 allows a break after it (not after an opening
  bracket, LB14, or before a closing bracket or `!`, LB13, …; the end of a span always allows it); otherwise an earlier
  opportunity is taken. A word is broken between two clusters (emergency break, UAX #14 section 6.1) only when no
  opportunity fits and it is the first item of the line. `WrapAnywhere()` still breaks anywhere.
- **Hyphenation** (`TextStyle.Hyphenate(language)`, `Hyphenation`): opt-in, left-to-right text. Words (runs of letters
  and combining marks that touch no digit and contain no soft hyphen) are hyphenated with Liang's algorithm over TeX
  patterns, with the exceptions of the pattern file and the minimum lengths (left/right) of the pattern authors; a
  hyphenation point is an opportunity that shows a hyphen, like a soft hyphen, and is used only where UAX #14 gives no
  opportunity. Built in: Polish and Slovak patterns of hyph-utf8 (MIT, unmodified in `Resources/Hyphenation`, licence
  `LICENSE-patterns.txt` packed into the package); the Czech hyph-utf8 patterns are GPL 2 and are not shipped
  (`Hyphenation.RegisterPatterns` takes any patterns, a whole TeX pattern file included).
- **Soft hyphens, hyphenation points and zero width spaces**: soft hyphens and zero width spaces are not drawn
  (HarfBuzz gives them the space glyph with no advance, which text extraction would read as a space); the hyphen drawn
  at a soft hyphen or hyphenation point stands for no text (its glyph run entry has no characters), so copied text
  reads the word whole. The same hyphen glyph may also draw a real hyphen-minus elsewhere in the document (the ToUnicode
  map has one entry per glyph and then maps it to `-`), so a run that ends with a break hyphen
  (`GlyphRun.EndsWithBreakHyphen`) carries its text without the hyphen as `/ActualText` (see the OpenType features
  below); extractors that honour it read the word whole in every case.
- **Widths and alignment** use advance widths (pen positions), as typesetting does: a line starts at its first glyph's
  origin and ends after its last glyph's advance. Left, centre and right alignment therefore line up with other text and
  boxes by the font's design, whatever the side bearings of the first and last glyph are (until 2026.12.2 alignment
  subtracted the bearings, which moved text by 0.1–1 pt and a centred rotated watermark by several points). Only a span
  with `RemoveExtents()` measures its ink and is placed by it. Line fitting has always used advances.
- **Shaping units**: HarfBuzz shapes in the font's design units (`UnitsPerEm`), so advances and kerning are exact; until
  2026.12.3 it shaped at 512 units per em, which rounded every advance by up to 1/1024 em and moved the end of a 10 pt
  line by up to 0.35 pt. `TextShaper.FontShapingScale` is kept for compatibility (fallback for a font without units per em).
- **Right-to-left content** (`ContentFromRightToLeft`) aligns inside the line: left, centre and right put the line at
  the left edge, the middle and the right edge (before 2026.12.3 left and centre moved it past the right edge).
- **Justification** (`TextDescriptor.AlignJustify`, `TextParagraphSettings`, `TextBlock.Distribute`): line breaking is
  unchanged; when a line is drawn, its free space (the available width minus the first-line indent minus the line's
  width without its trailing spaces) is divided equally among the spaces U+0020 between the first and the last visible
  content of the line. Every item of the line gets a `GlyphSpacing` in its `TextDrawingRequest`, and
  `TextShapingResult.PositionText` shifts each glyph by the extra space of the widened spaces before it in **buffer order**
  (HarfBuzz output is in visual order for both directions), so the same code justifies left-to-right and right-to-left
  runs; right-to-left lines place their items with `RightToLeftLineLayout.GetDistancesFromRightEdge(elements, widths)`,
  the widened widths. A line of a bidi paragraph drops its hanging spaces first (`BidiLayout.TrimLineEnd`, rule L1),
  then the free space is counted per item (in logical order, which does not change the count), and
  `BidiLayout.ArrangeLine(items, widths)` places the items in visual order (rule L2) with their widened widths, so the
  spaces of right-to-left and mixed lines widen in visual order. Not justified: the last line of a paragraph (its last item ends in it; a `\n` starts a new
  paragraph), the clamped line with the ellipsis, a line with no free space and a line without a space between words
  (unless `letterSpacingForSingleWords`: the free space is then divided among the gaps between glyph clusters and between
  the items). The space glyphs stay in the content stream at their new positions (the own writer positions every glyph
  with `TJ` adjustments; the CID fonts have no single-byte space for `Tw`), so extraction reads one space per gap
  (`ParagraphLayoutTests.Justify_ExtractedTextKeepsOneSpaceBetweenWords`, also with PdfPig's `ContentOrderTextExtractor`).
  Tagged output is unchanged (one `P` per block, the same marked content). Text without `AlignJustify` takes none of
  these paths (byte-identical output). The paragraph settings of a text are one `TextParagraphSettings` shared by its
  blocks (null without settings), and the working objects of a draw (line items, request, justification widths) are one
  thread-static set taken and given back by each `Draw`: anything stored per `TextBlock` stays alive with the element tree
  for the whole document (a first version kept them per block and raised the grid export's peak by 22 MB).
- **First-line indent** (`FirstLineIndent`): `BreakLine` starts the first line of a block (item 0, glyph 0) with the
  indent as used width, `TextLine.Indent` carries it to `Measure` (width) and `Draw` (offset from the start edge, the
  right edge for right-to-left content and for a bidi paragraph whose direction is right to left). Every `\n` paragraph
  is a block of its own, so each is indented.
- **Paragraph spacing** (`ParagraphSpacing`, unchanged): the blocks of one text are the items of a column with that
  spacing.
- **Line limit** (`ClampLines`, `Elements/Text/TextClamp.cs`): one `TextClamp` is shared by the blocks of a text. A
  block's allowance is the limit minus all lines of the blocks before it at the same width (counted once per block and
  width) minus the lines it drew on earlier pages. `NextLine` (used by the line cache and the uncached path) stops at the
  allowance; when text follows the last allowed line (more items, or a later block), that line is broken again in the
  width left beside the ellipsis (`TruncatedLine`) and gets the ellipsis as an extra `TextBlockSpan` in the style of the
  line's last span (`TextLine.Clamped`); drawing it ends the block, and blocks without allowance measure as empty. "…"
  becomes "..." in a font without U+2026; a font with neither (a script font drawing the fallback piece of a span, e.g.
  Noto Sans Hebrew without "…" and ".") gives way to the first font that has the ellipsis, as the automatic font
  fallback chooses. In a bidi paragraph the ellipsis takes the paragraph level, so it ends the line at its logical end
  (the left end of a right-to-left line). The ellipsis spans (`TextClamp.EllipsisSpans`, shared by the blocks of the
  text) are reported to a font subset callback.
- **Line height** (`LineHeight`, unchanged, now documented): `TextLine.From` makes a line as high as the largest
  `LineHeight × (|ascent| + |descent|)` of its items (the font's own metrics from Skia, not the font size) and moves the
  baseline down by the ascent plus half the extra space (half-leading, as CSS does with the font size instead).
- **OpenType features** (`TextStyle.FontFeatures`, an immutable `FontFeatureSet` compared by value, so it keys the font
  and shaper caches; `Fluent/FontFeatureExtensions.cs`): `TextShaper.BuildShapingFeatures` starts from the defaults
  (`-liga`, `-clig`) and applies the style's values (a style without features shapes with exactly the former array).
  Styles combine per tag: an inherited style keeps its own values and takes the parent's other features, an override
  takes the given values. Ligature glyphs need nothing special for extraction: a glyph run gives a cluster's characters
  to its first glyph, so the ToUnicode CMap maps a ligature glyph to all its letters. A glyph can stand for different
  characters in one document (small capitals from `smcp` and `c2sc` share glyphs): `FontResource.Use` reports a glyph
  whose recorded text differs, and `PdfDocumentCanvas.DrawText` then wraps the run in
  `/Span <</ActualText <FEFF…>>> BDC … EMC` (ISO 32000-1 14.9.4) around its text object; only runs of styles with
  features ask, so documents without features keep their bytes. A run gets **one** such span whatever asks for it (glyphs
  shared by other characters, a right-to-left run, a break hyphen at its end): the text is the run's characters in
  logical order (`GlyphRun.LogicalText`, without soft hyphens and bidi controls); spans are never nested, and they nest
  only inside the marked content of a tagged paragraph (`TextEngineInteractionTests`). Mirrored glyphs record their
  mirror in ToUnicode (`GlyphRun.ShownCharactersOf`) before the check, so mirroring alone never counts as a shared glyph.

## Text layout: bidirectional text and font fallback

Code: `Drawing/Bidi` (`UnicodeBidi` the algorithm, `BidiData` the lookups, `BidiData.Generated.cs` the tables),
`Elements/Text/BidiLayout.cs` (the text block as a bidi paragraph), `Elements/Text/FontFallback.cs`,
`TextBlock.ResetState`/`Draw`/`BreakLine`; tests `LitoPDF.UnitTests/Bidi`; golden document `bidi-text`.

- **Unicode data** comes from the UCD by `pwsh scripts/unicode/generate-bidi-data.ps1` (pinned version and SHA-256 of
  every file, cache in `artifacts/unicode-<version>`): Bidi_Class as a two-stage table (blocks of 128 code points,
  41 kB), the paired brackets with their canonical equivalents, Bidi_Mirroring_Glyph; it also writes the conformance
  files into `LitoPDF.UnitTests/Resources/Unicode`. To move to a new Unicode version change the version and the hashes,
  run the script and the unit tests, and update README and NOTICE. Never edit the generated file by hand.
- **Conformance:** `BidiConformanceTests` runs every case of `BidiTest.txt` (class sequences, each paragraph direction
  of its bitset) and `BidiCharacterTest.txt` (code points, brackets): levels (characters removed by X9 excepted) and the
  visual order of one line after L1 and L2. Nothing is excluded; a failing case is a bug in `UnicodeBidi`.
- **Algorithm** (`UnicodeBidi`, UAX #9 revision 52): P2–P3, X1–X10 with the 125-level stack and the overflow counters,
  isolating run sequences (BD13) with sos/eos computed before any level changes, W1–W7, N0 (BD16 with the 63-entry
  stack: an overflow means no pairs in that sequence), N1–N2, I1–I2; per line L1 and L2. The characters removed by X9
  stay in the arrays and get the level of the character before them (section 5.2), which never splits a level run.
  L3 is left to HarfBuzz's mark positioning, L4 to HarfBuzz (it mirrors the characters of a run shaped right to left).
- **Fast path:** `BidiLayout.IsNeeded` searches each span for a character at or above U+0590 (one vectorised
  `IndexOfAnyInRange`) and only then looks up bidi classes: R, AL, AN or an explicit control make the block a bidi
  paragraph. Anything else (Latin, Greek, Cyrillic, punctuation, `ContentFromRightToLeft` with Latin text) takes the
  earlier code unchanged; all golden documents except `bidi-text` are byte-identical, and the grid export is not slower.
- **Bidi paragraph:** the block's items form the paragraph text (a page number as `0`, an embedded element as U+FFFC, a
  span with an explicit `TextStyle.Direction` wrapped in LRI LRO … PDF PDI / RLI RLO … PDF PDI). It is resolved once
  (`TextBlock.ResetState`, after the font fallback), and every span is split where the level or the script changes
  (Common and Inherited characters join the run before them); each piece has one level and is shaped in its direction
  (`TextBlockSpan.BidiDirection`, passed to `TextShaper.Shape`). Pieces of one span are marked
  (`ContinuesInNextItem`): `TextBlock.BreakLine` moves such a piece to the next line with the following one when the
  text has no break opportunity between them (an opening bracket in one font before a word in another; the
  opportunities are those of the whole span text, `TextBlockSpan.ContextBreaks`). Lines are broken over the pieces in
  logical order; `BidiLayout.TrimLineEnd` then drops spaces at the end of the line (L1: they hang), a justified line
  spreads its free space (see Justification), and `BidiLayout.ArrangeLine` orders the pieces by their levels (L2, one
  level per piece) with their widths in the line. The first-line indent is at the start edge of the paragraph
  direction. The pieces are still drawn in logical order. The spaces where the line breaks
  (`BidiLayout.CollectHangingSpaces`: those removed by L1 and those skipped where the line breaks inside a span) are
  drawn after the line's items at its visual end (left of a right-to-left line, right of a left-to-right one), where they
  take no room and draw no background or lines: text extraction without line detection, and copy in viewers, then reads
  a space between the last word of a line and the first word of the next one
  (`TextEngineInteractionTests.MultiLineBidiText_ExtractsWithASeparatorBetweenLines`). Text on the fast path is
  unchanged (its line-end spaces are not drawn, extractors detect the new line by position).
- **PDF output:** a right-to-left glyph run lists its glyphs in the logical order of their characters (each placed
  further left) and is wrapped in `/Span <</ActualText <FEFF…>>> BDC … EMC` with its characters in logical order
  (`ContentStreamBuilder.BeginActualText`, nested inside the marked content of a tagged paragraph). A glyph that HarfBuzz
  mirrored (a ')' drawn for '(') records its Bidi_Mirroring_Glyph in ToUnicode (`GlyphRun.ShownCharactersOf`), so the
  same glyph in left-to-right text keeps its own text (ToUnicode keeps the first text of a glyph). Bidi controls, like
  the soft hyphen and U+200B, are not drawn (HarfBuzz gives them a space glyph without advance).
- **Automatic font fallback** (`FontFallback.SplitWithFontFallback`): per grapheme cluster (`StringInfo`, UAX #29) the
  first option with every visible character of the cluster: the style's font, its `TextStyle.Fallback` chain, then
  (unless `AutomaticFontFallback` is off) every registered family in `DocumentSpecificFontManager.FallbackFamilies()`
  order: document fonts in registration order, then `FontManager.FamilyOrder` (global registrations, Lato first).
  A cluster of the scripts Common/Inherited stays in the current fallback font when that font has it and the next
  cluster of a real script uses the same font (HarfBuzz `GetScript`). System fonts are only named in the error message.
- **Test fonts:** Noto Sans Arabic 2.013 and Noto Sans Hebrew 3.001 (OFL 1.1) live in
  `LitoPDF.GoldenDocuments/Resources/Fonts` (embedded there, linked as content into the unit tests) and are registered
  per document (`DocumentSettings.Fonts`), never globally in tests: a global registration would let other tests find
  Hebrew or Arabic glyphs.

## Structure elements: columns, lazy content, z-index, dynamic components, positions

Code: `Elements/MultiColumn.cs`, `Elements/Lazy.cs`, `Elements/ZIndex.cs`, `Elements/Dynamic.cs`,
`Elements/CapturePosition.cs`, `Fluent/StructureExtensions.cs`; tests `MultiColumnTests`, `LazyTests`, `ZIndexTests`,
`StatelessDynamicTests`, `PositionCaptureTests`; golden document `structure-features`. A document that uses none of
them is byte-identical to before (no extra allocation on the hot paths: the z-index check is one flag of the page
context).

- **MultiColumn.** The layout engine measures without changing state, but how much of a content fits into column 2
  depends on where column 1 ended. The element therefore keeps a second instance of the content (the fluent handler is
  called twice: the *probe*), laid out on a `FreeCanvas` with a page context that does not register sections. Measuring
  a page runs the probe column by column (measure, then draw at the measured height); drawing then draws the real
  content with exactly the column heights found, so both instances stay in step and the content is laid out about
  twice. The probe is reset and replays the columns of the earlier pages when it has run ahead of the real content (the
  element measured again with another size on the same page, `ScaleToFit`, balancing). Filling is sequential (each
  column to the bottom); `Balanced()` bisects, on the page where the rest fits, between the content's one-column height
  divided by the column count and the sequential height (to 0.5 pt). Inside, a column is a page for the content: table
  headers repeat per column, a page break moves to the next column; dividers are filled shapes (artifacts when tagged).
  A stateful dynamic component shared by both instances would be advanced by the probe: create it inside the handler.
- **Lazy.** `LazyElement` has no children until it is first measured in a pass; then it composes the handler's content,
  applies the inherited text style and content direction, caching proxies (when enabled), page context and canvas, and
  resets its state, as the generator does before a pass. When a drawing ends the content (`FullRender`), it is
  released; a later drawing (repeated header, the next pass) composes it again. A page number of a later page inside
  lazy content cannot be detected before the layout, so composing it in a single-pass document throws
  `DocumentLayoutException`. A font subset callback gets the glyphs of lazy content by laying it out once more on a
  `FreeCanvas` (`ComposeForGlyphs`). The debugging element trace does not cover lazy content. In a tagged PDF the
  structure tree keeps the layout elements it uses as keys until the document ends, so lazy content saves less memory
  there. Measured with the on-demand benchmark scenarios (`Scenarios.OnDemand`, not gated):
  `dotnet LitoPDF.Benchmarks.dll peak grid-chunks-5000` and `… grid-chunks-5000-lazy`, the 5 000-row grid export in 50
  tables of 100 rows with "page X of Y" (two passes), one core, reference gen0 budget 6 MB, Windows notebook, .NET 10,
  median of 3 fresh processes; both PDFs are byte-identical:

  | | Peak working set | Peak private bytes | GC heap after the generation | Allocated |
  |---|---:|---:|---:|---:|
  | chunks composed up front | 87.8 MiB | 57.8 MiB | 26.4 MiB | 128.8 MiB |
  | each chunk `Lazy` | 60.8 MiB | 29.4 MiB | 3.1 MiB | 175.8 MiB |

  Lazy content allocates more because it is composed once per pass (twice here); the time was the same within the noise
  (`profile`, about 1.2 s per document on that machine).
- **ZIndex.** `ZIndexElement` only carries a value; the containers with several children (column, row, layers, table)
  find each child's z-index on its chain of single-child elements (`ZIndexOrder.Of`) and paint by a stable sort, only
  when the page context says the document has a z-index (`PageContext.UsesZIndex`, set by the walk before a pass and by
  lazy content). Table cells sort by (content z-index, planning order). Tagged PDF: the structure tree orders children by
  the arrival of their first content, so a reordered container opens a *reorder scope* (`StructureTree.BeginReorder`,
  `BeginSlot(logicalIndex)`, `EndSlot`, `EndReorder`): every sibling's content starts a new marked-content sequence, and
  at the end the kids the siblings added to the enclosing structure element are put back into logical order (ISO
  32000-1 14.7.2: the structure tree, not the content stream, gives the reading order). Table rows and cells are sorted
  by position anyway. Not reordered: inlined elements, decoration (paint in their order); bookmarks follow the
  paint order.
- **Stateless dynamic components.** `IDynamicComponent.Compose(DynamicContext)` without state; `DynamicHost` counts the
  pages of the content being composed (`DynamicContext.ComponentPageIndex`, reset when the content ends or the state is
  reset) and gives a dummy state to the shared proxy, so nothing is copied or restored. The delegate forms wrap a
  function in such a component.
- **Positions.** `CapturePositionElement` asks the canvas for the bounding box of the space it is given
  (`ICanvas.TryGetPageBounds`, a default interface method returning false): the own writer converts its PDF matrix back
  to page space, the Skia canvases and `PositionCanvas` (used by `GetPositions`) track the layout transformation, the
  layout passes on `FreeCanvas` report nothing, so each fragment is recorded once, in the drawing pass, with the page
  size of `PageContext.PageSize`. `DocumentSettings.PositionsCaptured` gets them after the drawing pass.

Box appearance inside these elements is covered by `BoxAppearanceStructureTests` (group opacity, clipping, shadows and
rounded corners in `MultiColumn` with `Lazy` content, under `ZIndex`, page conditions and `PreventPageBreak`: same layout,
every layer painted once, paint order by z-index, logical reading order when tagged). The golden document
`project-overview` is the acceptance document of SVG, box appearance, paging and structure together (a two-page report:
SVG logo and charts, KPI cards, a clipped rounded table, a translucent note, a rotated watermark, two columns, odd and
even page headers); it must not use the `Canvas` element (`ProjectOverviewTests` checks the composed element tree with
`GoldenInspection`) and draws no image.

## Generation: passes, memory, settings and concurrency

Performance and scalability (code: Drawing/DocumentGenerator.cs, Drawing/DocumentSettings.cs, Elements/Text/TextBlock.cs):

- **Passes.** A document is laid out and drawn in **one pass** unless something on a page depends on later pages: a page
  number other than the current one (TotalPages, section page numbers; TextBlockPageNumber.DependsOnLaterPages) or a
  dynamic component (it is told the total). Such a document first runs a counting pass on a FreeCanvas. A font subset
  callback adds its glyph-collecting pass. The output of one and two passes is byte-identical for the same content.
- **Memory.** Line breaking is cached per text block, start position and width (TextBlock.LineCache, lazily, for the
  largest height asked); a text block that is drawn completely releases its lines and the shaping results of its spans
  (ReleaseLayout; pooled ShapedGlyph and cluster arrays go back to ArrayPool), so a pass holds layout data only of
  the content still to be drawn. A text drawn again (page header, repeated table header) is shaped again, with the same
  result, unless the shaping cache has it: each `TextShaper` (one per text style and document) keeps the results of
  texts of at most 48 characters it has shaped twice (a direct-mapped table of 512 texts seen once decides; at most 256
  results, then it starts again), shared by every span with that text and never pooled or released by them; text seen
  once costs one string hash. The key is the text with the direction asked for (a bidi piece is shaped left to right or
  right to left, `TextShaper.Shape(text, direction)`); everything else that changes the result (font, size, OpenType
  features, letter spacing, the style's direction and hyphenation language) is part of the shaper's style. A cached
  result computes its line-break array once (not pooled) and shares it, as it shares its glyphs. The shaper also reads the scale of its fonts once, and `PdfDocumentCanvas.DrawText`
  reads the properties of the Skia font only when the run's font changes. GlyphRun arrays are rented per draw and returned after the canvas drew them: a canvas must not keep a
  GlyphRun. No LINQ, closures or iterators in Measure/Draw of tables and text and in the tree walks
  (Helpers.VisitChildren reads ContainerElement.Child directly). The 18 default Lato styles (12 MB) are registered
  from the mapped assembly image without a copy (FontManager.EmbeddedResourceData: SKData over the
  UnmanagedMemoryStream of a non-collectible assembly), so only the pages of the fonts actually used become resident;
  this took about 20 MB off every process (peak of the grid export 129 → 110 MB with the reference GC).
- **Settings.** DocumentSettings (per call, else DocumentMetadata.Settings, else the static Settings) is resolved
  once into ResolvedSettings at the start of a generation and reaches elements through IPageContext.Settings. Code
  that runs during a generation must not read Settings.* statics.
- **Cancellation and limits.** The token and DocumentSettings.Timeout are checked once per page (GenerationControl);
  cancellation throws OperationCanceledException, the time limit TimeoutException, the page limit
  DocumentLayoutException (a document of exactly MaxPages pages is allowed). An aborted own-writer document writes
  nothing more (PdfDocumentCanvas.Abort).
- **Output.** The own writer only appends: GeneratePdf(stream) writes to any writable stream (no seeking; blocks of
  64 kB for a stream that is not a MemoryStream). The SkiaSharp writers still require a seekable stream.
- **Concurrency.** Static state shared by generations is immutable or concurrent: FontManager registrations
  (ConcurrentDictionary; register fonts before generating), the text style caches, ImageEncoder.EncodeCached
  (one encoding per image instance and options, ConditionalWeakTable; only the first encoding passes
  EncodedDataGate), the form font, Placeholders.Random (Random.Shared). Every other cache is per document
  (DocumentSpecificFontManager, element state). Tests: GenerationSettingsTests (settings of two threads, 600
  documents in 8 threads without memory growth, cancellation, time limit, non-seekable stream).
- **Profiling.** dotnet LitoPDF.Benchmarks.dll profile <scenario> [n] generates a scenario n times in one process and
  prints time and allocations per run; attach dotnet-trace collect --profile dotnet-sampled-thread-time or
  dotnet-gcdump collect -p <pid> to it, or set LITOPDF_PROFILE_ALLOCATIONS=1 for sampled allocations by type.
  LITOPDF_PEAK_GC=1 makes the peak child print the GC heap figures. Profile before and after a change.
## Benchmarks

`Source/LitoPDF.Benchmarks` measures the golden documents (`LitoPDF.GoldenDocuments`) with BenchmarkDotNet:
the 5 000-row grid export, the acceptance protocol and the small document on **one core** (affinity mask and
`DOTNET_PROCESSOR_COUNT=1`, like the one vCPU of the production App Service plan), and 8 acceptance protocols
generated at once on **four cores** (the size of a GitHub-hosted runner; fewer when the machine has fewer).
Peak memory is measured separately: each scenario runs three times in a fresh child process that generates it once
and reads the operating system's peak counters (Windows peak working set and peak private bytes, Linux `VmHWM`).

**Peak memory and the GC configuration.** The workstation GC lets a process allocate its *gen0 budget* before it
collects, and .NET sizes that budget from the CPU's largest cache (about half of the L3), not from the work.
Measured on .NET 10 (diagnostic runs on the diag/peak-memory branch): 6 MB on a notebook CPU with a 12 MB L3,
80 MB on a GitHub runner's Xeon Platinum 8573C (260 MB L3). The 5 000-row grid export allocates 125 MB, so a one-shot
process with an 80 MB budget collects only twice and holds the garbage: for the same code the peak was 204–216 MB on
Xeon runners (8573C, 6975P-C), 138 MB on an AMD EPYC 9V74 runner and 129 MB on the notebook; with the gen0 budget
pinned (`DOTNET_GCgen0size=0x600000`) the Xeon runner measured 129 MB as well. Of those 129 MB about 85 MB was what
any generation costs in a fresh process (the small acceptance protocol peaked at 87 MB: runtime, mapped assemblies,
JIT, ICU, Skia, HarfBuzz, and 20 MB of default fonts that are no longer copied, see Generation); the rest is the
export's own memory: 30–40 MB of managed heap in use (layout data still to draw, gen2 garbage not collected yet) plus
the GC's and native working memory.

- The **gated peak** (`peakWorkingSetBytes`, compared with the baseline and the goal) is the **library's footprint
  independent of the host**: measured with the **reference gen0 budget of 6 MB** (`DOTNET_GCgen0size=0x600000`, what
  .NET picks on a 12 MB L3 CPU), the same on every machine. It measures what the library holds and allocates in flight,
  not the runner's CPU.
- The **host-default peak** (`peakWorkingSetHostGcBytes`, row "peak, host GC" in the job summary, with the gen0 budget
  the runtime chose and the cache size of the runner) is **what an application with default GC settings sees on that
  machine**. It is informative and never gates.
- **Production is not the reference.** The one-vCPU App Service plan (P0v3) very likely runs on server CPUs with a large
  L3 as well, so an application with default GC settings sees roughly the host-default peak of a large-L3 runner, not the
  reference peak. In a long-running service the gen0 budget is shared by all its requests (an export adds its own
  in-flight memory plus whatever of the budget is not yet used), but a burst of garbage up to the budget is normal.
- **Bounding it in an application:** set the environment variable `DOTNET_GCgen0size` (hex bytes, e.g. `0x1000000` =
  16 MB; on App Service an app setting). Measured on .NET 10.0.12 locally: the runtimeconfig keys `System.GC.Gen0Size`
  and `GCgen0size` are **not** honoured (the budget stayed at the default), only the environment variable is.
  `DOTNET_GCHeapHardLimit` also shrinks the budget (512 MB limit on the 80 MB-budget Xeon runner: peak 168 MB instead
  of 216 MB, before the font change). The library itself does not call `GC.Collect`.
- Trade-off, measured on a GitHub runner (AMD EPYC 9V74, 32 MB L3, default budget 16 MB; one core with `taskset` and
  `DOTNET_PROCESSOR_COUNT=1`; peak = median of 3 fresh processes, identical to ±0.2 MB; time = median of iterations
  11–20 of `profile <scenario> 20`, after tiered JIT warm-up; commit c32aa9c with the font change):

  | gen0 budget (`DOTNET_GCgen0size`) | gen0 GCs | grid 5000 peak | grid 5000 time | grid PDF/UA peak | grid PDF/UA time |
  |---|---:|---:|---:|---:|---:|
  | 6 MB (`0x600000`, reference) | 20 | 115 MB | 491 ms | 130 MB | 607 ms |
  | 16 MB (`0x1000000`, = this runner's default) | 7 | 121 MB | 478 ms | 142 MB | 642 ms |
  | 32 MB (`0x2000000`) | 3 | 137 MB | 597 ms | 156 MB | 646 ms |
  | 80 MB (`0x5000000`, default of a 260 MB L3 Xeon) | 2 | 160 MB | 483 ms | 181 MB | 678 ms |

  The time does not measurably depend on the budget (the differences are within the runner's noise; gen0 GCs of this
  workload are cheap because little survives), the peak grows with it. A pinned 80 MB budget on the EPYC gave 160 MB,
  while the Xeon 8573C's own default (also reported as 80 MB) gave 204–216 MB before the font change (about 185 MB
  expected after it; not measured, no Xeon runner was assigned to the later runs): the default configuration of a large-L3 host costs more than the gen0 budget alone, so
  `DOTNET_GCgen0size=0x1000000` (16 MB) is a reasonable bound for an application on such a host.

```shell
cd Source
dotnet build LitoPDF.Benchmarks -c Release
dotnet LitoPDF.Benchmarks/bin/Release/net10.0/LitoPDF.Benchmarks.dll run          # full BenchmarkDotNet job (minutes)
dotnet LitoPDF.Benchmarks/bin/Release/net10.0/LitoPDF.Benchmarks.dll run --ci     # short job used by CI
dotnet LitoPDF.Benchmarks/bin/Release/net10.0/LitoPDF.Benchmarks.dll gate         # compare with the baseline
```

- Results: `benchmarks/results/results.json` (git-ignored; per scenario mean, allocated bytes, peak memory,
  environment) plus the BenchmarkDotNet reports in `benchmarks/results/bdn`.
- Goals (`goals` in the baseline): absolute limits per scenario. The 5 000-row grid export may allocate and
  peak at most 150 MB (over **fails**; the peak with the reference gen0 budget, see above) and should take at most
  2.2 s (over warns); the acceptance protocol at most 100 ms (warns). `pwsh scripts/benchmarks-linux.ps1 -Cpus 1 -OutName linux-1cpu` runs the container on one CPU, like
  production.
- Gate: `benchmarks/baseline.json` is committed. **Allocations** (managed bytes per operation, deterministic for a
  runtime) growing more than 10 % **fail** the CI job; **mean time** and **peak memory** growing more than 10 % only
  **warn**, because shared CI runners are noisy and a gate nobody trusts gets ignored. The comparison (current,
  baseline, delta, QuestPDF 2026.9.2 target) goes to the job summary.
- The baseline comes from a Linux CI-mode run; times in it are informative only (they depend on the machine).
- CI: the `benchmarks` job in `.github/workflows/ci.yml` runs on every push to `main` and uploads `results.json`
  as the artifact `benchmarks` (kept 90 days).
- Refreshing the baseline after an intended change (or a runtime update): download the `benchmarks` artifact of a
  green run and run `gate --results <artifact>/results.json --update-baseline`, or run
  `pwsh scripts/benchmarks-linux.ps1 -UpdateBaseline` (Docker, `mcr.microsoft.com/dotnet/sdk:10.0`). Commit the
  baseline with the change and say why in the message: the git history of `benchmarks/baseline.json` is the
  long-term performance history.
- The older NUnit-wrapped benchmarks in `LitoPDF.Examples/*Benchmark.cs` are `[Explicit]` experiments, not gated.

## Releases

- Packages: `LitoPDF`, `LitoPDF.FontSubset`, `LitoPDF.FontSubset.Glue`; namespaces and assemblies have the same names.
- Version `YYYY.M.patch` (e.g. `2026.12.0`); the patch number restarts in each month.
- A release is a signed annotated tag `vYYYY.M.patch` on `main`
  (`git tag -s v2026.12.0 -m "LitoPDF 2026.12.0"`), pushed by a maintainer. The
  `Release` workflow then builds, tests, packs and publishes to nuget.org (Trusted Publishing,
  no stored API key).
- Update `Source/LitoPDF/Resources/ReleaseNotes.txt` in the last commit before the tag.

## Commit messages

- English commit messages that say what changes and why.
- No AI attribution lines (`Co-authored-by` of an AI, `Claude-Session`, "Generated with …").
  Enable the check once per clone: `git config core.hooksPath scripts/git-hooks`.
