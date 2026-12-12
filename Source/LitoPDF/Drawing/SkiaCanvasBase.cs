using System;
using LitoPDF.Infrastructure;
using SkiaSharp;
using SkiaSharp.HarfBuzz;

namespace LitoPDF.Drawing
{
    internal abstract class SkiaCanvasBase : ICanvas, IRenderingCanvas
    {
        internal SKCanvas? Canvas { get; set; }

        // the layout transformation (without a canvas's own scaling, e.g. to the DPI of an image), for TryGetPageBounds;
        // elements undo every translation, rotation and scaling they apply, so it is the identity again when a page ends
        private SKMatrix _layout = SKMatrix.Identity;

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
            PageCanvas.DrawRect(vector.X, vector.Y, size.Width, size.Height, paint);
        }

        public void DrawStrokedRectangle(Position vector, Size size, float lineWidth, string color)
        {
            if (size.Width < Size.Epsilon || size.Height < Size.Epsilon || lineWidth < Size.Epsilon)
                return;

            using var paint = new SKPaint
            {
                Color = SKColor.Parse(color),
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
            PageCanvas.DrawText(textBlob, position.X, position.Y, fontManager.ToPaint(style));
        }

        public void DrawImage(SKImage image, Position vector, Size size)
        {
            PageCanvas.DrawImage(image, new SKRect(vector.X, vector.Y, size.Width, size.Height), SKSamplingOptions.Default);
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
        /// No-op: SkiaSharp's canvases (raster images, SVG, XPS and the <c>SKDocument</c> PDF of <see cref="PdfWriter.Skia"/>)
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
    }
}
