# AGENTS.md

Instructions for AI coding agents in this repository (LitoPDF, an MIT .NET PDF library by Intelis that grew out of FossPDF).
Read `CONTRIBUTING.md` as well; its rules apply to agents in full.

## Clean-room rule — read first

**Never read, search for, fetch, quote or recall the source code of QuestPDF 2023 or later**
(GitHub repository, NuGet package, decompiled code, snippets in issues, blogs or answers).
Its licence forbids copying and building a competing library. Allowed: this repository,
QuestPDF public documentation and release notes only as a list of features, observable output,
standards (ISO 32000, PDF/A, PDF/UA, Unicode UAX, OpenType) and third-party library docs.
Record the sources you used for a feature in `docs/sources-log.md`. If a task cannot be done
without a forbidden source, stop and report it.

## Working rules

- Build and test from `Source/`: `dotnet build LitoPDF.sln -c Release`,
  `dotnet test LitoPDF.sln -c Release`. Run tests once per finished block of changes, not after
  every small edit; a build is enough in between.
- Shipped libraries build with warnings as errors: fix warnings, do not suppress them.
- Package versions only in `Source/Directory.Packages.props`; never a `Version=` on a `PackageReference`.
  After a version change refresh the lock files: `dotnet restore LitoPDF.sln --force-evaluate`.
- Preserve rendering behaviour unless the task is to change it; a change in output needs a test.
- Native Skia and HarfBuzz are shared with the consuming application (one native Skia per process):
  do not add another drawing engine or a second SkiaSharp major version.
- English for code, comments, commit messages and repository docs.
- Trunk-based: commit to `main`, no pull requests. Never push anything to the FossPDF repository (`upstream`).
- Do not push, tag or publish packages; a person does that. No AI attribution in commits.
