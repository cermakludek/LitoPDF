using LitoPDF.Drawing;
using LitoPDF.Drawing.Svg;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;

namespace LitoPDF.Elements
{
    /// <summary>
    /// Draws an <see cref="SvgImage"/> as vector graphics through the vector drawing contract of the canvas
    /// (docs/adr/0004-vector-drawing.md, docs/adr/0005-svg.md) into the whole available space; the fluent API puts an
    /// aspect ratio around it for the image-like scalings.
    /// </summary>
    /// <remarks>
    /// In a tagged PDF the drawing is a <c>Figure</c>, like an image: PDF/UA needs its alternative text
    /// (<c>AlternativeText</c>) unless it is <c>Decorative</c>. Its text is part of the figure.
    /// </remarks>
    internal sealed class SvgDrawing : Element, ICacheable
    {
        public SvgImage? Image { get; set; }

        /// <summary>The text style in effect where the drawing is placed (set before layout): the fallback font of SVG text.</summary>
        public TextStyle TextStyle { get; set; } = TextStyle.LibraryDefault;

        internal override SpacePlan Measure(Size availableSpace)
        {
            return availableSpace.IsNegative()
                ? SpacePlan.Wrap()
                : SpacePlan.FullRender(availableSpace);
        }

        internal override void Draw(Size availableSpace)
        {
            // the layout passes draw nothing; shaping the text there would only cost time
            if (Image == null || Canvas is FreeCanvas)
                return;

            var structure = Pdf.PdfDocumentCanvas.StructureOf(Canvas);
            var opened = structure != null && structure.Begin(this, Pdf.Tagging.StructureType.Figure);

            Image.Draw(new SvgRenderContext(Canvas, PageContext.FontManager, TextStyle, PageContext.Settings.CheckIfAllTextGlyphsAreAvailable), availableSpace);

            if (opened)
                structure!.End();
        }
    }
}
