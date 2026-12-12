using LitoPDF.Drawing;
using LitoPDF.Infrastructure;

namespace LitoPDF.Elements.Text.Calculation
{
    internal class TextDrawingRequest
    {
        public required ICanvas Canvas { get; set; }
        public required IPageContext PageContext { get; set; }
        public int StartIndex { get; set; }
        public int EndIndex { get; set; }

        /// <summary>The line breaks at a soft hyphen after <see cref="EndIndex"/>: a hyphen is drawn there.</summary>
        public bool Hyphenated { get; set; }
        public float TotalAscent { get; set; }
        public Size TextSize { get; set; }

        /// <summary>The extra space a justified line puts into this item's text (empty for other lines).</summary>
        public GlyphSpacing Spacing { get; set; }
    }
}
