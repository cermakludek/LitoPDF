# LitoPDF

MIT-licensed .NET library that generates PDF documents from C# code with a fluent layout API (pages, columns, rows,
tables, text, images). PDF is written by LitoPDF's own managed writer; SkiaSharp and HarfBuzz are used for text
shaping, font data, image decoding and the image and SVG outputs. It started as a fork of
FossPDF, itself a fork of QuestPDF at its last MIT-licensed release (2022.12). No licence key is needed.

- Target framework: `net10.0`. Tested in CI on Windows and Linux.
- Default font: Lato 2.015 (Latin, Greek, Cyrillic), embedded. Other scripts need a registered font; a missing glyph
  throws by default.
- Text: full Unicode line breaking (UAX #14) and bidirectional algorithm (UAX #9) for Hebrew and Arabic with Latin,
  automatic fallback to registered fonts, opt-in hyphenation (Polish and Slovak patterns built in, own patterns),
  justification, first-line indent, line clamping with an ellipsis, OpenType features (ligatures, small capitals, figure
  styles); copied and searched text stays as written (ligatures, right-to-left runs, hyphens at line ends).
- PDF 1.7, deterministic output, fonts embedded as subsets, streaming to non-seekable streams, cancellation.
- PDF/A-2b, 2u, 2a, 3b, 3u, 3a; tagged PDF and PDF/UA-1; document outline.
- SVG images drawn as vector graphics (`Svg(...)`, a documented subset: paths, shapes, gradients, clip paths,
  use/symbol, group opacity, CSS classes, text kept as text); no external resources are loaded.
- Box appearance: rounded corners, border alignment, colours per side, dashed and dotted borders, linear and radial
  gradients, soft shadows, clipped content and group opacity.
- Layout: multi-column flow, lazy content, z-index, content on odd or even pages only (`ShowIf`), `PreventPageBreak`,
  `Shrink`, captured positions of elements.
- AcroForm fields (text, check box, radio button, empty signature field), attachments, Factur-X / ZUGFeRD 2 and
  ISDOC.PDF e-invoices.
- Merging with existing PDFs, underlay/overlay, AES-256 encryption.
- Not supported: digital signatures, linearization, a previewer application.

## Example

```csharp
using LitoPDF.Fluent;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;

Document
    .Create(container =>
    {
        container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(2, Unit.Centimetre);
            page.DefaultTextStyle(x => x.FontSize(11));

            page.Header()
                .Text("Hello PDF")
                .SemiBold().FontSize(24).FontColor(Colors.Blue.Darken2);

            page.Content()
                .PaddingVertical(1, Unit.Centimetre)
                .Column(column =>
                {
                    column.Spacing(10);
                    column.Item().Text(Placeholders.LoremIpsum());
                });

            page.Footer()
                .AlignCenter()
                .Text(text =>
                {
                    text.Span("Page ");
                    text.CurrentPageNumber();
                    text.Span(" of ");
                    text.TotalPages();
                });
        });
    })
    .GeneratePdf("hello.pdf");
```

## Links

- Documentation, feature status and limitations: [README](https://github.com/cermakludek/LitoPDF/blob/main/README.md)
- Release notes: [ReleaseNotes.txt](https://github.com/cermakludek/LitoPDF/blob/main/Source/LitoPDF/Resources/ReleaseNotes.txt)
- Licence: [MIT](https://github.com/cermakludek/LitoPDF/blob/main/LICENSE.md); third-party notices:
  [NOTICE.md](https://github.com/cermakludek/LitoPDF/blob/main/NOTICE.md)
- Security: [SECURITY.md](https://github.com/cermakludek/LitoPDF/blob/main/SECURITY.md)
