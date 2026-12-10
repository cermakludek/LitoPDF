using System;
using LitoPDF.Drawing;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;
using SkiaSharp;

namespace LitoPDF.Elements
{
    internal class DynamicImage : Element
    {
        public Func<Size, byte[]>? Source { get; set; }
        
        internal override SpacePlan Measure(Size availableSpace)
        {
            return availableSpace.IsNegative() 
                ? SpacePlan.Wrap() 
                : SpacePlan.FullRender(availableSpace);
        }

        internal override void Draw(Size availableSpace)
        {
            var imageData = Source?.Invoke(availableSpace);
            
            if (imageData == null)
                return;

            using var image = SKImage.FromEncodedData(imageData);
            // tagged PDF: an image is a figure; PDF/UA needs its alternative text (AlternativeText) unless it is Decorative
            var structure = Pdf.PdfDocumentCanvas.StructureOf(Canvas);
            var opened = structure != null && structure.Begin(this, Pdf.Tagging.StructureType.Figure);

            Canvas.DrawImage(image, Position.Zero, availableSpace);

            if (opened)
                structure!.End();
        }
    }
}
