using System;
using System.Collections.Generic;
using LitoPDF.Drawing.Vector;
using LitoPDF.Infrastructure;
using SkiaSharp;
using SkiaSharp.HarfBuzz;

namespace LitoPDF.Drawing
{
    internal abstract class SkiaCanvasBase : ICanvas, IRenderingCanvas
    {
        internal SKCanvas? Canvas { get; set; }

        // the layout transformation (without a canvas's own scaling, e.g. to the DPI of an image), for TryGetPageBounds;
        // elements undo every translation, rotation and scaling they apply (or restore a saved state), so it is the identity
        // again when a page ends
        private SKMatrix _layout = SKMatrix.Identity;

        // the opacity of the vector drawing contract (MultiplyOpacity): Skia has no global alpha in its canvas state, so it
        // is kept here, saved and restored together with the canvas (and the layout transformation), and multiplied into
        // every paint; balanced Save and Restore calls leave it at 1 at the end of every page
        private float _opacity = 1;
        private readonly Stack<(float Opacity, SKMatrix Layout)> _stateStack = new();

        // The drawing operations are valid only between BeginPage and EndPage.
        protected SKCanvas PageCanvas => Canvas ?? throw new InvalidOperationException("There is no page to draw on.");

        public abstract void BeginDocument();
        public abstract void EndDocument();

        public abstract void BeginPage(Size size);
        public abstract void EndPage();

        public void Translate(Position vector)
        {
            PageCanvas.Translate(vector.X, vector.Y);
            _layout = _layout.PreConcat(SKMatrix.CreateTranslation(vector.X, vector.Y));
        }

        public bool TryGetPageBounds(Size size, out Position topLeft, out Size boundsSize)
        {
            var bounds = _layout.MapRect(new SKRect(0, 0, size.Width, size.Height));
            topLeft = new Position(bounds.Left, bounds.Top);
            boundsSize = new Size(bounds.Width, bounds.Height);
            return true;
        }

        public void DrawRectangle(Position vector, Size size, string color)
        {
            if (size.Width < Size.Epsilon || size.Height < Size.Epsilon)
                return;

            var paint = color.ColorToPaint();

            if (_opacity < 1)
            {
                using var faded = paint.Clone();
                faded.Color = WithOpacity(paint.Color);
                PageCanvas.DrawRect(vector.X, vector.Y, size.Width, size.Height, faded);
                return;
            }

            PageCanvas.DrawRect(vector.X, vector.Y, size.Width, size.Height, paint);
        }

        public void DrawStrokedRectangle(Position vector, Size size, float lineWidth, string color)
        {
            if (size.Width < Size.Epsilon || size.Height < Size.Epsilon || lineWidth < Size.Epsilon)
                return;

            using var paint = new SKPaint
            {
                Color = WithOpacity(SKColor.Parse(color)),
                IsAntialias = true,
                Style = SKPaintStyle.Stroke,
                StrokeWidth = lineWidth,
                StrokeJoin = SKStrokeJoin.Miter,
                StrokeCap = SKStrokeCap.Butt
            };

            PageCanvas.DrawRect(vector.X, vector.Y, size.Width, size.Height, paint);
        }

        public void DrawText(GlyphRun glyphRun, Position position, TextStyle style, DocumentSpecificFontManager fontManager)
        {
            using var textBlob = glyphRun.ToSkTextBlob();
            var paint = fontManager.ToPaint(style);

            if (_opacity < 1)
            {
                using var faded = paint.Clone();
                faded.Color = WithOpacity(paint.Color);
                PageCanvas.DrawText(textBlob, position.X, position.Y, faded);
                return;
            }

            PageCanvas.DrawText(textBlob, position.X, position.Y, paint);
        }

        public void DrawImage(SKImage image, Position vector, Size size)
        {
            if (_opacity < 1)
            {
                using var paint = new SKPaint { Color = WithOpacity(SKColors.Black) };
                PageCanvas.DrawImage(image, SKRect.Create(vector.X, vector.Y, size.Width, size.Height), SKSamplingOptions.Default, paint);
                return;
            }

            PageCanvas.DrawImage(image, SKRect.Create(vector.X, vector.Y, size.Width, size.Height), SKSamplingOptions.Default);
        }

        public void DrawHyperlink(string url, Size size)
        {
            PageCanvas.DrawUrlAnnotation(new SKRect(0, 0, size.Width, size.Height), url).Dispose();
        }

