#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using LitoPDF.Drawing;
using LitoPDF.Drawing.Vector;
using LitoPDF.Infrastructure;
using SkiaSharp;

namespace LitoPDF.UnitTests.TestEngine
{
    /// <summary>
    /// A whole-document canvas that records every drawn glyph with its page position (pen position of the glyph origin,
    /// after the layout's translations), its advance and the characters it stands for. For text layout tests that check
    /// where words and lines end up without reading a PDF.
    /// </summary>
    internal sealed class GlyphRecordingCanvas : ICanvas, IRenderingCanvas
    {
        private SKMatrix _matrix = SKMatrix.Identity;
        private readonly Stack<SKMatrix> _saved = new();

        public List<RecordedGlyph> Glyphs { get; } = new();
        public int Page { get; private set; }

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

        public void DrawRectangle(Position vector, Size size, string color) { }
        public void DrawStrokedRectangle(Position vector, Size size, float lineWidth, string color) { }

        public void DrawText(GlyphRun glyphRun, Position position, TextStyle style, DocumentSpecificFontManager fontManager)
        {
            var advances = glyphRun.Font.GetGlyphWidths(glyphRun.Glyphs.AsSpan(0, glyphRun.Count).ToArray());

            for (var i = 0; i < glyphRun.Count; i++)
            {
                var point = _matrix.MapPoint(position.X + glyphRun.Positions[i].X, position.Y + glyphRun.Positions[i].Y);
                Glyphs.Add(new RecordedGlyph(Page, point.X, point.Y, advances[i], glyphRun.Glyphs[i], glyphRun.CharactersOf(i).ToString()) { Style = style });
            }
        }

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

        /// <summary>The glyphs grouped by baseline (page, Y), top to bottom, each line in its order of X.</summary>
        public IReadOnlyList<RecordedLine> Lines => Glyphs
            .GroupBy(x => (x.Page, Y: System.Math.Round(x.Y, 2)))
            .OrderBy(x => x.Key.Page).ThenBy(x => x.Key.Y)
            .Select(x => new RecordedLine(x.Key.Page, x.Key.Y, x.OrderBy(g => g.X).ToList()))
            .ToList();

        /// <summary>Lays the document out and draws it on a new recording canvas.</summary>
        public static GlyphRecordingCanvas Draw(IDocument document)
        {
            var canvas = new GlyphRecordingCanvas();
            var metadata = document.GetMetadata();
            DocumentGenerator.RenderDocument(canvas, document, metadata, ResolvedSettings.Resolve(metadata.Settings));
            return canvas;
        }
    }

    internal sealed record RecordedGlyph(int Page, float X, float Y, float Advance, ushort Glyph, string Characters)
    {
        public float Right => X + Advance;

        /// <summary>The text style the glyph was drawn with.</summary>
        public TextStyle? Style { get; init; }
    }

    internal sealed record RecordedLine(int Page, double Y, IReadOnlyList<RecordedGlyph> Glyphs)
    {
        /// <summary>The characters of the line in visual order.</summary>
        public string Text => string.Concat(Glyphs.Select(x => x.Characters));

        public float Left => Glyphs[0].X;

        /// <summary>Where the last glyph that is not a space ends.</summary>
        public float Right => Glyphs.Last(x => x.Characters != " ").Right;
    }
}
