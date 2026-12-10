using System.Collections.Generic;
using HarfBuzzSharp;
using SkiaSharp;

namespace FossPDF.Drawing;

public record FontToBeSubset
{
    // Always set by DocumentGenerator, the only place that creates the record.
    public SKTypeface Typeface { get; init; } = null!;
    public Font ShaperFont { get; init; } = null!;
    public HashSet<uint> Glyphs { get; init; } = null!;
}
