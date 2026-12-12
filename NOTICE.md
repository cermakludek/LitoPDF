# Notices

LitoPDF grew out of [FossPDF](https://github.com/FossPDF/FossPDF.Net),
which is itself a fork of [QuestPDF](https://github.com/QuestPDF/QuestPDF) at its last
MIT-licensed state (release 2022.12). The whole code base is under the MIT licence
(see `LICENSE.md`); the original copyright notices are kept.

LitoPDF does not contain, and must not contain, code from QuestPDF releases of 2023 or
later, which are published under a different, non-open-source licence. See `CONTRIBUTING.md`,
section *Clean-room rule*.

## Third-party components

| Component | Use | Licence |
|---|---|---|
| Lato 2.015 font family (Łukasz Dziedzic, latofonts.com), 18 styles | default font, embedded in `LitoPDF.dll` (`Source/LitoPDF/Resources/DefaultFont`) | SIL Open Font License 1.1 (`Source/LitoPDF/Resources/DefaultFont/OFL.txt`) |
| SkiaSharp (Microsoft / .NET Foundation) | drawing, PDF/SVG/image output | MIT |
| Skia (Google), native part of SkiaSharp | drawing engine | BSD 3-Clause |
| HarfBuzzSharp and SkiaSharp.HarfBuzz | text shaping, font subsetting | MIT |
| HarfBuzz, native part of HarfBuzzSharp | text shaping, font subsetting | MIT ("Old MIT") |
| sRGB ICC profile `sRGB-v2-magic.icc` (Compact ICC Profiles by Clinton Ingram, github.com/saucecontrol/Compact-ICC-Profiles), unmodified | destination profile of the sRGB output intent of every PDF (PDF/A), embedded in `LitoPDF.dll` (`Source/LitoPDF/Resources/ColorProfiles`) | CC0 1.0 Universal, public domain dedication (`Source/LitoPDF/Resources/ColorProfiles/CC0-1.0.txt`) |
| Unicode Character Database 18.0.0 (Unicode, Inc.): `LineBreak.txt`, `EastAsianWidth.txt`, `emoji-data.txt`, `DerivedGeneralCategory.txt` | line-break table generated from them (`Source/LitoPDF/Drawing/LineBreakData.g.cs`, generator `scripts/unicode/GenerateLineBreakData.cs`), compiled into `LitoPDF.dll` | Unicode License v3 (`Source/LitoPDF/Resources/Unicode-License-v3.txt`, packed as `licenses/Unicode-License-v3.txt`) |
| Hyphenation patterns of the hyph-utf8 project: Polish `hyph-pl.tex` 3.0a (© 1987–1995 Hanna Kołodziejska, Bogusław Jackowski, Marek Ryćko) and Slovak `hyph-sk.tex` 2.0 (© 1992 Jana Chlebíková), unmodified | built-in patterns of `Hyphenate("pl")` and `Hyphenate("sk")`, embedded in `LitoPDF.dll` (`Source/LitoPDF/Resources/Hyphenation`) | MIT (`Source/LitoPDF/Resources/Hyphenation/LICENSE-patterns.txt`, packed as `licenses/hyphenation-patterns-MIT.txt`; the Polish file is also offered as public domain). The Czech hyph-utf8 patterns (GPL 2) are not included |

The shipped packages (`LitoPDF`, `LitoPDF.FontSubset`, `LitoPDF.FontSubset.Glue`) depend on nothing else. They parse
and draw SVG with their own code and have no dependency on any SVG library.

## Test, sample and benchmark projects only (not shipped)

These are used by projects of this repository that are never packed or published:

- The Unicode 18.0.0 conformance test `LineBreakTest.txt` (Unicode License v3,
  `Source/LitoPDF.UnitTests/Resources/Unicode`), unmodified.
- NUnit (MIT), AwesomeAssertions (MIT), PdfPig (Apache-2.0), BenchmarkDotNet (MIT) and Microcharts (MIT).
- **Unit tests only:** Svg.Skia with Svg.Model, Svg.SceneGraph, Svg.Animation and ShimSkiaSharp (MIT) and their
  dependencies **Svg.Custom (MS-PL)** and **ExCSS (MIT)**. `LitoPDF.UnitTests` uses them as an independent reference
  renderer: the raster of an SVG drawn by LitoPDF is compared with Svg.Skia's raster of the same SVG. No shipped
  assembly references them, and they are not a dependency of any package.
- The Libre Barcode 39 font (OFL 1.1) and the Source Sans 3 font by Adobe (OFL 1.1,
  `Source/LitoPDF.UnitTests/Resources/Fonts/SourceSans3-OFL.md`; the CFF font of the font embedding tests, unmodified;
  also embedded in the non-shipped `LitoPDF.GoldenDocuments` for the small capitals of the `paragraph-features` document).
