using System.Collections.Generic;
using HarfBuzzSharp;
using SkiaSharp;

namespace LitoPDF.Drawing;

public record FontToBeSubset
{
    // Always set by DocumentGenerator, the only place that creates the record.
    public SKTypeface Typeface { get; init; } = null!;
    public Font ShaperFont { get; init; } = null!;
    public HashSet<uint> Glyphs { get; init; } = null!;

    /// <summary>The font family name under which the document's text styles find this typeface.</summary>
    public string FontFamily { get; init; } = null!;

    /// <summary>Weight, width and slant of the original typeface. A subset must be registered with them,
    /// not with the style the platform reads from the subset file (on Linux a Semibold subset was matched as Bold).</summary>
    public int FontWeight { get; init; }

    /// <inheritdoc cref="FontWeight"/>
    public int FontWidth { get; init; }

    /// <inheritdoc cref="FontWeight"/>
    public SKFontStyleSlant FontSlant { get; init; }
}
