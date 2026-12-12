using System;

namespace LitoPDF.Pdf.Content
{
    /// <summary>
    /// An affine transformation <c>[a b c d e f]</c> in the convention of ISO 32000-1 section 8.3.3: a point (x, y) maps to
    /// (a·x + c·y + e, b·x + d·y + f), and <c>A.Then(B)</c> applies A first, then B (PDF's <c>A × B</c>).
    /// Doubles, so the long chains of translations of a layout do not accumulate rounding.
    /// </summary>
    internal readonly record struct PdfMatrix(double A, double B, double C, double D, double E, double F)
    {
        public static PdfMatrix Identity => new(1, 0, 0, 1, 0, 0);

        public static PdfMatrix Translation(double x, double y) => new(1, 0, 0, 1, x, y);

        public static PdfMatrix Scaling(double x, double y) => new(x, 0, 0, y, 0, 0);

        /// <summary>Rotation by <paramref name="degrees"/>; in the Y-down space of the layout a positive angle turns clockwise, as in Skia.</summary>
        public static PdfMatrix Rotation(double degrees)
        {
            var radians = degrees * Math.PI / 180;
            var (sin, cos) = Math.SinCos(radians);

            // exact values at the right angles, which the layout uses most (SimpleRotate)
            if (degrees % 90 == 0)
            {
                sin = Math.Round(sin);
                cos = Math.Round(cos);
            }

            return new PdfMatrix(cos, sin, -sin, cos, 0, 0);
        }

        /// <summary>This transformation followed by <paramref name="next"/>.</summary>
        public PdfMatrix Then(PdfMatrix next) => new(
            A * next.A + B * next.C,
            A * next.B + B * next.D,
            C * next.A + D * next.C,
            C * next.B + D * next.D,
            E * next.A + F * next.C + next.E,
            E * next.B + F * next.D + next.F);

        public (double X, double Y) Transform(double x, double y) => (A * x + C * y + E, B * x + D * y + F);

        /// <summary>Only a translation and an axis-aligned scale (no rotation, no skew), so a rectangle stays a rectangle.</summary>
        public bool IsAxisAligned => B == 0 && C == 0;

        /// <summary>
        /// Whether the transformation keeps angles and scales every direction by the same factor (translation, rotation,
        /// uniform scaling, mirroring), so a line width is the same in every direction.
        /// </summary>
        public bool IsConformal
        {
            get
            {
                var first = A * A + B * B;
                var tolerance = 1e-6 * Math.Max(first, 1e-12);
                return Math.Abs(first - (C * C + D * D)) <= tolerance && Math.Abs(A * C + B * D) <= tolerance;
            }
        }

        /// <summary>The inverse transformation, or false when the matrix is singular (it maps the plane onto a line or a point).</summary>
        public bool TryInvert(out PdfMatrix inverse)
        {
            var determinant = A * D - B * C;

            if (determinant == 0 || !double.IsFinite(determinant))
            {
                inverse = default;
                return false;
            }

            inverse = new PdfMatrix(
                D / determinant, -B / determinant,
                -C / determinant, A / determinant,
                (C * F - D * E) / determinant, (B * E - A * F) / determinant);
            return true;
        }

        /// <summary>The matrix of a Skia transformation (no perspective): x' = ScaleX·x + SkewX·y + TransX, y' = SkewY·x + ScaleY·y + TransY.</summary>
        public static PdfMatrix FromSkia(SkiaSharp.SKMatrix m) => new(m.ScaleX, m.SkewY, m.SkewX, m.ScaleY, m.TransX, m.TransY);

        /// <summary>The factor by which the transformation scales lengths on average (square root of the determinant).</summary>
        public double LengthScale => Math.Sqrt(Math.Abs(A * D - B * C));

        /// <summary>The bounding box (left, bottom, right, top) of the rectangle (x, y, width, height) after the transformation.</summary>
        public (double Left, double Bottom, double Right, double Top) TransformBounds(double x, double y, double width, double height)
        {
            var (x1, y1) = Transform(x, y);
            var (x2, y2) = Transform(x + width, y);
            var (x3, y3) = Transform(x + width, y + height);
            var (x4, y4) = Transform(x, y + height);

            return (Math.Min(Math.Min(x1, x2), Math.Min(x3, x4)),
                Math.Min(Math.Min(y1, y2), Math.Min(y3, y4)),
                Math.Max(Math.Max(x1, x2), Math.Max(x3, x4)),
                Math.Max(Math.Max(y1, y2), Math.Max(y3, y4)));
        }
    }
}
