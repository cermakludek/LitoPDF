# Contributing to LitoPDF

LitoPDF is an open-source (MIT) .NET library for PDF generation, developed by Intelis as the PDF
engine of its Intercom application. It grew out of FossPDF, a fork of QuestPDF at its last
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

Work is trunk-based, as in Intercom: commits go straight to `main`, no pull requests.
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
