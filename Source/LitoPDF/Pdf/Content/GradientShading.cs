using System;
using System.Collections.Generic;
using LitoPDF.Drawing.Vector;
using LitoPDF.Pdf.Objects;

namespace LitoPDF.Pdf.Content
{
    /// <summary>
    /// Turns a gradient of the vector drawing contract into PDF shading dictionaries (ISO 32000-1 section 8.7.4.5): an axial
    /// shading (type 2) for a linear gradient, a radial shading (type 3) for a radial one, both over DeviceRGB for the colours
    /// and over DeviceGray for the alpha, which the canvas paints into a luminosity soft mask. The stops become one
    /// exponential interpolation function (type 2, <c>N 1</c>) per pair of stops, joined by a stitching function (type 3).
    /// </summary>
    /// <remarks>
    /// PDF shadings know only "extend" or "stop" at their ends. Repeat and reflect are therefore written as a stitching
    /// function over as many periods as the painted area needs: the shading's <c>/Domain</c> is the range of the gradient
    /// parameter t over the area (t = 0 at the start, 1 at the end of the gradient), its <c>/Coords</c> are the geometry
    /// at the ends of that range, and every whole period of t uses the function of the stops once (reflect: every other
    /// period with the encoding reversed, <c>/Encode [1 0]</c>).
    /// </remarks>
    internal static class GradientShading
    {
        /// <summary>The most periods a repeated gradient is written with; beyond, it falls back to padding.</summary>
        internal const int MaxPeriods = 512;

        /// <summary>
        /// The shading of <paramref name="gradient"/> (colours, or alpha when <paramref name="alpha"/>), in the gradient's own
        /// space, for an area whose bounding box in that space is given by its corners; null when the gradient paints
        /// nothing there.
        /// </summary>
        public static PdfDictionary? Build(PdfFileWriter writer, GradientPaint gradient, GradientStop[] stops, bool alpha,
            ReadOnlySpan<(double X, double Y)> areaCorners)
        {
            var periodic = gradient.Spread is GradientSpread.Repeat or GradientSpread.Reflect;
            double start = 0, end = 1;

            PdfArray coords;
            var type = gradient is LinearGradientPaint ? 2 : 3;

            switch (gradient)
            {
                case LinearGradientPaint linear:
                {
                    double x0 = linear.Start.X, y0 = linear.Start.Y;
                    double dx = linear.End.X - x0, dy = linear.End.Y - y0;

                    if (periodic && LinearRange(x0, y0, dx, dy, areaCorners) is var (a, b))
                        (start, end) = (a, b);
                    else
                        periodic = false;

                    coords = PdfArray.Reals(x0 + start * dx, y0 + start * dy, x0 + end * dx, y0 + end * dy);
                    break;
                }

                case RadialGradientPaint radial:
                {
                    double x0 = radial.StartCenter.X, y0 = radial.StartCenter.Y, r0 = radial.StartRadius;
                    double dx = radial.EndCenter.X - x0, dy = radial.EndCenter.Y - y0, dr = radial.EndRadius - r0;

                    if (periodic && RadialRange(x0, y0, r0, dx, dy, dr, areaCorners) is var (a, b))
                        (start, end) = (a, b);
                    else
                        periodic = false;

                    coords = PdfArray.Reals(
                        x0 + start * dx, y0 + start * dy, Math.Max(0, r0 + start * dr),
                        x0 + end * dx, y0 + end * dy, Math.Max(0, r0 + end * dr));
                    break;
                }

                default:
                    throw new NotSupportedException($"Unknown gradient {gradient.GetType().Name}.");
            }

            var stopsFunction = StopsFunction(stops, alpha);
            PdfObject function = stopsFunction;

            if (periodic)
            {
                // the function of the stops is written once and referenced by every period
                function = PeriodicFunction(writer.WriteObject(stopsFunction), start, end, gradient.Spread == GradientSpread.Reflect);
            }

            var extend = gradient.Spread != GradientSpread.None;

            return new PdfDictionary()
                .Set("ShadingType", new PdfInteger(type))
                .SetName("ColorSpace", alpha ? "DeviceGray" : "DeviceRGB")
                .Set("Coords", coords)
                .Set("Domain", start == 0 && end == 1 ? null : PdfArray.Reals(start, end))
                .Set("Function", function)
                .Set("Extend", new PdfArray(extend, extend));
        }

        /// <summary>
        /// The function of the stops over 0…1: one exponential interpolation (type 2) between every two stops of different
        /// offsets (two stops at the same offset make a hard edge: the later one wins from that offset on), stitched by a
        /// type 3 function when there are several.
        /// </summary>
        internal static PdfDictionary StopsFunction(GradientStop[] stops, bool alpha)
        {
            var functions = new List<PdfDictionary>();
            var bounds = new List<double>();

            for (var i = 0; i + 1 < stops.Length; i++)
            {
                if (stops[i + 1].Offset <= stops[i].Offset)
                    continue;

                if (functions.Count > 0)
                    bounds.Add(stops[i].Offset);

                functions.Add(Interpolation(stops[i], stops[i + 1], alpha));
            }

            // all stops at one offset (normalisation adds 0 and 1, so only when that offset is 0 or 1): the last colour
            if (functions.Count == 0)
                functions.Add(Interpolation(stops[^1], stops[^1], alpha));

            if (functions.Count == 1)
                return functions[0];

            var encode = new PdfArray();
            foreach (var _ in functions)
                encode.Add(0).Add(1);

            return new PdfDictionary()
                .Set("FunctionType", new PdfInteger(3))
                .Set("Domain", new PdfArray(0, 1))
                .Set("Functions", new PdfArray(functions))
                .Set("Bounds", PdfArray.Reals([.. bounds]))
                .Set("Encode", encode);
        }

