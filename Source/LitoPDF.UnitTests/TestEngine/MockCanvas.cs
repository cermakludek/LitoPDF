using System;
using LitoPDF.Drawing;
using LitoPDF.Drawing.Vector;
using LitoPDF.Infrastructure;
using SkiaSharp;

namespace LitoPDF.UnitTests.TestEngine
{
    internal class MockCanvas : ICanvas
    {
        public Action<Position> TranslateFunc { get; set; }
        public Action<float> RotateFunc { get; set; }
        public Action<float, float> ScaleFunc { get; set; }
        public Action<SKImage, Position, Size> DrawImageFunc { get; set; }
        public Action<Position, Size, string> DrawRectFunc { get; set; }

        public void Translate(Position vector) => TranslateFunc(vector);
        public void Rotate(float angle) => RotateFunc(angle);
        public void Scale(float scaleX, float scaleY) => ScaleFunc(scaleX, scaleY);

        public Action<Position, Size, float, string> DrawStrokedRectFunc { get; set; }

        public void DrawRectangle(Position vector, Size size, string color) => DrawRectFunc(vector, size, color);
        public void DrawStrokedRectangle(Position vector, Size size, float lineWidth, string color) => DrawStrokedRectFunc(vector, size, lineWidth, color);
        public void DrawText(GlyphRun glyphRun, Position position, TextStyle style, DocumentSpecificFontManager fontManager) => throw new NotImplementedException();
        public void DrawImage(SKImage image, Position position, Size size) => DrawImageFunc(image, position, size);

        public void DrawHyperlink(string url, Size size) => throw new NotImplementedException();
        public void DrawSectionLink(string sectionName, Size size) => throw new NotImplementedException();
        public void DrawSection(string sectionName) => throw new NotImplementedException();
        public void DrawBookmark(string title, int level, bool isHeading) => throw new NotImplementedException();
        public void DrawFormField(LitoPDF.Elements.FormFieldDefinition field, Size size) => throw new NotImplementedException();

        public void Save() => throw new NotImplementedException();
        public void Restore() => throw new NotImplementedException();
        public void Transform(SKMatrix matrix) => throw new NotImplementedException();
        public void MultiplyOpacity(float opacity) => throw new NotImplementedException();
        public void ClipPath(VectorPath path, FillRule rule) => throw new NotImplementedException();
        public void FillPath(VectorPath path, VectorPaint paint, FillRule rule) => throw new NotImplementedException();
        public void StrokePath(VectorPath path, VectorPaint paint, StrokeStyle stroke) => throw new NotImplementedException();
        public void SaveLayer(float opacity) => throw new NotImplementedException();
        public void FillBlurredPath(VectorPath path, SKColor color, float sigma) => throw new NotImplementedException();
    }
}
