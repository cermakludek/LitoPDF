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
| SkiaSharp (Microsoft / .NET Foundation) | drawing, PDF/SVG/XPS/image output | MIT |
| Skia (Google), native part of SkiaSharp | drawing engine | BSD 3-Clause |
| HarfBuzzSharp and SkiaSharp.HarfBuzz | text shaping, font subsetting | MIT |
| HarfBuzz, native part of HarfBuzzSharp | text shaping, font subsetting | MIT ("Old MIT") |
| sRGB ICC profile `sRGB-v2-magic.icc` (Compact ICC Profiles by Clinton Ingram, github.com/saucecontrol/Compact-ICC-Profiles), unmodified | destination profile of the sRGB output intent of every PDF (PDF/A), embedded in `LitoPDF.dll` (`Source/LitoPDF/Resources/ColorProfiles`) | CC0 1.0 Universal, public domain dedication (`Source/LitoPDF/Resources/ColorProfiles/CC0-1.0.txt`) |

Test and sample projects (not shipped) also use NUnit (MIT), AwesomeAssertions (MIT),
BenchmarkDotNet (MIT), Microcharts (MIT), Svg.Skia with Svg.Model, Svg.SceneGraph, Svg.Animation and ShimSkiaSharp
(MIT) and their Svg.Custom (MS-PL) and ExCSS (MIT) dependencies (the examples and the reference renderer of the SVG
tests; not part of the shipped packages, which parse SVG with their own code), the Libre Barcode 39 font (OFL 1.1) and the
Source Sans 3 font by Adobe (OFL 1.1, `Source/LitoPDF.UnitTests/Resources/Fonts/SourceSans3-OFL.md`; the CFF font of the
font embedding tests, unmodified).
