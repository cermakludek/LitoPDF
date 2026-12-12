# ADR 0001: LitoPDF writes PDF with its own managed writer

- Status: accepted (2026-12-10)
- Deciders: LitoPDF maintainers

## Context

LitoPDF (from FossPDF, from QuestPDF 2022.12) writes PDF through SkiaSharp's `SKDocument`. Its public API cannot
produce tagged PDF (PDF/UA), bookmarks, attachments (PDF/A-3, ISDOC.PDF, ZUGFeRD), AcroForm fields, encryption,
custom XMP or a chosen PDF version, and it controls neither compression nor object layout. Part of this is missing in
Skia itself. The business documents LitoPDF is used for (invoices, acceptance protocols, orders) need PDF/A-2/3 and later PDF/UA, fillable fields and attachments.

Options:

- **A**: keep `SKDocument` and post-process the finished PDF. Tagging after the fact is practically impossible; the
  ceiling would be PDF/A-3u without PDF/UA.
- **B**: a managed PDF writer inside LitoPDF; Skia stays for image decoding and raster output.
- **C**: a custom native Skia build. Permanent C++ build maintenance for every Skia release, and it still does not
  give attachments, forms, encryption or PDF/A-3.

## Decision

Option **B**. Stages: B1 core writer, B2 PDF/A, B3 forms, attachments, merging,
B4 tags and PDF/UA. The first host application migrates after B1 + B2.

## Architecture

```
Fluent API → elements → layout (unchanged)
                 │ ICanvas (Translate, Rotate, Scale, DrawRectangle, DrawText(GlyphRun), DrawImage, links, sections)
     ┌───────────┴──────────────┬───────────────────────────┐
 PdfDocumentCanvas (B1)    Skia canvases (raster PNG,    FreeCanvas (layout passes)
     │                      SVG, XPS, previewer,
     │                      old SKDocument PDF)
 LitoPDF.Pdf
   Objects/   object model, serializer, xref, Flate         (writer)
   Content/   content stream builder: paths, colours,       (writer)
              transforms, clipping, ExtGState, text
   Fonts/     font embedding: subset, CIDFont, widths,      (fonts)
              ToUnicode → EmbeddedFont
   Images/    JPEG pass-through, Flate + SMask → PdfImage   (images)
```

- **Text** reaches the canvas as a `GlyphRun` (glyph IDs, positions, `SKFont`, and the characters of every glyph),
  not as an `SKTextBlob`. Layout, shaping (HarfBuzz) and line breaking are unchanged.
- **Fonts**: TrueType (`glyf`) and CFF-flavoured OpenType are embedded as `Type0` fonts with a CIDFont descendant
  and the `Identity-H` encoding. **CID = glyph ID of the original font**: subsets keep glyph IDs (hb-subset with
  retained glyph IDs), so content streams write glyph IDs directly and `CIDToGIDMap` is `Identity`. One embedded
  font per typeface per document, holding exactly the glyphs drawn. Every glyph gets a ToUnicode entry from the
  characters of its first use.
- **Images**: an image whose encoded data is JPEG is embedded unchanged (`DCTDecode`); every other image is decoded by
  Skia and written as 8-bit RGB (or Gray) with `FlateDecode`, its alpha as an `SMask`. Identical images are embedded
  once (content hash).
- **Colour**: DeviceRGB (and DeviceGray) with the sRGB output intent, which B2 writes into every document together with the XMP metadata; PDF/A levels add their identification (see CONTRIBUTING.md, PDF/A).
- **Determinism**: no clock, no random, no hash-ordered output. Object numbers follow drawing order; dictionaries are
  written in a fixed key order; the document ID is derived from the content and the metadata.
- **Streaming**: finished pages are written to the output stream as they complete; fonts and images whose content is
  known only at the end are written after the last page. The writer only appends, so the output stream needs no seeking
  (`GeneratePdf(stream)` writes into the caller's stream directly).
- **`Canvas` element** (free drawing with SkiaSharp): rasterised into an image at `DocumentMetadata.RasterDpi`.
- **Version**: header `%PDF-1.7`.
- **Old path**: the `SKDocument` PDF canvas stays available (`Settings` switch) until B2, to compare output.

## Responsibilities

| Concern | Skia | LitoPDF writer |
|---|---|---|
| Shaping, font metrics, glyph outlines | HarfBuzz / Skia (unchanged) | – |
| PDF objects, content streams, fonts, images, links, metadata | – | yes |
| Image decoding (PNG, WebP, …), raster output (PNG, previews), SVG | yes | – |
| `Canvas` element drawing | yes (into a raster image) | embeds the image |

## Consequences

- Full control over standards (PDF/A, PDF/UA), determinism, size and speed; no native build.
- LitoPDF now owns correctness of the PDF syntax: validated in CI by qpdf, pdfcpu and veraPDF and by
  rendering comparisons.
