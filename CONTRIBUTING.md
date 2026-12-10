# Contributing to Intelis.FossPDF

This repository is the Intelis fork of FossPDF. It is maintained as a product: Intelis builds
its PDF output (the Intercom application) on it. Upstream FossPDF still gets our fixes as pull
requests, but this fork does not wait for them.

## Clean-room rule (mandatory, people and AI agents alike)

QuestPDF was MIT-licensed up to release 2022.12. Since 2023 it is source-available under a
licence that forbids copying its code, reverse engineering it and building a competing library.
This fork must stay free of that code, so:

**Allowed sources**

- this repository's code, which descends from the MIT-licensed QuestPDF up to 2022.12 and from FossPDF;
- the public documentation and release notes of QuestPDF, **only as a list of features**
  (what exists, not how it is built), and the observable behaviour of the published package
  (rendered output);
- standards and specifications: ISO 32000 (PDF), ISO 19005 (PDF/A), ISO 14289 (PDF/UA),
  Unicode (UAX #9, #14, #29 …), OpenType;
- third-party libraries under their own licences (Skia BSD-3, HarfBuzz MIT, qpdf Apache-2.0 …)
  and their documentation.

**Forbidden**

- reading, searching, quoting or recalling the **source code of QuestPDF 2023 or later**
  (any branch, tag, decompiled package or code snippet from it) while working on this fork;
- decompiling or reverse engineering QuestPDF binaries;
- copying QuestPDF documentation texts (describe features in your own words).

**Names:** existing API names may be kept or mirrored for source compatibility with code written
for QuestPDF. Prefer our own names for new features.

**Sources log:** every non-trivial feature records where its knowledge came from in
`docs/sources-log.md` (standard and section, library docs, observed behaviour). An AI agent
records the sources it used in the same file.

If you are unsure whether a source is allowed, do not use it and ask the maintainers.

## Branches

| Branch | Purpose |
|---|---|
| `intelis/main` | the main branch of the fork; releases are tagged here |
| `main` | mirror of `upstream/main` (FossPDF); never commit to it directly |
| short local branches | optional scratch space; fast-forwarded into `intelis/main`, not pushed |
| `upstream-pr/…` | fixes offered to upstream FossPDF, based on `upstream/main` |

Work is trunk-based, as in Intercom: commits go straight to `intelis/main`, no pull requests.
Before a push the build and the tests pass locally; CI then runs on every push to `intelis/main`
and a red run is fixed at once. No force push.

## Upstream synchronisation

Once a month (or when upstream releases), a maintainer fetches `upstream/main`, fast-forwards
`main` to it, reads the upstream changes and merges `main` into `intelis/main` locally; the merge
is pushed only when the build and the tests pass. Our fixes that are useful upstream are offered
to upstream FossPDF as pull requests from `upstream-pr/…` branches (that is upstream's process).

## Build and test

Requirements: .NET SDK 10 (`Source/global.json`). Everything runs from `Source/`:

```shell
dotnet build FossPDF.sln -c Release
dotnet test FossPDF.sln -c Release
```

- Package versions live only in `Source/Directory.Packages.props`; shared build settings in
  `Source/Directory.Build.props` and `.targets`. Restore is locked (`packages.lock.json` files
  are committed; after a version change run `dotnet restore FossPDF.sln --force-evaluate`).
- The shipped libraries (`FossPDF`, `FossPDF.FontSubset`, `FossPDF.FontSubset.Glue`) build with
  warnings as errors. Fix a warning, do not suppress it; a suppression needs a justification.
- FluentAssertions 8 or later must not be used (commercial licence); tests use AwesomeAssertions.
- Example tests do not open their output. Set `FOSSPDF_OPEN_RESULTS=1` to open generated files
  in the default viewer. Benchmarks and tests that need network are `[Explicit]`.
- Example tests that use Windows fonts (Calibri, Consolas, Segoe UI …) have the category
  `WindowsFonts`; on Linux run `dotnet test FossPDF.sln --filter "TestCategory!=WindowsFonts"`.

## Releases

- Packages: `Intelis.FossPDF`, `Intelis.FossPDF.FontSubset`, `Intelis.FossPDF.FontSubset.Glue`.
  The package IDs differ from upstream FossPDF on purpose; assembly and namespace names stay `FossPDF`.
- Version `YYYY.M.patch` (e.g. `2026.12.0`); the patch number restarts in each month.
- A release is a signed annotated tag `vYYYY.M.patch` on `intelis/main`
  (`git tag -s v2026.12.0 -m "Intelis.FossPDF 2026.12.0"`), pushed by a maintainer. The
  `Release` workflow then builds, tests, packs and publishes to the Intelis Azure Artifacts feed.
- Update `Source/FossPDF/Resources/ReleaseNotes.txt` in the last commit before the tag.

## Commits

- English commit messages that say what changes and why.
- No AI attribution lines (`Co-authored-by` of an AI, `Claude-Session`, "Generated with …").
  Enable the check once per clone: `git config core.hooksPath scripts/git-hooks`.
