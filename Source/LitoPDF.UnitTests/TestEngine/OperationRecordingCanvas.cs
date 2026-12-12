using System;
using System.Collections.Generic;
using LitoPDF.Drawing;
using LitoPDF.Drawing.Vector;
using LitoPDF.Infrastructure;
using LitoPDF.UnitTests.TestEngine.Operations;
using SkiaSharp;

namespace LitoPDF.UnitTests.TestEngine
{
    internal class OperationRecordingCanvas : ICanvas
    {
        public ICollection<OperationBase> Operations { get; } = new List<OperationBase>();

        public void Translate(Position vector) => Operations.Add(new CanvasTranslateOperation(vector));
        public void Rotate(float angle) => Operations.Add(new CanvasRotateOperation(angle));
        public void Scale(float scaleX, float scaleY) => Operations.Add(new CanvasScaleOperation(scaleX, scaleY));

        public void DrawRectangle(Position vector, Size size, string color) => Operations.Add(new CanvasDrawRectangleOperation(vector, size, color));
        public void DrawStrokedRectangle(Position vector, Size size, float lineWidth, string color) => Operations.Add(new CanvasDrawStrokedRectangleOperation(vector, size, lineWidth, color));
        public void DrawText(GlyphRun glyphRun, Position position, TextStyle style, DocumentSpecificFontManager fontManager) => throw new NotImplementedException();
        public void DrawImage(SKImage image, Position position, Size size) => Operations.Add(new CanvasDrawImageOperation(position, size));

        public void DrawHyperlink(string url, Size size) => throw new NotImplementedException();
        public void DrawSectionLink(string sectionName, Size size) => throw new NotImplementedException();
        public void DrawSection(string sectionName) => throw new NotImplementedException();
        public void DrawBookmark(string title, int level, bool isHeading) => throw new NotImplementedException();
        public void DrawFormField(LitoPDF.Elements.FormFieldDefinition field, Size size) => throw new NotImplementedException();

        public void Save() => Operations.Add(new CanvasVectorOperation(nameof(Save)));
        public void Restore() => Operations.Add(new CanvasVectorOperation(nameof(Restore)));
        public void Transform(SKMatrix matrix) => Operations.Add(new CanvasVectorOperation(nameof(Transform), matrix));
        public void MultiplyOpacity(float opacity) => Operations.Add(new CanvasVectorOperation(nameof(MultiplyOpacity), opacity));
        public void ClipPath(VectorPath path, FillRule rule) => Operations.Add(new CanvasVectorOperation(nameof(ClipPath), path, rule));
        public void FillPath(VectorPath path, VectorPaint paint, FillRule rule) => Operations.Add(new CanvasVectorOperation(nameof(FillPath), path, paint, rule));
        public void StrokePath(VectorPath path, VectorPaint paint, StrokeStyle stroke) => Operations.Add(new CanvasVectorOperation(nameof(StrokePath), path, paint, stroke));
        public void SaveLayer(float opacity) => Operations.Add(new CanvasVectorOperation(nameof(SaveLayer), opacity));
        public void FillBlurredPath(VectorPath path, SKColor color, float sigma) => Operations.Add(new CanvasVectorOperation(nameof(FillBlurredPath), path, color, sigma));
    }
}