        public void DrawSectionLink(string sectionName, Size size)
        {
            PageCanvas.DrawLinkDestinationAnnotation(new SKRect(0, 0, size.Width, size.Height), sectionName).Dispose();
        }

        public void DrawSection(string sectionName)
        {
            PageCanvas.DrawNamedDestinationAnnotation(new SKPoint(0, 0), sectionName).Dispose();
        }

        /// <summary>
        /// No-op: SkiaSharp's canvases (raster images, SVG and the <c>SKDocument</c> PDF of <see cref="PdfWriter.Skia"/>)
        /// cannot write a document outline, so documents from these canvases have no bookmarks.
        /// </summary>
        public void DrawBookmark(string title, int level, bool isHeading)
        {
        }

        /// <summary>
        /// No-op: SkiaSharp's canvases cannot write interactive form fields; the content of the field element is drawn as usual.
        /// </summary>
        public void DrawFormField(Elements.FormFieldDefinition field, Size size)
        {
        }

        public void Rotate(float angle)
        {
            PageCanvas.RotateDegrees(angle);
            _layout = _layout.PreConcat(SKMatrix.CreateRotationDegrees(angle));
        }

        public void Scale(float scaleX, float scaleY)
        {
            PageCanvas.Scale(scaleX, scaleY);
            _layout = _layout.PreConcat(SKMatrix.CreateScale(scaleX, scaleY));
        }

        #region Vector drawing

        public void Save()
        {
            PageCanvas.Save();
            _stateStack.Push((_opacity, _layout));
        }

        public void Restore()
        {
            if (_stateStack.Count == 0)
                throw new InvalidOperationException("Restore without a matching Save.");

            PageCanvas.Restore();
            (_opacity, _layout) = _stateStack.Pop();
        }

        public void Transform(SKMatrix matrix)
        {
            PageCanvas.Concat(in matrix);
            _layout = _layout.PreConcat(matrix);
        }

        public void MultiplyOpacity(float opacity)
        {
            _opacity *= float.IsNaN(opacity) ? 0 : Math.Clamp(opacity, 0, 1);
        }

        public void ClipPath(VectorPath path, FillRule rule)
        {
            using var skPath = path.ToSkPath(FillType(rule));
            PageCanvas.ClipPath(skPath, SKClipOperation.Intersect, antialias: true);
        }

        public void FillPath(VectorPath path, VectorPaint paint, FillRule rule)
        {
            if (path.IsEmpty)
                return;

            using var shader = paint is GradientPaint gradient ? CreateShader(gradient) : null;
            using var skPaint = ToSkPaint(paint, shader);
            if (skPaint == null)
                return;

            skPaint.Style = SKPaintStyle.Fill;
            using var skPath = path.ToSkPath(FillType(rule));
            PageCanvas.DrawPath(skPath, skPaint);
        }

        public void StrokePath(VectorPath path, VectorPaint paint, StrokeStyle stroke)
        {
            if (path.IsEmpty || !(stroke.Width > 0))
                return;

            using var shader = paint is GradientPaint gradient ? CreateShader(gradient) : null;
            using var skPaint = ToSkPaint(paint, shader);
            if (skPaint == null)
                return;

            skPaint.Style = SKPaintStyle.Stroke;
            skPaint.StrokeWidth = stroke.Width;
            skPaint.StrokeCap = stroke.Cap switch
            {
                LineCap.Round => SKStrokeCap.Round,
                LineCap.Square => SKStrokeCap.Square,
                _ => SKStrokeCap.Butt
            };
            skPaint.StrokeJoin = stroke.Join switch
            {
                LineJoin.Round => SKStrokeJoin.Round,
                LineJoin.Bevel => SKStrokeJoin.Bevel,
                _ => SKStrokeJoin.Miter
            };
            skPaint.StrokeMiter = Math.Max(1, stroke.MiterLimit);

            using var dash = stroke.HasDash ? SKPathEffect.CreateDash(DashIntervals(stroke.Dash!), stroke.DashOffset) : null;
            skPaint.PathEffect = dash;

            using var skPath = path.ToSkPath();
            PageCanvas.DrawPath(skPath, skPaint);
        }

