using LitoPDF.Elements;
using LitoPDF.Infrastructure;

namespace LitoPDF.Fluent
{
    /// <summary>
    /// Internal access to the vector drawing contract (docs/adr/0004-vector-drawing.md) for tests, golden documents and the
    /// public elements built on it. Not public API: the public elements (SVG, box appearance) decide their own surface.
    /// </summary>
    internal static class VectorDrawingExtensions
    {
        /// <summary>Draws vector graphics with <paramref name="handler"/> over the whole available space.</summary>
        public static void VectorDrawing(this IContainer element, DrawVectors handler)
        {
            element.Element(new VectorDrawing
            {
                Handler = handler
            });
        }
    }
}
