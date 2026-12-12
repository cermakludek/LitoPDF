#nullable enable
using System.Collections.Generic;
using LitoPDF.Drawing;
using LitoPDF.Drawing.Vector;
using LitoPDF.Infrastructure;
using SkiaSharp;

namespace LitoPDF.UnitTests.TestEngine
{
    /// <summary>
    /// A whole-document canvas that remembers what is painted, in paint order: filled rectangles by colour with their
    /// position on the page, and the number of glyph runs. For paint order and divider tests of complete documents.
    /// </summary>
    internal sealed class PaintRecordingCanvas : ICanvas, IRenderingCanvas
    {
        private SKMatrix _matrix = SKMatrix.Identity;
        private readonly Stack<SKMatrix> _saved = new();

        public List<(int Page, string Color, SKRect Bounds)> Rectangles { get; } = new();
        public int Page { get; private set; }
        public int GlyphRuns { get; private set; }

        public void BeginDocument() { }
        public void EndDocument() { }

        public void BeginPage(Size size)
        {
            Page++;
            _matrix = SKMatrix.Identity;
        }

        public void EndPage() { }

        public void Translate(Position vector) => _matrix = _matrix.PreConcat(SKMatrix.CreateTranslation(vector.X, vector.Y));
        public void Rotate(float angle) => _matrix = _matrix.PreConcat(SKMatrix.CreateRotationDegrees(angle));
        public void Scale(float scaleX, float scaleY) => _matrix = _matrix.PreConcat(SKMatrix.CreateScale(scaleX, scaleY));

        public void DrawRectangle(Position vector, Size size, string color) =>
            Rectangles.Add((Page, color, _matrix.MapRect(SKRect.Create(vector.X, vector.Y, size.Width, size.Height))));

        public void DrawStrokedRectangle(Position vector, Size size, float lineWidth, string color) =>
            DrawRectangle(vector, size, color);

        public void DrawText(GlyphRun glyphRun, Position position, TextStyle style, DocumentSpecificFontManager fontManager) => GlyphRuns++;
        public void DrawImage(SKImage image, Position position, Size size) { }
        public void DrawHyperlink(string url, Size size) { }
        public void DrawSectionLink(string sectionName, Size size) { }
        public void DrawSection(string sectionName) { }
        public void DrawBookmark(string title, int level, bool isHeading) { }
        public void DrawFormField(LitoPDF.Elements.FormFieldDefinition field, Size size) { }

        public void Save() => _saved.Push(_matrix);
        public void SaveLayer(float opacity) => _saved.Push(_matrix);
        public void Restore() => _matrix = _saved.Pop();
        public void Transform(SKMatrix matrix) => _matrix = _matrix.PreConcat(matrix);
        public void MultiplyOpacity(float opacity) { }
        public void ClipPath(VectorPath path, FillRule rule) { }
        public void FillPath(VectorPath path, VectorPaint paint, FillRule rule) { }
        public void StrokePath(VectorPath path, VectorPaint paint, StrokeStyle stroke) { }
        public void FillBlurredPath(VectorPath path, SKColor color, float sigma) { }
        /// <summary>Lays the document out and paints it on a new recording canvas.</summary>
        public static PaintRecordingCanvas Paint(IDocument document)
        {
            var canvas = new PaintRecordingCanvas();
            var metadata = document.GetMetadata();
            DocumentGenerator.RenderDocument(canvas, document, metadata, ResolvedSettings.Resolve(metadata.Settings));
            return canvas;
        }
    }
}
