# ADR 0006: Box appearance

- Status: accepted (2026-12-12)
- Deciders: LitoPDF maintainers

## Context

Business documents and reports are built of boxes: cards, panels, badges, table headers, overlays. Until now a box had a
solid background (`Background`) and solid borders centred on its edge (`Border…`), both separate elements, and square
corners. Rounded corners, a border that stays inside the box, gradients, shadows and the opacity of a whole part of the
page are common in such documents and had to be faked with images. The vector drawing contract of the canvas
(ADR 0004) gives every canvas paths, clips, gradients and opacity; this ADR builds the public box appearance on it and adds
what the contract lacked: group opacity and blurred fills.

## Decision

### Public API (`Fluent/BoxExtensions.cs`, `Fluent/BorderExtensions.cs`, `Fluent/ElementExtensions.cs`)

- Rounded corners: `CornerRadius(radius)`, `CornerRadius(topLeft, topRight, bottomRight, bottomLeft)`,
  `CornerRadiusTopLeft/TopRight/BottomRight/BottomLeft(radius)` (points or a `Unit`). Radii that do not fit are reduced
  proportionally (CSS Backgrounds 3, overlapping curves).
- Border alignment: `BorderAlignmentInside()`, `BorderAlignmentCenter()` (default, the former behaviour),
  `BorderAlignmentOutside()`. Widths per side as before (`BorderTop` …), colours per side: `BorderTopColor`,
  `BorderRightColor`, `BorderBottomColor`, `BorderLeftColor` over `BorderColor`. Line style: `BorderDashed()` (dashes of
  3 widths, gaps of 2) and `BorderDotted()` (round dots one width across, 2 widths apart), along the middle line of the
  border; they need one width on every side, otherwise the border stays solid. `BorderLinearGradient(angle, colors)` and
  `BorderLinearGradient(angle, ColorStop[])`.
- Gradients: `BackgroundLinearGradient(angle, colors)` / `(angle, ColorStop[])`, `BackgroundRadialGradient(colors)` /
  `(ColorStop[])` / `(centerX, centerY, ColorStop[])`. `ColorStop(offset, color)` is a new public record struct; colours are
  hex strings with alpha (`#AARRGGBB`). The angle is in degrees, 0 = left to right, 90 = top to bottom (clockwise on the
  page); the gradient line runs through the centre and is as long as the box's extent in that direction
  (|w·cos α| + |h·sin α|, as CSS `linear-gradient` sizes it), so the first and last colours meet opposite corners. A radial
  gradient is a circle around the centre (relative to the box, default the middle) to the farthest corner.
- Shadows: `Shadow(color, offsetX, offsetY, blur, spread)`, several calls add several shadows, the first on top. CSS
  `box-shadow` semantics without `inset`: the outer edge of the box (with its border and corners) grown by the spread,
  moved by the offset, blurred with a Gaussian of standard deviation blur / 2, drawn only outside the box.
- `ClipContent()`: the content is clipped to the inner edge of the border with its rounded corners (the box itself without
  a border), e.g. an image in a card.
- `Opacity(opacity)`: the content is drawn as one layer and blended with what lies under it (group opacity, CSS `opacity`).

### One element, the former output kept

All box calls style one internal element, `Elements/StyledBox`, when they follow each other directly, in any order:
`.Shadow(…).CornerRadius(8).Background(…).Border(1)` and `.Border(1).Background(…).CornerRadius(8)` are the same box.
`Background` and `Border` are now subclasses of it (the names stay for debugging output and tests), and
`Background(color)` / `Border…` join the box they follow. A second `Background(color)` on a box that already has a
background still nests a new box inside, as two `Background` calls always did; a gradient replaces the box's background.

A box that uses none of the new features (solid background, centred solid borders of one colour, square corners, no
shadow, no clip) draws exactly what the separate elements drew — the background rectangle, the content, the border as a
stroked rectangle or four bars — so every existing document keeps its bytes (all golden documents were compared in five
variants: own writer plain, PDF/A-2b, PDF/A-3a + PDF/UA-1, tagged, Skia writer; and the Skia raster). The only order that
changes is `Border(1).Background(c).Border(2)`, which used to draw two borders and now styles one box with width 2.

Drawing order of a styled box: shadows (last first), background, content (clipped when asked), border.

### Geometry

