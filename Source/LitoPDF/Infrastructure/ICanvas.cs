using LitoPDF.Drawing;
using LitoPDF.Drawing.Vector;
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

        #region Vector drawing (docs/adr/0004-vector-drawing.md)

        /// <summary>
        /// Saves the graphics state: the transformation, the clip and the opacity. Every <see cref="Save"/> needs its
        /// <see cref="Restore"/> before the element that called it returns (and before the page ends).
        /// </summary>
        void Save();

        /// <summary>Restores the graphics state of the matching <see cref="Save"/>.</summary>
        void Restore();

        /// <summary>
        /// Applies an affine transformation before the current one (like <see cref="Translate"/>, <see cref="Rotate"/> and
        /// <see cref="Scale"/>): a point p of the new space is drawn where the current space has <c>matrix · p</c>. The
        /// perspective part of <paramref name="matrix"/> must be the identity.
        /// </summary>
        void Transform(SKMatrix matrix);

        /// <summary>
        /// Multiplies the current opacity (1 = opaque, 0 = invisible) by <paramref name="opacity"/>, clamped to 0…1. Everything
        /// drawn afterwards — rectangles, text, images, paths — has its alpha multiplied by it, until <see cref="Restore"/>.
        /// Each primitive is blended on its own (no group): overlapping shapes under one opacity show through each other.
        /// </summary>
        void MultiplyOpacity(float opacity);

        /// <summary>
        /// Intersects the current clip with the inside of <paramref name="path"/> by <paramref name="rule"/>; drawing outside it
        /// is cut off until <see cref="Restore"/>. Call it only between <see cref="Save"/> and <see cref="Restore"/>.
        /// </summary>
        void ClipPath(VectorPath path, FillRule rule);

        /// <summary>Fills the inside of <paramref name="path"/> (by <paramref name="rule"/>) with <paramref name="paint"/>.</summary>
        void FillPath(VectorPath path, VectorPaint paint, FillRule rule);

        /// <summary>Strokes <paramref name="path"/> with <paramref name="paint"/> as <paramref name="stroke"/> describes.</summary>
        void StrokePath(VectorPath path, VectorPaint paint, StrokeStyle stroke);

        #endregion

        #region Box appearance (docs/adr/0006-box-appearance.md)

        /// <summary>
        /// Saves the graphics state like <see cref="Save"/> and starts a layer: everything drawn until the matching
        /// <see cref="Restore"/> is composited first on its own (an isolated transparency group, so overlapping shapes inside do
        /// not show through each other) and then drawn as one with <paramref name="opacity"/> (clamped to 0…1) times the current
        /// opacity. Inside the layer the opacity starts at 1. PDF: a transparency group form XObject; Skia: <c>SaveLayer</c>.
        /// </summary>
        void SaveLayer(float opacity);

        /// <summary>
        /// Fills <paramref name="path"/> (non-zero rule) with <paramref name="color"/> (alpha included, times the current
        /// opacity) blurred by a Gaussian of standard deviation <paramref name="sigma"/> in the current space: a soft shadow.
        /// The blur reaches about 3 sigma beyond the path. Skia draws it with a blur mask filter; the own PDF writer as a
        /// luminosity soft mask of a rasterised blur (docs/adr/0006-box-appearance.md). A sigma near 0 is a plain fill.
        /// </summary>
        void FillBlurredPath(VectorPath path, SKColor color, float sigma);

        #endregion
    }
}
