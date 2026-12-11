using System;
using System.Collections.Generic;
using LitoPDF.Drawing;
using LitoPDF.Elements.Text.Calculation;
using LitoPDF.Infrastructure;

namespace LitoPDF.Elements.Text.Items
{
    internal class TextBlockPageNumber : TextBlockSpan
    {
        public const string PageNumberPlaceholder = "123";
        public Func<IPageContext, string?> Source { get; set; } = _ => PageNumberPlaceholder;
        protected override bool EnableTextCache => false;

        /// <summary>
        /// Whether the number may change once later pages are laid out (the total, the pages of a section): the document
        /// then needs a layout pass that counts the pages first. Only the current page number is known when it is drawn.
        /// </summary>
        public bool DependsOnLaterPages { get; init; } = true;
        
        public override TextMeasurementResult? Measure(TextMeasurementRequest request)
        {
            UpdatePageNumberText(request.PageContext);
            return MeasureWithoutCache(request);
        }

        public override void Draw(TextDrawingRequest request)
        {
            UpdatePageNumberText(request.PageContext);
            base.Draw(request);
        }

        public override IReadOnlyCollection<uint>? GetGlyphCodepoints(DocumentSpecificFontManager fontManager)
        {
            // A page number is shaped again for every page, and a total is only known after the
            // first pass, so not every number it will show has been shaped yet. Keep all digits.
            AddGlyphsUsedBy("0123456789", fontManager);
            return base.GetGlyphCodepoints(fontManager);
        }

        private void UpdatePageNumberText(IPageContext context)
        {
            Text = Source(context) ?? string.Empty;
        }
    }
}
