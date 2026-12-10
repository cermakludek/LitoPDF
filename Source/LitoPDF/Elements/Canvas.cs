using LitoPDF.Drawing;
using LitoPDF.Helpers;
using LitoPDF.Infrastructure;
using SkiaSharp;

namespace LitoPDF.Elements
{
    public delegate void DrawOnCanvas(SKCanvas canvas, Size availableSpace);
    
    internal class Canvas : Element, ICacheable
    {
        public DrawOnCanvas? Handler { get; set; }
        
        internal override SpacePlan Measure(Size availableSpace)
        {
            return availableSpace.IsNegative() 
                ? SpacePlan.Wrap() 
                : SpacePlan.FullRender(availableSpace);
        }

        internal override void Draw(Size availableSpace)
        {
            // LitoPDF's own PDF writer has no Skia canvas: the drawing becomes a raster image (RasterDpi)
            if (Handler != null && Canvas is Pdf.PdfDocumentCanvas pdfCanvas)
            {
                // tagged PDF: a drawing is a figure; PDF/UA needs its alternative text (AlternativeText) unless it is Decorative
                var structure = pdfCanvas.Structure;
                var opened = structure != null && structure.Begin(this, Pdf.Tagging.StructureType.Figure);

                pdfCanvas.DrawRasterized(Handler, availableSpace);

                if (opened)
                    structure!.End();

                return;
            }

            var skiaCanvas = (Canvas as Drawing.SkiaCanvasBase)?.Canvas;
            
            if (Handler == null || skiaCanvas == null)
                return;

            var originalMatrix = skiaCanvas.TotalMatrix;
            Handler.Invoke(skiaCanvas, availableSpace);
            skiaCanvas.SetMatrix(originalMatrix);
        }
    }
}