        private static PdfDictionary Interpolation(GradientStop from, GradientStop to, bool alpha) => new PdfDictionary()
            .Set("FunctionType", new PdfInteger(2))
            .Set("Domain", new PdfArray(0, 1))
            .Set("C0", Components(from, alpha))
            .Set("C1", Components(to, alpha))
            .Set("N", new PdfInteger(1));

        private static PdfArray Components(GradientStop stop, bool alpha)
        {
            var c = stop.Color;
            return alpha
                ? new PdfArray(new PdfReal(c.Alpha / 255.0, 3))
                : new PdfArray(new PdfReal(c.Red / 255.0, 3), new PdfReal(c.Green / 255.0, 3), new PdfReal(c.Blue / 255.0, 3));
        }

        /// <summary>
        /// A stitching function over <paramref name="start"/>…<paramref name="end"/> that runs the function of the stops once
        /// per whole period of t (reflect: backwards in the odd periods).
        /// </summary>
        private static PdfDictionary PeriodicFunction(PdfReference stopsFunction, double start, double end, bool reflect)
        {
            var functions = new PdfArray();
            var bounds = new List<double>();
            var encode = new PdfArray();

            for (var k = Math.Floor(start); k < end; k++)
            {
                var low = Math.Max(start, k);
                var high = Math.Min(end, k + 1);

                if (high <= low)
                    continue;

                if (functions.Count > 0)
                    bounds.Add(low);

                functions.Add(stopsFunction);

                var e0 = low - k;
                var e1 = high - k;

                if (reflect && Math.Abs(k % 2) == 1)
                    (e0, e1) = (1 - e0, 1 - e1);

                encode.Add(new PdfReal(e0, 6)).Add(new PdfReal(e1, 6));
            }

            return new PdfDictionary()
                .Set("FunctionType", new PdfInteger(3))
                .Set("Domain", PdfArray.Reals(start, end))
                .Set("Functions", functions)
                .Set("Bounds", PdfArray.Reals([.. bounds]))
                .Set("Encode", encode);
        }

        /// <summary>
        /// The range of t a linear gradient takes over the area (the projection of its corners on the axis), widened to whole
        /// periods' worth of 0…1; null when the axis is degenerate or the range needs too many periods.
        /// </summary>
        private static (double Start, double End)? LinearRange(double x0, double y0, double dx, double dy,
            ReadOnlySpan<(double X, double Y)> corners)
        {
            var length = dx * dx + dy * dy;
            if (length == 0 || corners.Length == 0)
                return null;

            double min = 0, max = 1;
            foreach (var (x, y) in corners)
            {
                var t = ((x - x0) * dx + (y - y0) * dy) / length;
                min = Math.Min(min, t);
                max = Math.Max(max, t);
            }

            return Limit(min, max);
        }

        /// <summary>
        /// The range of t a radial gradient takes over the area. For each corner the t of the circles through it (the roots
        /// of |p − c(t)| = r(t) with r(t) ≥ 0); the end where the radius reaches 0 bounds the range. Null when the radius is
        /// constant (a cylinder, which never covers the area) or the range needs too many periods.
        /// </summary>
        private static (double Start, double End)? RadialRange(double x0, double y0, double r0, double dx, double dy, double dr,
            ReadOnlySpan<(double X, double Y)> corners)
        {
            if (dr == 0 || corners.Length == 0)
                return null;

            double min = 0, max = 1;

            // (dx² + dy² − dr²)·t² − 2·(q·d + r0·dr)·t + (q² − r0²) = 0, q = p − c0
            var a = dx * dx + dy * dy - dr * dr;
            Span<double> roots = stackalloc double[2];

            foreach (var (x, y) in corners)
            {
                var qx = x - x0;
                var qy = y - y0;
                var b = -2 * (qx * dx + qy * dy + r0 * dr);
                var c = qx * qx + qy * qy - r0 * r0;

                var count = 0;

                if (Math.Abs(a) < 1e-12)
                {
                    if (b != 0)
                        roots[count++] = -c / b;
                }
                else
                {
                    var discriminant = b * b - 4 * a * c;
                    if (discriminant >= 0)
                    {
                        var root = Math.Sqrt(discriminant);
                        roots[count++] = (-b + root) / (2 * a);
                        roots[count++] = (-b - root) / (2 * a);
                    }
                }

                for (var i = 0; i < count; i++)
                {
                    if (r0 + roots[i] * dr < 0)
                        continue;

                    min = Math.Min(min, roots[i]);
                    max = Math.Max(max, roots[i]);
                }
            }

            // no circle of negative radius: the range ends where the radius is 0
            var zero = -r0 / dr;
            if (dr > 0)
                min = zero;
            else
                max = zero;

            return Limit(min, max);
        }

        private static (double Start, double End)? Limit(double min, double max)
        {
            if (!double.IsFinite(min) || !double.IsFinite(max) || max <= min || max - min > MaxPeriods)
                return null;

            return (min, max);
        }
    }
}
