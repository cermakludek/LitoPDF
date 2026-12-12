# LitoPDF.FontSubset

C# bindings to the HarfBuzz subsetter, used by `LitoPDF.FontSubset.Glue`. Most applications do not need it: LitoPDF's
default PDF writer always embeds only the glyphs a document uses. It was written for the SkiaSharp PDF writer of FossPDF
(`PdfWriter.Skia` in LitoPDF); you can also use it to subset a font yourself.

```csharp
using LitoPDF.FontSubset;

var builder = new FontSubsetBuilder();
builder.SetFont(font);   // HarfBuzzSharp.Font
builder.AddGlyphs(glyphs); // glyph IDs to keep
byte[] subset = builder.Build();
```

Licence: MIT. Project: [github.com/cermakludek/LitoPDF](https://github.com/cermakludek/LitoPDF).
