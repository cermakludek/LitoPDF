# LitoPDF.FontSubset.Glue

A ready font subset callback for LitoPDF, built on `LitoPDF.FontSubset`. Most applications do not need it: LitoPDF's
default PDF writer always embeds only the glyphs a document uses, and a callback adds one layout pass. It was written
for the SkiaSharp PDF writer of FossPDF (`PdfWriter.Skia` in LitoPDF).

Register it once at start-up; it applies to every document that does not choose otherwise
(`DocumentSettings.FontSubsetting`):

```csharp
using LitoPDF.Drawing;
using LitoPDF.FontSubset.Glue;

FontManager.RegisterSubsetCallback(BuiltInFontSubsetting.Callback);
```

Licence: MIT. Project: [github.com/cermakludek/LitoPDF](https://github.com/cermakludek/LitoPDF).
