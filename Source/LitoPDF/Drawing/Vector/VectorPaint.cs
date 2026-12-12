using System;
using System.Collections.Generic;
using SkiaSharp;

namespace LitoPDF.Drawing.Vector
{
    /// <summary>The rule that decides which points a path encloses (ISO 32000-1 section 8.5.3.3, SVG <c>fill-rule</c>).</summary>
    internal enum FillRule : byte
    {
        NonZero,
        EvenOdd,
    }

    /// <summary>The shape at the open ends of a stroked line (ISO 32000-1 table 54).</summary>
    internal enum LineCap : byte
    {
        Butt,
        Round,
        Square,
    }

    /// <summary>The shape at the corners of a stroked path (ISO 32000-1 table 55).</summary>
    internal enum LineJoin : byte
    {
        Miter,
        Round,
        Bevel,
    }

    /// <summary>What a gradient paints outside its range from offset 0 to 1.</summary>
    internal enum GradientSpread : byte
    {
        /// <summary>The colours of the first and the last stop continue (PDF <c>/Extend [true true]</c>, Skia clamp, SVG pad).</summary>
        Pad,

        /// <summary>The gradient starts again from its first stop (SVG repeat, Skia repeat).</summary>
        Repeat,

        /// <summary>The gradient runs back and forth (SVG reflect, Skia mirror).</summary>
        Reflect,

        /// <summary>Nothing is painted outside the range (PDF <c>/Extend [false false]</c>, Skia decal).</summary>
        None,
    }

    /// <summary>A colour stop of a gradient: its offset (0 to 1 along the gradient) and its colour with alpha.</summary>
    internal readonly record struct GradientStop(float Offset, SKColor Color);

    /// <summary>
    /// How a stroked path is drawn: line width, caps, joins, miter limit and dash pattern, all in the current coordinate
    /// space (a transformation scales them with the path). The defaults are those of SVG: butt caps, miter joins, miter limit 4,
    /// solid line.
    /// </summary>
    internal sealed record StrokeStyle(float Width)
    {
        public LineCap Cap { get; init; } = LineCap.Butt;

        public LineJoin Join { get; init; } = LineJoin.Miter;

        /// <summary>The ratio of the miter length to the line width above which a miter join becomes a bevel (at least 1).</summary>
        public float MiterLimit { get; init; } = 4;

        /// <summary>Lengths of dashes and gaps, alternating, starting with a dash; null or empty is a solid line.</summary>
        public IReadOnlyList<float>? Dash { get; init; }

        /// <summary>How far into the dash pattern the line starts.</summary>
        public float DashOffset { get; init; }

        /// <summary>Whether the dash pattern paints anything as dashes (every length non-negative, their sum positive).</summary>
        internal bool HasDash
        {
            get
            {
                if (Dash is not { Count: > 0 })
                    return false;

                float sum = 0;
                foreach (var length in Dash)
                {
                    if (length < 0 || float.IsNaN(length))
                        return false;
                    sum += length;
                }

                return sum > 0;
            }
        }
    }

    /// <summary>
    /// What fills or strokes a path: a solid colour with alpha (<see cref="SolidPaint"/>) or a gradient
    /// (<see cref="LinearGradientPaint"/>, <see cref="RadialGradientPaint"/>). The current opacity of the canvas
    /// (<see cref="Infrastructure.ICanvas.MultiplyOpacity"/>) multiplies its alpha.
    /// </summary>
    internal abstract record VectorPaint;

    /// <summary>A solid colour; its alpha is the paint's opacity.</summary>
    internal sealed record SolidPaint(SKColor Color) : VectorPaint;

    /// <summary>Common data of the gradients: stops, spread and the gradient's own transformation.</summary>
    internal abstract record GradientPaint : VectorPaint
    {
        protected GradientPaint(IReadOnlyList<GradientStop> stops, GradientSpread spread, SKMatrix? transform)
        {
            Stops = stops ?? throw new ArgumentNullException(nameof(stops));
            Spread = spread;
            Transform = transform;
        }

        /// <summary>The colour stops in order of their offsets; offsets outside 0…1 are clamped, a stop before the previous one moves to it.</summary>
        public IReadOnlyList<GradientStop> Stops { get; }

        public GradientSpread Spread { get; }

        /// <summary>
        /// Maps the gradient's coordinates to the canvas's current coordinate space (SVG <c>gradientTransform</c>); null is
        /// the identity. The current transformation of the canvas applies after it.
        /// </summary>
        public SKMatrix? Transform { get; }

        /// <summary>
        /// The stops as drawn: sorted (each offset at least the previous one), clamped to 0…1, and with a stop at 0 and at 1
        /// (copies of the first and the last colour) when the given ones do not reach the ends. Empty when no stop is given.
        /// </summary>
        internal GradientStop[] NormalizedStops()
        {
            if (Stops.Count == 0)
                return [];

            var result = new List<GradientStop>(Stops.Count + 2);
            var previous = 0f;

            foreach (var stop in Stops)
            {
                var offset = float.IsNaN(stop.Offset) ? previous : Math.Clamp(stop.Offset, 0, 1);
                offset = Math.Max(offset, previous);
                result.Add(stop with { Offset = offset });
                previous = offset;
            }

            if (result[0].Offset > 0)
                result.Insert(0, result[0] with { Offset = 0 });

            if (result[^1].Offset < 1)
                result.Add(result[^1] with { Offset = 1 });

            return [.. result];
        }

        /// <summary>Whether every stop is opaque, so the gradient needs no soft mask in PDF.</summary>
        internal bool IsOpaque
        {
            get
            {
                foreach (var stop in Stops)
                {
                    if (stop.Color.Alpha != 255)
                        return false;
                }

                return true;
            }
        }
    }

    /// <summary>
    /// A linear (axial) gradient from <see cref="Start"/> (offset 0) to <see cref="End"/> (offset 1); the colour is constant
    /// along lines perpendicular to the axis. PDF: an axial shading (type 2).
    /// </summary>
    internal sealed record LinearGradientPaint(SKPoint Start, SKPoint End, IReadOnlyList<GradientStop> Stops,
            GradientSpread Spread = GradientSpread.Pad, SKMatrix? Transform = null)
        : GradientPaint(Stops, Spread, Transform);

    /// <summary>
    /// A radial gradient between two circles, the start circle (offset 0) and the end circle (offset 1), as PDF radial
    /// shadings (type 3), Skia's two-point conical gradient and SVG radial gradients with a focal point (<c>fx</c>,
    /// <c>fy</c>, <c>fr</c>) define it; a plain radial gradient has a start circle of radius 0 in the centre of the end circle.
    /// </summary>
    internal sealed record RadialGradientPaint(SKPoint StartCenter, float StartRadius, SKPoint EndCenter, float EndRadius,
            IReadOnlyList<GradientStop> Stops, GradientSpread Spread = GradientSpread.Pad, SKMatrix? Transform = null)
        : GradientPaint(Stops, Spread, Transform)
    {
        /// <summary>A plain radial gradient: offset 0 in the centre, 1 on the circle of <paramref name="radius"/>.</summary>
        public static RadialGradientPaint Circle(SKPoint center, float radius, IReadOnlyList<GradientStop> stops,
            GradientSpread spread = GradientSpread.Pad, SKMatrix? transform = null) =>
            new(center, 0, center, radius, stops, spread, transform);
    }
}
