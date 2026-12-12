using LitoPDF.Drawing;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;

namespace LitoPDF.Elements
{
    /// <summary>Draws with the vector primitives of <see cref="ICanvas"/> into the space of an element (top-left origin, points).</summary>
    internal delegate void DrawVectors(ICanvas canvas, Size availableSpace);

    /// <summary>
    /// An element that draws with the vector drawing contract of the canvas (docs/adr/0004-vector-drawing.md): paths, clips,
    /// gradients and opacity, written as vector graphics by every canvas (unlike <see cref="Canvas"/>, which the own PDF writer
    /// rasterises). It takes the whole available space. Internal: the building block of the public elements that draw
    /// vector graphics and of tests; the handler's <see cref="ICanvas.Save"/> and <see cref="ICanvas.Restore"/> calls must
    /// balance, and the element saves and restores around it in any case.
    /// </summary>
    /// <remarks>
    /// In a tagged PDF the drawing is a <c>Figure</c>, like an image: PDF/UA needs its alternative text
    /// (<c>AlternativeText</c>) unless it is <c>Decorative</c>, which makes every path an artifact.
    /// </remarks>
    internal sealed class VectorDrawing : Element, ICacheable
    {
        public DrawVectors? Handler { get; set; }

        internal override SpacePlan Measure(Size availableSpace)
        {
            return availableSpace.IsNegative()
                ? SpacePlan.Wrap()
                : SpacePlan.FullRender(availableSpace);
        }

        internal override void Draw(Size availableSpace)
        {
            if (Handler == null)
                return;

            var structure = Pdf.PdfDocumentCanvas.StructureOf(Canvas);
            var opened = structure != null && structure.Begin(this, Pdf.Tagging.StructureType.Figure);

            Canvas.Save();
            Handler(Canvas, availableSpace);
            Canvas.Restore();

            if (opened)
                structure!.End();
        }
    }
}
