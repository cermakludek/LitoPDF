# Sources log

Clean-room record (see `CONTRIBUTING.md`): for each feature or non-trivial change, what knowledge
it was built from. QuestPDF source code of 2023 or later is never a source.

| Date | Change (PR / work item) | Sources used | Author |
|---|---|---|---|
| 2026-12-10 | Build, CI, repository rules and the rename to LitoPDF (WI-07347, WI-07348) | this repository; .NET SDK, NuGet and GitHub Actions documentation; SkiaSharp API documentation (SKPaint → SKFont migration); IDisposableAnalyzers rule documentation | Intelis |
| 2026-12-10 | Port of the pending FossPDF fixes (WI-07349): FossPDF PR #21 by Remo Laubacher (commits 8106064 font subsetting, 88067d8 table column widths, 5b49457 text alignment, letter spacing and RTL, 514d134 shared image error; previewer 48c4386, CI 89fb7a8, b4aa041 and BOM 365cec3 not taken), PR #16 (dbee34a, 104e709, d16664e, afc0c17 text layout performance), PR #17 (739e6de, e99110c line alignment and leading spaces), PR #20 by Lily Romberg (ef235ac page-number digits, tests); fixes for FossPDF issue #8 (shared font style sets) and missing glyphs | FossPDF repository (MIT): the four PR branches, upstream commit 74b84fb and issue #8; HarfBuzz and SkiaSharp API documentation; Unicode default ignorable code points (UCD DerivedCoreProperties) | Intelis |
| 2026-12-10 | Core rendering tests over real PDFs and deterministic, correctly offset PDF dates (WI-07349) | PdfPig 0.1.16 documentation and API (UglyToad.PdfPig, Apache-2.0); ISO 32000-1 section 7.9.4 (date format D:YYYYMMDDHHmmSSOHH'mm); observed output of SkiaSharp's PDF metadata (offset of the process time zone appended to the wall-clock fields) | Intelis |
| 2026-12-10 | Default font Lato 1.104 (no Czech or other Central European letters) replaced by Lato 2.015, all 18 styles; tab drawn as a space; table cell spanning rows not drawn again on the next page (WI-07349) | Lato2OFL.zip from latofonts.com (OFL 1.1, SHA-256 42B54E96…20A5B8); OpenType OS/2 table (weight class); this repository | Intelis |
