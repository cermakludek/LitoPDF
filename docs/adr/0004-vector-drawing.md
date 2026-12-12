# ADR 0004: Vector drawing primitives of the canvas

- Status: accepted (2026-12-12)
- Deciders: LitoPDF maintainers

## Context

The canvas contract (`Source/LitoPDF/Infrastructure/ICanvas.cs`) had filled and stroked rectangles, text, images, links,
outline, form fields and translate/rotate/scale. SVG as vector graphics and box appearance (rounded corners, border
alignment, gradients, shadows, opacity) need general vector drawing in every canvas: the own PDF writer and the Skia
canvases (raster images, SVG, XPS, the Skia PDF), with the same geometry, so that the Skia raster stays the reference
of the rendering comparison. The `Canvas` element is no answer: the own writer rasterises it (ADR 0001).

## Decision

One small internal contract on `ICanvas`, implemented by every canvas (`PdfDocumentCanvas`, `SkiaCanvasBase`,
`FreeCanvas`, the test canvases):

```csharp
void Save();
void Restore();
void Transform(SKMatrix matrix);                 // before the current transformation, no perspective
void MultiplyOpacity(float opacity);             // multiplies the alpha of everything drawn afterwards, until Restore
void ClipPath(VectorPath path, FillRule rule);   // only between Save and Restore
void FillPath(VectorPath path, VectorPaint paint, FillRule rule);
void StrokePath(VectorPath path, VectorPaint paint, StrokeStyle stroke);
```

Types in `Source/LitoPDF/Drawing/Vector` (all internal):

- `VectorPath`: managed, thread-safe once built. Segments are move, line, cubic Bézier and close only;
  `QuadTo` is converted exactly (degree elevation), `ArcTo` (SVG endpoint form, SVG 1.1 F.6) into cubic curves of at
  most 90° each (control points at 4/3·tan(θ/4)); `AddRectangle`, `AddRoundedRectangle(x, y, w, h, CornerRadii)`
  (elliptical radii per corner, reduced as CSS Backgrounds 3 section 5.5 when they do not fit) and `AddEllipse`.
  `ToSkPath` builds the Skia path through `SKPathBuilder`, so both writers draw the same segments.
- `FillRule` (`NonZero`, `EvenOdd`), `StrokeStyle(Width) { Cap, Join, MiterLimit = 4, Dash, DashOffset }` (SVG defaults;
  lengths in the current space).
- `VectorPaint`: `SolidPaint(SKColor)` (alpha included), `LinearGradientPaint(start, end, stops, spread, transform)`,
  `RadialGradientPaint(startCenter, startRadius, endCenter, endRadius, stops, spread, transform)` (the two-circle model
  of PDF type 3 shadings, Skia's two-point conical gradient and SVG focal gradients; `Circle(...)` for the plain one).
  `GradientStop(offset, SKColor)`, `GradientSpread` `Pad`, `Repeat`, `Reflect`, `None`. The optional transform maps the
  gradient's space to the current space (SVG `gradientTransform`).

An internal element `Elements/VectorDrawing` (`container.VectorDrawing((canvas, size) => …)`, internal extension in
`Fluent/VectorDrawingExtensions.cs`) draws through the contract with a `Save`/`Restore` around the handler and is a
`Figure` in tagged output. It serves tests, the golden document `vector-primitives` and the public elements built
later; the contract itself adds no public API.

## Mapping to PDF (own writer)

- **Coordinates** stay as before: the canvas folds its transformation into page coordinates, so a path is written as
  `m`/`l`/`c`/`h` in page space and painted with `f`, `f*` or `S`; `Transform` only changes the canvas's matrix.
- **Save/Restore** are `q`/`Q`. `ContentStreamBuilder` saves the state it tracks (colours, graphics state dictionary,
  font, text state, line width, cap, join, miter limit, dash) with `q` and restores it with `Q`, so it still writes an
  operator only when the value differs from the one in effect. A page ending with an open `Save` fails.
- **Strokes**: width, `J`, `j`, `M`, `d`. Under a transformation that scales every direction alike, the lengths are
  scaled and the path is written in page space; otherwise (unequal scale, skew) the stroke is written in its own space
  inside `q … cm … S Q`, so the line is distorted with the space as in Skia. Borders and fake-bold text reset cap, join,
  miter limit 10 and dash to the initial values before they stroke (no operator while those are in effect).
- **Clipping**: the path, then `W n` or `W* n`, kept until the matching `Q`. An empty path clips everything.
- **Opacity**: `MultiplyOpacity` multiplies the alpha of every later rectangle, text, image and path; the result is the
  constant alpha of the existing graphics states (`/ca`, `/CA`, one `ExtGState` per alpha value). At full opacity the
  alpha is unchanged, so documents without the new calls keep their bytes. Each primitive is blended on its own; group
  opacity (overlapping children seen as one layer) would need a transparency group XObject and is not part of this step.
- **Gradients**: inside `q … Q`, a shading pattern (`/PatternType 2`) set by `/Pattern cs /Pn scn` (stroke: `CS`/`SCN`),
  whose `/Matrix` maps the gradient's space to the page (the pattern space is the page's default space whatever `cm`
  is in effect). Linear → axial shading (type 2), radial → radial shading (type 3), both DeviceRGB; the stops become one
  type 2 function (`/N 1`) per pair of stops of different offsets, stitched by a type 3 function (`/Bounds` at the inner
  offsets; two stops at one offset make a hard edge). `Pad` → `/Extend [true true]`, `None` → `[false false]`.
  `Repeat`/`Reflect`, which PDF shadings lack, are written as a stitching function over the range of t that the painted
  area needs (`/Domain [a b]`, `/Coords` at t = a and b, one period per unit of t, reflect with `/Encode [1 0]` in odd
  periods; for radial gradients the range ends where the radius is 0; more than 512 periods fall back to padding).
  A degenerate gradient (equal points, equal circles) paints its last colour (SVG).
