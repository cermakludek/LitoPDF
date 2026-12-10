using LitoPDF.Elements.Text.Items;

namespace LitoPDF.Elements.Text.Calculation
{
    internal class TextLineElement
    {
        public required ITextBlockItem Item { get; set; }
        public required TextMeasurementResult Measurement { get; set; }
    }
}
