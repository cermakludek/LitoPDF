using System.Collections.Generic;
using LitoPDF.Drawing.Vector;
using LitoPDF.Infrastructure;
using SkiaSharp;

namespace LitoPDF.Drawing
{
    /// <summary>
    /// Draws nothing, but follows the position of the elements on the page: the drawing pass of
    /// <c>GetPositions</c>, which only lays the document out to learn where the captured elements are.
    /// </summary>
    internal sealed class PositionCanvas : ICanvas, IRenderingCanvas
    {
        private SKMatrix _matrix = SKMatrix.Identity;
        private readonly Stack<SKMatrix> _saved = new();

        public void BeginDocument()
        {
        }

        public void EndDocument()
        {
        }

        public void BeginPage(Size size)
        {
            _matrix = SKMatrix.Identity;
            _saved.Clear();
        }

        public void EndPage()
        {
        }

        public void Translate(Position vector) => _matrix = _matrix.PreConcat(SKMatrix.CreateTranslation(vector.X, vector.Y));

        public void Rotate(float angle) => _matrix = _matrix.PreConcat(SKMatrix.CreateRotationDegrees(angle));

        public void Scale(float scaleX, float scaleY) => _matrix = _matrix.PreConcat(SKMatrix.CreateScale(scaleX, scaleY));

        public void Save() => _saved.Push(_matrix);

        public void SaveLayer(float opacity) => _saved.Push(_matrix);

        public void Restore() => _matrix = _saved.Pop();

        public void Transform(SKMatrix matrix) => _matrix = _matrix.PreConcat(matrix);

        public void MultiplyOpacity(float opacity)
        {
        }

        public void ClipPath(VectorPath path, FillRule rule)
        {
        }

        public void FillPath(VectorPath path, VectorPaint paint, FillRule rule)
        {
        }

        public void StrokePath(VectorPath path, VectorPaint paint, StrokeStyle stroke)
        {
        }

        public void FillBlurredPath(VectorPath path, SKColor color, float sigma)
        {
        }
        public bool TryGetPageBounds(Size size, out Position topLeft, out Size boundsSize)
        {
            var bounds = _matrix.MapRect(new SKRect(0, 0, size.Width, size.Height));
            topLeft = new Position(bounds.Left, bounds.Top);
            boundsSize = new Size(bounds.Width, bounds.Height);
            return true;
        }

        public void DrawRectangle(Position vector, Size size, string color)
        {
        }

        public void DrawStrokedRectangle(Position vector, Size size, float lineWidth, string color)
        {
        }

        public void DrawText(GlyphRun glyphRun, Position position, TextStyle style, DocumentSpecificFontManager fontManager)
        {
        }

        public void DrawImage(SKImage image, Position position, Size size)
        {
        }

        public void DrawHyperlink(string url, Size size)
        {
        }

        public void DrawSectionLink(string sectionName, Size size)
        {
        }

        public void DrawSection(string sectionName)
        {
        }

        public void DrawBookmark(string title, int level, bool isHeading)
        {
        }

        public void DrawFormField(Elements.FormFieldDefinition field, Size size)
        {
        }
    }
}