- **Gradient alpha**: when a stop is not opaque, the same `q … Q` sets a graphics state with a luminosity soft mask
  (`/SMask <</Type /Mask /S /Luminosity /G form>>`, together with `/ca`/`/CA` of the opacity). The mask is a form XObject
  over the bounding box of the painted area in page space with a transparency group `/CS /DeviceGray` that paints the
  alpha of the stops as a DeviceGray shading of the same geometry (`q matrix cm /Sh1 sh Q`); the group's black backdrop
  makes the mask 0 outside the box and where a `None` gradient does not extend. The mask space is the page, the CTM when
  `gs` is applied (before any `cm` of a stroke). Colours and alpha are interpolated separately (unpremultiplied), as Skia
  does.
- **Transparency group of the page**: a page with alpha below 1 or a soft mask gets `/Group <</S /Transparency /CS
  /DeviceRGB>>`, as before.
- **Images with opacity**: `MultiplyOpacity` + `DrawImage`; the image's own soft mask is kept.

## Mapping to Skia

`SKCanvas.Save`/`Restore`/`Concat`, `ClipPath` (anti-aliased, intersect), `DrawPath` with an `SKPaint` (stroke cap, join,
miter, `SKPathEffect.CreateDash`, an odd dash list repeated once), gradients by `SKShader.CreateLinearGradient` and
`CreateTwoPointConicalGradient` with the same normalised stops and tile modes clamp, repeat, mirror and decal, the
gradient transform as the local matrix. Opacity is kept by the canvas (Skia has no global alpha), saved with `Save` and
multiplied into every paint; a shader's output is multiplied by the paint alpha. `DrawImage` now places the image in its
rectangle (`SKRect.Create`); before it treated width and height as right and bottom, which only callers at the origin
(all existing elements) survived.

## PDF/A, PDF/UA, encryption

- PDF/A-2 and -3 allow transparency (ISO 19005-2 6.2.10, through the veraPDF rules): no `BM` is written (Normal), no
  `TR`, `TR2` or `HTP`; functions are of types 2 and 3 only; DeviceGray in the soft mask is allowed with the sRGB output
  intent (6.2.4.3); every page with transparency has its group with `/CS /DeviceRGB`. The golden `vector-primitives` passes
  veraPDF at 2b, 2u, 2a, 3b, 3u, 3a and PDF/UA-1.
- Tagged output: every path, clip and gradient is marked like a shape: content of the figure when drawn inside a
  `Figure` (`VectorDrawing`, `AlternativeText`), an artifact otherwise (`Decorative`, or outside a figure). `Save` and
  `Restore` end the open marked-content sequence first, so `q`/`Q` never cross `BDC … EMC`; the canvas's own `q … Q`
  around a gradient lies inside one sequence.
- Encryption and object streams need nothing new: patterns, shadings and functions are dictionaries, the soft-mask form
  is a stream written through the writer and encrypted like every stream.

## Left to the elements built on it

- Shadows: none in the contract. A blur-free shadow is a `FillPath` of the shape with an alpha colour under a
  `Transform`; a soft shadow can be layered alpha fills or a blurred raster (`SKImageFilter.CreateBlur` into an image)
  drawn with `DrawImage` under `MultiplyOpacity` and a clip.
- Group opacity (one transparency group for several overlapping shapes) and blend modes other than Normal.
- Border alignment inside/center/outside is geometry: inset or outset the path by half the width before stroking, or
  clip to the shape and stroke twice the width.
- Text along paths, patterns other than gradients, gradient interpolation in other colour spaces.

## Verification

- Unit tests: `LitoPDF.UnitTests/Pdf/VectorDrawingTests.cs` (content streams and objects of the own writer, tagging,
  PDF/A, encryption, determinism), `VectorPathTests.cs` (path model), `VectorDrawingRasterTests.cs` (Skia raster).
- Golden document `vector-primitives` (page 1: paths, strokes, rounded rectangles, clip, padded gradients, alpha
  gradients, opacity, a decorative drawing; page 2: repeated and reflected gradients and a gradient under opacity),
  with Windows and Linux baselines, veraPDF and the rendering comparison. The raster check (each renderer against
  Skia's raster) gates both pages. The parity check (against the Skia-writer PDF) gates page 1; page 2 has a known
  difference: SKPDF writes periodic gradients as PostScript calculator functions that pdf.js draws in other colours
  and poppler ignores the paint alpha of its gradient under opacity.
- Untagged documents that do not use the contract are byte-identical to before (all golden documents compared, own
  writer and Skia writer, plain, PDF/A and tagged).