        /// <summary>Skia needs an even number of intervals; an odd list repeats once, as SVG and PDF read it.</summary>
        private static float[] DashIntervals(IReadOnlyList<float> dash)
        {
            var count = dash.Count % 2 == 0 ? dash.Count : dash.Count * 2;
            var intervals = new float[count];
            for (var i = 0; i < count; i++)
                intervals[i] = dash[i % dash.Count];
            return intervals;
        }

        private static SKPathFillType FillType(FillRule rule) => rule == FillRule.EvenOdd ? SKPathFillType.EvenOdd : SKPathFillType.Winding;

        /// <summary>The Skia paint of a vector paint with the current opacity (a gradient's shader given), or null when it paints nothing.</summary>
        private SKPaint? ToSkPaint(VectorPaint paint, SKShader? shader)
        {
            switch (paint)
            {
                case SolidPaint solid:
                {
                    var color = WithOpacity(solid.Color);
                    return color.Alpha == 0 ? null : new SKPaint { Color = color, IsAntialias = true };
                }

                case GradientPaint:
                    // with a shader, the paint's alpha multiplies the shader's output (its colour is not used)
                    return shader == null || _opacity <= 0
                        ? null
                        : new SKPaint { Shader = shader, Color = WithOpacity(SKColors.Black), IsAntialias = true };

                default:
                    throw new NotSupportedException($"Unknown paint {paint.GetType().Name}.");
            }
        }

        /// <summary>The shader of a gradient (the stops normalised as the PDF writer does), or null without stops.</summary>
        internal static SKShader? CreateShader(GradientPaint gradient)
        {
            var stops = gradient.NormalizedStops();
            if (stops.Length == 0)
                return null;

            var colors = new SKColor[stops.Length];
            var positions = new float[stops.Length];
            for (var i = 0; i < stops.Length; i++)
            {
                colors[i] = stops[i].Color;
                positions[i] = stops[i].Offset;
            }

            var tileMode = gradient.Spread switch
            {
                GradientSpread.Repeat => SKShaderTileMode.Repeat,
                GradientSpread.Reflect => SKShaderTileMode.Mirror,
                GradientSpread.None => SKShaderTileMode.Decal,
                _ => SKShaderTileMode.Clamp
            };

            var localMatrix = gradient.Transform ?? SKMatrix.Identity;

            return gradient switch
            {
                LinearGradientPaint linear => SKShader.CreateLinearGradient(linear.Start, linear.End, colors, positions, tileMode, localMatrix),
                RadialGradientPaint radial => SKShader.CreateTwoPointConicalGradient(radial.StartCenter, radial.StartRadius,
                    radial.EndCenter, radial.EndRadius, colors, positions, tileMode, localMatrix),
                _ => throw new NotSupportedException($"Unknown gradient {gradient.GetType().Name}.")
            };
        }

        private SKColor WithOpacity(SKColor color) =>
            _opacity >= 1 ? color : color.WithAlpha((byte)Math.Round(color.Alpha * _opacity));

        #endregion

        #region Box appearance

        /// <summary>
        /// A Skia layer (<c>SaveLayer</c>) whose paint carries the opacity: the content is drawn into an offscreen layer and
        /// composited as one when <see cref="Restore"/> ends it. The opacity of the canvas starts at 1 inside the layer.
        /// </summary>
        public void SaveLayer(float opacity)
        {
            var alpha = (byte)Math.Round(255 * (float.IsNaN(opacity) ? 0 : Math.Clamp(opacity, 0, 1)) * _opacity);
            using var paint = new SKPaint { Color = SKColors.Black.WithAlpha(alpha) };

            PageCanvas.SaveLayer(paint);
            _stateStack.Push((_opacity, _layout));
            _opacity = 1;
        }

        /// <summary>A fill with a normal blur mask filter of <paramref name="sigma"/> in the current space (the mask filter respects the transformation).</summary>
        public void FillBlurredPath(VectorPath path, SKColor color, float sigma)
        {
            if (path.IsEmpty)
                return;

            color = WithOpacity(color);
            if (color.Alpha == 0)
                return;

            using var blur = sigma > BlurredFill.MinimumSigma ? SKMaskFilter.CreateBlur(SKBlurStyle.Normal, sigma, respectCTM: true) : null;
            using var paint = new SKPaint { Color = color, IsAntialias = true, MaskFilter = blur };
            using var skPath = path.ToSkPath();
            PageCanvas.DrawPath(skPath, paint);
        }

        #endregion
    }
}
