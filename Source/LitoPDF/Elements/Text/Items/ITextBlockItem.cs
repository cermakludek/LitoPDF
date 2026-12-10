using LitoPDF.Elements.Text.Calculation;
using LitoPDF.Infrastructure;

namespace LitoPDF.Elements.Text.Items
{
    internal interface ITextBlockItem
    {
        TextMeasurementResult? Measure(TextMeasurementRequest request);
        void Draw(TextDrawingRequest request);
    }
}
