using LitoPDF.Drawing;
using SkiaSharp;

namespace LitoPDF.Infrastructure
{
    internal interface ICanvas
    {
        void Translate(Position vector);

        void DrawRectangle(Position vector, Size size, string color);

        /// <summary>
        /// Strokes the outline of a rectangle with a line of <paramref name="lineWidth"/> centred on it (square corners), as a
        /// uniform border draws itself: one stroked path instead of four filled bars.
        /// </summary>
        void DrawStrokedRectangle(Position vector, Size size, float lineWidth, string color);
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

        /// <summary>
        /// Adds a widget of an interactive form field (ISO 32000-1 section 12.7) over the rectangle of <paramref name="size"/> at
        /// the current position, by <see cref="Elements.FormField"/>. Canvases without forms ignore it.
        /// </summary>
        void DrawFormField(Elements.FormFieldDefinition field, Size size);

        void Rotate(float angle);
        void Scale(float scaleX, float scaleY);

        /// <summary>
        /// The bounding box of a rectangle of <paramref name="size"/> at the current position, in points from the top-left
        /// corner of the page (Y down), for <see cref="Elements.CapturePositionElement"/>. False for canvases that do not
        /// track their position (the layout passes on a <see cref="Drawing.FreeCanvas"/>): positions come from the drawing pass.
        /// </summary>
        bool TryGetPageBounds(Size size, out Position topLeft, out Size boundsSize)
        {
            topLeft = default;
            boundsSize = default;
            return false;
        }
    }
}
