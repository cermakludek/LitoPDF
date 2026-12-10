using FossPDF.Elements.Text.Items;

namespace FossPDF.Elements.Text.Calculation
{
    internal class TextLineElement
    {
        public required ITextBlockItem Item { get; set; }
        public required TextMeasurementResult Measurement { get; set; }
    }
}