- **Border band**: per side, the share of the width outside the edge is 0 (inside), ½ (centre) or 1 (outside). Outer edge
  and inner edge are rectangles of those offsets; a rounded corner of radius r gets r + d on an edge d further out and
  max(0, r − d) on an edge d further in, separately horizontally and vertically (different side widths give elliptical
  inner corners, as in CSS); a square corner stays square (`CornerRadii.Grow`). The border is the ring between the outer and
  the inner path, filled by the even-odd rule. The background fills the box edge with its radii.
- **Colours per side**: the ring is drawn once per side, clipped to the quadrilateral between the side's outer corners and
  points on the lines from each outer corner through the inner corner (CSS joins colours along these lines), far enough to
  hold a rounded corner, never past the centre.
- **Dashes and dots**: a stroke of the border's width along the middle line of the band (`StrokeStyle` with `Dash`;
  dots are zero-length dashes with round caps, which PDF and Skia both draw as dots).
- **Shadows**: the shadow shape is the outer edge grown by the spread (radii grown alike), moved by the offset; it is
  drawn inside `Save`/`Restore` under an even-odd clip of a large rectangle and the outer edge, so it never shows under a
  translucent background.

### Shadow: blurred raster in a soft mask, colour as vector

Options considered:

1. **Layered alpha paths** (vector approximation): n copies of the shape, each grown a step, each with a small alpha.
   Exact for no PDF reader, a staircase of n bands unless n is large; 10–20 filled paths per shadow, every one with its
   own alpha state; neighbouring translucent fills show conflation seams in viewers that anti-alias each fill on its own;
   overlapping translucent layers do not add up to a Gaussian.
2. **Nine-patch of gradients**: linear gradients along the sides, radial ones at the corners, a solid middle, the stops
   approximating the erf profile. Smooth and resolution independent, but eight translucent gradients per shadow (each a
   shading pattern plus a soft mask in this writer), seams where the patches meet, and only right for corners whose radius
   fits the blur; rounded corners with a small blur and a spread are wrong.
3. **Blurred raster** (chosen): Skia rasterises the blurred coverage of the shape with the same `SKMaskFilter.CreateBlur`
   the Skia canvases draw with, into an 8-bit grey (A8) raster in page space; the PDF gets it as a DeviceGray image painted
   by a luminosity soft mask (`/SMask <</S /Luminosity /G form>>`, the form a transparency group `/CS /DeviceGray`), and a
   rectangle over the raster's area is filled with the shadow colour through that mask, with `/ca` the colour's alpha.

Why the raster:

- **Quality**: a Gaussian blur has no edges, so its raster has nothing to lose at a modest resolution; the colour stays
  a vector colour; there are no seams, the profile is the true Gaussian, rounded corners and spread are exact, and the
  result equals the Skia raster of the reference (the rendering comparison checks it). The raster has at least 150 DPI,
  4 pixels per standard deviation for small blurs, at most 300 DPI, and at most 4 megapixels (a coarser raster for very
  large shadows, whose ramp is wide anyway). PDF/A forbids `/Interpolate true`, so the image is not smoothed by the
  viewer: at 150 DPI a pixel is 0.48 pt and the ramp shows no steps at print or screen sizes.
- **Size**: the rows go through the PNG Paeth predictor (`/DecodeParms <</Predictor 15 …>>`) before Flate, so the
  smooth ramp compresses to about half of plain Flate. Measured on a 160 × 90 pt card with rounded corners (whole PDF
  minus the PDF without the shadow): blur 6 pt +3.7 kB, 12 pt +5.5 kB, 24 pt +10.3 kB, 48 pt +24 kB; a shadow without blur
  is a vector fill (+0.3 kB), a group opacity form +0.4 kB. The layered-paths option would be a few kB per shadow but look
  worse; the nine-patch about as large once its eight soft masks are written.
- **PDF/A**: images, soft masks in graphics states, transparency groups with `/CS /DeviceGray` (allowed with the sRGB
  output intent, ISO 19005-2 6.2.4.3) and constant alpha are allowed in PDF/A-2 and PDF/A-3; no `/Interpolate`, no
  transfer functions, blend mode Normal. veraPDF passes the golden document at 2b, 2u, 2a, 3b, 3u, 3a.
- **Printing**: the soft mask is composited by the viewer or the RIP like every other transparency the writer already
  produces (gradient alpha, ADR 0004); a printer that flattens transparency rasterises the shadow area as it would any
  transparent area.

A standard deviation up to 0.05 pt is a plain fill (`BlurredFill.MinimumSigma`). Under a transformation that does not
scale every direction alike the blur radius is the average scale (the square root of the determinant), so a shadow of a
strongly skewed box is round instead of elliptical; boxes are not skewed by the layout.

