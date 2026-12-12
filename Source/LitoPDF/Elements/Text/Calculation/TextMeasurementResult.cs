using System;
using LitoPDF.Drawing;

namespace LitoPDF.Elements.Text.Calculation
{
    internal class TextMeasurementResult
    {
        public float Width { get; set; }
        public float FirstGlyphBearing { get; set; }
        public float LastGlyphBearing { get; set; }
        public float Height => Math.Abs(Descent) + Math.Abs(Ascent);

        public float Ascent { get; set; }
        public float Descent { get; set; }

        public float LineHeight { get; set; }

        public int StartIndex { get; set; }
        public int EndIndex { get; set; }
        public int NextIndex { get; set; }
        public int TotalIndex { get; set; }

        /// <summary>The text breaks at a soft hyphen after <see cref="EndIndex"/>; <see cref="Width"/> includes the hyphen.</summary>
        public bool Hyphenated { get; set; }

        public bool IsLast => EndIndex == TotalIndex;

        /// <summary>A copy that ends at another glyph with another width (a line drawn without its trailing spaces).</summary>
        public TextMeasurementResult WithEnd(int endIndex, float width)
        {
            var copy = (TextMeasurementResult)MemberwiseClone();
            copy.EndIndex = endIndex;
            copy.Width = width;
            return copy;
        }
    }
}
