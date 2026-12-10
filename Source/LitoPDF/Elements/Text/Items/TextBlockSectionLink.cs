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
            request.Canvas.Translate(new Position(0, request.TotalAscent));
            request.Canvas.DrawSectionLink(SectionName, new Size(request.TextSize.Width, request.TextSize.Height));
            request.Canvas.Translate(new Position(0, -request.TotalAscent));
            
            base.Draw(request);
        }
    }
}
