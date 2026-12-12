namespace LitoPDF.Infrastructure
{
    /// <summary>
    /// A colour stop of a gradient (<c>BackgroundLinearGradient</c>, <c>BackgroundRadialGradient</c>,
    /// <c>BorderLinearGradient</c>): where along the gradient the colour is reached, from 0 (start) to 1 (end), and the colour
    /// as a hex string, alpha included (<c>#AARRGGBB</c>). Between two stops the colours are interpolated; two stops at the same
    /// offset make a hard edge.
    /// </summary>
    /// <param name="Offset">Position along the gradient, 0 to 1; values outside are clamped, and a stop never comes before the previous one.</param>
    /// <param name="Color">The colour, e.g. <c>#1E88E5</c> or <c>#801E88E5</c> (half transparent).</param>
    public readonly record struct ColorStop(float Offset, string Color);
}
