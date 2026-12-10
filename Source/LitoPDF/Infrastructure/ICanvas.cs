using LitoPDF.Drawing;
using SkiaSharp;

namespace LitoPDF.Infrastructure
{
    internal interface ICanvas
    {
        void Translate(Position vector);

        void DrawRectangle(Position vector, Size size, string color);
        void DrawText(GlyphRun glyphRun, Position position, TextStyle style, DocumentSpecificFontManager fontManager);
        void DrawImage(SKImage image, Position position, Size size);

        void DrawHyperlink(string url, Size size);
        void DrawSectionLink(string sectionName, Size size);
        void DrawSection(string sectionName);

        /// <summary>
        /// Adds an item of the document outline (ISO 32000-1 section 12.3.3) at the current position: the top-left corner of the
        /// element on the page drawn now. Called once per element and rendering pass, by <see cref="Elements.Bookmark"/> and
        /// <see cref="Elements.Heading"/> (<paramref name="isHeading"/>), in drawing order. Canvases without outlines ignore it.
        /// </summary>
        void DrawBookmark(string title, int level, bool isHeading);

        void Rotate(float angle);
        void Scale(float scaleX, float scaleY);
    }
}
