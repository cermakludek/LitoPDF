using LitoPDF.Drawing;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;
using SkiaSharp;

namespace LitoPDF.Elements
{
    internal class Image : Element, ICacheable
    {
        // Not owned: the image may be shared (Infrastructure.Image, disposed by its owner) and is
        // otherwise released by the SKImage's own finalizer, so this element never disposes it.
        public SKImage? InternalImage { get; set; }
        
        internal override SpacePlan Measure(Size availableSpace)
        {
            return availableSpace.IsNegative() 
                ? SpacePlan.Wrap() 
                : SpacePlan.FullRender(availableSpace);
        }

        internal override void Draw(Size availableSpace)
        {
            if (InternalImage == null)
                return;

            // tagged PDF: an image is a figure; PDF/UA needs its alternative text (AlternativeText) unless it is Decorative
            var structure = Pdf.PdfDocumentCanvas.StructureOf(Canvas);
            var opened = structure != null && structure.Begin(this, Pdf.Tagging.StructureType.Figure);

            Canvas.DrawImage(InternalImage, Position.Zero, availableSpace);

            if (opened)
                structure!.End();
        }
    }
}
