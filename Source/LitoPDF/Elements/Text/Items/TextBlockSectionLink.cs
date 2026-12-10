using LitoPDF.Elements.Text.Calculation;
using LitoPDF.Infrastructure;

namespace LitoPDF.Elements.Text.Items
{
    internal class TextBlockSectionLink : TextBlockSpan
    {
        // Set by the fluent API when the element is created.
        public string SectionName { get; set; } = null!;
        
        public override TextMeasurementResult? Measure(TextMeasurementRequest request)
        {
            return MeasureWithoutCache(request);
        }

        public override void Draw(TextDrawingRequest request)
        {
            // tagged PDF: a Link element holding the annotation and the text, continued on the next line by the same span
            var structure = Pdf.PdfDocumentCanvas.StructureOf(request.Canvas);
            var opened = structure != null && structure.Begin(this, Pdf.Tagging.StructureType.Link, Text);

            request.Canvas.Translate(new Position(0, request.TotalAscent));
            request.Canvas.DrawSectionLink(SectionName, new Size(request.TextSize.Width, request.TextSize.Height));
            request.Canvas.Translate(new Position(0, -request.TotalAscent));
            
            base.Draw(request);

            if (opened)
                structure!.End();
        }
    }
}