### Group opacity: transparency group form XObject

`Opacity(o)` calls the new `ICanvas.SaveLayer(o)` and `Restore`:

- **Own writer**: the content until `Restore` goes into the content stream of a form XObject (`/BBox` the page, identity
  matrix, so everything is written in page coordinates as before) with `/Group <</S /Transparency /I true /CS /DeviceRGB>>`
  (isolated, like Skia's layer); its resources are collected per form (fonts, images, alpha states, patterns, soft masks,
  nested forms). `Restore` writes the form and paints it with `q /Gn gs /Fmn Do Q`, `/ca` = o times the current opacity.
  Inside a transparency group alpha, soft mask and blend mode start at their initial values (ISO 32000-1 11.6.6), so the
  opacity restarts at 1 inside; every other parameter is inherited from the `Do`, so the form's content stream treats the
  line width, caps, joins, miter limit, dash and text state as unknown and writes them at their first use
  (`ContentStreamBuilder.ResetForForm`). The page gets its transparency group. Full opacity draws without a layer.
- **Skia**: `SKCanvas.SaveLayer` with a paint of that alpha; the canvas's opacity restarts at 1 inside.
- **Tagging**: content inside the form keeps its structure. The form's marked-content sequences have MCIDs of their own
  (from 0) and a parent tree entry of their own (`/StructParents` on the form); the structure elements refer to them with
  marked-content reference dictionaries `<</Type /MCR /Pg page /Stm form /MCID n>>` (ISO 32000-1 14.7.4.3, table 324).
  The `Do` stands outside any marked-content sequence (the open sequence is closed before the layer starts), so the
  form's own sequences are the content items and nothing is nested in an artifact. The form is painted exactly once, on
  the page given as `/Pg`. veraPDF PDF/UA-1 and PDF/A-2a/3a pass the golden document, whose opacity groups hold tagged
  text.

### PDF/A and PDF/UA

- Transparency groups (`/S /Transparency`, `/CS /DeviceRGB`, `/I true`), constant alpha and soft masks are allowed by
  ISO 19005-2/-3 6.2.10; the page with a group or a soft mask has its page group (`/CS /DeviceRGB`), as before.
- Shadows and the parts of a box (background, border) are shapes: artifacts in a tagged PDF, or content of a figure when
  drawn inside one. Clips are marked like shapes; `q`/`Q` never cross a marked-content sequence.
- Encryption needs nothing new: forms, images and soft-mask forms are streams written through the writer.

## Contract changes (additive)

- `ICanvas.SaveLayer(float opacity)` (paired with `Restore`) and `ICanvas.FillBlurredPath(VectorPath, SKColor, float sigma)`;
  implemented by `PdfDocumentCanvas`, `SkiaCanvasBase`, `FreeCanvas` and the test canvases.
- `CornerRadii.Grow(top, right, bottom, left)` and `Drawing/Vector/BlurredFill` (shared constants).
- `ContentStreamBuilder.ResetForForm()` and `PaintXObject(name)`; `StructureTree.BeginStream(form)` / `EndStream(content)`
  and marked-content references with `/Stm`.

## Not done

- Inset shadows, shadows of text, blend modes other than Normal.
- Dashed or dotted borders of different widths per side; per-side line styles; a gradient per side; radial border gradients.
- Elliptical corner radii in the public API (the path model has them).
- The layer's form uses the page as its bounding box; a tighter box would only save the viewer some work.

## Verification

- Unit tests: `LitoPDF.UnitTests/Pdf/BoxAppearanceTests.cs` (content streams and objects of the own writer: the plain box
  unchanged, chained calls on one element, rounded paths, the three alignments, side colours, dashes and dots, gradient
  geometry, shadows as soft-masked rasters, transparency group forms, nesting, per-form resources, inherited state,
  tagging through `/Stm`, PDF/A-2u, encryption, determinism) and `BoxAppearanceRasterTests.cs` (the Skia raster of each
  feature, group opacity against translucent colours).
- Golden document `box-appearance` (cards, alignments, side colours, dashes, gradient border, six kinds of shadows,
  overlay, group opacity, translucent gradients) with Windows and Linux baselines, veraPDF (2b, 2u, 2a, 3b, 3u, 3a,
  PDF/UA-1) and the rendering comparison (raster and parity in poppler, PDFium and pdf.js).
- All existing golden documents byte-identical (see above).
